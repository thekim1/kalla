using Kalla.Domain;

namespace Kalla.Worker.Jobs;

/// <summary>The worker's nightly schedule in Europe/Stockholm: the host's maintenance (02:00) and the engine's drift sweep (01:30).</summary>
public static class DailyRun
{
    /// <summary>
    /// The next <paramref name="time"/> in Stockholm after <paramref name="now"/>. When the time does not exist (the spring DST
    /// day) the run is an hour later; when it exists twice (the autumn day) the run is once, at the standard-time one.
    /// </summary>
    public static DateTimeOffset Next(DateTimeOffset now, TimeOnly time)
    {
        var local = TimeZoneInfo.ConvertTime(now, StockholmTime.Zone);
        for (var day = 0; day <= 2; day++)
        {
            var candidate = DateOnly.FromDateTime(local.DateTime).AddDays(day).ToDateTime(time);
            if (StockholmTime.Zone.IsInvalidTime(candidate))
            {
                candidate = candidate.AddHours(1);
            }

            var at = new DateTimeOffset(candidate, StockholmTime.Zone.GetUtcOffset(candidate));
            if (at > now)
            {
                return at.ToUniversalTime();
            }
        }

        return now.AddDays(1);
    }
}
