using System.Security.Cryptography;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Connectors.Crawl;

/// <summary>
/// The key of an address in the crawl frontier (<c>CrawlFrontier.UrlHash</c>, <c>CrawlClaims.UrlHash</c>, the <c>fetch</c> job and its dedup
/// key; connectors design §6.2). Open sources share the address's row, whose key is the hash of the address. A closed source has a row, and
/// so a request, a response and a job, of its own: its key is the hash of the source and the address, so no other source's key ever meets it,
/// and what is asked by the key asks for one partition only. The same key in SQL: <see cref="Persistence.CrawlSql.KeyOfDocument"/>.
/// </summary>
public static class FrontierKey
{
    /// <param name="partition">The closed source; null for the frontier that open sources share.</param>
    /// <param name="canonicalUrl">The canonical address (§3.1).</param>
    /// <returns>SHA-256 as lower-case hex.</returns>
    public static string Of(Guid? partition, string canonicalUrl)
    {
        var identity = UrlCanonicalizer.IdentityHash(canonicalUrl);
        if (partition is not { } source)
        {
            return Convert.ToHexStringLower(identity);
        }

        Span<byte> own = stackalloc byte[16 + SHA256.HashSizeInBytes];
        source.TryWriteBytes(own, bigEndian: true, out _);
        identity.CopyTo(own[16..]);
        return Convert.ToHexStringLower(SHA256.HashData(own));
    }
}
