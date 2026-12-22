using Kalla.Mcp.Evenemang.Events;
using Microsoft.Extensions.Time.Testing;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>Days, weekdays and times as the tool resolves them, in Europe/Stockholm (tools design §8.6).</summary>
public sealed class TimeTests
{
    /// <summary>Every period, from a Tuesday, a Saturday, a Sunday and over New Year (2026-12-30 is a Wednesday).</summary>
    [Theory]
    [InlineData("2026-12-22", "idag", "2026-12-22", "2026-12-22")]
    [InlineData("2026-12-22", "imorgon", "2026-12-23", "2026-12-23")]
    [InlineData("2026-12-22", "måndag", "2026-12-28", "2026-12-28")]
    [InlineData("2026-12-22", "tisdag", "2026-12-22", "2026-12-22")]
    [InlineData("2026-12-22", "onsdag", "2026-12-23", "2026-12-23")]
    [InlineData("2026-12-22", "torsdag", "2026-12-24", "2026-12-24")]
    [InlineData("2026-12-22", "fredag", "2026-12-25", "2026-12-25")]
    [InlineData("2026-12-22", "lördag", "2026-12-26", "2026-12-26")]
    [InlineData("2026-12-22", "söndag", "2026-12-27", "2026-12-27")]
    [InlineData("2026-12-22", "helgen", "2026-12-26", "2026-12-27")]
    [InlineData("2026-12-22", "sju_dagar", "2026-12-22", "2026-12-28")]
    [InlineData("2026-12-22", "alla", "2026-12-22", "2027-01-10")]
    [InlineData("2026-12-26", "idag", "2026-12-26", "2026-12-26")]
    [InlineData("2026-12-26", "imorgon", "2026-12-27", "2026-12-27")]
    [InlineData("2026-12-26", "måndag", "2026-12-28", "2026-12-28")]
    [InlineData("2026-12-26", "tisdag", "2026-12-29", "2026-12-29")]
    [InlineData("2026-12-26", "onsdag", "2026-12-30", "2026-12-30")]
    [InlineData("2026-12-26", "torsdag", "2026-12-31", "2026-12-31")]
    [InlineData("2026-12-26", "fredag", "2027-01-01", "2027-01-01")]
    [InlineData("2026-12-26", "lördag", "2026-12-26", "2026-12-26")]
    [InlineData("2026-12-26", "söndag", "2026-12-27", "2026-12-27")]
    [InlineData("2026-12-26", "helgen", "2026-12-26", "2026-12-27")]
    [InlineData("2026-12-26", "sju_dagar", "2026-12-26", "2027-01-01")]
    [InlineData("2026-12-26", "alla", "2026-12-26", "2027-01-10")]
    [InlineData("2026-12-27", "idag", "2026-12-27", "2026-12-27")]
    [InlineData("2026-12-27", "imorgon", "2026-12-28", "2026-12-28")]
    [InlineData("2026-12-27", "måndag", "2026-12-28", "2026-12-28")]
    [InlineData("2026-12-27", "tisdag", "2026-12-29", "2026-12-29")]
    [InlineData("2026-12-27", "onsdag", "2026-12-30", "2026-12-30")]
    [InlineData("2026-12-27", "torsdag", "2026-12-31", "2026-12-31")]
    [InlineData("2026-12-27", "fredag", "2027-01-01", "2027-01-01")]
    [InlineData("2026-12-27", "lördag", "2027-01-02", "2027-01-02")]
    [InlineData("2026-12-27", "söndag", "2026-12-27", "2026-12-27")]
    [InlineData("2026-12-27", "helgen", "2026-12-27", "2026-12-27")]
    [InlineData("2026-12-27", "sju_dagar", "2026-12-27", "2027-01-02")]
    [InlineData("2026-12-27", "alla", "2026-12-27", "2027-01-10")]
    [InlineData("2026-12-31", "imorgon", "2027-01-01", "2027-01-01")]
    [InlineData("2026-12-30", "måndag", "2027-01-04", "2027-01-04")]
    [InlineData("2026-12-30", "tisdag", "2027-01-05", "2027-01-05")]
    [InlineData("2026-12-30", "fredag", "2027-01-01", "2027-01-01")]
    [InlineData("2026-12-30", "helgen", "2027-01-02", "2027-01-03")]
    [InlineData("2026-12-30", "sju_dagar", "2026-12-30", "2027-01-05")]
    public async Task A_period_is_counted_from_today(string today, string period, string from, string to)
    {
        using var factory = new EvenemangFactory();
        factory.Settings["Events:Now"] = today + "T08:00";

        var result = await factory.SearchAsync($$"""{"period":"{{period}}"}""");

        Sample.At(result, "period", "from").ShouldBe(from);
        Sample.At(result, "period", "to").ShouldBe(to);
    }

    [Theory]
    [InlineData("{}", "2026-12-22", "2026-12-28")]
    [InlineData("""{"from":"2026-12-29"}""", "2026-12-29", "2026-12-29")]
    [InlineData("""{"to":"2026-12-29"}""", "2026-12-29", "2026-12-29")]
    [InlineData("""{"from":"2026-12-29","to":"2027-01-02"}""", "2026-12-29", "2027-01-02")]
    [InlineData("""{"from":"2026-12-29","to":"2026-12-29"}""", "2026-12-29", "2026-12-29")]
    public async Task Without_a_period_the_dates_or_seven_days_count(string arguments, string from, string to)
    {
        using var factory = new EvenemangFactory();

        var result = await factory.SearchAsync(arguments);

        Sample.At(result, "period", "from").ShouldBe(from);
        Sample.At(result, "period", "to").ShouldBe(to);
    }

    [Theory]
    [InlineData("2026-12-22T12:59:59", true)]
    [InlineData("2026-12-22T13:00:00", false)]
    [InlineData("2026-12-22T13:01:00", false)]
    public async Task An_event_has_ended_at_its_last_minute(string now, bool there)
    {
        using var factory = Sample.Server(now, Sample.Row("Kort", "2026-12-22 12:00", "2026-12-22 13:00"), Sample.Row("Sen", "2026-12-22 20:00", "2026-12-22 21:00"));

        Sample.Titles(await factory.SearchAsync("""{"period":"idag"}""")).ShouldBe(there ? ["Kort", "Sen"] : ["Sen"]);
    }

    [Fact]
    public async Task An_event_over_midnight_is_on_both_days_until_it_ends()
    {
        var row = Sample.Row("Nattvandring", "2026-12-31 22:00", "2027-01-01 01:30");
        var later = Sample.Row("Senare", "2027-01-05 10:00", "2027-01-05 11:00");
        using (var before = Sample.Server("2026-12-31T12:00", row, later))
        {
            foreach (var day in new[] { "2026-12-31", "2027-01-01" })
            {
                var found = (await before.SearchAsync($$"""{"from":"{{day}}"}""")).GetProperty("events").EnumerateArray().ShouldHaveSingleItem();
                var occurrence = found.GetProperty("occurrences").EnumerateArray().ShouldHaveSingleItem();
                Sample.At(occurrence, "date").ShouldBe("2026-12-31");
                Sample.At(occurrence, "weekday").ShouldBe("torsdag");
                Sample.At(occurrence, "start").ShouldBe("22:00");
                Sample.At(occurrence, "end").ShouldBe("01:30");
                Sample.At(occurrence, "end_date").ShouldBe("2027-01-01");
            }
        }

        using var during = Sample.Server("2027-01-01T01:29", row, later);
        Sample.Titles(await during.SearchAsync("""{"period":"idag"}""")).ShouldBe(["Nattvandring"]);
        using var after = Sample.Server("2027-01-01T01:30", row, later);
        Sample.At(await after.SearchAsync("""{"period":"idag"}"""), "status").ShouldBe("no_match");
    }

    [Fact]
    public async Task An_event_until_midnight_is_not_on_the_day_after()
    {
        using var factory = Sample.Server("2026-12-30T12:00", Sample.Row("Kväll", "2026-12-31 19:00", "2027-01-01 00:00"), Sample.Row("Senare", "2027-01-05 10:00", "2027-01-05 11:00"));

        Sample.Titles(await factory.SearchAsync("""{"from":"2026-12-31"}""")).ShouldBe(["Kväll"]);
        Sample.At(await factory.SearchAsync("""{"from":"2027-01-01"}"""), "status").ShouldBe("no_match");
    }

    [Fact]
    public async Task An_event_without_a_known_end_is_there_until_its_day_is_over()
    {
        EventRow[] rows = [Sample.Row("Invigning", "2026-12-22 13:00", "2026-12-22 13:00"), Sample.Row("Senare", "2027-01-05 10:00", "2027-01-05 11:00")];
        using (var late = Sample.Server("2026-12-22T23:59", rows))
        {
            var found = (await late.SearchAsync("""{"period":"idag"}""")).GetProperty("events").EnumerateArray().ShouldHaveSingleItem();
            var occurrence = found.GetProperty("occurrences").EnumerateArray().ShouldHaveSingleItem();
            Sample.At(occurrence, "start").ShouldBe("13:00");
            occurrence.TryGetProperty("end", out _).ShouldBeFalse();
            occurrence.TryGetProperty("end_date", out _).ShouldBeFalse();
        }

        using var after = Sample.Server("2026-12-23T00:00", rows);
        Sample.At(await after.SearchAsync("""{"from":"2026-12-22","to":"2026-12-23"}"""), "status").ShouldBe("no_match");
    }

    [Fact]
    public async Task An_event_of_several_days_is_found_on_each()
    {
        using var factory = Sample.Server("2026-12-22T12:00", Sample.Row("Utställning", "2026-12-20 10:00", "2027-01-05 16:00"));

        Sample.Titles(await factory.SearchAsync("""{"period":"idag"}""")).ShouldBe(["Utställning"]);
        Sample.Titles(await factory.SearchAsync("""{"from":"2027-01-01"}""")).ShouldBe(["Utställning"]);
    }

    /// <summary>In summer Sweden is two hours before UTC: the page's own "+01:00" would keep the event an hour too long.</summary>
    [Fact]
    public async Task A_summer_event_ends_by_summer_time()
    {
        var row = Sample.Row("Sommarlov", "2027-07-01 10:00", "2027-07-01 12:00");
        var later = Sample.Row("Senare", "2027-07-02 10:00", "2027-07-02 12:00");
        var time = new FakeTimeProvider(new DateTimeOffset(2027, 7, 1, 9, 59, 0, TimeSpan.Zero));
        using var factory = new EvenemangFactory { Source = new FixedSource(new EventCatalogue([row, later], time.GetUtcNow())), Time = time };

        var before = await factory.SearchAsync("""{"period":"idag"}""");
        Sample.Titles(before).ShouldBe(["Sommarlov"]);
        Sample.At(before, "now", "time").ShouldBe("11:59");
        Sample.At(before, "calendar", "fetched_at").ShouldBe("2027-07-01T11:59:00+02:00");

        time.Advance(TimeSpan.FromMinutes(1));
        Sample.At(await factory.SearchAsync("""{"period":"idag"}"""), "status").ShouldBe("no_match");
    }

    /// <summary>The date turns at midnight in Sweden, whatever the container's zone.</summary>
    [Theory]
    [InlineData("2026-12-22T22:59:00Z", "2026-12-22")]
    [InlineData("2026-12-22T23:00:00Z", "2026-12-23")]
    [InlineData("2027-07-01T21:59:00Z", "2027-07-01")]
    [InlineData("2027-07-01T22:00:00Z", "2027-07-02")]
    public void Today_is_the_day_in_Sweden(string utc, string date) =>
        new EventClock(new FakeTimeProvider(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture)))
            .Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ShouldBe(date);

    /// <summary>2027-03-28 02:00–03:00 does not exist and 2027-10-31 02:00–03:00 comes twice; neither may throw or end an event early.</summary>
    [Theory]
    [InlineData("2027-03-28 01:59", "2027-03-28T00:59:00Z")]
    [InlineData("2027-03-28 02:30", "2027-03-28T01:30:00Z")]
    [InlineData("2027-03-28 03:00", "2027-03-28T01:00:00Z")]
    [InlineData("2027-10-31 01:59", "2027-10-30T23:59:00Z")]
    [InlineData("2027-10-31 02:30", "2027-10-31T01:30:00Z")]
    [InlineData("2027-10-31 03:00", "2027-10-31T02:00:00Z")]
    public void The_days_the_clocks_change_have_an_instant_for_every_time(string local, string utc) =>
        SwedishTime.Instant(Sample.Local(local)).UtcDateTime
            .ShouldBe(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime);

    [Fact]
    public async Task The_weekend_of_a_clock_change_is_two_days()
    {
        using var factory = Sample.Server("2027-10-29T12:00", Sample.Row("Natt", "2027-10-30 22:00", "2027-10-31 02:30"), Sample.Row("Dag", "2027-10-31 10:00", "2027-10-31 11:00"));

        var result = await factory.SearchAsync("""{"period":"helgen"}""");

        (Sample.At(result, "period", "from"), Sample.At(result, "period", "to")).ShouldBe(("2027-10-30", "2027-10-31"));
        Sample.Titles(result).ShouldBe(["Natt", "Dag"]);
    }

    [Fact]
    public void The_set_clock_starts_at_its_time_and_goes_on()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2030, 5, 5, 5, 5, 0, TimeSpan.Zero));
        var clock = EventClock.From(new EventOptions { Now = "2026-12-22T08:00" }, time);
        clock.Now.ShouldBe(new DateTimeOffset(2026, 12, 22, 8, 0, 0, TimeSpan.FromHours(1)));

        time.Advance(TimeSpan.FromHours(3));
        clock.Now.ShouldBe(new DateTimeOffset(2026, 12, 22, 11, 0, 0, TimeSpan.FromHours(1)));
    }
}
