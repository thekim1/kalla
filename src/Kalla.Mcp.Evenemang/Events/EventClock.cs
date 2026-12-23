namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// The calendar's "now". A type of its own rather than the host's <see cref="TimeProvider"/>, so that <c>Events:Now</c>
/// cannot move the clock of anything else in the process.
/// </summary>
public sealed class EventClock(TimeProvider time)
{
    /// <summary>The time in Sweden.</summary>
    public DateTimeOffset Now => SwedishTime.At(time.GetUtcNow());

    /// <summary><paramref name="time"/>, or a clock that starts at <see cref="EventOptions.Now"/> and goes on from there.</summary>
    public static EventClock From(EventOptions options, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(options);
        return new EventClock(options.StartsAt is { } start ? new StartedClock(time, SwedishTime.Instant(start)) : time);
    }

    private sealed class StartedClock(TimeProvider time, DateTimeOffset start) : TimeProvider
    {
        private readonly TimeSpan _shift = start - time.GetUtcNow();

        public override DateTimeOffset GetUtcNow() => (time.GetUtcNow() + _shift).ToUniversalTime();
    }
}
