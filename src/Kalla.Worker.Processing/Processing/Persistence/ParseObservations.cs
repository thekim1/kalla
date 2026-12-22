using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kalla.Worker.Processing.Clean;

namespace Kalla.Worker.Processing.Persistence;

/// <summary>
/// One <c>ParseObservations</c> row per non-preview parse (processing design §3.5): the domain, the path pattern (digits
/// and the last segment replaced by <c>*</c>), the document's full media type, the share of pages per strategy, the applied
/// parse rule and the parser's build (parser route only), the §8 score and the quality facts. The document page shows a
/// document's latest rows, and the run report's site-profile section compares the HTML ones.
/// </summary>
public static partial class ParseObservations
{
    // The columns' lengths: every value is bounded to its column, so no observation can fail a document's commit.
    internal const int MaxDomain = 253, MaxPathPattern = 500, MaxDocumentType = 255, MaxStrategy = 255, MaxParseRule = 200, MaxParserBuild = 100;

    public static ParseObservationRecord Create(Guid documentId, string classification, Uri? url, string? displayName, string documentType,
        ParsedDocument parsed, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        var domain = url?.IdnHost ?? "upload";
        var path = url is not null ? Uri.UnescapeDataString(url.AbsolutePath) : "/" + (displayName ?? string.Empty);
        // A page without a strategy of its own (a sheet, a slide) was read as the whole file was.
        var whole = parsed.Strategy ?? "unknown";
        var shares = parsed.Pages.Count == 0
            ? new SortedDictionary<string, double>(StringComparer.Ordinal) { [whole] = 1 }
            : new SortedDictionary<string, double>(parsed.Pages.GroupBy(p => p.Strategy ?? whole, StringComparer.Ordinal)
                .ToDictionary(g => g.Key, g => Math.Round(g.Count() / (double)parsed.Pages.Count, 4), StringComparer.Ordinal), StringComparer.Ordinal);
        var metrics = parsed.Facts.Where(f => f.Key.StartsWith("quality.", StringComparison.Ordinal))
            .ToDictionary(f => f.Key["quality.".Length..], f => f.Value, StringComparer.Ordinal);
        // Strategy is one value: the strategy most pages took; the shares go into the metrics.
        foreach (var (strategy, share) in shares)
        {
            metrics["strategy." + strategy] = share;
        }

        if (Tables(parsed) is { } tables)
        {
            metrics["tables"] = tables;
        }

        var dominant = shares.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
        return new ParseObservationRecord(Guid.CreateVersion7(now), classification, documentId, Cut(domain, MaxDomain), Cut(PathPattern(path), MaxPathPattern),
            Cut(documentType, MaxDocumentType), Cut(dominant, MaxStrategy), (decimal)QualityFacts.Score(parsed),
            JsonSerializer.Serialize(new SortedDictionary<string, double>(metrics, StringComparer.Ordinal)), now)
        {
            ParseRule = parsed.ParseRule is { } rule ? Cut(rule, MaxParseRule) : null,
            ParserBuild = parsed.ParserBuild is { } build ? Cut(build, MaxParserBuild) : null,
        };
    }

    /// <summary>
    /// The parser's table count: the pages' sum, or for a document without pages (a Word file) the tables of its one result.
    /// Null off the parser route, and for a parse stored before the pages carried their count.
    /// </summary>
    private static int? Tables(ParsedDocument parsed) =>
        parsed.ParserBuild is null ? null
        : parsed.Pages.Count == 0 ? parsed.Tables.Count
        : parsed.Pages.Any(p => p.TableCount is not null) ? parsed.Pages.Sum(p => p.TableCount ?? 0)
        : null;

    /// <summary>The value's first <paramref name="length"/> UTF-16 units, never half a surrogate pair (it cannot be sent as UTF-8).</summary>
    private static string Cut(string value, int length) =>
        value.Length <= length ? value : value[..(char.IsHighSurrogate(value[length - 1]) ? length - 1 : length)];

    /// <summary><c>/kommun/protokoll/2024/kf-12.pdf</c> → <c>/kommun/protokoll/0/*</c>.</summary>
    public static string PathPattern(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var segments = path.Split('/');
        if (segments.Length > 1)
        {
            segments[^1] = "*";
        }

        return string.Join('/', segments.Select(s => s == "*" ? s : Digits().Replace(s, "0"))).ToLower(CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"\d+")]
    private static partial Regex Digits();
}
