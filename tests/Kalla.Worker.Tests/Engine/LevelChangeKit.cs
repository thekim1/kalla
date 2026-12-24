using System.Net;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A change of a source's level as the tests of it need it: the admin's write, the scheduler's pass, the nightly sweeps, and what is left
/// at a level, read from the tables and from the files of the blob store itself.
/// </summary>
internal static class LevelChangeKit
{
    /// <summary>The worker's own scheduler stays out of the way: the tests run its pass themselves.</summary>
    public static readonly Dictionary<string, string?> QuietScheduler = new() { ["Worker:SchedulerSeconds"] = "600" };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The admin's change: the source's level, its knowledge base <c>internal</c> either way.</summary>
    public static async Task<SourceSeed> SetLevelAsync(RagDatabaseFixture database, SourceSeed seed, string level)
    {
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """UPDATE config."Collections" SET "Classification" = 'internal' WHERE "Id" = $1""", seed.CollectionId);
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """UPDATE config."Sources" SET "Classification" = $2 WHERE "Id" = $1""", seed.SourceId, level);
        return seed with { Classification = level };
    }

    public static SyncScheduler Scheduler(RagDatabaseFixture database)
    {
        var db = database.Database(RagDatabase.Worker);
        return new SyncScheduler(db, database.Queue(RagDatabase.Worker), new EngineSettings(db, TimeProvider.System, NullLogger<EngineSettings>.Instance), new RunStore(db),
            Options.Create(new WorkerOptions()), TimeProvider.System, NullLogger<SyncScheduler>.Instance);
    }

    /// <summary>One pass of the scheduler, and the run its sync of the source opens.</summary>
    public static async Task<Guid> LevelRunAsync(RagDatabaseFixture database, SourceSeed seed)
    {
        (await Scheduler(database).TickAsync(Ct)).ShouldBe(1, "the change starts one sync, at the scheduler's next pass");
        return await Sql.ScalarAsync<Guid>(database.Connection(null), """
            SELECT "Id" FROM content."Jobs" WHERE "Class" = 'sync' AND "Payload" ->> 'sourceId' = $1 AND "Payload" ->> 'trigger' = 'config-change'
            ORDER BY "EnqueuedAt" DESC LIMIT 1
            """, seed.SourceId.ToString());
    }

    /// <summary>Waits until the source has no claim at another level than its own: its sync has just ended, and removes them last.</summary>
    public static async Task ClaimsLeftAsync(RagDatabaseFixture database, SourceSeed seed)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (await Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."CrawlClaims" c JOIN config."Sources" s ON s."Id" = c."SourceId" WHERE s."Id" = $1 AND c."Classification" <> s."Classification"
            """, seed.SourceId) > 0)
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(10));
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>The night's sweeps, as the maintenance runs them on the weekly night of every upload source, with every tombstone past the purge delay.</summary>
    public static async Task SweepAsync(RagDatabaseFixture database, IServiceProvider services)
    {
        await services.GetRequiredService<DocumentPurge>().RunAsync(Ct);
        await services.GetRequiredService<QuarantinePurge>().RunAsync(Ct);
        await services.GetRequiredService<LeftLevelSweep>().RunAsync(Ct);
        foreach (var source in await Sql.ScalarAsync<Guid[]>(database.Connection(null), """SELECT coalesce(array_agg("Id"), '{}') FROM config."Sources" WHERE "Type" = 'upload'"""))
        {
            await services.GetRequiredService<UnusedUploads>().OfSourceAsync(source, Ct);
        }

        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '40 days'""");
        await services.GetRequiredService<BlobPurgeSweep>().RunAsync(Ct);
    }

    /// <summary>
    /// One night of the source: its runs become a day older, the drift sweep and, half an hour later, the maintenance run, and the sync it starts ends, a job that waits for the next
    /// hour (a spent budget) on its last attempt. Returns how many syncs it started.
    /// </summary>
    public static async Task<int> NightAsync(RagDatabaseFixture database, IServiceProvider services, SourceSeed seed)
    {
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Runs" SET "StartedAt" = "StartedAt" - interval '1 day' WHERE "SourceId" = $1""", seed.SourceId);
        await services.GetRequiredService<DriftSweep>().RunAsync(Ct);
        await IdleAsync(database, seed);
        var before = await SyncsAsync();
        await services.GetRequiredService<MaintenanceService>().RunAsync(Ct);
        (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "the night's sync is the only one");
        await IdleAsync(database, seed);
        return (int)(await SyncsAsync() - before);

        Task<long> SyncsAsync() => Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Runs" WHERE "SourceId" = $1 AND "Kind" = 'sync'
            """, seed.SourceId);
    }

    /// <summary>Waits until the source has no run and no job going on.</summary>
    public static async Task IdleAsync(RagDatabaseFixture database, SourceSeed seed)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (await Sql.ScalarAsync<long>(database.Connection(null), """
            WITH hurried AS (UPDATE content."Jobs" SET "AvailableAt" = now(), "MaxAttempts" = "Attempts" + 1
                              WHERE "State" = 'queued' AND "Attempts" > 0 AND "Class" = 'embed' AND "AvailableAt" > now() RETURNING 1)
            SELECT (SELECT count(*) FROM content."Runs" WHERE "SourceId" = $1 AND "State" = 'running')
                 + (SELECT count(*) FROM content."Jobs" WHERE "State" IN ('queued', 'running') AND "Class" <> 'eval'
                       AND ("Payload" ->> 'sourceId' = $1::text OR "RunId" IN (SELECT "Id" FROM content."Runs" WHERE "SourceId" = $1)))
                 + (SELECT count(pg_notify('rag_jobs', 'embed')) FROM hurried)
            """, seed.SourceId) > 0)
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(90));
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>
    /// Everything of the source at <paramref name="level"/>: rows of its documents, sets, chunks, claims and slots, and every file of the
    /// blob store that names the level, or that is stored as only the level stores it (plain at <c>public</c>, <c>URB2</c> at others).
    /// </summary>
    public static async Task<IReadOnlyList<string>> AtAsync(RagDatabaseFixture database, SourceSeed seed, DirectoryInfo blobs, string level)
    {
        var left = new List<string>();
        await using (var connection = new NpgsqlConnection(database.Connection(null)))
        {
            await connection.OpenAsync(Ct);
            await using var command = new NpgsqlCommand("""
                SELECT 'document ' || "CanonicalIdentity" FROM content."Documents" WHERE "SourceId" = $1 AND "Classification" = $2
                UNION ALL SELECT 'set ' || s."State" || ' ' || d."CanonicalIdentity" FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId"
                           WHERE d."SourceId" = $1 AND s."Classification" = $2
                UNION ALL SELECT DISTINCT 'chunks ' || d."CanonicalIdentity" FROM content."Chunks" c JOIN content."Documents" d ON d."Id" = c."DocumentId"
                           WHERE d."SourceId" = $1 AND c."Classification" = $2
                UNION ALL SELECT 'claim ' || encode("UrlHash", 'hex') FROM content."CrawlClaims" WHERE "SourceId" = $1 AND "Classification" = $2
                UNION ALL SELECT 'frontier ' || f."Url" FROM content."CrawlFrontier" f WHERE f."Classification" = $2
                           AND NOT EXISTS (SELECT 1 FROM content."CrawlClaims" c WHERE c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash")
                UNION ALL SELECT 'slot ' || "FileName" FROM content."Uploads" WHERE "SourceId" = $1 AND "Classification" = $2
                UNION ALL SELECT 'quarantined ' || coalesce("Name", "Url") FROM content."QuarantinedFiles" WHERE "SourceId" = $1 AND "Classification" = $2
                """, connection) { Parameters = { new() { Value = seed.SourceId }, new() { Value = level } } };
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                left.Add(reader.GetString(0));
            }
        }

        var files = new List<string>();
        foreach (var file in blobs.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            var key = Path.GetRelativePath(blobs.FullName, file.FullName).Replace('\\', '/');
            var parts = key.Split('/');
            if (parts is ["raw" or "parse" or "stages", var at, ..])
            {
                if (at == level)
                {
                    files.Add(key);
                }
            }
            else if (parts is ["quarantine", ..] or ["uploads", _, not "batches", _])
            {
                var start = new byte[4];
                await using var stream = file.OpenRead();
                var read = await stream.ReadAsync(start, Ct);
                if (read == 4 && start.AsSpan().SequenceEqual("URB2"u8) != (level == Classification.Public))
                {
                    files.Add(key);
                }
            }
        }

        // The stage outputs of those files, and of files that are gone.
        left.AddRange(files.Select(f => "file " + f));
        left.Sort(StringComparer.Ordinal);
        return left;
    }

    /// <summary>The <c>NodeOutputs</c> rows whose blob is one of <paramref name="files"/> (a parse output's is a prefix).</summary>
    public static async Task<long> OutputRowsAsync(RagDatabaseFixture database, IEnumerable<string> files) =>
        await Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."NodeOutputs" n WHERE EXISTS (SELECT 1 FROM unnest($1::text[]) f WHERE f = n."BlobPath" OR starts_with(f, n."BlobPath" || '/'))
            """, (object)files.Select(f => f.StartsWith("file ", StringComparison.Ordinal) ? f[5..] : f).ToArray());

    /// <summary>Whether any file of the store holds <paramref name="text"/> as it is.</summary>
    public static async Task<IReadOnlyList<string>> ReadableAsync(DirectoryInfo blobs, string text)
    {
        var found = new List<string>();
        foreach (var file in blobs.EnumerateFiles("*", SearchOption.AllDirectories))
        {
            if ((await File.ReadAllBytesAsync(file.FullName, Ct)).AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0)
            {
                found.Add(Path.GetRelativePath(blobs.FullName, file.FullName));
            }
        }

        return found;
    }

    /// <summary>
    /// Asks again and again, in one statement each time, as a search does, how many of the source's documents answer, until it is
    /// disposed; <see cref="Answers.Fewest"/> is the smallest answer.
    /// </summary>
    public static Answers Watch(RagDatabaseFixture database, SourceSeed seed) => new(database, seed);

    internal sealed class Answers : IAsyncDisposable
    {
        private readonly CancellationTokenSource _stop = new();
        private readonly Task _asking;

        public Answers(RagDatabaseFixture database, SourceSeed seed) => _asking = AskAsync(database.Connection(null), seed);

        public long Fewest { get; private set; } = long.MaxValue;

        public int Asked { get; private set; }

        public async ValueTask DisposeAsync()
        {
            await _stop.CancelAsync();
            await _asking;
            _stop.Dispose();
        }

        private async Task AskAsync(string connectionString, SourceSeed seed)
        {
            await using var connection = new NpgsqlConnection(connectionString);
            await connection.OpenAsync(Ct);
            while (!_stop.IsCancellationRequested)
            {
                await using var command = new NpgsqlCommand("""
                    SELECT count(DISTINCT c."DocumentId") FROM content."Chunks" c
                      JOIN content."Documents" d ON d."Id" = c."DocumentId" AND d."DeletedAt" IS NULL
                      JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" AND s."Id" = c."ChunkSetId" AND s."State" = 'live'
                     WHERE d."SourceId" = $1 AND c."DeletedAt" IS NULL AND c."Classification" IN ('public', 'internal') AND d."Classification" IN ('public', 'internal')
                    """, connection) { Parameters = { new() { Value = seed.SourceId } } };
                Fewest = Math.Min(Fewest, (long)(await command.ExecuteScalarAsync(Ct))!);
                Asked++;
                await Task.Delay(5, CancellationToken.None);
            }
        }
    }
}

/// <summary>A gateway that refuses for good the embeddings of a text, or has no budget for them.</summary>
internal sealed class Refusals
{
    public volatile string? Text;

    /// <summary>The embeddings of this text answer that the budget is spent.</summary>
    public volatile string? Unpaid;

    public DelegatingHandler Handler() => new Refuser(this);

    private sealed class Refuser(Refusals refusals) : DelegatingHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            return refusals.Text is { } text && body.Contains(text, StringComparison.Ordinal) ? Refusal(HttpStatusCode.BadRequest, "refused")
                : refusals.Unpaid is { } unpaid && body.Contains(unpaid, StringComparison.Ordinal) ? Refusal(HttpStatusCode.PaymentRequired, "budget_exceeded")
                : await base.SendAsync(request, cancellationToken);
        }

        private static HttpResponseMessage Refusal(HttpStatusCode status, string code) =>
            new(status) { Content = new StringContent($$$"""{"error":{"message":"{{{code}}}","type":"invalid_request_error","code":"{{{code}}}"}}""") };
    }
}
