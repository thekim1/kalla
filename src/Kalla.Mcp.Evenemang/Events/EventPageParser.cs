using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>Why a page was refused.</summary>
public enum EventPageFault
{
    TooLarge,
    NoMarker,
    SeveralMarkers,
    NotJson,
    NoCategories,
    NoEvents,
    BadRows,
}

/// <summary>A catalogue, or the reason there is none.</summary>
public sealed class EventPageResult
{
    public EventPageResult(EventCatalogue catalogue) => Catalogue = catalogue;

    public EventPageResult(EventPageFault fault) => Fault = fault;

    public EventCatalogue? Catalogue { get; }

    public EventPageFault? Fault { get; }

    /// <summary>What was missing, for a log: fixed words, never the page's.</summary>
    public string? Reason => Fault switch
    {
        null => null,
        EventPageFault.TooLarge => "the page is over the size limit",
        EventPageFault.NoMarker => "the calendar's script was not found",
        EventPageFault.SeveralMarkers => "the calendar's script was found more than once",
        EventPageFault.NotJson => "no whole JSON object follows the calendar's script",
        EventPageFault.NoCategories => "categories is missing or empty",
        EventPageFault.NoEvents => "events is not a list",
        _ => "too many events lack a name, a readable time, isFree or an address on an allowed host",
    };
}

/// <summary>
/// Reads the calendar out of a whole HTML page (tools design §8.6): the script's marker once, then one JSON value after it.
/// The page is untrusted and its format has no contract, so it is taken whole or refused; nothing here throws on its content.
/// </summary>
public static class EventPageParser
{
    public const int MaxPageBytes = 2 * 1024 * 1024;

    private const int MaxDepth = 16;
    private const int MaxUrlLength = 500;

    /// <summary>The most rows, in per cent, that may be unreadable or on another host before the page is refused.</summary>
    private const int MaxBadPercent = 5;

    private const string TimeFormat = "yyyy-MM-dd HH:mm:ss";

    private static ReadOnlySpan<byte> Marker => "angular.module(\"SchoolBreakListing\").value(\"config\", angular.fromJson("u8;

    /// <param name="html">The page, UTF-8.</param>
    /// <param name="fetchedAt">When it was read.</param>
    /// <param name="linkHosts"><see cref="EventOptions.LinkHosts"/>.</param>
    public static EventPageResult Parse(ReadOnlyMemory<byte> html, DateTimeOffset fetchedAt, IEnumerable<string> linkHosts)
    {
        if (html.Length > MaxPageBytes)
        {
            return new(EventPageFault.TooLarge);
        }

        var page = html.Span;
        var at = page.IndexOf(Marker);
        if (at < 0)
        {
            return new(EventPageFault.NoMarker);
        }

        var rest = page[(at + Marker.Length)..];
        if (rest.IndexOf(Marker) >= 0)
        {
            return new(EventPageFault.SeveralMarkers);
        }

        try
        {
            var reader = new Utf8JsonReader(rest, new JsonReaderOptions { MaxDepth = MaxDepth });
            using var document = JsonDocument.ParseValue(ref reader);
            return Read(document.RootElement, fetchedAt, new HashSet<string>(linkHosts, StringComparer.OrdinalIgnoreCase));
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: text that is no text (half a surrogate pair, broken UTF-8) outside a row.
            return new(EventPageFault.NotJson);
        }
    }

    private static EventPageResult Read(JsonElement config, DateTimeOffset fetchedAt, HashSet<string> linkHosts)
    {
        if (config.ValueKind != JsonValueKind.Object)
        {
            return new(EventPageFault.NotJson);
        }

        if (!config.TryGetProperty("categories", out var categories) || categories.ValueKind != JsonValueKind.Array || categories.GetArrayLength() == 0)
        {
            return new(EventPageFault.NoCategories);
        }

        if (!config.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Array)
        {
            return new(EventPageFault.NoEvents);
        }

        var rows = new List<EventRow>(events.GetArrayLength());
        var skipped = 0;
        foreach (var item in events.EnumerateArray())
        {
            if (Row(item, linkHosts) is { } row)
            {
                rows.Add(row);
            }
            else
            {
                skipped++;
            }
        }

        var unlinked = rows.Count(r => r.Url is null);
        return (skipped + unlinked) * 100L > events.GetArrayLength() * (long)MaxBadPercent
            ? new(EventPageFault.BadRows)
            : new(new EventCatalogue(rows, fetchedAt, skipped, unlinked));
    }

    /// <summary>The row, or null when its name, times or <c>isFree</c> cannot be read. Its text may be empty.</summary>
    private static EventRow? Row(JsonElement item, HashSet<string> linkHosts)
    {
        try
        {
            if (item.ValueKind != JsonValueKind.Object
                || Text(item, "name") is not { } name || EventText.Title(name) is not { Length: > 0 } title
                || Time(item, "from") is not { } from || Time(item, "to") is not { } to || from > to
                || !item.TryGetProperty("isFree", out var free) || free.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                return null;
            }

            return new EventRow(title, EventText.Body(Text(item, "text") ?? ""), Categories(item), free.GetBoolean(), from, to, Link(Text(item, "url"), linkHosts));
        }
        catch (Exception e) when (e is InvalidOperationException or RegexMatchTimeoutException)
        {
            return null; // A string that is not valid text, or one the cleaning gave up on.
        }
    }

    private static string? Text(JsonElement item, string member) =>
        item.TryGetProperty(member, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static DateTime? Time(JsonElement item, string member) =>
        DateTime.TryParseExact(Text(item, member), TimeFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
        && SwedishTime.IsReadable(time) ? time : null;

    /// <summary>The names the tool knows, in its own order; any other (the page gives every event one of its own) says nothing to a reader.</summary>
    private static List<string> Categories(JsonElement item)
    {
        if (!item.TryGetProperty("categories", out var categories) || categories.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var given = categories.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object).Select(c => Text(c, "name")).ToHashSet(StringComparer.Ordinal);
        return [.. EventCategories.Names.Where(given.Contains)];
    }

    /// <summary>The address as <c>https</c>, when it is a plain web address on an allowed host.</summary>
    private static string? Link(string? url, HashSet<string> linkHosts)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || !(uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
            || uri.UserInfo.Length > 0 || !uri.IsDefaultPort || !linkHosts.Contains(uri.IdnHost))
        {
            return null;
        }

        var link = "https://" + uri.IdnHost + uri.PathAndQuery;
        return link.Length <= MaxUrlLength ? link : null;
    }
}
