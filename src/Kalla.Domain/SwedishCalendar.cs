namespace Kalla.Domain;

/// <summary>
/// Swedish working days (tools design §6.3, <c>current_date</c>): weekends, the public holidays of the Act on public
/// holidays (SFS 1989:253) and midsommarafton, julafton and nyårsafton are not working days. Computed (Easter by the
/// Gregorian computus), table-tested for 2020–2040.
/// </summary>
public static class SwedishCalendar
{
    /// <summary>The non-working day's Swedish name on <paramref name="date"/>, or null for a weekday without one.</summary>
    public static string? HolidayName(DateOnly date)
    {
        var easter = EasterSunday(date.Year);
        return (date.Month, date.Day) switch
        {
            (1, 1) => "nyårsdagen",
            (1, 6) => "trettondedag jul",
            (5, 1) => "första maj",
            (6, 6) => "Sveriges nationaldag",
            (12, 24) => "julafton",
            (12, 25) => "juldagen",
            (12, 26) => "annandag jul",
            (12, 31) => "nyårsafton",
            _ when date == easter.AddDays(-2) => "långfredagen",
            _ when date == easter => "påskdagen",
            _ when date == easter.AddDays(1) => "annandag påsk",
            _ when date == easter.AddDays(39) => "Kristi himmelsfärdsdag",
            _ when date == easter.AddDays(49) => "pingstdagen",
            (6, >= 19 and <= 25) when date.DayOfWeek == DayOfWeek.Friday => "midsommarafton",
            (6, >= 20 and <= 26) when date.DayOfWeek == DayOfWeek.Saturday => "midsommardagen",
            (10, 31) or (11, >= 1 and <= 6) when date.DayOfWeek == DayOfWeek.Saturday => "alla helgons dag",
            _ => null,
        };
    }

    /// <summary>Whether <paramref name="date"/> is a working day: a weekday that is none of the days above.</summary>
    public static bool IsWorkingDay(DateOnly date) =>
        date.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday) && HolidayName(date) is null;

    /// <summary>
    /// The date <paramref name="days"/> working days after <paramref name="date"/> (before it when negative); 0 gives
    /// <paramref name="date"/> itself, working day or not.
    /// </summary>
    public static DateOnly AddWorkingDays(DateOnly date, int days)
    {
        var step = Math.Sign(days);
        var remaining = Math.Abs(days);
        var current = date;
        while (remaining > 0)
        {
            current = current.AddDays(step);
            if (IsWorkingDay(current))
            {
                remaining--;
            }
        }

        return current;
    }

    /// <summary>Easter Sunday of <paramref name="year"/> (Gregorian; the anonymous algorithm of Meeus/Jones/Butcher).</summary>
    public static DateOnly EasterSunday(int year)
    {
        var a = year % 19;
        var b = year / 100;
        var c = year % 100;
        var d = b / 4;
        var e = b % 4;
        var f = (b + 8) / 25;
        var g = (b - f + 1) / 3;
        var h = ((19 * a) + b - d - g + 15) % 30;
        var i = c / 4;
        var k = c % 4;
        var l = (32 + (2 * e) + (2 * i) - h - k) % 7;
        var m = (a + (11 * h) + (22 * l)) / 451;
        var month = (h + l - (7 * m) + 114) / 31;
        var day = ((h + l - (7 * m) + 114) % 31) + 1;
        return new DateOnly(year, month, day);
    }
}
