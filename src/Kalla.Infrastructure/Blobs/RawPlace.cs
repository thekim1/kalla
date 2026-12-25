using Kalla.Domain;
using Kalla.Domain.Ports;

namespace Kalla.Infrastructure.Blobs;

/// <summary>
/// Where raw content is kept (data-model §9): the bytes as fetched, <c>raw/{level}/{contentHash}</c>, which every open source of the level
/// shares, or <c>raw/{level}/{sourceId}/{contentHash}</c>, a closed source's own partition, which no other source reads or writes; and the
/// links of a crawled page beside them. Every key under <c>raw/</c> is built and read here, but for the purge of documents, which builds the
/// same one in SQL.
/// </summary>
/// <param name="Level">The level the content is encrypted by.</param>
/// <param name="Partition">The closed source it was fetched for; null for the part that open sources share.</param>
public sealed record RawPlace(string Level, Guid? Partition)
{
    /// <summary>The first segment of every raw key.</summary>
    public const string Area = "raw";

    private const string LinksSuffix = ".links.json.gz";

    /// <summary>Everything of a level, the partitions too.</summary>
    public static BlobKey Of(string level) => new($"{Area}/{level}");

    /// <summary>The content with this hash (lower-case hex).</summary>
    public BlobKey Content(string contentHash) =>
        new(Partition is { } source ? $"{Area}/{Level}/{source:D}/{contentHash}" : $"{Area}/{Level}/{contentHash}");

    /// <summary>The links of the crawled page with this content.</summary>
    public BlobKey Links(string contentHash) => new(Content(contentHash).Value + LinksSuffix);

    /// <summary>The content and, for a crawled page, its links beside it.</summary>
    public IEnumerable<string> Keys(string contentHash) => [Content(contentHash).Value, Links(contentHash).Value];

    /// <summary>As the overload for the hash's bytes.</summary>
    public IEnumerable<string> Keys(byte[] contentHash) => Keys(Convert.ToHexStringLower(contentHash));

    /// <summary>The place and the content hash that a raw key names, of a content or of its links; null for any other key.</summary>
    public static (RawPlace Place, byte[] ContentHash)? Parse(string key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var (level, partition, file) = key.Split('/') switch
        {
            [Area, var l, var f] => (l, (Guid?)null, f),
            [Area, var l, var source, var f] when Guid.TryParseExact(source, "D", out var id) => (l, id, f),
            _ => (string.Empty, null, string.Empty),
        };
        var hex = file.EndsWith(LinksSuffix, StringComparison.Ordinal) ? file[..^LinksSuffix.Length] : file;
        return Classification.IsValid(level) && hex.Length == 64 && hex.All(char.IsAsciiHexDigitLower) ? (new RawPlace(level, partition), Convert.FromHexString(hex)) : null;
    }
}
