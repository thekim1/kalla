using System.Diagnostics.Metrics;
using Microsoft.Extensions.Options;
using Kalla.Domain.Entities;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Processing.Embedding;

/// <summary>
/// The per-instance bound on concurrent embedding requests, adaptive (AIMD; processing design §11, engine design §18).
/// It starts at <c>Worker:Concurrency:embed</c>, which it never exceeds. A call's latency depends on its input count as
/// much as on the gateway's load, so the calls are kept in three bands by input count (1–8, 9–32, 33–64), each with a
/// baseline of its own (#1421). Each minute, on the clock's timer, it closes a window of the latencies of the calls that
/// ended in it, per band: when a band with calls this minute has a p95 above twice its baseline (that band's lowest
/// per-minute p95 of the last 24 hours, this window's included, never below 200 ms), the limit halves; otherwise it grows
/// by one. A band with no call this minute is not compared. A window in which no call ended in any band grows it only
/// when no call is in flight either: calls stalled at the gateway for longer than a minute hold the limit until they end
/// and their latency decides. A <c>429</c> or a capacity
/// refusal (<c>503</c> with <c>Retry-After</c>) halves it at once. The limit halves at most once a minute, so a burst
/// of refusals from the calls in flight counts as one, and never falls below 1. A lower limit admits no new call until
/// the calls in flight have ended below it. The gauge <c>rag.embed.concurrency_limit</c> records each change. The
/// fleet-wide cap (<c>Embedding:GlobalMaxInFlight</c>) comes with the first multi-host deployment.
/// </summary>
public sealed class EmbeddingConcurrency : IDisposable
{
    /// <summary>The length of one latency window and of each additive step.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    /// <summary>The lowest baseline: below it, small differences in fast calls would read as overload.</summary>
    public static readonly TimeSpan BaselineFloor = TimeSpan.FromMilliseconds(200);

    /// <summary>The windows the baseline looks back over: 24 hours of minutes.</summary>
    private const int BaselineWindows = 24 * 60;

    /// <summary>The highest input count of each band but the last; a call above the last of these is in the last band.</summary>
    private static readonly int[] BandUpperBounds = [8, 32];

    private readonly Lock _lock = new();
    private readonly Queue<TaskCompletionSource> _waiters = new();
    private readonly Band[] _bands = [new(), new(), new()];
    private readonly Gauge<int> _gauge;
    private readonly TimeProvider _clock;
    private readonly ITimer _timer;
    private readonly int _max;
    private int _limit;
    private int _inFlight;
    private bool _halvedThisWindow;

    public EmbeddingConcurrency(IOptions<WorkerOptions> options, TimeProvider clock, IMeterFactory meters)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(meters);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _max = options.Value.ConcurrencyOf(JobClasses.Embed);
        _limit = _max;
        _gauge = meters.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName).CreateGauge<int>("rag.embed.concurrency_limit",
            description: "The worker's current limit on concurrent embedding requests (adaptive, at most Worker:Concurrency:embed).");
        _gauge.Record(_limit);
        _timer = clock.CreateTimer(_ => CloseWindow(), null, Window, Window);
    }

    /// <summary>The current limit.</summary>
    public int Limit
    {
        get
        {
            lock (_lock)
            {
                return _limit;
            }
        }
    }

    /// <summary>The requests holding a slot now (for tests and diagnostics).</summary>
    internal int InFlight
    {
        get
        {
            lock (_lock)
            {
                return _inFlight;
            }
        }
    }

    /// <summary>
    /// Runs one embedding request of <paramref name="inputs"/> inputs in a slot: waits for one, times the call on the clock
    /// and reports how it ended. A <c>gateway.rate_limited</c> or <c>gateway.unavailable</c> refusal halves the limit; any
    /// other end but the caller's cancellation adds the call's latency to the open window of its input count's band.
    /// </summary>
    public async Task<T> RunAsync<T>(int inputs, Func<CancellationToken, Task<T>> call, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(inputs, 1);
        ArgumentNullException.ThrowIfNull(call);
        var band = _bands[BandOf(inputs)];
        await WaitAsync(cancellationToken);
        var started = _clock.GetTimestamp();
        var refused = false;
        try
        {
            return await call(cancellationToken);
        }
        catch (StageTransientException e) when (e.Code is EmbeddingClient.RateLimited or EmbeddingClient.Unavailable)
        {
            refused = true;
            throw;
        }
        finally
        {
            Ended(band, refused, refused || cancellationToken.IsCancellationRequested ? null : _clock.GetElapsedTime(started));
        }
    }

    public void Dispose() => _timer.Dispose();

    private Task WaitAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        TaskCompletionSource waiter;
        lock (_lock)
        {
            if (_inFlight < _limit && _waiters.Count == 0)
            {
                _inFlight++;
                return Task.CompletedTask;
            }

            waiter = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _waiters.Enqueue(waiter);
        }

        if (cancellationToken.CanBeCanceled)
        {
            // A cancelled waiter stays queued until a grant skips it.
            var registration = cancellationToken.Register(() => waiter.TrySetCanceled(cancellationToken));
            _ = waiter.Task.ContinueWith(_ => registration.Dispose(), CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return waiter.Task;
    }

    private static int BandOf(int inputs)
    {
        var band = 0;
        while (band < BandUpperBounds.Length && inputs > BandUpperBounds[band])
        {
            band++;
        }

        return band;
    }

    private void Ended(Band band, bool refused, TimeSpan? latency)
    {
        lock (_lock)
        {
            _inFlight--;
            if (latency is { } elapsed)
            {
                band.Latencies.Add(elapsed.TotalMilliseconds);
            }

            if (refused && !_halvedThisWindow)
            {
                HalveLocked();
            }

            GrantLocked();
        }
    }

    /// <summary>
    /// The minute's decision: halve when a band's p95 is slow against its own baseline, unless a refusal already did this
    /// minute, else add one; a minute without an ended call in any band adds one only when none is in flight.
    /// </summary>
    private void CloseWindow()
    {
        lock (_lock)
        {
            var anyCall = false;
            var slow = false;
            foreach (var band in _bands)
            {
                if (band.Close() is { } p95)
                {
                    anyCall = true;
                    slow |= p95 > 2 * band.Baseline();
                }
            }

            if (!_halvedThisWindow)
            {
                if (slow)
                {
                    HalveLocked();
                }
                else if (_limit < _max && (anyCall || _inFlight == 0))
                {
                    SetLocked(_limit + 1);
                }
            }

            _halvedThisWindow = false;
            GrantLocked();
        }
    }

    /// <summary>One band of input counts: the open window's latencies and the per-minute p95s of the last 24 hours.</summary>
    private sealed class Band
    {
        private readonly Queue<double?> _windows = new();

        public List<double> Latencies { get; } = [];

        /// <summary>Closes the open window: keeps its p95 (none without a call) and returns it.</summary>
        public double? Close()
        {
            double? p95 = Latencies.Count > 0 ? P95(Latencies) : null;
            Latencies.Clear();
            _windows.Enqueue(p95);
            if (_windows.Count > BaselineWindows)
            {
                _windows.Dequeue();
            }

            return p95;
        }

        /// <summary>The lowest per-minute p95 of the windows kept, at least <see cref="BaselineFloor"/>.</summary>
        public double Baseline()
        {
            var lowest = double.MaxValue;
            foreach (var window in _windows)
            {
                if (window is { } p95 && p95 < lowest)
                {
                    lowest = p95;
                }
            }

            return Math.Max(lowest, BaselineFloor.TotalMilliseconds);
        }

        /// <summary>Nearest rank: the smallest latency at or above 95 % of the window's calls.</summary>
        private static double P95(List<double> latencies)
        {
            latencies.Sort();
            return latencies[(int)Math.Ceiling(0.95 * latencies.Count) - 1];
        }
    }

    private void HalveLocked()
    {
        _halvedThisWindow = true;
        SetLocked(Math.Max(1, _limit / 2));
    }

    private void SetLocked(int limit)
    {
        if (limit != _limit)
        {
            _limit = limit;
            _gauge.Record(limit);
        }
    }

    /// <summary>Hands free slots under the limit to the oldest waiters, skipping cancelled ones.</summary>
    private void GrantLocked()
    {
        while (_inFlight < _limit && _waiters.TryDequeue(out var next))
        {
            if (next.TrySetResult())
            {
                _inFlight++;
            }
        }
    }
}
