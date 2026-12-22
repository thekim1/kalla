using System.Text.Json.Serialization;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>The days a search can name; the server counts them out, so that a model does no calendar arithmetic.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<EventPeriod>))]
public enum EventPeriod
{
    [JsonStringEnumMemberName("idag")] Today,
    [JsonStringEnumMemberName("imorgon")] Tomorrow,
    [JsonStringEnumMemberName("måndag")] Monday,
    [JsonStringEnumMemberName("tisdag")] Tuesday,
    [JsonStringEnumMemberName("onsdag")] Wednesday,
    [JsonStringEnumMemberName("torsdag")] Thursday,
    [JsonStringEnumMemberName("fredag")] Friday,
    [JsonStringEnumMemberName("lördag")] Saturday,
    [JsonStringEnumMemberName("söndag")] Sunday,
    [JsonStringEnumMemberName("helgen")] Weekend,
    [JsonStringEnumMemberName("sju_dagar")] SevenDays,
    [JsonStringEnumMemberName("alla")] All,
}

/// <summary>The first and the last day of a search, both included.</summary>
public readonly record struct DayRange(DateOnly From, DateOnly To)
{
    /// <summary>
    /// The days of <paramref name="period"/> seen from <paramref name="today"/>: a weekday is the next one, today included,
    /// and the weekend is this week's, so on a Sunday only that Sunday is left of it. <see cref="EventPeriod.All"/> ends
    /// with the calendar.
    /// </summary>
    public static DayRange Of(EventPeriod period, DateOnly today, DateOnly? lastDay) => period switch
    {
        EventPeriod.Today => new(today, today),
        EventPeriod.Tomorrow => new(today.AddDays(1), today.AddDays(1)),
        EventPeriod.Weekend when today.DayOfWeek == DayOfWeek.Sunday => new(today, today),
        EventPeriod.Weekend when today.DayOfWeek == DayOfWeek.Saturday => new(today, today.AddDays(1)),
        EventPeriod.Weekend => new(Next(today, DayOfWeek.Saturday), Next(today, DayOfWeek.Sunday)),
        EventPeriod.SevenDays => new(today, today.AddDays(6)),
        EventPeriod.All => new(today, lastDay is { } last && last > today ? last : today),
        EventPeriod.Sunday => Single(Next(today, DayOfWeek.Sunday)),
        _ => Single(Next(today, DayOfWeek.Monday + (period - EventPeriod.Monday))),
    };

    private static DayRange Single(DateOnly day) => new(day, day);

    private static DateOnly Next(DateOnly today, DayOfWeek day) => today.AddDays(((int)day - (int)today.DayOfWeek + 7) % 7);
}
