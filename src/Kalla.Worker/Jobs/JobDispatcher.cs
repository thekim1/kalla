using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Jobs;
using Kalla.ServiceDefaults;
using Kalla.Worker.Engine;

namespace Kalla.Worker.Jobs;

/// <summary>
/// Fills this instance's job slots (engine design §9.3, data-model §4.2). One loop per class it runs, each with
/// <c>Worker:Concurrency:&lt;class&gt;</c> slots; a free slot probes the departments with ready jobs in ascending order of
/// the jobs this instance already runs for them (ties: higher priority, then older), one dequeue statement per probe, the
/// first hit wins. A loop that finds nothing waits for a wake-up of its class (<see cref="JobWakeUps"/>: a local signal or a
/// <c>rag_jobs</c> notification) or until the class's next queued job is due, at most <c>Worker:IdleWaitSeconds</c>
/// (30 s), so an idle worker issues no queue statement between notifications (#505); after a job or a wake-up it looks
/// again at once.
/// <para>
/// The list of ready departments is one pass over the class's queued jobs, so its cost grows with the queue. A lane keeps
/// the list it read for <see cref="ReadyListLifetime"/> and claims from it while it keeps giving jobs (#764): the order
/// between its departments is recomputed for every claim from the jobs this instance runs now, a department whose dequeue
/// finds nothing leaves the list, and a list that gives no job is read again before the lane decides it is idle. So a
/// department that becomes ready, or a higher priority in another department, is seen within that lifetime; within a
/// department the dequeue statement itself takes the highest priority first.
/// </para>
/// </summary>
/// <remarks>
/// Each job runs in its own scope under the <c>ConfigVersion</c> log scope. Capacity refusals (an unconfirmed config, a
/// transient result with <c>CountsAttempt = false</c>) requeue without an attempt. A clean stop stops dequeuing, gives
/// running jobs <c>Worker:StopGraceSeconds</c>, then cancels the rest and releases them without an attempt. A process that
/// dies writes nothing: the reaper reclaims its jobs. Each attempt gets its own <see cref="JobUsage"/>: the calls a handler
/// made and did not commit with its own outcome are written with the outcome the dispatcher writes (in the completion's
/// transaction; after a retry, failure or release, which the queue writes without one), and dropped when the lease was lost
/// (engine design §10.6).
/// </remarks>
public sealed partial class JobDispatcher(
    IJobQueue queue,
    JobDatabase database,
    IGatewayModelPrices prices,
    RunningJobs running,
    WorkerIdentity identity,
    JobWakeUps wakeUps,
    IEnumerable<IJobHandler> handlers,
    IServiceScopeFactory scopes,
    ConfigVersionState config,
    JobMetrics metrics,
    IOptions<WorkerOptions> options,
    TimeProvider time,
    ILogger<JobDispatcher> logger) : BackgroundService
{
    /// <summary>Requeue reason of jobs released by a clean stop.</summary>
    public const string ShutdownReason = "shutdown";

    /// <summary>Requeue reason and <c>LastError</c> of a job refused for an unconfirmed config (engine design §7.3).</summary>
    public const string ConfigUnconfirmedReason = ConfigVersionState.UnconfirmedCode;

    /// <summary><c>LastError</c> of an unhandled exception in a handler (type name in the log only).</summary>
    public const string ExceptionCode = "job.exception";

    /// <summary>How long a lane claims from the ready departments it read before reading them again (#764).</summary>
    public static readonly TimeSpan ReadyListLifetime = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan DefaultCapacityDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MaxDatabaseBackoff = TimeSpan.FromSeconds(30);

    private readonly CancellationTokenSource _dispatching = new();
    private readonly CancellationTokenSource _cancelJobs = new();
    // Keyed by execution (job id and lease number, engine design §7.5): a job reclaimed while it still runs here may run here
    // again, and the first execution's end must not drop the second's task, which a graceful stop waits for.
    private readonly ConcurrentDictionary<JobLeaseId, Task> _jobs = new();
    // The lane loops, once started: a stop waits for them before it reads _jobs, since a lane registers a job only after
    // starting it, and a dequeue in flight when the stop begins registers its job after that (#1577).
    private volatile Task? _lanes;
    private volatile bool _disposed;

    /// <summary>The executions whose tasks a graceful stop waits for, by job id and lease number.</summary>
    internal IReadOnlyCollection<JobLeaseId> Executions => [.. _jobs.Keys];

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var byClass = handlers.ToDictionary(h => h.JobClass, StringComparer.Ordinal);
        var lanes = new List<Lane>();
        foreach (var jobClass in options.Value.ClassList())
        {
            if (byClass.TryGetValue(jobClass, out var handler))
            {
                lanes.Add(new Lane(JobClassPolicy.For(jobClass), handler, options.Value.ConcurrencyOf(jobClass)));
            }
            else
            {
                LogClassWithoutHandler(logger, jobClass);
            }
        }

        await identity.Registered.WaitAsync(stoppingToken);
        using var dispatching = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _dispatching.Token);
        LogStarted(logger, string.Join(", ", lanes.Select(l => $"{l.Policy.Class}×{l.Concurrency}")));
        // The lanes start only once _lanes is set, so a stop either sees them or comes before any job is leased.
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _lanes = Task.WhenAll(lanes.Select(async lane =>
        {
            await start.Task;
            await RunLaneAsync(lane, dispatching.Token, stoppingToken);
        }));
        start.SetResult();
        await _lanes;
    }

    /// <remarks>
    /// A stop can come again after <see cref="Dispose"/>: a test's WebApplicationFactory stops the host while
    /// <c>Program</c>'s run stops and disposes it (#805). The first stop has done the work, so a later one does nothing.
    /// </remarks>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            await StopDispatchingAsync(cancellationToken);
        }
        catch (ObjectDisposedException) when (_disposed)
        {
            // Disposed while this stop waited: the other stop has finished.
            return;
        }

        await base.StopAsync(cancellationToken);
    }

    private async Task StopDispatchingAsync(CancellationToken cancellationToken)
    {
        await _dispatching.CancelAsync();
        if (_lanes is { } lanes)
        {
            // Once dispatching is cancelled, a lane finishes the dequeue it is in, registers what that leased, and ends.
            await lanes.WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        }

        var all = Task.WhenAll(_jobs.Values);
        if (!all.IsCompleted)
        {
            LogDraining(logger, _jobs.Count, options.Value.StopGraceSeconds);
            try
            {
                await all.WaitAsync(TimeSpan.FromSeconds(options.Value.StopGraceSeconds), time, cancellationToken);
            }
            catch (Exception ex) when (ex is TimeoutException or OperationCanceledException)
            {
                // Out of grace: cancel what is left and release it without an attempt.
                await _cancelJobs.CancelAsync();
                await Task.WhenAll(_jobs.Values).WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
    }

    public override void Dispose()
    {
        _disposed = true;
        base.Dispose();
        _dispatching.Dispose();
        _cancelJobs.Dispose();
    }

    private async Task RunLaneAsync(Lane lane, CancellationToken dispatching, CancellationToken stoppingToken)
    {
        var idleCap = TimeSpan.FromSeconds(options.Value.IdleWaitSeconds);
        var failures = 0;
        try
        {
            while (true)
            {
                await lane.Slots.WaitAsync(dispatching);
                LeasedJob? job;
                TimeSpan? nextReadyIn;
                try
                {
                    (job, nextReadyIn) = await TryDequeueAsync(lane, dispatching);
                    failures = 0;
                }
                catch (Exception ex) when (!dispatching.IsCancellationRequested)
                {
                    // Postgres unavailable: back off 1 s → 30 s (engine design §16).
                    lane.Ready = null;
                    lane.Slots.Release();
                    var delay = TimeSpan.FromTicks(Math.Min(TimeSpan.FromSeconds(1 << Math.Min(failures++, 5)).Ticks, MaxDatabaseBackoff.Ticks));
                    LogDequeueFailed(logger, ex, lane.Policy.Class, delay.TotalSeconds);
                    await Task.Delay(delay, time, dispatching);
                    continue;
                }

                if (job is null)
                {
                    // A wake-up that came while probing or running jobs is still pending, so this returns at once.
                    lane.Slots.Release();
                    await wakeUps.WaitAsync(lane.Policy.Class, IdleWait(nextReadyIn, idleCap), dispatching);
                    continue;
                }

                var cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _cancelJobs.Token);
                var entry = running.Add(job, lane.Policy.Lease, cancellation);
                var task = RunJobAsync(entry, lane, stoppingToken);
                _jobs[job.LeaseId] = task;
                _ = task.ContinueWith(t => _jobs.TryRemove(KeyValuePair.Create(entry.Job.LeaseId, t)), CancellationToken.None,
                    TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            }
        }
        catch (OperationCanceledException) when (dispatching.IsCancellationRequested)
        {
            // Stopping: no more dequeues.
        }
    }

    /// <summary>
    /// The lane's next job, with per-department fairness (data-model §4.2): fewest running here first, then priority, then
    /// age. The departments come from the ready list the lane holds when that is younger than <see cref="ReadyListLifetime"/>,
    /// else from a new one (#764). Without a hit, how long until the class's next queued job is due, only ever from a list
    /// read in this call, so an idle lane's wait is computed from the queue as it is now.
    /// </summary>
    private async Task<(LeasedJob? Job, TimeSpan? NextReadyIn)> TryDequeueAsync(Lane lane, CancellationToken cancellationToken)
    {
        var policy = lane.Policy;
        var ready = lane.Ready;
        var fresh = false;
        if (ready is null || time.GetElapsedTime(ready.ReadAt) >= ReadyListLifetime)
        {
            ready = await ReadReadyAsync(lane, cancellationToken);
            fresh = true;
        }

        while (true)
        {
            foreach (var department in ready.Departments
                         .OrderBy(d => running.CountFor(policy.Class, d.DepartmentId))
                         .ThenByDescending(d => d.MaxPriority)
                         .ThenBy(d => d.OldestAvailableAt)
                         .ThenBy(d => d.DepartmentId)
                         .ToList())
            {
                // A stopping lane leases nothing more: the job would only wait out the stop's grace and be released (#1577).
                cancellationToken.ThrowIfCancellationRequested();
                // Not cancellable: a dequeue cancelled after its commit would strand a leased job until the reaper.
                var job = await queue.DequeueAsync(new DequeueRequest(policy.Class, department.DepartmentId, identity.InstanceId, policy.Lease), CancellationToken.None);
                if (job is not null)
                {
                    return (job, null);
                }

                ready.Departments.Remove(department); // drained, here or by another instance
            }

            lane.Ready = null;
            if (fresh)
            {
                return (null, ready.NextReadyIn);
            }

            // The kept list is used up: only the queue itself says whether the lane is idle.
            ready = await ReadReadyAsync(lane, cancellationToken);
            fresh = true;
        }
    }

    private async Task<ReadyList> ReadReadyAsync(Lane lane, CancellationToken cancellationToken)
    {
        var read = await queue.ReadyDepartmentsAsync(lane.Policy.Class, cancellationToken);
        return lane.Ready = new ReadyList(time.GetTimestamp(), [.. read.Departments], read.NextReadyIn);
    }

    /// <summary>
    /// Until the next queued job is due, rounded up to a whole millisecond and at least one (a timer that fires a little
    /// early costs one more probe), and at most <paramref name="cap"/>.
    /// </summary>
    internal static TimeSpan IdleWait(TimeSpan? nextReadyIn, TimeSpan cap) =>
        nextReadyIn is { } next && next < cap ? TimeSpan.FromMilliseconds(Math.Ceiling(Math.Max(next.TotalMilliseconds, 1))) : cap;

    private async Task RunJobAsync(RunningJob entry, Lane lane, CancellationToken stoppingToken)
    {
        await Task.Yield();
        var job = entry.Job;
        var started = time.GetTimestamp();
        var outcome = "unrecorded";
        var usage = new JobUsage(prices, time, (record, embedding) => metrics.ModelCall(job.Class, record, embedding));
        try
        {
            using (ConfigVersionLogScope.Begin(logger, config))
            using (logger.BeginScope(JobScope(job)))
            {
                var result = await ExecuteAsync(lane.Handler, entry, usage);
                outcome = result is null ? await CancelledAsync(entry, usage, stoppingToken) : await ApplyAsync(job, result, usage);
            }
        }
        catch (Exception ex)
        {
            // The outcome could not be written: the lease runs out and the reaper returns the job.
            LogOutcomeFailed(logger, ex, job.Id, job.Class);
        }
        finally
        {
            metrics.Duration(job.Class, outcome, time.GetElapsedTime(started));
            running.Remove(job.LeaseId);
            entry.Dispose();
            lane.Slots.Release();
        }
    }

    /// <summary>Runs the handler; null when it was cancelled (lease lost or stopping).</summary>
    private async Task<JobResult?> ExecuteAsync(IJobHandler handler, RunningJob entry, JobUsage usage)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            return await handler.ExecuteAsync(new JobContext(entry.Job, scope.ServiceProvider, usage), entry.Token);
        }
        catch (Exception) when (entry.Token.IsCancellationRequested)
        {
            // Cancelled, or failing because it was: the caller decides from why the token fired.
            return null;
        }
        catch (ApiFaultException ex) when (IsConfigUnconfirmed(ex))
        {
            // EnsureConfirmed outside the grace window: a capacity refusal, 2 s then 5 s (engine design §7.3, §15).
            var delay = entry.Job.LastError == ConfigUnconfirmedReason ? TimeSpan.FromSeconds(5) : TimeSpan.FromSeconds(2);
            return new JobResult.TransientError(ConfigUnconfirmedReason, delay, CountsAttempt: false);
        }
        catch (Exception ex)
        {
            // Types and throw site only: an exception message may carry content (engine design §7.3, repo-and-deployment §9).
            LogJobException(logger, entry.Job.Id, entry.Job.Class, ExceptionSummary.Types(ex), ExceptionSummary.Site(ex));
            return new JobResult.TransientError(ExceptionCode);
        }
    }

    private async Task<string> ApplyAsync(LeasedJob job, JobResult result, JobUsage usage)
    {
        switch (result)
        {
            case JobResult.Success success:
                if (await CompleteAsync(job, success.ResultJson, usage))
                {
                    LogSucceeded(logger, job.Id, job.Class);
                    return JobStatesOutcome.Succeeded;
                }

                return LeaseLost(job);

            case JobResult.Committed:
                // The handler's own transaction carried its calls; calls a handler committed without stay pending and go on their own.
                await WriteUsageAsync(job, usage);
                LogSucceeded(logger, job.Id, job.Class);
                return JobStatesOutcome.Succeeded;

            case JobResult.TransientError { CountsAttempt: false } refusal:
                if (!await queue.ReleaseAsync(job, refusal.Code, refusal.RetryAfter ?? DefaultCapacityDelay, CancellationToken.None))
                {
                    return LeaseLost(job);
                }

                await WriteUsageAsync(job, usage);
                metrics.Requeued(job.Class, refusal.Code);
                LogRequeued(logger, job.Id, job.Class, refusal.Code);
                return JobStatesOutcome.Requeued;

            case JobResult.TransientError transient:
                return await FailAsync(job, transient.Code, fatal: false, transient.RetryAfter, usage);

            case JobResult.FatalError fatal:
                return await FailAsync(job, fatal.Code, fatal: true, retryAfter: null, usage);

            default:
                throw new InvalidOperationException($"Unknown job result {result.GetType().Name}.");
        }
    }

    /// <summary>
    /// The job's completion; with calls pending, they are added to <c>CollectionDailyUsage</c> as the last statement of the
    /// completion's transaction (engine design §10.6). False when the lease was lost (nothing is written).
    /// </summary>
    private async Task<bool> CompleteAsync(LeasedJob job, string? resultJson, JobUsage usage)
    {
        if (!usage.HasPending)
        {
            return await queue.CompleteAsync(job, resultJson, null, CancellationToken.None);
        }

        await using var commit = await EngineCommit.BeginAsync(database, CancellationToken.None);
        if (!await commit.CompleteJobAsync(queue, job, resultJson, CancellationToken.None))
        {
            return false;
        }

        await commit.AddUsageAsync(usage, CancellationToken.None);
        await commit.CommitAsync(CancellationToken.None);
        return true;
    }

    /// <summary>
    /// The attempt's pending calls in their own transaction, after an outcome the queue wrote without one (the queue's
    /// <c>FailAsync</c> and <c>ReleaseAsync</c> take none). A failure is logged; the outcome stands.
    /// </summary>
    private async Task WriteUsageAsync(LeasedJob job, JobUsage usage)
    {
        try
        {
            await usage.WriteOwnAsync(database, CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogUsageFailed(logger, ex, job.Id, job.Class);
        }
    }

    private async Task<string> FailAsync(LeasedJob job, string code, bool fatal, TimeSpan? retryAfter, JobUsage usage)
    {
        var state = await queue.FailAsync(job, code, fatal, retryAfter, CancellationToken.None);
        if (state is null)
        {
            return LeaseLost(job);
        }

        await WriteUsageAsync(job, usage);

        if (state == Domain.Entities.JobStates.Dead)
        {
            metrics.Dead(job.Class);
        }

        LogFailed(logger, job.Id, job.Class, code, state);
        return state;
    }

    private async Task<string> CancelledAsync(RunningJob entry, JobUsage usage, CancellationToken stoppingToken)
    {
        var job = entry.Job;
        if (entry.LeaseLost)
        {
            return JobStatesOutcome.LeaseLost;
        }

        if (!_cancelJobs.IsCancellationRequested && stoppingToken.IsCancellationRequested)
        {
            // Torn down without a clean stop: behave as a crash and leave the job to the reaper.
            return JobStatesOutcome.Abandoned;
        }

        if (await queue.ReleaseAsync(job, ShutdownReason, TimeSpan.Zero, CancellationToken.None))
        {
            await WriteUsageAsync(job, usage);
            metrics.Requeued(job.Class, ShutdownReason);
            LogRequeued(logger, job.Id, job.Class, ShutdownReason);
            return JobStatesOutcome.Requeued;
        }

        return LeaseLost(job);
    }

    private string LeaseLost(LeasedJob job)
    {
        metrics.LeaseLost(job.Class);
        LogLeaseLost(logger, job.Id, job.Class, job.LeaseNumber);
        return JobStatesOutcome.LeaseLost;
    }

    private static bool IsConfigUnconfirmed(ApiFaultException ex) =>
        ex.Status == StatusCodes.Status503ServiceUnavailable &&
        ex.Extensions?.TryGetValue("code", out var code) == true && code as string == ConfigVersionState.UnconfirmedCode;

    private static Dictionary<string, object> JobScope(LeasedJob job)
    {
        var scope = new Dictionary<string, object>
        {
            ["JobId"] = job.Id,
            ["LeaseNumber"] = job.LeaseNumber,
            ["JobClass"] = job.Class,
            ["Classification"] = job.Classification,
        };
        if (job.RunId is { } runId)
        {
            scope["RunId"] = runId;
        }

        return scope;
    }

    private sealed class Lane(JobClassPolicy policy, IJobHandler handler, int concurrency)
    {
        public JobClassPolicy Policy => policy;
        public IJobHandler Handler => handler;
        public int Concurrency => concurrency;

        /// <summary>Free slots. Never disposed: running jobs release theirs after the loop has ended.</summary>
        public SemaphoreSlim Slots { get; } = new(concurrency, concurrency);

        /// <summary>The ready departments the lane's loop last read, while it claims from them; only that loop touches it.</summary>
        public ReadyList? Ready { get; set; }
    }

    /// <summary>A class's ready departments as read at <paramref name="ReadAt"/> (a <see cref="TimeProvider"/> timestamp), less those found drained since.</summary>
    private sealed record ReadyList(long ReadAt, List<ReadyDepartment> Departments, TimeSpan? NextReadyIn);

    /// <summary>The <c>outcome</c> dimension of <c>rag.jobs.duration</c>: a job state, or what happened instead.</summary>
    private static class JobStatesOutcome
    {
        public const string Succeeded = "succeeded";
        public const string Requeued = "requeued";
        public const string LeaseLost = "lease_lost";
        public const string Abandoned = "abandoned";
    }

    [LoggerMessage(LogLevel.Information, "Dispatcher started: {Lanes}")]
    private static partial void LogStarted(ILogger logger, string lanes);

    [LoggerMessage(LogLevel.Information, "Job class {JobClass} has no handler in this build and is not dispatched")]
    private static partial void LogClassWithoutHandler(ILogger logger, string jobClass);

    [LoggerMessage(LogLevel.Warning, "Dequeue of {JobClass} failed; retrying in {DelaySeconds} s")]
    private static partial void LogDequeueFailed(ILogger logger, Exception exception, string jobClass, double delaySeconds);

    [LoggerMessage(LogLevel.Information, "Stopping: waiting up to {GraceSeconds} s for {Count} running jobs")]
    private static partial void LogDraining(ILogger logger, int count, int graceSeconds);

    [LoggerMessage(LogLevel.Error, "Job {JobId} ({JobClass}) threw {ExceptionType} at {ThrowSite}")]
    private static partial void LogJobException(ILogger logger, Guid jobId, string jobClass, string exceptionType, string throwSite);

    [LoggerMessage(LogLevel.Debug, "Job {JobId} ({JobClass}) succeeded")]
    private static partial void LogSucceeded(ILogger logger, Guid jobId, string jobClass);

    [LoggerMessage(LogLevel.Information, "Job {JobId} ({JobClass}) requeued without an attempt: {Reason}")]
    private static partial void LogRequeued(ILogger logger, Guid jobId, string jobClass, string reason);

    [LoggerMessage(LogLevel.Warning, "Job {JobId} ({JobClass}) failed with {Code}; now {State}")]
    private static partial void LogFailed(ILogger logger, Guid jobId, string jobClass, string code, string state);

    [LoggerMessage(LogLevel.Warning, "Job {JobId} ({JobClass}) lost its lease {LeaseNumber} before its outcome was written")]
    private static partial void LogLeaseLost(ILogger logger, Guid jobId, string jobClass, int leaseNumber);

    [LoggerMessage(LogLevel.Error, "The model-call usage of job {JobId} ({JobClass}) could not be recorded; its outcome stands")]
    private static partial void LogUsageFailed(ILogger logger, Exception exception, Guid jobId, string jobClass);

    [LoggerMessage(LogLevel.Error, "The outcome of job {JobId} ({JobClass}) could not be written; the reaper returns it when its lease ends")]
    private static partial void LogOutcomeFailed(ILogger logger, Exception exception, Guid jobId, string jobClass);
}
