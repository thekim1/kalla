using System.Globalization;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>What to search for. <c>Days</c> goes before <c>Period</c>; with neither it is the coming seven days. A null filter is not used.</summary>
public sealed record EventQuery(EventPeriod? Period, DayRange? Days, EventCategory? Category, bool OnlyFree, IReadOnlyList<string> Words, int Limit);

/// <summary>
/// The search (tools design §8.6), over one copy of the calendar at one time. It never fills a gap: nothing found, days
/// the calendar does not reach and an empty calendar are answers of their own.
/// </summary>
public static class EventSearch
{
    public const int MaxOccurrences = 14;
    public const int MaxOtherTitles = 10;

    public const string SignUp = "Vissa aktiviteter kräver anmälan; det står på aktivitetens sida.";
    public const string NoMatch = "Inget i kalendern passar sökningen.";
    public const string TodayOver = "Dagens aktiviteter är slut.";
    public const string TodaysMatchesOver = "De av dagens aktiviteter som passar sökningen är slut.";
    public const string Passed = "Dagarna har passerat.";
    public const string Empty = "Det finns inga kommande lovaktiviteter i kalendern just nu.";
    public const string Scope = "Lovaktiviteter i Umeå kommun";
    public const string SourceTitle = "Händer på lovet";

    private const string DateFormat = "yyyy-MM-dd";
    private const string TimeFormat = "HH:mm";

    private static readonly StringComparer Swedish = StringComparer.Create(CultureInfo.GetCultureInfo("sv-SE"), CompareOptions.None);

    public static EventSearchResult Run(EventCatalogue catalogue, EventQuery query, DateTimeOffset now, string sourceUrl)
    {
        ArgumentNullException.ThrowIfNull(catalogue);
        ArgumentNullException.ThrowIfNull(query);
        var today = DateOnly.FromDateTime(now.DateTime);
        var days = query.Days ?? DayRange.Of(query.Period ?? EventPeriod.SevenDays, today, catalogue.LastDay);
        var coming = catalogue.Rows.Where(r => !r.HasEnded(now)).ToList();

        var status = EventStatus.Ok;
        var note = SignUp;
        List<EventEntry> events = [];
        List<string> otherTitles = [];
        if (coming.Count == 0)
        {
            (status, note) = (EventStatus.Empty, Empty);
        }
        else if (days.To < today)
        {
            (status, note) = (EventStatus.OutsideData, Passed);
        }
        else if (catalogue.LastDay is { } last && days.From > last)
        {
            (status, note) = (EventStatus.OutsideData,
                $"Kalendern sträcker sig till {SwedishTime.DayAndMonth(last)} {last.Year.ToString(CultureInfo.InvariantCulture)}. Inget är publicerat för de dagarna ännu.");
        }
        else
        {
            var within = coming.Where(r => r.IsWithin(days.From, days.To)).ToList();
            events = Group(within.Where(r => Fits(r, query)));
            if (events.Count == 0)
            {
                // Late in the day "nothing" would read as if the day had been empty.
                var wereToday = days.To == today
                                && catalogue.Rows.Any(r => r.HasEnded(now) && r.IsWithin(today, today) && Fits(r, query));
                (status, note) = (EventStatus.NoMatch, !wereToday ? NoMatch : within.Count == 0 ? TodayOver : TodaysMatchesOver);
                otherTitles = [.. within.OrderBy(r => r.From).ThenBy(r => r.Title, Swedish).Select(r => EventText.WithoutLink(r.Title)).Distinct(StringComparer.Ordinal).Take(MaxOtherTitles)];
            }
        }

        var stale = catalogue.IsStale(now);
        if (stale)
        {
            var fetched = SwedishTime.At(catalogue.FetchedAt);
            note = $"Kalendern hämtades senast {SwedishTime.DayAndMonth(DateOnly.FromDateTime(fetched.DateTime))} kl. {Time(fetched.DateTime)} och kan ha ändrats. {note}";
        }

        var shown = events.Take(query.Limit).ToList();
        return new EventSearchResult(
            status,
            new NowEntry(Date(today), SwedishTime.Weekday(today), Time(now.DateTime)),
            new PeriodEntry(Date(days.From), Date(days.To)),
            events.Count, shown.Count, shown.Count < events.Count, shown, otherTitles,
            new CalendarEntry(Scope,
                SwedishTime.At(catalogue.FetchedAt).ToString("yyyy-MM-dd'T'HH:mm:sszzz", CultureInfo.InvariantCulture), stale,
                new SourceEntry(SourceTitle, sourceUrl),
                catalogue.FirstDay is { } first ? Date(first) : null, catalogue.LastDay is { } end ? Date(end) : null),
            note);
    }

    private static bool Fits(EventRow row, EventQuery query) =>
        (query.Category is not { } category || row.Categories.Contains(EventCategories.Name(category), StringComparer.Ordinal))
        && (!query.OnlyFree || row.Free)
        && row.Matches(query.Words);

    /// <summary>Rows with the same name, text, categories and price are one event. The name alone is not enough: the page has one name with two texts that say opposite things.</summary>
    private static List<EventEntry> Group(IEnumerable<EventRow> rows) =>
        [.. rows.GroupBy(r => (r.Title, r.Text, Categories: string.Join('|', r.Categories), r.Free))
            .Select(g => g.OrderBy(r => r.From).ThenBy(r => r.To).ThenBy(r => r.Url is null).DistinctBy(r => (r.From, r.To)).ToList())
            .OrderBy(g => g[0].From).ThenBy(g => g[0].Title, Swedish).ThenBy(g => g[0].Text, Swedish)
            .Select(Entry)];

    private static EventEntry Entry(List<EventRow> rows)
    {
        var shown = rows.Take(MaxOccurrences).ToList();
        var url = shown.Find(r => r.Url is not null)?.Url;
        string Linked(string text) => url is null ? EventText.WithoutLink(text) : text;
        return new(Linked(rows[0].Title), Linked(rows[0].Text), rows[0].Categories, rows[0].Free,
            [.. shown.Select(Occurrence)], rows.Count - shown.Count, url);
    }

    private static OccurrenceEntry Occurrence(EventRow row)
    {
        if (!row.HasKnownEnd)
        {
            return new(Date(row.FirstDay), SwedishTime.Weekday(row.FirstDay), Time(row.From));
        }

        var end = DateOnly.FromDateTime(row.To);
        return new(Date(row.FirstDay), SwedishTime.Weekday(row.FirstDay), Time(row.From), Time(row.To), end == row.FirstDay ? null : Date(end));
    }

    private static string Date(DateOnly day) => day.ToString(DateFormat, CultureInfo.InvariantCulture);

    private static string Time(DateTime time) => time.ToString(TimeFormat, CultureInfo.InvariantCulture);
}
