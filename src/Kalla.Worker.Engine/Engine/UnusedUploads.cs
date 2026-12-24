using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors.Deletion;

namespace Kalla.Worker.Engine;

/// <summary>
/// The uploaded files nothing uses any more (data-model §8, §9), by the one rule of <see cref="UploadUse"/>: the earlier version of a replaced
/// file, a deleted file that can no longer be restored, their copies at other levels, bytes that never got a slot (the same file uploaded
/// twice, a commit that failed), and all of a deleted source, its batches' manifests too. Each is tombstoned, and <see cref="BlobPurgeSweep"/>
/// removes it after the blob purge delay. A file found in use again has its tombstone taken away, so the delay
/// counts from its last use and not from an earlier one.
/// <para>
/// The database knows no replaced hash, so the store is asked: <c>uploads/{sourceId}/</c> is listed, one source at a time, in the nights after
/// one of its files was deleted or replaced 14 days ago, when a file can no longer be restored and an earlier version is no longer kept
/// for a rollback, and otherwise one night a week. The weekly listing finds the rest: what waited longer than that, and what was left before there was
/// this step.
/// </para>
/// The delete of a source lists it at once (<see cref="Commands.DeleteSourceHandler"/>), since its row may be gone the next night.
/// Part of the nightly <c>MaintenanceService</c> (the host's), after the purge of chunk sets and documents and before the blob purge.
/// </summary>
public sealed partial class UnusedUploads(JobDatabase database, IBlobStore blobs, TimeProvider time, ILogger<UnusedUploads> logger)
{
    public const int BatchSize = 1000;

    /// <summary>The tombstone reason of a file nothing uses.</summary>
    public const string UnusedReason = "upload.unused";

    private static readonly TimeSpan Due = DocumentLifecycle.Grace;

    // Three nights, so that one or two missed ones leave nothing to the weekly listing.
    private static readonly TimeSpan DueNights = TimeSpan.FromDays(3);

    // The sources of the slots too: a deleted source's row goes before its slots do.
    private const string SourcesSql = """
        SELECT x.id, bool_or(x.due) FROM (
            SELECT "Id" AS id, false AS due FROM config."Sources" WHERE "Type" = 'upload'
            UNION ALL
            SELECT "SourceId", coalesce("DeletedAt" > $1 AND "DeletedAt" <= $2, false) OR coalesce("ReplacedAt" > $1 AND "ReplacedAt" <= $2, false)
              FROM content."Uploads") x
         GROUP BY x.id ORDER BY x.id
        """;

    // A tombstone that is there keeps its date: the file has been unused since then.
    private const string TombstoneSql = """
        INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason")
        SELECT k, $2, $3 FROM unnest($1::text[]) k ORDER BY k
        ON CONFLICT ("Key") DO NOTHING
        """;

    // A row another writer has is left to the next listing.
    private const string UsedAgainSql = """
        DELETE FROM content."BlobTombstones" WHERE "Key" IN (
            SELECT "Key" FROM content."BlobTombstones" WHERE "Key" = ANY($1) FOR UPDATE SKIP LOCKED)
        """;

    /// <summary>Lists tonight's sources; returns how many files were tombstoned.</summary>
    public async Task<long> RunAsync(CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var sources = new List<Guid>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(SourcesSql, connection) { Parameters = { Db.P(Db.Utc(now - Due - DueNights)), Db.P(Db.Utc(now - Due)) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var sourceId = reader.GetGuid(0);
                if (reader.GetBoolean(1) || IsWeekly(sourceId, now))
                {
                    sources.Add(sourceId);
                }
            }
        }

        long total = 0;
        foreach (var sourceId in sources)
        {
            total += await TryOfSourceAsync(sourceId, cancellationToken);
        }

        return total;
    }

    /// <summary>Whether tonight is the source's night of the week.</summary>
    internal static bool IsWeekly(Guid sourceId, DateTimeOffset now) =>
        DateOnly.FromDateTime(now.UtcDateTime).DayNumber % 7 == sourceId.ToByteArray()[^1] % 7;

    /// <summary>One source's files; a source whose files can't be listed is logged and left to its next night, and holds up nothing else.</summary>
    internal async Task<long> TryOfSourceAsync(Guid sourceId, CancellationToken cancellationToken)
    {
        try
        {
            return await OfSourceAsync(sourceId, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogNotListed(logger, ex, sourceId);
            return 0;
        }
    }

    /// <summary>One source's files.</summary>
    internal async Task<long> OfSourceAsync(Guid sourceId, CancellationToken cancellationToken)
    {
        var files = new List<UploadFile>();
        var manifests = new List<string>();
        await foreach (var blob in blobs.ListAsync(new BlobKey($"uploads/{sourceId:D}"), cancellationToken))
        {
            if (UploadFile.Of(blob.Key.Value) is { } file)
            {
                files.Add(file);
            }
            else if (UploadFile.ManifestOf(blob.Key.Value) is not null)
            {
                manifests.Add(blob.Key.Value);
            }
        }

        if (files.Count + manifests.Count == 0)
        {
            return 0;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        var used = await UploadUse.OfSourceAsync(connection, sourceId, cancellationToken);
        var inUse = files.GroupBy(f => (f.SlotId, f.Sha256)).Where(v => used.ContainsKey(v.Key)).SelectMany(v =>
        {
            var stored = v.Select(f => f.Level).ToHashSet(StringComparer.Ordinal);
            return v.Where(f => UploadUse.Reads(used[v.Key], stored, f.Level));
        }).Select(f => f.Key).ToHashSet(StringComparer.Ordinal);
        var unused = files.Select(f => f.Key).Where(k => !inUse.Contains(k)).ToList();
        if (!await UploadUse.IsLiveAsync(connection, null, sourceId, cancellationToken))
        {
            unused.AddRange(manifests);
        }

        return await MarkAsync(connection, inUse, unused, UnusedReason, time.GetUtcNow(), cancellationToken);
    }

    /// <summary>Tombstones the files that are not used, and takes the tombstones of those that are; returns how many were tombstoned.</summary>
    internal static async Task<long> MarkAsync(NpgsqlConnection connection, IEnumerable<string> used, IEnumerable<string> unused, string reason, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        foreach (var batch in used.Chunk(BatchSize))
        {
            await using var command = new NpgsqlCommand(UsedAgainSql, connection) { Parameters = { Db.P(batch) } };
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        long total = 0;
        foreach (var batch in unused.Chunk(BatchSize))
        {
            await using var command = new NpgsqlCommand(TombstoneSql, connection) { Parameters = { Db.P(batch), Db.P(Db.Utc(now)), Db.P(reason) } };
            total += await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return total;
    }

    [LoggerMessage(LogLevel.Error, "The uploaded files of source {SourceId} could not be looked through; they are tried again on its next night")]
    private static partial void LogNotListed(ILogger logger, Exception exception, Guid sourceId);
}
