using Kalla.Domain;
using Kalla.Domain.Ports;

namespace Kalla.Infrastructure.Blobs;

/// <summary>
/// The blobs whose key names a source and not a level (data-model §9): a slot's upload
/// <c>uploads/{sourceId}/{slot}/{sha256}</c>, as the admin wrote it, and a quarantined file <c>quarantine/{sourceId}/{sha256}</c>. They
/// are encrypted by the source's level when they were written, and a key is written once. So a copy at another level, which a change
/// of the source's level needs, stands beside it with the level in its name (<c>….internal</c>); a read at a level takes that copy
/// when there is one, else the blob without a level.
/// </summary>
public static class LevelBlobKeys
{
    /// <summary>A slot's upload as the admin wrote it.</summary>
    public static BlobKey Upload(Guid sourceId, Guid uploadId, string sha256) => new($"uploads/{sourceId:D}/{uploadId:D}/{sha256}");

    /// <summary>A quarantined file, always written with its level.</summary>
    public static BlobKey Quarantine(Guid sourceId, string sha256, string level) => At(new BlobKey($"quarantine/{sourceId:D}/{sha256}"), level);

    /// <summary>The copy of <paramref name="key"/> at <paramref name="level"/>.</summary>
    public static BlobKey At(BlobKey key, string level)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Classification.IsValid(level) ? new BlobKey($"{key.Value}.{level}") : throw new ArgumentException($"'{level}' is not a level.", nameof(level));
    }

    /// <summary>The level the last segment of a key names, or null.</summary>
    public static string? LevelOf(string segment)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var dot = segment.LastIndexOf('.');
        return dot >= 0 && Classification.IsValid(segment[(dot + 1)..]) ? segment[(dot + 1)..] : null;
    }

    /// <summary>Where the slot's upload is read at <paramref name="level"/>.</summary>
    public static async Task<BlobKey> UploadAtAsync(IBlobStore store, Guid sourceId, Guid uploadId, string sha256, string level, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(store);
        var key = Upload(sourceId, uploadId, sha256);
        var copy = At(key, level);
        return await store.ExistsAsync(copy, cancellationToken) ? copy : key;
    }
}
