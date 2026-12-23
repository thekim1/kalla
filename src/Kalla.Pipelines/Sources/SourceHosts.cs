using System.Globalization;
using System.Net;
using System.Text.Json;

namespace Kalla.Pipelines.Sources;

/// <summary>
/// The hosts whose pages a website source's settings can take in, as the crawler reads them (connectors design §5.1): the start
/// addresses' and listed addresses' hosts, <c>extraHosts</c>, and the hosts an <c>include</c> pattern names literally, whose pages are
/// taken in as leaves. An address whose host can't be read counts as a host of its own, so that a change is never missed.
/// </summary>
public static class SourceHosts
{
    public static IReadOnlyList<string> Of(string settings)
    {
        using var json = JsonDocument.Parse(settings);
        return Of(json.RootElement);
    }

    /// <summary>The hosts, lower-case A-labels, distinct and in order.</summary>
    public static IReadOnlyList<string> Of(JsonElement settings)
    {
        IEnumerable<string> Texts(string name) => settings.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
            ? list.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!) : [];
        var addresses = Texts("startUrls").Concat(Texts("urls")).Select(HostOfAddress);
        var patterns = Texts("include").Where(p => !p.StartsWith(UrlPattern.RegexPrefix, StringComparison.Ordinal)).Select(UrlPattern.Normalize)
            .Select(p => p.Split('/')[0]).Where(h => h.Length > 0 && !h.Contains('*', StringComparison.Ordinal)).Select(h => Canonical(h.Split(':')[0]));
        return [.. addresses.Concat(Texts("extraHosts").Select(Canonical)).Concat(patterns).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    private static string HostOfAddress(string address)
    {
        var text = address.Trim();
        var start = text.IndexOf("://", StringComparison.Ordinal);
        if (start < 0)
        {
            return text;
        }

        var authority = text[(start + 3)..];
        authority = authority.IndexOfAny(['/', '?', '#']) is var end and >= 0 ? authority[..end] : authority;
        var port = authority.LastIndexOf(':');
        return Canonical(port > authority.LastIndexOf(']') ? authority[..port] : authority);
    }

    private static string Canonical(string host)
    {
        var text = host.TrimEnd('.');
        if (text.Length > 0 && char.IsAsciiDigit(text[0]) && IPAddress.TryParse(text, out var address))
        {
            return address.ToString();
        }

        try
        {
            return new IdnMapping { UseStd3AsciiRules = true }.GetAscii(text.ToLowerInvariant()).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return text.ToLowerInvariant();
        }
    }
}
