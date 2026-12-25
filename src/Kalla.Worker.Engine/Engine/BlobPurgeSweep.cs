using System.Data.Common;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>What one purge sweep did.</summary>
/// <param name="Purged">Blobs deleted from the store, their tombstones removed.</param>
/// <param name="Kept">Tombstones dropped without a purge because the key is referenced again.</param>
/// <param name="Left">Tombstones left for the next night: an upload of their source is on its way, or the store failed.</param>
public sealed record PurgeResult(long Purged, long Kept, long Left);

/// <summary>
/// The blob-tombstone purge (data-model §8, §9; issue #34): tombstones older than <c>Settings.BlobPurgeDelayDays</c> (35),
/// oldest first, 100 per transaction under an advisory lock (a commit that replaces one of their files waits for it), so every restore point within the backup retention still
/// finds its blobs. A tombstoned key that a row references again (the same content fetched or uploaded since, a cache row
/// re-created) is <b>never purged</b>: its tombstone is dropped. Otherwise the blob is deleted (idempotent) and then its row.
/// The reference checks by area: <c>raw/</c> a document of that level and content hash whose raw content is there, in the part that open
/// sources share or in its closed source's own (<see cref="RawPlace"/>; soft-deleted ones count: they may be revived), or a chunk set made from it, <c>stages/</c> and <c>parse/</c> the <c>NodeOutputs</c> row of the cache key at that level (a parse output's key is a
/// prefix: its ranges go with it), <c>uploads/</c> the rule of <see cref="UploadUse"/>, <c>quarantine/</c> its <c>QuarantinedFiles</c> row. For the last two <see cref="UploadUse.Reads"/> says which copy is the one read (<see cref="LevelBlobKeys"/>).
/// <para>
/// A tombstone is left as it is, for the next night to ask again, when nothing uses the file but an upload of its source has not had its
/// sync yet, which may have put the same bytes in the slot (its commit holds the slot, <see cref="UploadSlotLock"/>, so it is not missed),
/// and when the store fails for the key. Each tombstone is looked at once a night, so one that is left holds up no other.
/// </para>
/// </summary>
public sealed partial class BlobPurgeSweep(JobDatabase database, IBlobStore blobs, EngineSettings settings, ILogger<BlobPurgeSweep> logger)
{
    public const int BatchSize = 100;

    private const long LockKey = 0x5241_4731_0003;

    private const string BatchSql = """
        SELECT "Key", "DeletedAt" FROM content."BlobTombstones"
         WHERE "DeletedAt" < now() - make_interval(days => $1) AND "DeletedAt" >= $3 AND ("DeletedAt", "Key") > ($3, $4)
         ORDER BY "DeletedAt", "Key" LIMIT $2 FOR UPDATE SKIP LOCKED
        """;

    /// <summary>The closed source in whose own part the raw content of the document <c>d</c> is; null: in the part that open sources share.</summary>
    internal const string PartitionOfDocument = """CASE WHEN d."Partitioned" THEN d."SourceId" END""";

    // A set answers with a content its document has left when the new one was refused; a change of the level reads it again. It counts where its
    // document is: what a source that was marked closed had in the shared part goes when its pages have been fetched into its own.
    internal const string RawSql = $"""
        SELECT EXISTS (SELECT 1 FROM content."Documents" d WHERE d."Classification" = $1 AND d."ContentHash" = $2 AND {PartitionOfDocument} IS NOT DISTINCT FROM $3::uuid)
            OR EXISTS (SELECT 1 FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId"
                        WHERE s."Classification" = $1 AND s."ContentHash" = $2 AND {PartitionOfDocument} IS NOT DISTINCT FROM $3::uuid)
        """;

    private const string OutputSql = """SELECT EXISTS (SELECT 1 FROM content."NodeOutputs" WHERE "CacheKey" = $1 AND "Classification" = $2)""";

    private const string QuarantinedSql = """SELECT DISTINCT "Classification" FROM content."QuarantinedFiles" WHERE "SourceId" = $1 AND "Sha256" = $2""";

    private const string DeleteRowsSql = """DELETE FROM content."BlobTombstones" WHERE "Key" = ANY($1)""";

    public async Task<PurgeResult> RunAsync(CancellationToken cancellationToken)
    {
        var days = (await settings.GetAsync(cancellationToken)).BlobPurgeDelayDays;
        long purged = 0, kept = 0, left = 0;
        // The last tombstone looked at; an empty time is before every row's.
        var (lastAt, lastKey) = (DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc), string.Empty);
        while (true)
        {
            await using var connection = await database.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock($1)", connection, transaction) { Parameters = { Db.P(LockKey) } })
            {
                if (await lockCommand.ExecuteScalarAsync(cancellationToken) is not true)
                {
                    return new PurgeResult(purged, kept, left);
                }
            }

            var keys = new List<string>();
            await using (var batch = new NpgsqlCommand(BatchSql, connection, transaction) { Parameters = { Db.P(days), Db.P(BatchSize), Db.P(lastAt), Db.P(lastKey) } })
            await using (var reader = await batch.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    keys.Add(lastKey = reader.GetString(0));
                    lastAt = reader.GetFieldValue<DateTime>(1);
                }
            }

            // The slots first, then what is on its way to them, then each file's use: a commit that is not seen here waits for this transaction.
            IReadOnlySet<Guid> committed = new HashSet<Guid>();
            if (keys.Select(UploadFile.Of).OfType<UploadFile>().Select(f => f.SlotId).ToList() is { Count: > 0 } slots)
            {
                await UploadSlotLock.TakeAsync(connection, transaction, slots, cancellationToken);
                committed = await UploadUse.CommittedAsync(connection, transaction, cancellationToken);
            }

            var done = new List<string>();
            var failed = new Dictionary<string, (int Count, Exception First)>(StringComparer.Ordinal);
            foreach (var key in keys)
            {
                try
                {
                    if (await ReferencedAsync(connection, transaction, key, cancellationToken))
                    {
                        kept++;
                        LogKept(logger, key);
                    }
                    else if (UploadFile.Of(key) is { } file && committed.Contains(file.SourceId))
                    {
                        left++;
                        continue;
                    }
                    else
                    {
                        if (BlobKey.TryCreate(key, out var blob) && blob.IsBlob)
                        {
                            await DeleteAsync(blob, cancellationToken);
                        }

                        purged++;
                    }

                    done.Add(key);
                }
                catch (Exception ex) when (ex is not DbException && !cancellationToken.IsCancellationRequested)
                {
                    // The store's failure; the database's own ends the transaction, and the night's purge with it.
                    left++;
                    var place = string.Join('/', key.Split('/').Take(2));
                    failed[place] = failed.TryGetValue(place, out var before) ? (before.Count + 1, before.First) : (1, ex);
                }
            }

            foreach (var (place, (count, first)) in failed)
            {
                LogNotPurged(logger, first, count, place);
            }

            await using (var delete = new NpgsqlCommand(DeleteRowsSql, connection, transaction) { Parameters = { Db.P(done.ToArray()) } })
            {
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            if (keys.Count < BatchSize)
            {
                return new PurgeResult(purged, kept, left);
            }
        }
    }

    /// <summary>The blob, or for a parse output (<c>parse/{level}/{key}</c>) every blob below it: its result, documents and ranges.</summary>
    private async Task DeleteAsync(BlobKey key, CancellationToken cancellationToken)
    {
        if (key.Value.Split('/') is ["parse", _, _])
        {
            var stored = new List<BlobKey>();
            await foreach (var blob in blobs.ListAsync(key, cancellationToken))
            {
                stored.Add(blob.Key);
            }

            foreach (var blob in stored)
            {
                await blobs.DeleteAsync(blob, cancellationToken);
            }

            return;
        }

        await blobs.DeleteAsync(key, cancellationToken);
    }

    /// <summary>Whether a row still references the key (see the class remarks); an unparsable key is unreferenced.</summary>
    private async Task<bool> ReferencedAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string key, CancellationToken cancellationToken)
    {
        if (UploadFile.Of(key) is { } file)
        {
            return await IsReadAsync(await UploadUse.OfAsync(connection, transaction, file, cancellationToken), key, file.Level, cancellationToken);
        }

        if (UploadFile.ManifestOf(key) is { } manifestOf)
        {
            return await UploadUse.IsLiveAsync(connection, transaction, manifestOf, cancellationToken);
        }

        if (RawPlace.Parse(key) is { } raw)
        {
            await using var used = new NpgsqlCommand(RawSql, connection, transaction)
            {
                Parameters = { Db.P(raw.Place.Level), Db.P(raw.ContentHash), Db.P(raw.Place.Partition) },
            };
            return await used.ExecuteScalarAsync(cancellationToken) is true;
        }

        var parts = key.Split('/');
        if (parts is ["quarantine", var source, var name] && Guid.TryParse(source, out var sourceId) && Hash(name) is { } sha)
        {
            var levels = new HashSet<string>(StringComparer.Ordinal);
            await using (var read = new NpgsqlCommand(QuarantinedSql, connection, transaction) { Parameters = { Db.P(sourceId), Db.P(sha) } })
            await using (var reader = await read.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    levels.Add(reader.GetString(0));
                }
            }

            return await IsReadAsync(levels, key, LevelBlobKeys.LevelOf(name) ?? string.Empty, cancellationToken);
        }

        (string Sql, NpgsqlParameter[] Parameters)? check = parts switch
        {
            ["stages", var level, _, var output] when Hash(output) is { } cacheKey => (OutputSql, [Db.P(cacheKey), Db.P(level)]),
            ["parse", var level, var prefix, ..] when Hash(prefix) is { } cacheKey => (OutputSql, [Db.P(cacheKey), Db.P(level)]),
            _ => null,
        };
        if (check is not { } query)
        {
            return false;
        }

        await using var command = new NpgsqlCommand(query.Sql, connection, transaction);
        command.Parameters.AddRange(query.Parameters);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    /// <summary>Whether <paramref name="key"/>, the copy at <paramref name="level"/> (empty: the blob without one), is the one read at one of <paramref name="levels"/>.</summary>
    private async Task<bool> IsReadAsync(IReadOnlySet<string> levels, string key, string level, CancellationToken cancellationToken)
    {
        if (levels.Count == 0)
        {
            return false;
        }

        var plain = new BlobKey(level.Length == 0 ? key : key[..^(level.Length + 1)]);
        var stored = new HashSet<string>(StringComparer.Ordinal);
        foreach (var copy in Domain.Classification.All.Append(string.Empty))
        {
            if (await blobs.ExistsAsync(copy.Length == 0 ? plain : LevelBlobKeys.At(plain, copy), cancellationToken))
            {
                stored.Add(copy);
            }
        }

        return UploadUse.Reads(levels, stored, level);
    }

    /// <summary>The 32-byte hash a key segment starts with (<c>{hex}</c>, <c>{hex}.json.gz</c>, <c>{hex}.links.json.gz</c>), or null.</summary>
    internal static byte[]? Hash(string segment)
    {
        var dot = segment.IndexOf('.', StringComparison.Ordinal);
        var hex = dot < 0 ? segment : segment[..dot];
        if (hex.Length != 64)
        {
            return null;
        }

        try
        {
            return Convert.FromHexString(hex);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    [LoggerMessage(LogLevel.Information, "Tombstoned blob {Key} is referenced again; it is kept and its tombstone dropped")]
    private static partial void LogKept(ILogger logger, string key);

    [LoggerMessage(LogLevel.Error, "{Count} blobs under {Place} could not be purged; their tombstones stay and they are tried again tomorrow")]
    private static partial void LogNotPurged(ILogger logger, Exception exception, int count, string place);
}
