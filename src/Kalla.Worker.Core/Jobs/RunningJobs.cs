using System.Collections.Concurrent;
using System.Reflection;
using Kalla.Domain.Ports;

namespace Kalla.Worker.Jobs;

/// <summary>This process's registration in <c>content."WorkerInstances"</c>: a new v7 id per start (engine design §5.2).</summary>
public sealed class WorkerIdentity
{
    private readonly TaskCompletionSource _registered = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Guid InstanceId { get; } = Guid.CreateVersion7();

    public string BuildVersion { get; } =
        typeof(WorkerIdentity).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "unknown";

    /// <summary>Completes once the instance row exists; the dispatcher dequeues nothing before.</summary>
    public Task Registered => _registered.Task;

    /// <summary>Called by the heartbeat, in the host (#511), once the instance row exists.</summary>
    public void MarkRegistered() => _registered.TrySetResult();
}

/// <summary>A job this instance runs: its lease, and the token that stops it when the lease is lost or the worker stops.</summary>
public sealed class RunningJob(LeasedJob job, TimeSpan lease, CancellationTokenSource cancellation) : IDisposable
{
    private volatile bool _leaseLost;

    public LeasedJob Job => job;
    public TimeSpan Lease => lease;
    public CancellationToken Token => cancellation.Token;
    public bool LeaseLost => _leaseLost;

    internal void LoseLease()
    {
        _leaseLost = true;
        cancellation.Cancel();
    }

    public void Dispose() => cancellation.Dispose();
}

/// <summary>
/// The jobs this instance runs: the lease heartbeat renews them, the dispatcher counts them per class and department for
/// fairness (data-model §4.2, in memory per instance). Keyed by job id and lease number (engine design §7.5): a job reclaimed
/// while its first execution still runs here can be leased again by this instance, and one execution's end never removes
/// or replaces the other's entry.
/// </summary>
public sealed class RunningJobs
{
    private readonly ConcurrentDictionary<JobLeaseId, RunningJob> _jobs = new();

    public int Count => _jobs.Count;

    public RunningJob Add(LeasedJob job, TimeSpan lease, CancellationTokenSource cancellation)
    {
        ArgumentNullException.ThrowIfNull(job);
        var running = new RunningJob(job, lease, cancellation);
        if (!_jobs.TryAdd(job.LeaseId, running))
        {
            throw new InvalidOperationException($"Job {job.Id} already runs here under lease {job.LeaseNumber}.");
        }

        return running;
    }

    /// <summary>Removes this execution's entry, never another execution's of the same job.</summary>
    public void Remove(JobLeaseId lease) => _jobs.TryRemove(lease, out _);

    /// <summary>Whether this execution of the job runs here.</summary>
    public bool Contains(JobLeaseId lease) => _jobs.ContainsKey(lease);

    /// <summary>Running jobs of <paramref name="jobClass"/> for <paramref name="departmentId"/> (null: the platform-owned objects' bucket).</summary>
    public int CountFor(string jobClass, Guid? departmentId) =>
        _jobs.Values.Count(r => r.Job.DepartmentId == departmentId && string.Equals(r.Job.Class, jobClass, StringComparison.Ordinal));

    public IReadOnlyList<JobLease> Leases() => [.. _jobs.Values.Select(r => new JobLease(r.Job.Id, r.Job.LeaseNumber, r.Lease))];

    /// <summary>Cancels every execution of <paramref name="requested"/> that the database no longer holds for this instance under its lease number.</summary>
    public IReadOnlyList<LeasedJob> LoseLeases(IReadOnlyList<JobLease> requested, IReadOnlySet<JobLeaseId> renewed)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(renewed);
        var lost = new List<LeasedJob>();
        foreach (var lease in requested)
        {
            if (!renewed.Contains(lease.Id) && _jobs.TryGetValue(lease.Id, out var running))
            {
                running.LoseLease();
                lost.Add(running.Job);
            }
        }

        return lost;
    }
}
