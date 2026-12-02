using System.Collections.Concurrent;

namespace Kalla.Tools.Execution;

/// <summary>Why <see cref="ServerBulkhead.TryEnterAsync"/> refused a call.</summary>
public enum BulkheadRefusal
{
    None,

    /// <summary>Every slot stayed taken for the whole wait.</summary>
    Full,

    /// <summary>The circuit is open (or half-open with its trial call in flight): no request.</summary>
    CircuitOpen,
}

/// <summary>
/// One tool server's bulkhead in this process (tools design §2.2): at most <c>ToolServers.MaxConcurrentCalls</c> calls in
/// flight, a further call waits up to 1 s and is then refused; a circuit that opens after 5 consecutive
/// <c>unavailable</c>/<c>timeout</c> outcomes and half-opens after 30 s, letting one trial call through: its success
/// closes the circuit, its failure opens it again. A hung server costs at most its own slots.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA1001",
    Justification = "The semaphore's wait handle is never created, so it holds nothing to dispose; a replaced bulkhead may still have calls in flight.")]
public sealed class ServerBulkhead
{
    public const int FailuresToOpen = 5;
    public static readonly TimeSpan OpenPeriod = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(1);

    private readonly SemaphoreSlim _slots;
    private readonly TimeProvider _time;
    private readonly Lock _gate = new();
    private int _failures;
    private DateTimeOffset? _openUntil;
    private bool _trialInFlight;

    public ServerBulkhead(int maxConcurrentCalls, TimeProvider time)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrentCalls, 1);
        MaxConcurrentCalls = maxConcurrentCalls;
        _slots = new SemaphoreSlim(maxConcurrentCalls, maxConcurrentCalls);
        _time = time;
    }

    public int MaxConcurrentCalls { get; }

    /// <summary>Slots free now (tests).</summary>
    public int Available => _slots.CurrentCount;

    /// <summary>Whether the circuit is open now (half-open counts as not open).</summary>
    public bool IsOpen
    {
        get
        {
            lock (_gate)
            {
                return _openUntil is { } until && _time.GetUtcNow() < until;
            }
        }
    }

    /// <summary>
    /// A slot, or why there is none. The lease must be disposed; report the call's result with
    /// <see cref="Lease.Succeeded"/> or <see cref="Lease.Failed"/> before that.
    /// </summary>
    public async Task<(Lease? Lease, BulkheadRefusal Refusal)> TryEnterAsync(CancellationToken cancellationToken)
    {
        bool trial;
        lock (_gate)
        {
            trial = false;
            if (_openUntil is { } until)
            {
                if (_time.GetUtcNow() < until || _trialInFlight)
                {
                    return (null, BulkheadRefusal.CircuitOpen);
                }

                // Half-open: this call is the trial.
                _trialInFlight = true;
                trial = true;
            }
        }

        bool entered;
        try
        {
            // The wait is on the bulkhead's clock, so a test advances it instead of waiting a real second.
            using var wait = new CancellationTokenSource(MaxWait, _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, wait.Token);
            try
            {
                entered = await _slots.WaitAsync(Timeout.Infinite, linked.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                entered = false;
            }
        }
        catch
        {
            if (trial)
            {
                EndTrial();
            }

            throw;
        }

        if (!entered)
        {
            if (trial)
            {
                EndTrial();
            }

            return (null, BulkheadRefusal.Full);
        }

        return (new Lease(this, trial), BulkheadRefusal.None);
    }

    private void EndTrial()
    {
        lock (_gate)
        {
            _trialInFlight = false;
        }
    }

    /// <summary>Records a call's result; true when this failure opened the circuit.</summary>
    private bool Record(bool failure, bool trial)
    {
        lock (_gate)
        {
            if (trial)
            {
                _trialInFlight = false;
            }

            if (!failure)
            {
                _failures = 0;
                _openUntil = null;
                return false;
            }

            _failures++;
            if (trial || _failures >= FailuresToOpen)
            {
                var opened = _openUntil is null || trial;
                _openUntil = _time.GetUtcNow() + OpenPeriod;
                _failures = 0;
                return opened;
            }

            return false;
        }
    }

    /// <summary>A taken slot.</summary>
    public sealed class Lease(ServerBulkhead owner, bool trial) : IDisposable
    {
        private bool _recorded;
        private int _disposed;

        /// <summary>The call reached an answer (any outcome but <c>unavailable</c>/<c>timeout</c>).</summary>
        public void Succeeded()
        {
            _recorded = true;
            owner.Record(failure: false, trial);
        }

        /// <summary>The call ended <c>unavailable</c> or <c>timeout</c>; true when the circuit opened now.</summary>
        public bool Failed()
        {
            _recorded = true;
            return owner.Record(failure: true, trial);
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 1)
            {
                return;
            }

            if (!_recorded && trial)
            {
                owner.EndTrial();
            }

            owner._slots.Release();
        }
    }
}

/// <summary>The bulkheads of this process, one per server; a changed <c>MaxConcurrentCalls</c> gets a new one.</summary>
public sealed class ServerBulkheads(TimeProvider time)
{
    private readonly ConcurrentDictionary<Guid, ServerBulkhead> _bulkheads = new();

    public ServerBulkhead For(Guid serverId, int maxConcurrentCalls)
    {
        var size = Math.Max(1, maxConcurrentCalls);
        return _bulkheads.AddOrUpdate(serverId, _ => new ServerBulkhead(size, time),
            (_, current) => current.MaxConcurrentCalls == size ? current : new ServerBulkhead(size, time));
    }
}
