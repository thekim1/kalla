using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Jobs;
using Kalla.TestKit;
using Kalla.Worker.Commands;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using static Kalla.Worker.Tests.Commands;

namespace Kalla.Worker.Tests;

/// <summary>
/// The lease number (engine design §7.5, §9.4; data-model §4.2; #1434): every dequeue and every reclaim raises it, and every
/// statement about a leased job matches it, so a job the reaper takes back from a live instance and that instance leases
/// again runs once to its end: the first execution's claims, outcome and heartbeat are refused, and its end leaves the
/// second's entries alone.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class LeaseNumberTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(1);

    /// <summary>
    /// The worker's heartbeat never ticks on its own (<see cref="WorkerHost.ManualHeartbeat"/>): the test renews leases itself
    /// (<see cref="WorkerHeartbeat.RenewLeasesAsync"/>, the heartbeat's own step) when it wants the next heartbeat.
    /// </summary>
    private static readonly Dictionary<string, string?> Settings = new(WorkerHost.ManualHeartbeatSettings)
    {
        ["Worker:Classes"] = JobClasses.Command,
    };

    [Fact]
    public async Task Each_dequeue_and_each_reclaim_raises_the_number_and_an_older_number_is_refused_by_every_statement()
    {
        var queue = database.Queue(RagDatabase.Worker);
        var owner = Guid.NewGuid();
        await RegisterAsync(owner);
        var request = new JobRequest(JobClasses.Sync, Guid.NewGuid(), Classification.Internal, """{"sourceId":"00000000-0000-0000-0000-000000000001"}""");
        await queue.EnqueueAsync([request], null, Ct);
        var first = (await queue.DequeueAsync(new DequeueRequest(JobClasses.Sync, request.DepartmentId, owner, Lease), Ct)).ShouldNotBeNull();
        first.LeaseNumber.ShouldBe(1);
        first.LeaseOwner.ShouldBe(owner);

        // The reaper takes it back from the live instance (as after a late heartbeat), and the same instance leases it again.
        (await new JobReaper(database.Database(RagDatabase.Worker)).ReapAsync(TimeSpan.FromMilliseconds(1), Ct)).Reclaimed.Select(r => r.Id).ShouldBe([first.Id]);
        (await Sql.ScalarAsync<int>(database.Connection(null), """SELECT "LeaseNumber" FROM content."Jobs" WHERE "Id" = $1""", first.Id)).ShouldBe(2);
        var second = (await queue.DequeueAsync(new DequeueRequest(JobClasses.Sync, request.DepartmentId, owner, Lease), Ct)).ShouldNotBeNull();
        (second.Id, second.LeaseOwner, second.LeaseNumber).ShouldBe((first.Id, owner, 3));

        // The first execution: same job, same owner, an older number. The heartbeat leaves it out; complete, fail, release refuse it.
        (await queue.HeartbeatAsync(owner, [new JobLease(first.Id, first.LeaseNumber, Lease), new JobLease(second.Id, second.LeaseNumber, Lease)], Ct))
            .ShouldBe([second.LeaseId]);
        (await queue.CompleteAsync(first, null, null, Ct)).ShouldBeFalse();
        (await queue.FailAsync(first, "x", fatal: true, null, Ct)).ShouldBeNull();
        (await queue.ReleaseAsync(first, "busy", TimeSpan.Zero, Ct)).ShouldBeFalse();
        (await FetchJobHandler.LeaseHeldAsync(database.Database(RagDatabase.Worker), first, Ct)).ShouldBeFalse();
        (await FetchJobHandler.LeaseHeldAsync(database.Database(RagDatabase.Worker), second, Ct)).ShouldBeTrue();
        (await HoldsAsync(first)).ShouldBeFalse();
        (await HoldsAsync(second)).ShouldBeTrue();

        // A release (a capacity refusal) is followed by a new dequeue: the number goes on rising.
        (await queue.ReleaseAsync(second, "busy", TimeSpan.Zero, Ct)).ShouldBeTrue();
        var third = (await queue.DequeueAsync(new DequeueRequest(JobClasses.Sync, request.DepartmentId, owner, Lease), Ct)).ShouldNotBeNull();
        third.LeaseNumber.ShouldBe(4);
        (await queue.CompleteAsync(second, null, null, Ct)).ShouldBeFalse();
        (await queue.CompleteAsync(third, null, null, Ct)).ShouldBeTrue();
        var row = await Sql.JobAsync(database.Connection(null), first.Id);
        (row.State, row.Attempts, row.Reclaims).ShouldBe((JobStates.Succeeded, (short)1, (short)1));
    }

    [Fact]
    public async Task A_job_reclaimed_from_a_live_instance_and_leased_there_again_runs_once_to_its_end()
    {
        var probe = new LeaseProbeCommand();
        await using var worker = await WorkerHost.StartAsync(database, s =>
        {
            s.AddSingleton<ICommandHandler>(probe);
            WorkerHost.ManualHeartbeat(s);
        }, Settings);
        var running = worker.Services.GetRequiredService<RunningJobs>();
        var dispatcher = worker.Services.GetServices<IHostedService>().OfType<JobDispatcher>().Single();
        var heartbeat = worker.Services.GetServices<IHostedService>().OfType<WorkerHeartbeat>().Single();
        var jobId = await EnqueueAsync(database, Command(LeaseProbeCommand.KindName));
        var first = await probe.StartedAsync(0);

        // The reaper takes the job back from this live instance, which dequeues it again while the first execution still works.
        (await new JobReaper(database.Database(RagDatabase.Worker)).ReapAsync(TimeSpan.FromMilliseconds(1), Ct)).Reclaimed.Select(r => r.Id).ShouldBe([jobId]);
        var second = await probe.StartedAsync(1);
        (second.Job.Id, second.Job.LeaseOwner).ShouldBe((jobId, first.Job.LeaseOwner));
        second.Job.LeaseNumber.ShouldBe(first.Job.LeaseNumber + 2, "the reclaim and the new dequeue each raise it");
        running.Contains(first.Job.LeaseId).ShouldBeTrue();
        running.Contains(second.Job.LeaseId).ShouldBeTrue();
        dispatcher.Executions.ShouldBe([first.Job.LeaseId, second.Job.LeaseId], ignoreOrder: true);

        // Before any heartbeat: the first execution's next claim is refused, and so are its outcomes.
        first.Token.IsCancellationRequested.ShouldBeFalse("no heartbeat runs but the test's own");
        (await FetchJobHandler.LeaseHeldAsync(database.Database(RagDatabase.Worker), first.Job, Ct)).ShouldBeFalse();
        (await HoldsAsync(first.Job)).ShouldBeFalse();
        var queue = database.Queue(RagDatabase.Worker);
        (await queue.CompleteAsync(first.Job, null, null, Ct)).ShouldBeFalse();
        (await queue.FailAsync(first.Job, "x", fatal: false, null, Ct)).ShouldBeNull();

        // The next heartbeat cancels the first execution only; the dispatcher writes nothing for it.
        await heartbeat.RenewLeasesAsync(Ct);
        first.Token.IsCancellationRequested.ShouldBeTrue("the heartbeat no longer renews the first execution's lease");
        second.Token.IsCancellationRequested.ShouldBeFalse();
        await WaitUntilAsync(() => Task.FromResult(!running.Contains(first.Job.LeaseId) && dispatcher.Executions.Count == 1));
        running.Contains(second.Job.LeaseId).ShouldBeTrue();
        dispatcher.Executions.ShouldBe([second.Job.LeaseId]);
        (await Sql.JobAsync(database.Connection(null), jobId)).State.ShouldBe(JobStates.Running);

        // The second execution finishes the job once, and only its model call is counted.
        second.Finish("""{"execution":2}""");
        await WaitForStateAsync(database, jobId, JobStates.Succeeded);
        var row = await Sql.JobAsync(database.Connection(null), jobId);
        (row.Attempts, row.Reclaims, row.Result).ShouldBe(((short)1, (short)1, """{"execution": 2}"""));
        await WaitUntilAsync(() => Task.FromResult(running.Count == 0));
        (await CallsAsync(probe.CollectionId)).ShouldBe(1, "the first execution's call is dropped with its lost lease");
    }

    [Fact]
    public async Task A_finished_first_execution_leaves_the_second_its_running_entry_and_its_task()
    {
        var probe = new LeaseProbeCommand();
        await using var worker = await WorkerHost.StartAsync(database, s =>
        {
            s.AddSingleton<ICommandHandler>(probe);
            WorkerHost.ManualHeartbeat(s);
        }, Settings);
        var running = worker.Services.GetRequiredService<RunningJobs>();
        var dispatcher = worker.Services.GetServices<IHostedService>().OfType<JobDispatcher>().Single();
        var heartbeat = worker.Services.GetServices<IHostedService>().OfType<WorkerHeartbeat>().Single();
        var jobId = await EnqueueAsync(database, Command(LeaseProbeCommand.KindName));
        var first = await probe.StartedAsync(0);
        await new JobReaper(database.Database(RagDatabase.Worker)).ReapAsync(TimeSpan.FromMilliseconds(1), Ct);
        var second = await probe.StartedAsync(1);

        // The first execution ends before any heartbeat: its success is refused, and its end removes only its own entries.
        first.Finish("""{"execution":1}""");
        await WaitUntilAsync(() => Task.FromResult(!running.Contains(first.Job.LeaseId) && dispatcher.Executions.Count == 1));
        running.Contains(second.Job.LeaseId).ShouldBeTrue();
        running.Count.ShouldBe(1);
        dispatcher.Executions.ShouldBe([second.Job.LeaseId]);
        (await Sql.JobAsync(database.Connection(null), jobId)).State.ShouldBe(JobStates.Running);

        // The second still has its lease renewed and is not cancelled by the heartbeat.
        await heartbeat.RenewLeasesAsync(Ct);
        second.Token.IsCancellationRequested.ShouldBeFalse();

        second.Finish("""{"execution":2}""");
        await WaitForStateAsync(database, jobId, JobStates.Succeeded);
        (await Sql.JobAsync(database.Connection(null), jobId)).Result.ShouldBe("""{"execution": 2}""");
        await WaitUntilAsync(() => Task.FromResult(running.Count == 0 && dispatcher.Executions.Count == 0));
        (await CallsAsync(probe.CollectionId)).ShouldBe(1);
    }

    [Fact]
    public void Two_executions_of_one_job_keep_their_own_entries()
    {
        var running = new RunningJobs();
        var job = Leased(leaseNumber: 1);
        var again = job with { LeaseNumber = 3 };
        using var firstToken = new CancellationTokenSource();
        using var secondToken = new CancellationTokenSource();
        var first = running.Add(job, Lease, firstToken);
        var second = running.Add(again, Lease, secondToken);

        running.Leases().Select(l => l.Id).ShouldBe([job.LeaseId, again.LeaseId], ignoreOrder: true);
        running.LoseLeases(running.Leases(), new HashSet<JobLeaseId> { again.LeaseId }).ShouldBe([job]);
        (first.LeaseLost, second.LeaseLost).ShouldBe((true, false));

        running.Remove(job.LeaseId);
        running.Contains(again.LeaseId).ShouldBeTrue();
        running.CountFor(job.Class, job.DepartmentId).ShouldBe(1);
    }

    private async Task<bool> HoldsAsync(LeasedJob job)
    {
        await using var commit = await EngineCommit.BeginAsync(database.Database(RagDatabase.Worker), Ct);
        return await commit.HoldJobAsync(job, Ct);
    }

    private Task<long> CallsAsync(Guid collectionId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT coalesce(sum("Calls"), 0) FROM content."CollectionDailyUsage" WHERE "CollectionId" = $1""",
            collectionId);

    private Task RegisterAsync(Guid instance) =>
        new WorkerInstanceStore(database.Database(RagDatabase.Worker)).HeartbeatAsync(instance, "test", [JobClasses.Sync], Ct);

    private static LeasedJob Leased(int leaseNumber) =>
        new(Guid.NewGuid(), JobClasses.Command, 0, Guid.NewGuid(), null, Classification.Internal, null, "{}", Attempts: 1, MaxAttempts: 3, Reclaims: 0,
            RunId: null, LastError: null, EnqueuedAt: DateTimeOffset.UtcNow, LeaseUntil: DateTimeOffset.UtcNow.AddMinutes(1), LeaseOwner: Guid.NewGuid(),
            LeaseNumber: leaseNumber);
}

/// <summary>
/// <c>test-lease-probe</c>: each execution records one model call in its attempt's usage, then waits until the test finishes it
/// (<see cref="Execution.Finish"/>) or its token fires. Executions are kept in the order they started.
/// </summary>
internal sealed class LeaseProbeCommand : ICommandHandler
{
    public const string KindName = "test-lease-probe";

    private readonly ConcurrentDictionary<int, TaskCompletionSource<Execution>> _started = new();
    private int _count = -1;

    public string Kind => KindName;

    /// <summary>The collection the probe's calls are counted for.</summary>
    public Guid CollectionId { get; } = Guid.NewGuid();

    /// <summary>The <paramref name="index"/>th execution (from 0), once it has started.</summary>
    public Task<Execution> StartedAsync(int index) => Slot(index).Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);

    public async Task<JobResult> ExecuteAsync(JobContext context, JsonElement payload, CancellationToken cancellationToken)
    {
        await new UsageSink(context.Usage, new UsageOwner(CollectionId, Classification.Internal, null, null))
            .RecordAsync(new GatewayCallUsage("lease-probe", "probe-model", 100, 0, 10, 0.01m));
        var execution = new Execution(context.Job, cancellationToken);
        Slot(Interlocked.Increment(ref _count)).TrySetResult(execution);
        return new JobResult.Success(await execution.Finished.WaitAsync(cancellationToken));
    }

    private TaskCompletionSource<Execution> Slot(int index) =>
        _started.GetOrAdd(index, _ => new TaskCompletionSource<Execution>(TaskCreationOptions.RunContinuationsAsynchronously));

    /// <summary>One execution: the job as it leased it, its token, and the result it returns once finished.</summary>
    internal sealed class Execution(LeasedJob job, CancellationToken token)
    {
        private readonly TaskCompletionSource<string> _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public LeasedJob Job => job;
        public CancellationToken Token => token;
        public Task<string> Finished => _finished.Task;

        public void Finish(string resultJson) => _finished.TrySetResult(resultJson);
    }
}
