using System.Reflection;
using System.Text.Json;
using Npgsql;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.CommandJobs;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The re-learning trigger as a reader of <c>ParseObservations</c> (connectors design §5.6): a baseline of rows from before
/// the columns were widened (the strategy cut to 30 characters, no rule or build) compares with a run's whole rows as equals,
/// since the comparison reads the media type and the metrics only; and its query still finds both sides by their indexes.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class ParseObservationReaderTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private const string Metrics = """{"emptyRoot":0,"boilerplateShare":0.4543,"chars":1634}""";

    [Theory]
    [InlineData("text/html")]
    [InlineData("application/xhtml+xml")]
    public async Task A_baseline_of_cut_rows_and_a_run_of_whole_rows_is_no_drop(string mediaType)
    {
        var (seed, host, runId) = await RunAsync();
        try
        {
            var whole = $"parse=html(profile={host}@1)";
            await ObservationsAsync(seed, host, mediaType, whole[..30], DateTimeOffset.UtcNow.AddDays(-3));
            await ObservationsAsync(seed, host, mediaType, whole, DateTimeOffset.UtcNow);

            await using var connection = new NpgsqlConnection(database.Connection(RagDatabase.Worker));
            await connection.OpenAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            (await SiteProfileRelearnTriggers.AfterRunAsync(connection, transaction, runId, seed.SourceId, seed.Classification, seed.DepartmentId, DateTimeOffset.UtcNow, Ct))
                .ShouldBeEmpty();
            await transaction.CommitAsync(Ct);

            using var section = JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
                """SELECT ("Report" -> 'siteProfiles' -> 0)::text FROM content."Runs" WHERE "Id" = $1""", runId));
            (section.RootElement.GetProperty("pages").GetInt32(), section.RootElement.GetProperty("baselinePages").GetInt32()).ShouldBe((6, 6), "both sides count");
            section.RootElement.GetProperty("drop").GetArrayLength().ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task The_triggers_query_reads_the_run_and_the_baseline_by_index()
    {
        var (seed, host, runId) = await RunAsync();
        try
        {
            await ObservationsAsync(seed, host, "text/html", "html", DateTimeOffset.UtcNow);
            var sql = (string)typeof(SiteProfileRelearnTriggers).GetField("QualitySql", BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
            await using var connection = new NpgsqlConnection(database.Connection(null));
            await connection.OpenAsync(Ct);
            await using var transaction = await connection.BeginTransactionAsync(Ct); // rolled back with its rows and statistics
            await using (var fill = new NpgsqlCommand("""
                INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score", "Metrics", "ObservedAt")
                SELECT gen_random_uuid(), 'internal', gen_random_uuid(), 'h' || i % 200 || '.example.se', '/kommun/' || i % 50 || '/*', 'text/html', 'html', 0.8, '{}', now() - make_interval(mins => i * 5)
                FROM generate_series(30, 30000) i;
                ANALYZE content."ParseObservations";
                """, connection, transaction))
            {
                await fill.ExecuteNonQueryAsync(Ct);
            }

            var plan = new List<string>();
            await using (var explain = new NpgsqlCommand("EXPLAIN " + sql, connection, transaction)
            {
                Parameters = { Db.P(runId), Db.P(seed.SourceId), Db.P(seed.Classification), Db.P(SiteProfileRelearnTriggers.BaselineDays) },
            })
            await using (var reader = await explain.ExecuteReaderAsync(Ct))
            {
                while (await reader.ReadAsync(Ct))
                {
                    plan.Add(reader.GetString(0));
                }
            }

            var text = string.Join('\n', plan);
            TestContext.Current.TestOutputHelper?.WriteLine(text);
            text.ShouldNotContain("Seq Scan on \"ParseObservations\"");
            text.ShouldContain("IX_ParseObservations_Classification_Domain_ObservedAt");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>A crawl source with a profile applied to its host 30 days ago and a run that started an hour ago.</summary>
    private async Task<(SourceSeed Seed, string Host, Guid RunId)> RunAsync()
    {
        var host = $"h{Guid.NewGuid():N}.example.se";
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        var (profileId, versionId, runId) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt") VALUES ($1, $2, $3, now())
            """, profileId, seed.Classification, host);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
            VALUES ($2, $1, 1, '{}'::jsonb, 'manual', 'applied', 'system:worker', now() - interval '30 days', now() - interval '30 days', 'system:worker')
            """, profileId, versionId);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "AppliedVersionId" = $2 WHERE "Id" = $1""", profileId, versionId);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "Phase", "State", "StartedAt")
            VALUES ($1, $2, $3, 'sync', 'manual', 'reconcile', 'running', now() - interval '1 hour')
            """, runId, seed.SourceId, seed.Classification);
        return (seed, host, runId);
    }

    /// <summary>Six documents of the source on the host, each parsed once at <paramref name="at"/>.</summary>
    private async Task ObservationsAsync(SourceSeed seed, string host, string mediaType, string strategy, DateTimeOffset at)
    {
        for (var i = 0; i < 6; i++)
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://{host}/sida-{Guid.NewGuid():N}");
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score", "Metrics", "ObservedAt")
                VALUES ($1, $2, $3, $4, '/*', $5, $6, 0.8, $7::jsonb, $8)
                """, Guid.CreateVersion7(), seed.Classification, document, host, mediaType, strategy, Metrics, at);
        }
    }
}
