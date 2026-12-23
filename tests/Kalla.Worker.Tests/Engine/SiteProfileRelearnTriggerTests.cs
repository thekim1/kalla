using System.Text.Json;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.CommandJobs;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A-46 (connectors design §5.6 <i>Re-learning</i>): when a crawl's run finishes, its report gets a <c>siteProfiles</c> section
/// comparing the host's parses in the run with the parses before it under the applied version. The umea.se redesign's numbers
/// (<see cref="Processing.SiteProfileRelearnCheckTests"/>: every page's profile root gone) are a drop that enqueues a
/// re-learning of the host; the same host not yet due gets it delayed until it is (<c>scheduled</c>); the corpus parsed again is
/// no drop; and parses older than the applied version are not its baseline.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class SiteProfileRelearnTriggerTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    // Measured on the corpus and its redesign under the umea.se profile (SiteProfileRelearnCheckTests).
    private const string Corpus = """{"emptyRoot":0,"boilerplateShare":0.4543,"chars":1634}""";
    private const string Redesigned = """{"emptyRoot":1,"boilerplateShare":0.4546,"chars":1634}""";

    [Fact]
    public async Task A_redesign_in_a_runs_parses_is_a_drop_that_enqueues_a_re_learning_of_the_host()
    {
        var host = $"h{Guid.NewGuid():N}.example.se";
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/start" }, sitemaps = new[] { $"https://{host}/sitemap.xml" } });
        try
        {
            var profileId = await ProfileAsync(seed, host, appliedDaysAgo: 30, nextLearnAfter: null);
            var runId = await RunAsync(seed);
            await ObservationsAsync(seed, host, Corpus, DateTimeOffset.UtcNow.AddDays(-3));
            await ObservationsAsync(seed, host, Redesigned, DateTimeOffset.UtcNow);

            var jobs = await AfterRunAsync(seed, runId);

            var job = jobs.ShouldHaveSingleItem();
            (job.Class, job.DedupKey).ShouldBe((JobClasses.Preview, JobDedupKeys.SiteProfileLearn(seed.Classification, host)));
            using (var payload = JsonDocument.Parse(job.Payload))
            {
                var learn = ContractJson.Deserialize<SiteProfileLearnPayload>(payload.RootElement);
                (learn.Url, learn.Relearn, learn.SourceId, learn.RunId).ShouldBe(($"https://{host}/start", true, seed.SourceId, runId));
                learn.Sitemaps.ShouldBe([$"https://{host}/sitemap.xml"]);
            }

            var section = await SectionAsync(runId);
            section.GetProperty("host").GetString().ShouldBe(host);
            (section.GetProperty("pages").GetInt32(), section.GetProperty("baselinePages").GetInt32()).ShouldBe((6, 6));
            (section.GetProperty("emptyRootRate").GetProperty("baseline").GetDouble(), section.GetProperty("emptyRootRate").GetProperty("run").GetDouble())
                .ShouldBe((0.0, 1.0));
            section.GetProperty("drop").EnumerateArray().Select(r => r.GetString()).ShouldBe(["emptyRoot"]);
            section.GetProperty("relearn").GetString().ShouldBe("enqueued");
            section.TryGetProperty("relearnAfter", out _).ShouldBeFalse("nothing to wait for");

            // Not due yet (re-learned inside the week): the re-learning waits in the queue until the host is due, so later runs
            // whose parses join the baseline cannot talk the drop away.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "NextLearnAfter" = now() + interval '3 days' WHERE "Id" = $1""", profileId);
            var delayed = (await AfterRunAsync(seed, runId)).ShouldHaveSingleItem();
            delayed.Delay.ShouldBeInRange(TimeSpan.FromDays(3) - TimeSpan.FromMinutes(5), TimeSpan.FromDays(3));
            var scheduled = await SectionAsync(runId);
            scheduled.GetProperty("relearn").GetString().ShouldBe("scheduled");
            scheduled.GetProperty("relearnAfter").GetDateTimeOffset().ShouldBe(
                await Sql.ScalarAsync<DateTime>(database.Connection(null), """SELECT "NextLearnAfter" FROM content."SiteProfiles" WHERE "Id" = $1""", profileId),
                TimeSpan.FromMilliseconds(1), "the date the run page shows");

            // The run is finished again (its waiting deletions confirmed) after the re-learning: its outcome stays, and the
            // same run sets off no second one.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Runs" SET "Report" = jsonb_set("Report", '{siteProfiles,0}', "Report" #> '{siteProfiles,0}' || '{"outcome":"proposed","version":2}') WHERE "Id" = $1
                """, runId);
            (await AfterRunAsync(seed, runId)).ShouldBeEmpty();
            var kept = await SectionAsync(runId);
            (kept.GetProperty("relearn").GetString(), kept.GetProperty("outcome").GetString(), kept.GetProperty("version").GetInt32()).ShouldBe(("scheduled", "proposed", 2));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task The_corpus_parsed_again_is_no_drop_and_parses_before_the_applied_version_are_no_baseline()
    {
        var host = $"h{Guid.NewGuid():N}.example.se";
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{host}/" } });
        try
        {
            await ProfileAsync(seed, host, appliedDaysAgo: 2, nextLearnAfter: null);
            var runId = await RunAsync(seed);
            // Older than the applied version: the redesign under an earlier profile, not this one's baseline.
            await ObservationsAsync(seed, host, Redesigned, DateTimeOffset.UtcNow.AddDays(-5));
            await ObservationsAsync(seed, host, Corpus, DateTimeOffset.UtcNow.AddDays(-1));
            await ObservationsAsync(seed, host, Corpus, DateTimeOffset.UtcNow);

            (await AfterRunAsync(seed, runId)).ShouldBeEmpty();
            var section = await SectionAsync(runId);
            section.GetProperty("baselinePages").GetInt32().ShouldBe(6, "only the parses since the version was applied");
            section.GetProperty("drop").GetArrayLength().ShouldBe(0);
            section.GetProperty("relearn").GetString().ShouldBe("none");

            // Negative proof: with the older parses counted, the same run would look like a recovery, not a steady host.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."SiteProfileVersions" v SET "AppliedAt" = now() - interval '30 days'
                FROM content."SiteProfiles" p WHERE p."AppliedVersionId" = v."Id" AND p."Host" = $1
                """, host);
            (await AfterRunAsync(seed, runId)).ShouldBeEmpty();
            (await SectionAsync(runId)).GetProperty("baselinePages").GetInt32().ShouldBe(12);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private async Task<IReadOnlyList<JobRequest>> AfterRunAsync(SourceSeed seed, Guid runId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(RagDatabase.Worker));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        var jobs = await SiteProfileRelearnTriggers.AfterRunAsync(connection, transaction, runId, seed.SourceId, seed.Classification, seed.DepartmentId,
            DateTimeOffset.UtcNow, Ct);
        await transaction.CommitAsync(Ct);
        return jobs;
    }

    private async Task<JsonElement> SectionAsync(Guid runId)
    {
        var json = await Sql.ScalarAsync<string>(database.Connection(null), """SELECT ("Report" -> 'siteProfiles')::text FROM content."Runs" WHERE "Id" = $1""", runId);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.EnumerateArray().ShouldHaveSingleItem().Clone();
    }

    private async Task<Guid> ProfileAsync(SourceSeed seed, string host, int appliedDaysAgo, DateTimeOffset? nextLearnAfter)
    {
        var (profileId, versionId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt", "NextLearnAfter") VALUES ($1, $2, $3, now(), $4)
            """, profileId, seed.Classification, host, (object?)nextLearnAfter ?? DBNull.Value);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
            VALUES ($2, $1, 1, '{}'::jsonb, 'manual', 'applied', 'system:worker', now() - make_interval(days => $3), now() - make_interval(days => $3), 'system:worker')
            """, profileId, versionId, appliedDaysAgo);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "AppliedVersionId" = $2 WHERE "Id" = $1""", profileId, versionId);
        return profileId;
    }

    /// <summary>A crawl run that started an hour ago.</summary>
    private async Task<Guid> RunAsync(SourceSeed seed)
    {
        var runId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Worker), """
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "Phase", "State", "StartedAt",
                                       "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd")
            VALUES ($1, $2, $3, 'sync', 'manual', 'reconcile', 'running', now() - interval '1 hour', 0, 0, 0, 0, 0, 0, 0)
            """, runId, seed.SourceId, seed.Classification);
        return runId;
    }

    /// <summary>Six HTML documents of the source on the host, each parsed once at <paramref name="at"/> with <paramref name="metrics"/>.</summary>
    private async Task ObservationsAsync(SourceSeed seed, string host, string metrics, DateTimeOffset at)
    {
        for (var i = 0; i < 6; i++)
        {
            var document = await CommandSeeds.DocumentAsync(database, seed, $"https://{host}/sida-{Guid.NewGuid():N}");
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score", "Metrics", "ObservedAt")
                VALUES ($1, $2, $3, $4, '/*', 'text/html', 'html', 0.8, $5::jsonb, $6)
                """, Guid.CreateVersion7(), seed.Classification, document, host, metrics, at);
        }
    }
}
