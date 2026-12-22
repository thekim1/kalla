namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// Europe/Stockholm, whatever the container's own time zone is, and the Swedish names of days and months. The calendar's
/// times are local times without an offset; the offset the page gives beside them is wrong half the year and is ignored.
/// </summary>
public static class SwedishTime
{
    private static readonly TimeZoneInfo Zone = TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm");

    private static readonly string[] Weekdays = ["söndag", "måndag", "tisdag", "onsdag", "torsdag", "fredag", "lördag"];

    private static readonly string[] Months =
        ["januari", "februari", "mars", "april", "maj", "juni", "juli", "augusti", "september", "oktober", "november", "december"];

    public static DateTimeOffset At(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, Zone);

    /// <summary>
    /// The instant of a local time. In autumn's repeated hour it is the later one, so an event is not taken as ended an hour
    /// early; a time in spring's skipped hour is read with the winter offset, as a clock that was not changed would show it.
    /// </summary>
    public static DateTimeOffset Instant(DateTime local) =>
        new(local, Zone.IsInvalidTime(local) ? Zone.BaseUtcOffset : Zone.GetUtcOffset(local));

    /// <summary>Whether a year is one a calendar can have; far from the ends of what the date types hold.</summary>
    public static bool IsReadable(DateTime local) => local.Year is >= 2000 and < 2100;

    public static string Weekday(DateOnly day) => Weekdays[(int)day.DayOfWeek];

    /// <summary><c>22 december</c>.</summary>
    public static string DayAndMonth(DateOnly day) => FormattableString.Invariant($"{day.Day} {Months[day.Month - 1]}");
}
