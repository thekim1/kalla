using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>A job carries a level its source no longer has (engine design §15): nothing of it is written.</summary>
public sealed class SourceReclassifiedException : Exception
{
    public SourceReclassifiedException()
        : base(SourceLevels.Reclassified)
    {
    }

    public SourceReclassifiedException(string message)
        : base(message)
    {
    }

    public SourceReclassifiedException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>
/// The fence on a source's level (engine design §15, <i>A source's level changes</i>): every transaction that stores something of a
/// document holds the source's row at the level it writes (<c>content.rag_hold_source_level</c>, FOR SHARE), so a change of the
/// level waits for the writes going on and refuses the ones after it. What a refused job stored before its transaction, its blobs, is
/// tombstoned (<see cref="TombstoneAsync(NpgsqlConnection, NpgsqlTransaction?, IReadOnlyCollection{string}, string, DateTimeOffset, CancellationToken)"/>).
/// </summary>
internal static class SourceLevels
{
    /// <summary>The reason of a run or a job that ended because its source has another level now.</summary>
    public const string Reclassified = "source.reclassified";

    /// <summary>The <c>Jobs.Result</c> of such a job, as a paused source's.</summary>
    public const string CancelledResult = """{"cancelled":"source.reclassified"}""";

    /// <summary>
    /// What <c>EXISTS</c> asks of the document <c>$1</c>: that it, or an attachment below it, is not at the level <c>$2</c>, or its
    /// answering copy is not. Asked of every file a sync reads, so the document, its attachments and theirs are three lookups by index:
    /// one condition of all three reads the whole table.
    /// </summary>
    internal const string BehindTree = """
        (SELECT 1 FROM (SELECT d."Classification", d."LiveChunkSetId" FROM content."Documents" d WHERE d."Id" = $1 AND d."DeletedAt" IS NULL
                        UNION ALL
                        SELECT d."Classification", d."LiveChunkSetId" FROM content."Documents" d WHERE d."ParentDocumentId" = $1 AND d."DeletedAt" IS NULL
                        UNION ALL
                        SELECT d."Classification", d."LiveChunkSetId" FROM content."Documents" p JOIN content."Documents" d ON d."ParentDocumentId" = p."Id"
                         WHERE p."ParentDocumentId" = $1 AND p."DeletedAt" IS NULL AND d."DeletedAt" IS NULL) x
          LEFT JOIN content."ChunkSets" c ON c."Id" = x."LiveChunkSetId"
         WHERE x."Classification" <> $2 OR c."Classification" <> $2)
        """;

    private const string HoldSql = "SELECT content.rag_hold_source_level($1, $2)";

    // Dated anew when the key waits already: whoever leaves a blob last gives it the whole delay. In key order, so two writers of
    // overlapping keys never wait on each other.
    private const string TombstoneSql = """
        INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason")
        SELECT k, $2, $3 FROM (SELECT DISTINCT unnest($1::text[]) AS k) x ORDER BY k
        ON CONFLICT ("Key") DO UPDATE SET "DeletedAt" = EXCLUDED."DeletedAt", "Reason" = EXCLUDED."Reason"
        """;

    private const string ReclaimSql = """DELETE FROM content."BlobTombstones" WHERE "Key" = $1""";

    /// <summary>Holds the source at <paramref name="level"/> to the end of the transaction.</summary>
    /// <exception cref="SourceReclassifiedException">The source has another level; the caller's transaction rolls back.</exception>
    public static async Task HoldAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid sourceId, string level, CancellationToken cancellationToken)
    {
        await using var command = new NpgsqlCommand(HoldSql, connection, transaction) { Parameters = { Db.P(sourceId), Db.P(level) } };
        if (await command.ExecuteScalarAsync(cancellationToken) is not true)
        {
            throw new SourceReclassifiedException();
        }
    }

    /// <summary>
    /// Tombstones <paramref name="keys"/>, whether or not something else at their level still uses them: <see cref="BlobPurgeSweep"/>
    /// asks that when the delay has passed, and only it can ask it without missing a document that leaves the level at the same time.
    /// </summary>
    public static async Task TombstoneAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, IReadOnlyCollection<string> keys, string reason,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return;
        }

        await using var command = new NpgsqlCommand(TombstoneSql, connection, transaction)
        {
            Parameters = { Db.P(keys.ToArray()), Db.P(now.ToUniversalTime()), Db.P(reason) },
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>As the overload with a connection, in a transaction of its own.</summary>
    public static async Task TombstoneAsync(JobDatabase database, IReadOnlyCollection<string> keys, string reason, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (keys.Count == 0)
        {
            return;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await TombstoneAsync(connection, null, keys, reason, now, cancellationToken);
    }

    /// <summary>
    /// Takes the tombstone from a file that is about to be used, or written again, though the blob purge may be removing it: the row is what the
    /// two wait for each other on, so afterwards the file is gone or stays.
    /// </summary>
    public static async Task ReclaimAsync(JobDatabase database, BlobKey key, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ReclaimSql, connection) { Parameters = { Db.P(key.Value) } };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A content's raw blob at <paramref name="level"/> and, for a crawled page, its links beside it.</summary>
    public static IEnumerable<string> RawKeys(string level, byte[] contentHash)
    {
        var key = $"raw/{level}/{Convert.ToHexStringLower(contentHash)}";
        return [key, key + ".links.json.gz"];
    }

    /// <summary>
    /// The blobs a refused fetch wrote under <paramref name="rawKey"/>: never a slot's upload as the admin wrote it, which is the only
    /// copy there is.
    /// </summary>
    public static IEnumerable<string> Written(string rawKey) =>
        rawKey.StartsWith("raw/", StringComparison.Ordinal) ? [rawKey, rawKey + ".links.json.gz"]
        : LevelBlobKeys.LevelOf(rawKey[(rawKey.LastIndexOf('/') + 1)..]) is not null ? [rawKey]
        : [];

    /// <summary>Whether <paramref name="run"/> goes on at a level <paramref name="source"/> no longer has.</summary>
    public static bool IsStale(RunRow run, SourceContext source) =>
        run.State == RunStates.Running && !string.Equals(run.Classification, source.Classification, StringComparison.Ordinal);
}
