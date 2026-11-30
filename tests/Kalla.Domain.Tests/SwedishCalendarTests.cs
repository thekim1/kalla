namespace Kalla.Domain.Tests;

/// <summary><c>SwedishCalendar</c> 2020–2040 (tools design §6.3, §11.1).</summary>
public sealed class SwedishCalendarTests
{
    // Easter Sunday 2020–2040, from the published tables (not from the algorithm under test).
    public static TheoryData<int, int, int> Easter() => new()
    {
        { 2020, 4, 12 }, { 2021, 4, 4 }, { 2022, 4, 17 }, { 2023, 4, 9 }, { 2024, 3, 31 }, { 2025, 4, 20 }, { 2026, 4, 5 },
        { 2027, 3, 28 }, { 2028, 4, 16 }, { 2029, 4, 1 }, { 2030, 4, 21 }, { 2031, 4, 13 }, { 2032, 3, 28 }, { 2033, 4, 17 },
        { 2034, 4, 9 }, { 2035, 3, 25 }, { 2036, 4, 13 }, { 2037, 4, 5 }, { 2038, 4, 25 }, { 2039, 4, 10 }, { 2040, 4, 1 },
    };

    [Theory]
    [MemberData(nameof(Easter))]
    public void Each_year_has_its_holidays(int year, int month, int day)
    {
        var easter = new DateOnly(year, month, day);
        SwedishCalendar.EasterSunday(year).ShouldBe(easter);

        var days = Enumerable.Range(0, DateTime.IsLeapYear(year) ? 366 : 365).Select(d => new DateOnly(year, 1, 1).AddDays(d))
            .Select(d => (Date: d, Name: SwedishCalendar.HolidayName(d))).Where(d => d.Name is not null).ToDictionary(d => d.Name!, d => d.Date);
        days.Count.ShouldBe(16);
        days["nyårsdagen"].ShouldBe(new DateOnly(year, 1, 1));
        days["trettondedag jul"].ShouldBe(new DateOnly(year, 1, 6));
        days["långfredagen"].ShouldBe(easter.AddDays(-2));
        days["långfredagen"].DayOfWeek.ShouldBe(DayOfWeek.Friday);
        days["påskdagen"].ShouldBe(easter);
        days["annandag påsk"].ShouldBe(easter.AddDays(1));
        days["första maj"].ShouldBe(new DateOnly(year, 5, 1));
        days["Kristi himmelsfärdsdag"].ShouldBe(easter.AddDays(39));
        days["Kristi himmelsfärdsdag"].DayOfWeek.ShouldBe(DayOfWeek.Thursday);
        days["pingstdagen"].ShouldBe(easter.AddDays(49));
        days["Sveriges nationaldag"].ShouldBe(new DateOnly(year, 6, 6));
        days["midsommarafton"].DayOfWeek.ShouldBe(DayOfWeek.Friday);
        days["midsommardagen"].ShouldBe(days["midsommarafton"].AddDays(1));
        days["midsommardagen"].Day.ShouldBeInRange(20, 26);
        days["alla helgons dag"].DayOfWeek.ShouldBe(DayOfWeek.Saturday);
        days["alla helgons dag"].ShouldBeInRange(new DateOnly(year, 10, 31), new DateOnly(year, 11, 6));
        days["julafton"].ShouldBe(new DateOnly(year, 12, 24));
        days["juldagen"].ShouldBe(new DateOnly(year, 12, 25));
        days["annandag jul"].ShouldBe(new DateOnly(year, 12, 26));
        days["nyårsafton"].ShouldBe(new DateOnly(year, 12, 31));
        foreach (var date in days.Values)
        {
            SwedishCalendar.IsWorkingDay(date).ShouldBeFalse(date.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    [Theory]
    [InlineData("2026-06-19", "midsommarafton")]
    [InlineData("2026-06-20", "midsommardagen")]
    [InlineData("2026-10-31", "alla helgons dag")]
    [InlineData("2025-06-20", "midsommarafton")]
    [InlineData("2025-11-01", "alla helgons dag")]
    [InlineData("2024-05-09", "Kristi himmelsfärdsdag")]
    [InlineData("2026-11-12", null)]
    public void Named_days(string date, string? name) => SwedishCalendar.HolidayName(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(name);

    [Theory]
    [InlineData("2026-11-12", true)] // a Thursday
    [InlineData("2026-11-14", false)] // a Saturday
    [InlineData("2026-11-15", false)] // a Sunday
    [InlineData("2026-12-24", false)] // julafton
    [InlineData("2026-04-03", false)] // långfredagen
    [InlineData("2026-04-07", true)]
    public void Working_days(string date, bool working) =>
        SwedishCalendar.IsWorkingDay(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture)).ShouldBe(working);

    [Theory]
    [InlineData("2026-11-12", 10, "2026-11-26")] // tools design §6.3's current_date example
    [InlineData("2026-12-23", 1, "2026-12-28")] // over julafton, juldagen, annandag jul and a weekend
    [InlineData("2026-12-30", 1, "2027-01-04")] // over nyårsafton, nyårsdagen and a weekend
    [InlineData("2027-01-05", 1, "2027-01-07")] // over trettondedag jul
    [InlineData("2026-04-07", -1, "2026-04-02")] // back over annandag påsk, Easter and långfredagen
    [InlineData("2026-11-14", 0, "2026-11-14")]
    [InlineData("2026-11-12", 250, "2027-11-10")] // the bounds of add_working_days, values computed outside .NET
    [InlineData("2026-11-12", -60, "2026-08-20")]
    public void Adds_working_days(string from, int days, string expected)
    {
        var culture = System.Globalization.CultureInfo.InvariantCulture;
        SwedishCalendar.AddWorkingDays(DateOnly.Parse(from, culture), days).ShouldBe(DateOnly.Parse(expected, culture));
    }
}
