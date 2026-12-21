using Npgsql;
using Kalla.Worker.Engine;

namespace Kalla.Worker.Commands;

/// <summary>
/// The document a personal-data decision (<c>clear-pii-flag</c>, <c>reject-pii-document</c>; processing design §9.5) works on,
/// read in two statements of the command's transaction. First the document's row alone is locked <c>FOR UPDATE</c>, as the
/// swap's fence locks it (<c>FOR SHARE</c>), so a swap in flight commits before or waits. Then its current set is read with a
/// statement of its own, which under READ COMMITTED sees what such a swap committed. One statement that joins the set and
/// locks the document would re-check only the document's new row after the wait and keep the set row read before it: the
/// set the swap moved in would come back as none, and nothing would be held or released.
/// </summary>
internal sealed record PiiDecisionDocument(bool Deleted, DateTimeOffset? DecidedAt, Guid? SetId, string? SetState, string? SetPiiCounts)
{
    private const string DocumentSql = """
        SELECT "DeletedAt" IS NOT NULL, "PiiDecidedAt", "LiveChunkSetId"
        FROM content."Documents"
        WHERE "Id" = $1
        FOR UPDATE
        """;

    private const string SetSql = """
        SELECT "State", "PiiCounts"::text FROM content."ChunkSets" WHERE "Id" = $1
        """;

    /// <summary>The document, locked; null when there is none.</summary>
    public static async Task<PiiDecisionDocument?> LockAsync(EngineCommit commit, Guid documentId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        bool deleted;
        DateTimeOffset? decidedAt;
        Guid? setId;
        await using (var command = new NpgsqlCommand(DocumentSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(documentId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return null;
            }

            deleted = reader.GetBoolean(0);
            decidedAt = Db.Nullable<DateTimeOffset>(reader, 1);
            setId = Db.Nullable<Guid>(reader, 2);
        }

        if (setId is not { } set)
        {
            return new PiiDecisionDocument(deleted, decidedAt, null, null, null);
        }

        await using (var command = new NpgsqlCommand(SetSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(set) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            return await reader.ReadAsync(cancellationToken)
                ? new PiiDecisionDocument(deleted, decidedAt, set, Db.String(reader, 0), Db.String(reader, 1))
                : new PiiDecisionDocument(deleted, decidedAt, null, null, null);
        }
    }

    /// <summary>
    /// The command's decision time as stored: UTC, at PostgreSQL's microsecond precision, so that a retry of the command that
    /// last decided compares equal and is not stale.
    /// </summary>
    public static DateTimeOffset Stored(DateTimeOffset decidedAt)
    {
        var utc = decidedAt.ToUniversalTime();
        return new DateTimeOffset(utc.Ticks - (utc.Ticks % 10), TimeSpan.Zero);
    }

    /// <summary>A later decision is already recorded: this command was made before it and changes nothing.</summary>
    public bool IsNewerThan(DateTimeOffset commandDecidedAt) => DecidedAt is { } last && last > Stored(commandDecidedAt);
}
