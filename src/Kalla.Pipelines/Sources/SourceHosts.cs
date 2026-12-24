using System.Globalization;
using System.Net;
using System.Net.Sockets;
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

    /// <summary>The hosts of <paramref name="addresses"/>, read as a source's start addresses are.</summary>
    public static IReadOnlyList<string> OfAddresses(IEnumerable<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        return [.. addresses.Select(HostOfAddress).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }

    /// <summary>The host of <paramref name="url"/> as <see cref="Of(string)"/> writes it.</summary>
    public static string HostOf(Uri url)
    {
        ArgumentNullException.ThrowIfNull(url);
        // IdnHost leaves out an IPv6 address's brackets.
        return Canonical(url.HostNameType == UriHostNameType.IPv6 ? url.Host : url.IdnHost);
    }

    /// <summary>
    /// What a host is reserved under: a host and its <c>www.</c> name are one site, so the reservation of either holds for both. Any other
    /// name, a sub-domain among them, is a host of its own.
    /// </summary>
    public static string ReservationKey(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var name = Canonical(host);
        return name.StartsWith("www.", StringComparison.Ordinal) && name.IndexOf('.', 4) > 0 ? name[4..] : name;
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
        authority = authority[(authority.LastIndexOf('@') + 1)..]; // a user name in the address is no part of its host
        var port = authority.LastIndexOf(':');
        return Canonical(port > authority.LastIndexOf(']') ? authority[..port] : authority);
    }

    private static string Canonical(string host)
    {
        var text = host.TrimEnd('.');
        if (text.Length > 0 && (char.IsAsciiDigit(text[0]) || text[0] == '[') && IPAddress.TryParse(text, out var address))
        {
            address = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
            return address.AddressFamily == AddressFamily.InterNetworkV6 ? $"[{address}]" : address.ToString();
        }

        try
        {
            // As a request writes it (Uri.IdnHost), which takes an underscore in a name too.
            return new IdnMapping().GetAscii(text.ToLowerInvariant()).ToLowerInvariant();
        }
        catch (ArgumentException)
        {
            return text.ToLowerInvariant();
        }
    }
}
