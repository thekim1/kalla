using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Entities;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Embedding;

namespace Kalla.Worker.Tests.Processing;

/// <summary>
/// The adaptive embedding limit (processing design §11, engine design §18) on a fake clock: a minute's p95 above twice the
/// baseline of its band of input counts (1–8, 9–32, 33–64) halves it, a band compared only with its own baseline, a <c>429</c> or a capacity refusal halves it at once, recovery adds one a minute, it stays between 1
/// and <c>Worker:Concurrency:embed</c>, the baseline is the lowest per-minute p95 of the last 24 hours with a 200 ms
/// floor, and <c>rag.embed.concurrency_limit</c> records every change. Each call's latency is the fake time it advances.
/// </summary>
public sealed class EmbeddingConcurrencyTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan Slow = TimeSpan.FromMilliseconds(700);

    /// <summary>The longest a test waits for a continuation on the thread pool (real time; a hang, not a result).</summary>
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void The_limit_starts_at_the_configured_value_and_the_gauge_records_it()
    {
        using var rig = new Rig(max: 8);

        rig.Limiter.Limit.ShouldBe(8);
        rig.Recorded.ShouldBe([8]);
    }

    [Fact]
    public async Task A_minute_whose_p95_is_above_twice_the_baseline_halves_the_limit()
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast);
        rig.Limiter.Limit.ShouldBe(8, "the first minute sets the baseline, 300 ms");

        await rig.MinuteAsync(Slow);
        rig.Limiter.Limit.ShouldBe(4, "700 ms is above twice 300 ms");
        await rig.MinuteAsync(Slow);
        rig.Limiter.Limit.ShouldBe(2, "the baseline is still the lowest minute, 300 ms");

        rig.Recorded.ShouldBe([8, 4, 2]);
    }

    [Fact]
    public async Task The_p95_decides_not_the_mean_and_twice_the_baseline_itself_is_no_overload()
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast);

        // 19 fast calls and 1 slow one: the p95 (nearest rank, the 19th of 20) is fast.
        await rig.MinuteAsync([.. Enumerable.Repeat(Fast, 19), Slow]);
        rig.Limiter.Limit.ShouldBe(8);

        // 18 fast calls and 2 slow ones: the p95 is slow.
        await rig.MinuteAsync([.. Enumerable.Repeat(Fast, 18), Slow, Slow]);
        rig.Limiter.Limit.ShouldBe(4);

        await rig.MinuteAsync(2 * Fast);
        rig.Limiter.Limit.ShouldBe(5, "exactly twice the baseline is not above it");
    }

    [Theory]
    [InlineData(EmbeddingClient.RateLimited)]
    [InlineData(EmbeddingClient.Unavailable)]
    public async Task A_429_or_a_capacity_refusal_halves_the_limit_at_once_and_once_a_minute(string code)
    {
        using var rig = new Rig(max: 8);

        await rig.RefusedAsync(code);
        rig.Limiter.Limit.ShouldBe(4, "no need to wait for the minute");
        await rig.RefusedAsync(code);
        await rig.RefusedAsync(code);
        rig.Limiter.Limit.ShouldBe(4, "a burst of refusals in one minute halves once");

        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(4, "the minute that halved adds nothing");
        await rig.RefusedAsync(code);
        rig.Limiter.Limit.ShouldBe(2, "a refusal in the next minute halves again");
        rig.Recorded.ShouldBe([8, 4, 2]);
    }

    [Fact]
    public async Task Other_failures_are_no_refusal_and_count_their_latency()
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast);

        for (var i = 0; i < 5; i++)
        {
            await Should.ThrowAsync<StageTransientException>(() => rig.Limiter.RunAsync<int>(1, _ =>
            {
                rig.Clock.Advance(Slow);
                throw new StageTransientException("gateway.timeout", null, countsAttempt: true);
            }, Ct));
        }

        rig.Limiter.Limit.ShouldBe(8, "a timeout is not a refusal");
        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(4, "but its latency counts in the minute's p95");
        rig.Limiter.InFlight.ShouldBe(0);
    }

    [Fact]
    public async Task Recovery_adds_one_a_minute_up_to_the_configured_value_and_never_above_it()
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast);
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        rig.EndMinute();
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(2);

        var seen = new List<int>();
        for (var minute = 0; minute < 10; minute++)
        {
            await rig.MinuteAsync(Fast);
            seen.Add(rig.Limiter.Limit);
        }

        seen.ShouldBe([3, 4, 5, 6, 7, 8, 8, 8, 8, 8]);
        rig.Recorded.ShouldBe([8, 4, 2, 3, 4, 5, 6, 7, 8]);
    }

    [Fact]
    public async Task A_quiet_minute_adds_one_too()
    {
        using var rig = new Rig(max: 8);
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        rig.EndMinute();

        rig.IdleMinutes(2);

        rig.Limiter.Limit.ShouldBe(6);
    }

    [Fact]
    public async Task The_limit_never_falls_below_one()
    {
        using var rig = new Rig(max: 3);
        await rig.MinuteAsync(Fast);

        for (var minute = 0; minute < 4; minute++)
        {
            await rig.RefusedAsync(EmbeddingClient.RateLimited);
            rig.EndMinute();
            await rig.MinuteAsync(Slow);
            await rig.MinuteAsync(Slow);
        }

        rig.Limiter.Limit.ShouldBe(1);
        rig.Recorded.ShouldBe([3, 1]);
        await rig.CallAsync(Fast);
        rig.Limiter.InFlight.ShouldBe(0, "a limit of 1 still admits a call");
    }

    [Fact]
    public async Task The_baseline_has_a_floor_of_200_ms()
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(TimeSpan.FromMilliseconds(50));

        await rig.MinuteAsync(TimeSpan.FromMilliseconds(400));
        rig.Limiter.Limit.ShouldBe(8, "400 ms is above twice 50 ms but not above twice the 200 ms floor");

        await rig.MinuteAsync(TimeSpan.FromMilliseconds(401));
        rig.Limiter.Limit.ShouldBe(4);
    }

    [Fact]
    public async Task Full_batches_after_a_minute_of_small_calls_compare_with_their_own_band_and_the_limit_keeps_rising()
    {
        var small = TimeSpan.FromMilliseconds(210);
        var full = TimeSpan.FromMilliseconds(450);
        using var rig = new Rig(max: 128);
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(64);

        await rig.MinuteAsync(small, inputs: 1);
        rig.Limiter.Limit.ShouldBe(65);

        // One baseline for every call (the rule before #1421) would read 450 ms as above twice 210 ms and halve each minute.
        var seen = new List<int>();
        for (var minute = 0; minute < 60; minute++)
        {
            await rig.MinuteAsync(full, inputs: 64);
            seen.Add(rig.Limiter.Limit);
        }

        seen.ShouldBe([.. Enumerable.Range(66, 60)], "the 33–64 band's own baseline is 450 ms");
        rig.Recorded.ShouldBe([128, 64, .. Enumerable.Range(65, 61)]);

        await rig.MinuteAsync(full, inputs: 1);
        rig.Limiter.Limit.ShouldBe(62, "in the 1–8 band, 450 ms is above twice its 210 ms baseline");
        rig.Recorded[^1].ShouldBe(62);
    }

    [Fact]
    public async Task A_full_batch_band_that_doubles_its_own_p95_halves_the_limit_whatever_the_other_bands_do()
    {
        var full = TimeSpan.FromMilliseconds(450);
        using var rig = new Rig(max: 16);
        await rig.MinuteAsync(TimeSpan.FromMilliseconds(210), inputs: 4);
        await rig.MinuteAsync(full, inputs: 64);
        rig.Limiter.Limit.ShouldBe(16);

        await rig.MinuteAsync(2 * full, inputs: 64);
        rig.Limiter.Limit.ShouldBe(16, "exactly twice its baseline is not above it");

        for (var i = 0; i < 20; i++)
        {
            await rig.CallAsync(TimeSpan.FromMilliseconds(210), inputs: 4);
        }

        await rig.MinuteAsync(2 * full + TimeSpan.FromMilliseconds(1), inputs: 64);
        rig.Limiter.Limit.ShouldBe(8, "the 33–64 band is above twice 450 ms, though the 1–8 band's calls this minute are fast");

        await rig.MinuteAsync(TimeSpan.FromMilliseconds(210), inputs: 4);
        rig.Limiter.Limit.ShouldBe(9, "a band with no call this minute is not compared");
        rig.Recorded.ShouldBe([16, 8, 9]);
    }

    [Theory]
    [InlineData(8, 9, 8)]
    [InlineData(32, 33, 8)]
    [InlineData(1, 8, 4)]
    [InlineData(9, 32, 4)]
    [InlineData(33, 64, 4)]
    public async Task The_bands_are_one_to_8_9_to_32_and_33_to_64_inputs(int baselineInputs, int slowInputs, int limit)
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast, baselineInputs);

        await rig.MinuteAsync(Slow, slowInputs);

        rig.Limiter.Limit.ShouldBe(limit);
    }

    [Theory]
    [InlineData(24 * 60 - 2, 4)]
    [InlineData(24 * 60 - 1, 8)]
    public async Task The_baseline_forgets_minutes_older_than_24_hours(int quietMinutes, int limit)
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast);
        rig.IdleMinutes(quietMinutes);

        await rig.MinuteAsync(Slow);

        rig.Limiter.Limit.ShouldBe(limit);
    }

    [Fact]
    public async Task A_lower_limit_admits_no_new_call_until_the_calls_in_flight_end_below_it()
    {
        using var rig = new Rig(max: 4);
        var gates = Enumerable.Range(0, 4).Select(_ => new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)).ToList();
        var running = gates.Select(g => rig.Limiter.RunAsync(1, _ => g.Task, Ct)).ToList();
        rig.Limiter.InFlight.ShouldBe(4);
        var waiting = rig.Limiter.RunAsync(1, _ => Task.FromResult(-1), Ct);

        gates[0].SetException(new StageTransientException(EmbeddingClient.RateLimited, TimeSpan.FromSeconds(5), countsAttempt: false));
        await Should.ThrowAsync<StageTransientException>(() => running[0].WaitAsync(Wait, Ct));
        rig.Limiter.Limit.ShouldBe(2);
        rig.Limiter.InFlight.ShouldBe(3);

        gates[1].SetResult(1);
        (await running[1].WaitAsync(Wait, Ct)).ShouldBe(1);
        rig.Limiter.InFlight.ShouldBe(2);
        waiting.IsCompleted.ShouldBeFalse("two calls still hold the two slots");

        gates[2].SetResult(2);
        (await running[2].WaitAsync(Wait, Ct)).ShouldBe(2);
        (await waiting.WaitAsync(Wait, Ct)).ShouldBe(-1);

        gates[3].SetResult(3);
        (await running[3].WaitAsync(Wait, Ct)).ShouldBe(3);
        rig.Limiter.InFlight.ShouldBe(0);
    }

    [Fact]
    public async Task Calls_stalled_across_minutes_hold_the_limit_until_they_end_and_then_halve_it()
    {
        using var rig = new Rig(max: 8);
        await rig.MinuteAsync(Fast);
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(4);

        var gates = Enumerable.Range(0, 2).Select(_ => new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously)).ToList();
        var stalled = gates.Select(g => rig.Limiter.RunAsync(1, _ => g.Task, Ct)).ToList();
        rig.IdleMinutes(3);
        rig.Limiter.Limit.ShouldBe(4, "no call ended, but two are in flight: a stall, not a quiet gateway");

        gates.ForEach(g => g.SetResult(1));
        foreach (var call in stalled)
        {
            (await call.WaitAsync(Wait, Ct)).ShouldBe(1);
        }

        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(2, "the stalled calls' latency, over three minutes, decides when they end");
        rig.Recorded.ShouldBe([8, 4, 2]);
    }

    [Fact]
    public async Task A_call_cancelled_while_running_frees_its_slot_and_records_no_latency()
    {
        using var rig = new Rig(max: 2);
        await rig.MinuteAsync(Fast);
        await rig.RefusedAsync(EmbeddingClient.RateLimited);
        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(1);

        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var running = rig.Limiter.RunAsync(1, async ct =>
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return 0;
        }, cancel.Token);
        var waiting = rig.Limiter.RunAsync(1, _ =>
        {
            rig.Clock.Advance(Fast);
            return Task.FromResult(-1);
        }, Ct);
        rig.Limiter.InFlight.ShouldBe(1);
        rig.Clock.Advance(TimeSpan.FromSeconds(10));

        await cancel.CancelAsync();
        await Should.ThrowAsync<OperationCanceledException>(() => running.WaitAsync(Wait, Ct));
        (await waiting.WaitAsync(Wait, Ct)).ShouldBe(-1, "the freed slot goes to the waiter");
        rig.Limiter.InFlight.ShouldBe(0);

        rig.EndMinute();
        rig.Limiter.Limit.ShouldBe(2, "the cancelled call's 10 s is no latency: the minute's p95 is the waiter's 300 ms");
    }

    [Fact]
    public async Task A_cancelled_waiter_never_takes_a_slot()
    {
        using var rig = new Rig(max: 1);
        var gate = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = rig.Limiter.RunAsync(1, _ => gate.Task, Ct);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var cancelled = rig.Limiter.RunAsync(1, _ => Task.FromResult(-1), cancel.Token);

        await cancel.CancelAsync();
        await Should.ThrowAsync<TaskCanceledException>(() => cancelled.WaitAsync(Wait, Ct));
        gate.SetResult(1);
        (await running.WaitAsync(Wait, Ct)).ShouldBe(1);

        rig.Limiter.InFlight.ShouldBe(0);
        await rig.CallAsync(Fast);
        rig.Limiter.InFlight.ShouldBe(0);
    }

    /// <summary>
    /// A limiter on its own fake clock and meter factory; the minutes are counted from its start, so each
    /// <see cref="EndMinute"/> moves the clock to the next whole minute, where the limiter's timer closes the window.
    /// </summary>
    private sealed class Rig : IDisposable
    {
        private readonly ServiceProvider _metrics = new ServiceCollection().AddMetrics().BuildServiceProvider();
        private readonly MetricCollector<int> _gauge;
        private readonly DateTimeOffset _start;
        private int _minutes;

        public Rig(int max)
        {
            var meters = _metrics.GetRequiredService<System.Diagnostics.Metrics.IMeterFactory>();
            _gauge = new MetricCollector<int>(meters, Microsoft.Extensions.Hosting.Extensions.TelemetryName, "rag.embed.concurrency_limit");
            var options = new WorkerOptions();
            options.Concurrency[JobClasses.Embed] = max;
            Limiter = new EmbeddingConcurrency(Options.Create(options), Clock, meters);
            _start = Clock.GetUtcNow();
        }

        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 12, 6, 8, 0, 0, TimeSpan.Zero));

        public EmbeddingConcurrency Limiter { get; }

        /// <summary>Every value the gauge recorded, in order.</summary>
        public IReadOnlyList<int> Recorded => [.. _gauge.GetMeasurementSnapshot().Select(m => m.Value)];

        /// <summary>
        /// One call of <paramref name="inputs"/> inputs and <paramref name="latency"/>; a call the limiter never admits fails
        /// after <see cref="Wait"/>.
        /// </summary>
        public Task<int> CallAsync(TimeSpan latency, int inputs = 1) => Limiter.RunAsync(inputs, _ =>
        {
            Clock.Advance(latency);
            return Task.FromResult(0);
        }, Ct).WaitAsync(Wait, Ct);

        public Task<StageTransientException> RefusedAsync(string code) => Should.ThrowAsync<StageTransientException>(() =>
            Limiter.RunAsync<int>(1, _ => throw new StageTransientException(code, TimeSpan.FromSeconds(5), countsAttempt: false), Ct));

        /// <summary>Twenty calls of <paramref name="latency"/> and <paramref name="inputs"/> inputs, then the end of the minute.</summary>
        public Task MinuteAsync(TimeSpan latency, int inputs = 1) => MinuteAsync([.. Enumerable.Repeat(latency, 20)], inputs);

        public async Task MinuteAsync(IReadOnlyList<TimeSpan> latencies, int inputs = 1)
        {
            foreach (var latency in latencies)
            {
                await CallAsync(latency, inputs);
            }

            EndMinute();
        }

        public void EndMinute() => IdleMinutes(1);

        /// <summary>Moves the clock to the end of the minute <paramref name="minutes"/> − 1 whole minutes on.</summary>
        public void IdleMinutes(int minutes)
        {
            _minutes += minutes;
            Clock.Advance(_start + (_minutes * EmbeddingConcurrency.Window) - Clock.GetUtcNow());
        }

        public void Dispose()
        {
            Limiter.Dispose();
            _gauge.Dispose();
            _metrics.Dispose();
        }
    }
}
