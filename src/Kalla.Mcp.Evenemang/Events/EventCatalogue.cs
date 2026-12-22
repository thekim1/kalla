namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// Where the tool gets the calendar. <see cref="Current"/> only hands over the last good copy: it never waits, reads or
/// sends anything, because the tool is declared closed-world on the promise that no call starts a request (tools design
/// §8.6). An implementation that fetches does so on its own schedule and replaces the copy when a new one is accepted.
/// </summary>
public interface IEventSource
{
    /// <summary>The last good copy, or null when there has never been one. Its age is the reader's to judge, from <see cref="EventCatalogue.FetchedAt"/>.</summary>
    EventCatalogue? Current { get; }
}

/// <summary>A server with no source configured: every search says that the calendar cannot be read.</summary>
public sealed class NoEventSource : IEventSource
{
    public EventCatalogue? Current => null;
}

/// <summary>One accepted copy of the calendar, immutable.</summary>
/// <param name="Rows">Its rows, in the page's order; none is a calendar without events, not a fault.</param>
/// <param name="FetchedAt">When the page was read.</param>
/// <param name="SkippedRows">Rows left out because a required field could not be read.</param>
/// <param name="UnlinkedRows">Rows kept without a link because their address is on another host.</param>
public sealed record EventCatalogue(IReadOnlyList<EventRow> Rows, DateTimeOffset FetchedAt, int SkippedRows = 0, int UnlinkedRows = 0)
{
    /// <summary>Older than this, the answer is given with a warning.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(6);

    /// <summary>Older than this, there is no answer: old times are worse than none.</summary>
    public static readonly TimeSpan UnusableAfter = TimeSpan.FromHours(72);

    public DateOnly? FirstDay { get; } = Rows.Count == 0 ? null : Rows.Min(r => r.FirstDay);

    public DateOnly? LastDay { get; } = Rows.Count == 0 ? null : Rows.Max(r => r.LastDay);

    public bool IsStale(DateTimeOffset now) => now - FetchedAt > StaleAfter;

    public bool IsUsable(DateTimeOffset now) => now - FetchedAt <= UnusableAfter;
}

/// <summary>One time of one event, its texts already cleaned (<see cref="EventText"/>).</summary>
public sealed class EventRow
{
    private readonly DateTimeOffset _end;
    private readonly string[] _words;

    public EventRow(string title, string text, IReadOnlyList<string> categories, bool free, DateTime from, DateTime to, string? url)
    {
        ArgumentNullException.ThrowIfNull(categories);
        (Title, Text, Categories, Free, From, To, Url) = (title, text, categories, free, from, to, url);
        // An event without a length has no known end: it is there until its day is over.
        _end = SwedishTime.Instant(HasKnownEnd ? to : from.Date.AddDays(1));
        FirstDay = DateOnly.FromDateTime(from);
        // Until midnight is that evening, not also the day after.
        LastDay = DateOnly.FromDateTime(to > from ? to.AddTicks(-1) : to);
        _words = [.. OwnWords(title), .. OwnWords(text), .. categories.SelectMany(EventText.Words)];
    }

    public string Title { get; }

    public string Text { get; }

    /// <summary>Those of <see cref="EventCategories.Names"/> the page gives it, in that order.</summary>
    public IReadOnlyList<string> Categories { get; }

    public bool Free { get; }

    /// <summary>Local time, as <see cref="To"/>.</summary>
    public DateTime From { get; }

    public DateTime To { get; }

    /// <summary>False when the calendar gives the start as the end too.</summary>
    public bool HasKnownEnd => To > From;

    /// <summary>An <c>https</c> address on an allowed host, or null.</summary>
    public string? Url { get; }

    public DateOnly FirstDay { get; }

    public DateOnly LastDay { get; }

    /// <summary>The organiser's words, without the placeholder's.</summary>
    private static IEnumerable<string> OwnWords(string text) => EventText.Words(text.Replace(EventText.Masked, " ", StringComparison.Ordinal));

    public bool HasEnded(DateTimeOffset now) => _end <= now;

    public bool IsWithin(DateOnly from, DateOnly to) => FirstDay <= to && LastDay >= from;

    /// <summary>Whether every word of the search begins a word of the name, the text or a category.</summary>
    public bool Matches(IReadOnlyList<string> words) =>
        words.All(w => _words.Any(own => own.StartsWith(w, StringComparison.Ordinal)));
}
