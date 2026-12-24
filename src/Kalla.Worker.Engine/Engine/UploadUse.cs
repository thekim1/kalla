using Npgsql;
using Kalla.Infrastructure.Blobs;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Connectors.Uploads;

namespace Kalla.Worker.Engine;

/// <summary>
/// A stored file of an upload source, as its key names it. <c>Level</c> is the one a copy names (<see cref="LevelBlobKeys"/>), and empty for
/// the file as it was uploaded.
/// </summary>
internal sealed record UploadFile(string Key, Guid SourceId, Guid SlotId, string Sha256, string Level)
{
    public static UploadFile? Of(string key) =>
        key.Split('/') is ["uploads", var source, var slot, var file] && Guid.TryParse(source, out var sourceId) && Guid.TryParse(slot, out var slotId)
            && file.Split('.') is [{ Length: 64 } sha, .. { Length: <= 1 } level] && (level is [] || LevelBlobKeys.LevelOf(file) is not null)
            ? new UploadFile(key, sourceId, slotId, sha, level is [var named] ? named : string.Empty)
            : null;

    /// <summary>The source of a batch's manifest, or null for any other key.</summary>
    public static Guid? ManifestOf(string key) =>
        key.Split('/') is ["uploads", var source, "batches", _] && Guid.TryParse(source, out var sourceId) ? sourceId : null;
}

/// <summary>
/// The one rule for what an upload source still uses of its stored files (data-model §8, §9), which both <see cref="UnusedUploads"/> and
/// <see cref="BlobPurgeSweep"/> ask. A version of a file, the bytes with one hash in one slot, is used by
/// <list type="bullet">
/// <item>its slot, while it has these bytes and is not deleted, and for the 14 days in which a deleted file can be restored;</item>
/// <item>its document, while that has them as its content, until it is purged;</item>
/// <item>a chunk set of the document made from them: the one that answers, which an earlier version does until a new one is ready and for as
/// long as the new one is refused, one kept for a rollback, or one being written.</item>
/// </list>
/// A deleted source uses nothing: none of it can be brought back.
/// </summary>
internal static class UploadUse
{
    private const string Kept = """(u."DeletedAt" IS NULL OR u."DeletedAt" > now() - $2::interval)""";

    // One statement, so a version that goes from the slot to the document, or from the document to its set, is seen in one of them.
    private const string OfSourceSql = $"""
        SELECT x.identity, x.sha, x.level FROM config."Sources" s CROSS JOIN LATERAL (
            SELECT 'upload:' || u."Id"::text AS identity, u."Sha256" AS sha, u."Classification" AS level FROM content."Uploads" u
             WHERE u."SourceId" = s."Id" AND {Kept}
            UNION
            SELECT d."CanonicalIdentity", d."ContentHash", d."Classification" FROM content."Documents" d
             WHERE d."SourceId" = s."Id" AND d."IdentityKind" = 'upload' AND d."ContentHash" IS NOT NULL
            UNION
            SELECT d."CanonicalIdentity", c."ContentHash", c."Classification" FROM content."Documents" d JOIN content."ChunkSets" c ON c."DocumentId" = d."Id"
             WHERE d."SourceId" = s."Id" AND d."IdentityKind" = 'upload') x
         WHERE s."Id" = $1 AND s."DeletedAt" IS NULL
        """;

    // The same for one slot ($3) and its document ($4, the identity's hash), by index.
    internal const string OfSlotSql = $"""
        SELECT x.identity, x.sha, x.level FROM config."Sources" s CROSS JOIN LATERAL (
            SELECT 'upload:' || u."Id"::text AS identity, u."Sha256" AS sha, u."Classification" AS level FROM content."Uploads" u
             WHERE u."Id" = $3 AND u."SourceId" = s."Id" AND {Kept}
            UNION
            SELECT d."CanonicalIdentity", d."ContentHash", d."Classification" FROM content."Documents" d
             WHERE d."SourceId" = s."Id" AND d."IdentityKind" = 'upload' AND d."IdentityHash" = $4 AND d."ContentHash" IS NOT NULL
            UNION
            SELECT d."CanonicalIdentity", c."ContentHash", c."Classification" FROM content."Documents" d JOIN content."ChunkSets" c ON c."DocumentId" = d."Id"
             WHERE d."SourceId" = s."Id" AND d."IdentityKind" = 'upload' AND d."IdentityHash" = $4) x
         WHERE s."Id" = $1 AND s."DeletedAt" IS NULL
        """;

    private const string LiveSourceSql = """SELECT EXISTS (SELECT 1 FROM config."Sources" WHERE "Id" = $1 AND "DeletedAt" IS NULL)""";

    // An upload whose sync has not written its slots yet: the bytes it was committed with have no row.
    private const string CommittedSql = """
        SELECT DISTINCT "Payload" ->> 'sourceId' FROM content."Jobs"
         WHERE "Class" = 'sync' AND "State" IN ('queued', 'running') AND "Payload" ->> 'batchId' IS NOT NULL
        """;

    /// <summary>The versions the source uses, each with the levels it is used at.</summary>
    public static Task<IReadOnlyDictionary<(Guid SlotId, string Sha256), IReadOnlySet<string>>> OfSourceAsync(NpgsqlConnection connection, Guid sourceId,
        CancellationToken cancellationToken) =>
        ReadAsync(OfSourceSql, connection, null, cancellationToken, Db.P(sourceId), Db.P(DocumentLifecycle.Grace));

    /// <summary>The levels at which <paramref name="file"/>'s version is used.</summary>
    public static async Task<IReadOnlySet<string>> OfAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, UploadFile file, CancellationToken cancellationToken)
    {
        var used = await ReadAsync(OfSlotSql, connection, transaction, cancellationToken, Db.P(file.SourceId), Db.P(DocumentLifecycle.Grace), Db.P(file.SlotId),
            Db.P(EngineText.IdentityHash(UploadConnector.IdentityOf(file.SlotId))));
        return used.GetValueOrDefault((file.SlotId, file.Sha256), new HashSet<string>());
    }

    public static async Task<bool> IsLiveAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid sourceId, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(LiveSourceSql, connection, transaction) { Parameters = { Db.P(sourceId) } };
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    /// <summary>The sources with an upload whose sync has not ended.</summary>
    public static async Task<IReadOnlySet<Guid>> CommittedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken)
    {
        var sources = new HashSet<Guid>();
        await using var command = new NpgsqlCommand(CommittedSql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            sources.Add(Guid.Parse(reader.GetString(0)));
        }

        return sources;
    }

    /// <summary>
    /// Whether the copy that names <paramref name="level"/> (empty: the file without one) is read, when the version is used at
    /// <paramref name="levels"/> and <paramref name="stored"/> is what the store has of it. At a level its copy is read, else the file without
    /// one; and while there is neither, any copy that is left, since the level is given to it from that.
    /// </summary>
    public static bool Reads(IReadOnlySet<string> levels, IReadOnlySet<string> stored, string level) =>
        levels.Any(l => stored.Contains(l) ? level == l : !stored.Contains(string.Empty) || level.Length == 0);

    private static async Task<IReadOnlyDictionary<(Guid SlotId, string Sha256), IReadOnlySet<string>>> ReadAsync(string sql, NpgsqlConnection connection,
        NpgsqlTransaction? transaction, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        var used = new Dictionary<(Guid, string), IReadOnlySet<string>>();
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (UploadConnector.SlotOf(reader.GetString(0)) is { } slot)
            {
                var version = (slot, Convert.ToHexStringLower(reader.GetFieldValue<byte[]>(1)));
                if (!used.TryGetValue(version, out var levels))
                {
                    used[version] = levels = new HashSet<string>(StringComparer.Ordinal);
                }

                ((HashSet<string>)levels).Add(reader.GetString(2));
            }
        }

        return used;
    }
}
