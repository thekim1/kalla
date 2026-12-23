using System.Text;
using System.Text.RegularExpressions;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// A page's bytes as UTF-8, which <see cref="EventPageParser"/> reads. The charset is found as a browser finds it: a byte
/// order mark, the <c>Content-Type</c> header, a <c>meta</c> tag at the start of the page, else UTF-8. The ASCII and Latin-1
/// labels mean windows-1252, as on the web.
/// </summary>
internal static partial class PageCharset
{
    /// <summary>How far into the page a <c>meta</c> tag counts, as in the HTML standard.</summary>
    private const int MetaBytes = 1024;

    /// <summary>The page in UTF-8, or null when it names a charset that is not known. Bytes that are already UTF-8 are left as they are.</summary>
    public static ReadOnlyMemory<byte>? ToUtf8(ReadOnlyMemory<byte> page, string? headerCharset)
    {
        var label = Mark(page.Span) ?? Clean(headerCharset) ?? Meta(page.Span) ?? "utf-8";
        if (label is "utf-8" or "utf8")
        {
            return page;
        }

        // Two returns: a conditional would turn the null into an empty page.
        if (Find(label) is not { } encoding)
        {
            return null;
        }

        return Encoding.Convert(encoding, Encoding.UTF8, page.ToArray());
    }

    private static string? Mark(ReadOnlySpan<byte> page) =>
        page.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? "utf-8"
        : page.StartsWith((ReadOnlySpan<byte>)[0xFE, 0xFF]) ? "utf-16be"
        : page.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xFE]) ? "utf-16le"
        : null;

    /// <summary>A tag that could be read as ASCII is not in UTF-16, whatever it says.</summary>
    private static string? Meta(ReadOnlySpan<byte> page)
    {
        var match = MetaTag().Match(Encoding.Latin1.GetString(page[..Math.Min(page.Length, MetaBytes)]));
        return !match.Success ? null
            : Clean(match.Groups[1].Value) is { } label && !label.StartsWith("utf-16", StringComparison.Ordinal) ? label
            : "utf-8";
    }

    private static string? Clean(string? label) => label?.Trim(' ', '"', '\'').ToLowerInvariant() is { Length: > 0 } clean ? clean : null;

    private static Encoding? Find(string label)
    {
        if (label is "us-ascii" or "ascii" or "iso-8859-1" or "iso8859-1" or "latin1" or "l1")
        {
            label = "windows-1252";
        }

        try
        {
            return CodePagesEncodingProvider.Instance.GetEncoding(label) ?? Encoding.GetEncoding(label);
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    [GeneratedRegex("""<meta\s[^>]*?charset\s*=\s*["']?\s*([a-z0-9._:-]+)""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 1000)]
    private static partial Regex MetaTag();
}
