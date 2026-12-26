using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Processing.Embedding;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>A seeded source and the config rows around it.</summary>
internal sealed record SourceSeed(Guid SourceId, Guid CollectionId, Guid DepartmentId, Guid PipelineId, Guid VersionId, string Classification);

/// <summary>
/// Blocks embedding requests while armed (only those whose body contains <see cref="Only"/>, when set); counts the
/// requests that reached it.
/// </summary>
internal sealed class EmbeddingGate : DelegatingHandler
{
    private volatile TaskCompletionSource _open = Opened();
    private int _requests;

    public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>When set, an armed gate blocks only the requests whose body contains this text.</summary>
    public string? Only { get; set; }

    /// <summary>Embedding requests sent through the gate (every gateway call of the worker).</summary>
    public int Requests => Volatile.Read(ref _requests);

    public void Arm() => _open = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Open() => _open.TrySetResult();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requests);
        var gate = _open;
        if (!gate.Task.IsCompleted && (Only is not { } only ||
            (request.Content is not null && (await request.Content.ReadAsStringAsync(cancellationToken)).Contains(only, StringComparison.Ordinal))))
        {
            Blocked.TrySetResult();
            await gate.Task.WaitAsync(cancellationToken);
        }

        return await base.SendAsync(request, cancellationToken);
    }

    private static TaskCompletionSource Opened()
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        source.SetResult();
        return source;
    }
}

/// <summary>
/// The engine end to end on the test database: config rows for a URL-list source, the in-process Kestrel test site
/// (connectors design §18), the FakeGateway in process for embeddings, and a worker with the engine (Program.cs's wiring)
/// whose egress, DNS and host budget point at the site.
/// </summary>
internal static class EngineKit
{
    public static readonly Guid ProfileId = Guid.Parse("01929b6e-0000-7000-8000-0000000e1e01");
    public const int Dimensions = 1024;

    /// <summary>The finalizer's interval in the engine tests: a run takes two passes (reconcile, then finish), so it sets the pace of every run.</summary>
    public const double FinalizerSeconds = 0.2;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A web page with enough text to chunk; <paramref name="extra"/> is added to the body.</summary>
    public static string Page(string title, string extra = "") => $$"""
        <!doctype html><html lang="sv"><head><title>{{title}}</title></head><body><main>
        <h1>{{title}}</h1>
        <p>Umeå kommun ansvarar för {{title}}. Här finns information om hur du ansöker, vad det kostar och vem du kontaktar.</p>
        <h2>Så ansöker du</h2>
        <p>Du ansöker via e-tjänsten. Handläggningstiden är normalt fyra veckor. {{extra}}</p>
        </main></body></html>
        """;

    public static async Task<TestSite> SiteAsync(Func<string, HttpContext, Task<IResult>> page) =>
        await TestSite.StartAsync(app => app.MapGet("/p/{name}", (string name, HttpContext context) => page(name, context)));

    /// <summary>
    /// Clears what earlier tests' sites left in the frontier at <paramref name="site"/>'s port: a port can come again, the rows stay
    /// across tests, and they would answer for this one's addresses.
    /// </summary>
    public static Task ForgetPortAsync(RagDatabaseFixture database, TestSite site) => Sql.ExecuteAsync(database.Connection(null), """
        WITH rows AS (DELETE FROM content."CrawlFrontier" WHERE "Host" LIKE '%:' || $1::text RETURNING "Classification", "UrlHash")
        DELETE FROM content."CrawlClaims" c USING rows WHERE c."Classification" = rows."Classification" AND c."UrlHash" = rows."UrlHash"
        """, site.Port);

    public static IResult Html(string body) => Results.Content(body, "text/html; charset=utf-8");

    public static Task<SourceSeed> SeedUrlListAsync(RagDatabaseFixture database, IEnumerable<Uri> urls, string collectionClassification = Classification.Internal) =>
        SeedAsync(database, SourceTypes.UrlList, "url-list", JsonSerializer.Serialize(new { urls = urls.Select(u => u.AbsoluteUri).ToArray() }), collectionClassification);

    /// <summary>A crawl source on the <c>website</c> template; <paramref name="settings"/> is its <c>Sources.Settings</c> object.</summary>
    public static Task<SourceSeed> SeedCrawlAsync(RagDatabaseFixture database, object settings, string collectionClassification = Classification.Internal) =>
        SeedAsync(database, SourceTypes.Crawl, "website", JsonSerializer.Serialize(settings), collectionClassification);

    /// <summary>
    /// A source of type <c>upload</c> on the <c>files</c> template, with no settings; <paramref name="collectionId"/> and
    /// <paramref name="sourceId"/> fix the ids (fixture content written under known ids, as <see cref="SmokeSet"/>'s).
    /// </summary>
    public static Task<SourceSeed> SeedUploadAsync(RagDatabaseFixture database, string collectionClassification = Classification.Internal,
        Guid? collectionId = null, Guid? sourceId = null) =>
        SeedAsync(database, SourceTypes.Upload, "files", "{}", collectionClassification, collectionId, sourceId);

    /// <summary>A new published version of the seed's pipeline (number 2 or later) with <paramref name="parameters"/>; the old one is superseded.</summary>
    public static async Task<Guid> PublishAsync(RagDatabaseFixture database, SourceSeed seed, string template, string parameters)
    {
        var version = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO config."PipelineVersions" ("Id", "PipelineId", "Number", "State", "Definition", "PublishedAt")
            SELECT $1, $2, max("Number") + 1, 'published', $3::jsonb, now() FROM config."PipelineVersions" WHERE "PipelineId" = $2
            """, version, seed.PipelineId, Definition(template, parameters));
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE config."PipelineVersions" SET "State" = 'superseded' WHERE "PipelineId" = $1 AND "Id" <> $2 AND "State" = 'published'
            """, seed.PipelineId, version);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Pipelines" SET "PublishedVersionId" = $1 WHERE "Id" = $2""", version, seed.PipelineId);
        return version;
    }

    private static string Definition(string template, string parameters) =>
        "{\"schema\":\"pipeline/v2\",\"template\":\"" + template + "\",\"templateVersion\":1,\"params\":" + parameters + "}";

    private static async Task<SourceSeed> SeedAsync(RagDatabaseFixture database, string type, string template, string settings, string collectionClassification,
        Guid? collectionId = null, Guid? sourceId = null)
    {
        var suffix = Guid.NewGuid().ToString("N")[..12];
        await using var db = TestPostgres.Context(database.Connection(null));
        if (!db.EmbeddingProfiles.Any(p => p.Id == ProfileId))
        {
            db.EmbeddingProfiles.Add(new EmbeddingProfile
            {
                Id = ProfileId,
                Name = "engine-test-embedding",
                GatewayModel = "bge-m3",
                Dimensions = Dimensions,
                MaxInputTokens = 8192,
                MaxResidency = Residency.Eu,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        var department = new Department { Id = Guid.CreateVersion7(), Name = "Engine " + suffix, CostCenterCode = suffix, SyncedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Id = collectionId ?? Guid.CreateVersion7(),
            Slug = "engine-" + suffix,
            Name = "Engine " + suffix,
            DepartmentId = department.Id,
            Classification = collectionClassification,
            EmbeddingProfileId = ProfileId,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { DepartmentId = department.Id, Name = template + " " + suffix, TemplateId = template, UpdatedAt = DateTimeOffset.UtcNow };
        db.Add(department);
        db.Add(collection);
        db.Add(pipeline);
        await db.SaveChangesAsync(Ct);
        var version = new PipelineVersion
        {
            PipelineId = pipeline.Id,
            Number = 1,
            State = PipelineVersionStates.Published,
            Definition = Definition(template, "{}"),
            PublishedAt = DateTimeOffset.UtcNow,
        };
        db.Add(version);
        await db.SaveChangesAsync(Ct);
        pipeline.PublishedVersionId = version.Id;
        var source = new Source
        {
            Id = sourceId ?? Guid.CreateVersion7(),
            CollectionId = collection.Id,
            Type = type,
            Name = "Källa " + suffix,
            Classification = collectionClassification,
            Settings = settings,
            PipelineId = pipeline.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(source);
        await db.SaveChangesAsync(Ct);
        return new SourceSeed(source.Id, collection.Id, department.Id, pipeline.Id, version.Id, collectionClassification);
    }

    /// <summary>Replaces the source's URL list (an admin edit).</summary>
    public static Task SetUrlsAsync(RagDatabaseFixture database, SourceSeed seed, IEnumerable<Uri> urls) =>
        Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "Settings" = $2::jsonb WHERE "Id" = $1""", seed.SourceId,
            JsonSerializer.Serialize(new { urls = urls.Select(u => u.AbsoluteUri).ToArray() }));

    /// <summary>Pauses the source, so no later test's scheduler or finalizer picks it up.</summary>
    public static Task PauseAsync(RagDatabaseFixture database, SourceSeed seed) =>
        Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'paused' WHERE "Id" = $1""", seed.SourceId);

    /// <summary>
    /// A worker with the engine, wired to the site, the FakeGateway and a blob root of its own; <paramref name="settings"/> and
    /// <paramref name="services"/> add to (and override) the defaults; <paramref name="background"/> names the schedulers and
    /// sweepers it runs (<see cref="WorkerHost.Background"/>, none by default).
    /// </summary>
    public static Task<WorkerHost> StartWorkerAsync(RagDatabaseFixture database, TestSite site, FakeGatewayFactory gateway, DirectoryInfo blobs,
        EmbeddingGate? gate = null, FakeLogCollector? logs = null, IReadOnlyDictionary<string, string?>? settings = null,
        Action<IServiceCollection>? services = null, IReadOnlyCollection<Type>? background = null) =>
        StartCoreAsync(database, site, gateway, blobs, gate, logs ?? Logs, settings, services, background);

    public static FakeLogCollector Logs { get; } = new();

    private static Task<WorkerHost> StartCoreAsync(RagDatabaseFixture database, TestSite site, FakeGatewayFactory gateway, DirectoryInfo blobs,
        EmbeddingGate? gate, FakeLogCollector? logs, IReadOnlyDictionary<string, string?>? settings, Action<IServiceCollection>? extra,
        IReadOnlyCollection<Type>? background) =>
        WorkerHost.StartAsync(database, services =>
        {
            services.AddSingleton<IDnsResolver>(site.Resolver());
            services.AddSingleton<IEgressPolicySource>(new FixedEgressPolicy(site.Port, site.SecurePort));
            services.AddSingleton<ICrawlPolicySource>(new FixedCrawlPolicy("site.test"));
            services.UseGatewayCredentialCeiling();
            var client = services.AddHttpClient(EmbeddingClient.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => gateway.Server.CreateHandler());
            if (gate is not null)
            {
                client.AddHttpMessageHandler(() => gate);
            }

            extra?.Invoke(services);
        }, Merge(new Dictionary<string, string?>
        {
            ["Gateway:BaseUrl"] = "http://fake-gateway",
            ["Gateway:Key"] = FakeGateway.WorkerCredentialKey,
            ["BlobStore:Root"] = blobs.FullName,
            ["Crawl:AllowedPrivateRanges"] = "127.0.0.1/32",
            // Learning on a first sync (A-45) is switched on by the tests that check it; the rest keep site.test without a profile.
            ["Crawl:LearnSiteProfiles"] = "false",
            ["Worker:FinalizerSeconds"] = FinalizerSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
        }, settings), logs, engine: true, background: background);

    private static Dictionary<string, string?> Merge(Dictionary<string, string?> defaults, IReadOnlyDictionary<string, string?>? settings)
    {
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            defaults[key] = value;
        }

        return defaults;
    }

    /// <summary>Pauses every source but <paramref name="seeds"/>, so a sweep over all documents sees only this test's.</summary>
    public static Task PauseOtherSourcesAsync(RagDatabaseFixture database, params SourceSeed[] seeds) =>
        Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'paused' WHERE NOT ("Id" = ANY($1))""",
            (object)seeds.Select(s => s.SourceId).ToArray());

    /// <summary>A "sync now" (or retry failed, or a publish's reprocess) as the admin enqueues it (dedup <c>sync:{sourceId}</c>); the run's id is the job's.</summary>
    public static async Task<Guid> SyncNowAsync(RagDatabaseFixture database, SourceSeed seed, SyncKind kind = SyncKind.Sync, RunTrigger trigger = RunTrigger.Manual,
        bool incremental = false, Guid? continuesRunId = null, bool force = false)
    {
        var payload = new SyncPayload
        {
            SourceId = seed.SourceId, Kind = kind, Trigger = trigger, Incremental = incremental, ContinuesRunId = continuesRunId, Force = force,
        };
        var job = new Domain.Ports.JobRequest(JobClasses.Sync, seed.DepartmentId, seed.Classification, ContractJson.Serialize(payload))
        {
            DedupKey = JobDedupKeys.Sync(seed.SourceId),
            Priority = 10,
        };
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        return job.Id;
    }

    public static async Task<RunCounters> WaitForRunAsync(RagDatabaseFixture database, Guid runId, TimeSpan? timeout = null)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            if (await RunAsync(database, runId) is { State: not RunStates.Running } run)
            {
                return run;
            }

            if (waited.Elapsed > (timeout ?? TimeSpan.FromSeconds(90)))
            {
                throw new TimeoutException($"Run {runId} did not finish; jobs: {await JobsTextAsync(database, runId)}\n" +
                    string.Join("\n", Logs.GetSnapshot().Where(e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Warning).Take(5).Select(e => e.Text)));
            }

            await Task.Delay(100, Ct);
        }
    }

    public static async Task<RunCounters?> RunAsync(RagDatabaseFixture database, Guid runId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT "State", "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions" FROM content."Runs" WHERE "Id" = $1
            """, connection) { Parameters = { new NpgsqlParameter { Value = runId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        return await reader.ReadAsync(Ct)
            ? new RunCounters(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6))
            : null;
    }

    /// <summary>The source's searchable chunks: not deleted, in the live set of a live document, with a vector and a keyword vector.</summary>
    public static Task<long> LiveChunksAsync(RagDatabaseFixture database, SourceSeed seed) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Chunks" c
            JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" AND d."DeletedAt" IS NULL
            JOIN content."ChunkSets" s ON s."Id" = c."ChunkSetId" AND s."State" = 'live'
            WHERE d."SourceId" = $1 AND c."DeletedAt" IS NULL AND c."Embedding" IS NOT NULL AND c."SearchVector" IS NOT NULL
            """, seed.SourceId);

    /// <summary>Searchable chunks of the source that are not in a live set: must always be 0.</summary>
    public static Task<long> StrayChunksAsync(RagDatabaseFixture database, SourceSeed seed) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."Id" = c."DocumentId"
            WHERE d."SourceId" = $1 AND c."DeletedAt" IS NULL AND c."ChunkSetId" IS DISTINCT FROM d."LiveChunkSetId"
            """, seed.SourceId);

    /// <summary>Documents of the source with more than one live or held set (a duplicate).</summary>
    public static Task<long> DuplicateSetsAsync(RagDatabaseFixture database, SourceSeed seed) =>
        Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM (
                SELECT s."DocumentId" FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId"
                WHERE d."SourceId" = $1 AND s."State" IN ('live', 'held') GROUP BY s."DocumentId" HAVING count(*) > 1) x
            """, seed.SourceId);

    public static Task<long> DocumentsAsync(RagDatabaseFixture database, SourceSeed seed, bool live = true) =>
        Sql.ScalarAsync<long>(database.Connection(null),
            live ? """SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "LiveChunkSetId" IS NOT NULL"""
                 : """SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1""", seed.SourceId);

    /// <summary>
    /// The collection's <c>CollectionDailyUsage</c> rows summed per step (a test that runs over midnight has two days), with
    /// the days and departments they were written under.
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, DailyUsage>> DailyUsageAsync(RagDatabaseFixture database, Guid collectionId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT "Step", array_agg(DISTINCT "Day"), array_agg(DISTINCT "Classification"), array_agg(DISTINCT "DepartmentId"), sum("Calls")::int,
                   sum("InputTokens")::bigint, sum("CachedInputTokens")::bigint, sum("OutputTokens")::bigint, sum("CostUsd"), sum("EstimatedCalls")::int,
                   sum("EstimatedCostUsd")
            FROM content."CollectionDailyUsage" WHERE "CollectionId" = $1 GROUP BY "Step"
            """, connection) { Parameters = { new NpgsqlParameter { Value = collectionId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new Dictionary<string, DailyUsage>(StringComparer.Ordinal);
        while (await reader.ReadAsync(Ct))
        {
            rows[reader.GetString(0)] = new DailyUsage(reader.GetFieldValue<DateOnly[]>(1), reader.GetFieldValue<string[]>(2), reader.GetFieldValue<Guid[]>(3),
                reader.GetInt32(4), reader.GetInt64(5), reader.GetInt64(6), reader.GetInt64(7), reader.GetDecimal(8), reader.GetInt32(9), reader.GetDecimal(10));
        }

        return rows;
    }

    /// <summary>Today in Europe/Stockholm, the day a usage row is written under.</summary>
    public static DateOnly StockholmToday() => StockholmTime.Today(TimeProvider.System);

    private static async Task<string> JobsTextAsync(RagDatabaseFixture database, Guid runId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT string_agg("Class" || ':' || "State" || ':' || coalesce("LastError", '-'), ', ') FROM content."Jobs" WHERE "RunId" = $1 OR "Id" = $1
            """, connection) { Parameters = { new NpgsqlParameter { Value = runId } } };
        return (await command.ExecuteScalarAsync(Ct))?.ToString() ?? "none";
    }
}

internal sealed record RunCounters(string State, int Added, int Updated, int Unchanged, int Deleted, int Failed, int ProposedDeletions);

/// <summary>A collection's <c>CollectionDailyUsage</c> for one step, summed over its days.</summary>
internal sealed record DailyUsage(DateOnly[] Days, string[] Classifications, Guid[] Departments, int Calls, long InputTokens, long CachedInputTokens,
    long OutputTokens, decimal CostUsd, int EstimatedCalls, decimal EstimatedCostUsd);
