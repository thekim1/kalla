using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure;
using Kalla.Infrastructure.Persistence;
using Kalla.ServiceDefaults;
using Kalla.TestKit;
using Kalla.Worker.Commands;
using Kalla.Worker.Connectors.Malware;
using Kalla.Worker.Engine;
using Kalla.Worker.Evaluation;
using Kalla.Worker.Jobs;
using Kalla.Worker.Preview;
using Kalla.Worker.Tests.Blobs;

namespace Kalla.Worker.Tests;

/// <summary>
/// A worker as Program.cs builds it, on the test server, as <c>kalla_worker</c>, with short timings: heartbeat 1 s,
/// instance timeout 10 s, reaper 1 s, stop grace 5 s, no maintenance loop; the dispatcher's idle wait is the production
/// one (30 s), so a job that only an idle lane's timeout would find shows as a slow test; and the test run's blob master
/// keys (<see cref="TestBlobKeys"/>); with <c>engine</c> also the pipeline
/// engine as Program.cs adds it (<c>AddRagEngine</c>). Of the hosted services it runs what the tests rely on: the job
/// loop, the reaper, the run finalizer, the config and gateway context readers, the crawl settings source and the
/// shutdown drain; the schedulers and sweepers (<see cref="Background"/>) only when a test names them, so no work the test
/// didn't start comes once their first timer fires. <see cref="KillAsync"/> tears it down
/// without a clean stop, as a crash would: no lease is released and the instance row stays.
/// </summary>
internal sealed class WorkerHost : IAsyncDisposable
{
    public const int HeartbeatSeconds = 1;

    /// <summary>
    /// How long the reaper waits after an instance's last heartbeat before it takes the instance's jobs back. Ten
    /// heartbeats: at 3 s a live worker under load (a heartbeat late, or the wall clock that <c>now()</c> reads moving
    /// 2 s further than the process's monotonic clock) had its running job reclaimed and dequeued again, so the same job ran twice at once and the test saw
    /// the second run's work after the first one had succeeded (#1417, #1399).
    /// </summary>
    public const int InstanceTimeoutSeconds = 10;
    public const int ReaperSeconds = 1;

    /// <summary>
    /// The worker's schedulers and sweepers, off in a test host unless the test names them (<c>background</c>): each
    /// enqueues or changes work of its own once its timer fires (the schedulers after <c>Worker:SchedulerSeconds</c>,
    /// 60 s), for every source and collection the shared test database holds, in the middle of whatever test then runs.
    /// Their tests build them or name them.
    /// </summary>
    public static IReadOnlyList<Type> Background { get; } =
    [
        typeof(SyncScheduler), typeof(EvalScheduler), typeof(HnswCheckScheduler), typeof(DriftSweepService), typeof(PreviewBlobSweep),
        typeof(KeywordStatisticsService), typeof(MalwareScanOffNotice),
    ];

    private readonly WebApplication _app;
    private readonly long _started;
    private bool _gone;

    private WorkerHost(WebApplication app, FakeLogCollector logs, DateTimeOffset startedAt, long started)
    {
        _app = app;
        _started = started;
        Logs = logs;
        StartedAt = startedAt;
        InstanceId = app.Services.GetRequiredService<WorkerIdentity>().InstanceId;
    }

    public Guid InstanceId { get; }

    /// <summary>
    /// Settings for a worker whose heartbeat never ticks on its own (<see cref="ManualHeartbeat"/>): the instance timeout is
    /// long enough that the worker's own reaper never finds the silent instance's jobs.
    /// </summary>
    public static IReadOnlyDictionary<string, string?> ManualHeartbeatSettings { get; } = new Dictionary<string, string?>
    {
        ["Worker:InstanceTimeoutSeconds"] = "600",
    };

    /// <summary>
    /// Replaces the worker's heartbeat with one on a <see cref="FakeTimeProvider"/> that is never advanced: it registers the
    /// instance as usual, but its periodic timer never fires, so a test renews the leases itself when it wants the next
    /// heartbeat (<see cref="WorkerHeartbeat.RenewLeasesAsync"/>) and no wall-clock tick can come between its steps. Use with
    /// <see cref="ManualHeartbeatSettings"/>; leases are then renewed only by the test.
    /// </summary>
    public static void ManualHeartbeat(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);
        var index = services.ToList().FindIndex(d => d.ServiceType == typeof(IHostedService) && d.ImplementationType == typeof(WorkerHeartbeat));
        if (index < 0)
        {
            throw new InvalidOperationException("The worker's heartbeat is not registered.");
        }

        // Same position: the heartbeat still stops after the dispatcher has drained.
        services[index] = ServiceDescriptor.Singleton<IHostedService>(sp => ActivatorUtilities.CreateInstance<WorkerHeartbeat>(sp, new FakeTimeProvider()));
    }
    public IServiceProvider Services => _app.Services;

    /// <summary>What the host logged (the collector the test passed, else one of its own).</summary>
    public FakeLogCollector Logs { get; }

    /// <summary>When the host started; its background services' first timers count from here.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>The host's age at <paramref name="timestamp"/> (a <see cref="Stopwatch.GetTimestamp"/> value).</summary>
    public TimeSpan Age(long timestamp) => Stopwatch.GetElapsedTime(_started, timestamp);

    public static async Task<WorkerHost> StartAsync(RagDatabaseFixture database, Action<IServiceCollection>? services = null,
        IReadOnlyDictionary<string, string?>? settings = null, FakeLogCollector? logs = null, bool engine = false,
        IReadOnlyCollection<Type>? background = null)
    {
        if (background?.Except(Background).ToList() is [_, ..] unknown)
        {
            throw new ArgumentException($"Not a background service of the test host: {string.Join(", ", unknown)}", nameof(background));
        }

        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development, ApplicationName = "worker-test" });
        builder.WebHost.UseTestServer();
        var configuration = new Dictionary<string, string?>
        {
            ["ConnectionStrings:ragdb"] = database.Connection(RagDatabase.Worker),
            ["Worker:HeartbeatSeconds"] = Invariant(HeartbeatSeconds),
            ["Worker:InstanceTimeoutSeconds"] = Invariant(InstanceTimeoutSeconds),
            ["Worker:ReaperSeconds"] = Invariant(ReaperSeconds),
            ["Worker:StopGraceSeconds"] = "5",
            ["Worker:Maintenance"] = "false",
            ["KeyProvider:Directory"] = TestBlobKeys.Directory,
        };
        foreach (var (key, value) in settings ?? new Dictionary<string, string?>())
        {
            configuration[key] = value;
        }

        builder.Configuration.AddInMemoryCollection(configuration);
        logs ??= new FakeLogCollector();
        builder.Logging.ClearProviders().AddProvider(new FakeLoggerProvider(logs));
        builder.DefaultWorkerPoolSize();
        builder.AddServiceDefaults();
        builder.AddRagDatabase();
        builder.AddRagConfigMonitor();
        builder.AddRagWorker();
        if (engine)
        {
            builder.AddRagEngine();
            builder.AddRagPreviewAndEvaluation();
        }

        services?.Invoke(builder.Services);
        var off = Background.Except(background ?? []).ToHashSet();
        foreach (var hosted in builder.Services.Where(d => d.ServiceType == typeof(IHostedService) && !d.IsKeyedService
                     && ImplementationType(d) is { } type && off.Contains(type)).ToList())
        {
            builder.Services.Remove(hosted);
        }

        var app = builder.Build();
        app.MapDefaultEndpoints();
        var (startedAt, started) = (DateTimeOffset.UtcNow, Stopwatch.GetTimestamp());
        await app.StartAsync(TestContext.Current.CancellationToken);
        await app.Services.GetRequiredService<WorkerIdentity>().Registered.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        return new WorkerHost(app, logs, startedAt, started);
    }

    /// <summary>
    /// For a failure message: the work since the host started, each with the host's age (s) when it came. The jobs (the
    /// fixture's reset clears the table before each test) with their class, payload kind or trigger, run and state; the
    /// source runs and evaluation runs started since; and what the worker's own services logged about enqueuing.
    /// </summary>
    public async Task<string> WorkSinceStartAsync(RagDatabaseFixture database)
    {
        var rows = await Sql.ScalarAsync<string>(database.Connection(null), WorkSql, StartedAt);
        var logged = Logs.GetSnapshot().Where(e => e.Timestamp >= StartedAt && e.Category?.StartsWith("Kalla.", StringComparison.Ordinal) == true
                && (e.Level >= LogLevel.Warning || e.Message.Contains("enqueue", StringComparison.OrdinalIgnoreCase) || e.Category.EndsWith(".JobDispatcher", StringComparison.Ordinal)))
            .Select(e => $"+{(e.Timestamp - StartedAt).TotalSeconds:F3} {e.Level} {e.Category}: {e.Message}");
        var (wall, monotonic) = (DateTimeOffset.UtcNow - StartedAt, Stopwatch.GetElapsedTime(_started));
        return $"worker {InstanceId}, {monotonic.TotalSeconds:F1} s old (the wall clock moved {(wall - monotonic).TotalSeconds:F1} s more)\n{rows}\nwarnings, enqueues and the dispatcher's log:\n  {string.Join("\n  ", logged.DefaultIfEmpty("-"))}";
    }

    private const string WorkSql = """
        SELECT 'jobs:' || coalesce((
                   SELECT string_agg(format(E'\n  +%s %s %s job %s, run %s, source %s, collection %s, %s (attempts %s, reclaims %s, dedup %s)%s',
                              round(extract(epoch FROM j."EnqueuedAt" - $1)::numeric, 1), j."Class",
                              coalesce(j."Payload" ->> 'kind', '-') || '/' || coalesce(j."Payload" ->> 'trigger', '-'), j."Id", coalesce(j."RunId"::text, '-'),
                              coalesce(j."Payload" ->> 'sourceId', '-'), coalesce(j."Payload" ->> 'collectionId', '-'), j."State", j."Attempts", j."Reclaims",
                              coalesce(j."DedupKey", '-'), coalesce(', ended +' || round(extract(epoch FROM j."CompletedAt" - $1)::numeric, 1), '')),
                              '' ORDER BY j."EnqueuedAt")
                   FROM content."Jobs" j), ' -')
            || E'\nruns:' || coalesce((
                   SELECT string_agg(format(E'\n  +%s run %s of source %s, %s/%s, %s%s', round(extract(epoch FROM r."StartedAt" - $1)::numeric, 1), r."Id",
                              r."SourceId", r."Kind", r."Trigger", r."State", coalesce(', ended +' || round(extract(epoch FROM r."FinishedAt" - $1)::numeric, 1), '')),
                              '' ORDER BY r."StartedAt")
                   FROM content."Runs" r WHERE r."StartedAt" >= $1), ' -')
            || E'\nevaluation runs:' || coalesce((
                   SELECT string_agg(format(E'\n  +%s evaluation run %s of collection %s, %s/%s%s', round(extract(epoch FROM e."StartedAt" - $1)::numeric, 1), e."Id",
                              coalesce(s."CollectionId"::text, '-'), e."Kind", e."Variant", coalesce(', ended +' || round(extract(epoch FROM e."FinishedAt" - $1)::numeric, 1), '')),
                              '' ORDER BY e."StartedAt")
                   FROM content."EvaluationRuns" e LEFT JOIN content."EvaluationSets" s ON s."Id" = e."SetId" WHERE e."StartedAt" >= $1), ' -')
        """;

    /// <summary>A clean stop: drain, release, unregister.</summary>
    public async Task StopAsync()
    {
        await _app.StopAsync(CancellationToken.None);
        await _app.DisposeAsync();
        _gone = true;
    }

    /// <summary>Gone without a clean stop: the background services are cancelled and nothing is written.</summary>
    public async Task KillAsync()
    {
        await _app.DisposeAsync();
        _gone = true;
    }

    public async ValueTask DisposeAsync()
    {
        if (!_gone)
        {
            await StopAsync();
        }
    }

    /// <summary>
    /// A registration's implementation type; for a factory (<c>AddHostedService(sp => sp.GetRequiredService&lt;T&gt;())</c>)
    /// the factory's declared result, as <c>TryAddEnumerable</c> reads it.
    /// </summary>
    private static Type? ImplementationType(ServiceDescriptor descriptor) =>
        descriptor.ImplementationType ?? descriptor.ImplementationInstance?.GetType() ?? descriptor.ImplementationFactory?.GetType().GenericTypeArguments[^1];

    private static string Invariant(int value) => value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Command jobs as the admin enqueues them (hand-off H4): <c>kalla_admin</c> has S I on <c>Jobs</c>.</summary>
internal static class Commands
{
    public static JobRequest Command(string kind, Guid? departmentId = null, object? parameters = null, string? dedupKey = null)
    {
        var payload = new Dictionary<string, object?> { ["kind"] = kind };
        if (parameters is not null)
        {
            foreach (var property in JsonSerializer.SerializeToElement(parameters, JsonOptions).EnumerateObject())
            {
                payload[property.Name] = property.Value;
            }
        }

        return new JobRequest(JobClasses.Command, departmentId ?? Guid.NewGuid(), Classification.Internal, JsonSerializer.Serialize(payload, JsonOptions))
        {
            DedupKey = dedupKey,
        };
    }

    public static async Task<Guid> EnqueueAsync(RagDatabaseFixture database, JobRequest job)
    {
        var inserted = await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, TestContext.Current.CancellationToken);
        inserted.ShouldContain(job.Id);
        return job.Id;
    }

    public static async Task WaitUntilAsync(Func<Task<bool>> condition, TimeSpan? timeout = null)
    {
        var deadline = Stopwatch.StartNew();
        while (!await condition())
        {
            if (deadline.Elapsed > (timeout ?? TimeSpan.FromSeconds(20)))
            {
                throw new TimeoutException("Condition not met in time.");
            }

            await Task.Delay(50, TestContext.Current.CancellationToken);
        }
    }

    public static Task WaitForStateAsync(RagDatabaseFixture database, Guid jobId, string state, TimeSpan? timeout = null) =>
        WaitUntilAsync(async () => (await Sql.JobAsync(database.Connection(null), jobId)).State == state, timeout);

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
}

/// <summary>
/// <c>test-block</c>: records when each job starts, then waits for <see cref="Release"/> (or its token). Started released,
/// it completes at once.
/// </summary>
internal sealed class BlockingCommand(bool released = false) : ICommandHandler
{
    public const string KindName = "test-block";

    private readonly TaskCompletionSource _release = NewReleased(released);
    private readonly ConcurrentDictionary<Guid, TaskCompletionSource<TimeSpan>> _started = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();

    public string Kind => KindName;

    public int StartedCount => _started.Values.Count(s => s.Task.IsCompleted);

    public void Release() => _release.TrySetResult();

    /// <summary>When (on this handler's clock) <paramref name="jobId"/> started here.</summary>
    public Task<TimeSpan> StartedAsync(Guid jobId, TimeSpan timeout) =>
        Started(jobId).Task.WaitAsync(timeout, TestContext.Current.CancellationToken);

    public TimeSpan Now => _clock.Elapsed;

    public async Task<JobResult> ExecuteAsync(JobContext context, JsonElement payload, CancellationToken cancellationToken)
    {
        Started(context.Job.Id).TrySetResult(_clock.Elapsed);
        await _release.Task.WaitAsync(cancellationToken);
        return new JobResult.Success();
    }

    private TaskCompletionSource<TimeSpan> Started(Guid jobId) =>
        _started.GetOrAdd(jobId, _ => new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously));

    private static TaskCompletionSource NewReleased(bool released)
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (released)
        {
            source.SetResult();
        }

        return source;
    }
}

/// <summary><c>test-refuse-once</c>: the first run of each job finds the config unconfirmed (503), the second succeeds.</summary>
internal sealed class RefuseOnceCommand : ICommandHandler
{
    public const string KindName = "test-refuse-once";

    private readonly ConcurrentDictionary<Guid, int> _runs = new();

    public string Kind => KindName;

    public int Runs(Guid jobId) => _runs.GetValueOrDefault(jobId);

    public Task<JobResult> ExecuteAsync(JobContext context, JsonElement payload, CancellationToken cancellationToken)
    {
        if (_runs.AddOrUpdate(context.Job.Id, 1, (_, n) => n + 1) == 1)
        {
            // What ConfigVersionState.EnsureConfirmed throws outside the grace window.
            throw new ApiFaultException(StatusCodes.Status503ServiceUnavailable, "unconfirmed",
                new Dictionary<string, object?> { ["code"] = Infrastructure.Config.ConfigVersionState.UnconfirmedCode });
        }

        return Task.FromResult<JobResult>(new JobResult.Success());
    }
}

/// <summary><c>test-hold</c>: holds a pooled connection through <c>RagDbContext</c> for 50 ms, as a job's short statement would.</summary>
internal sealed class HoldConnectionCommand : ICommandHandler
{
    public const string KindName = "test-hold";

    public string Kind => KindName;

    public async Task<JobResult> ExecuteAsync(JobContext context, JsonElement payload, CancellationToken cancellationToken)
    {
        var db = context.Services.GetRequiredService<RagDbContext>();
        await db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(0.05)", cancellationToken);
        return new JobResult.Success();
    }
}
