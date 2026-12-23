using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>What one purge sweep did.</summary>
/// <param name="Purged">Blobs deleted from the store, their tombstones removed.</param>
/// <param name="Kept">Tombstones dropped without a purge because the key is referenced again.</param>
public sealed record PurgeResult(long Purged, long Kept);

/// <summary>
/// The blob-tombstone purge (data-model §8, §9; issue #34): tombstones older than <c>Settings.BlobPurgeDelayDays</c> (35),
/// oldest first, 1,000 per transaction under an advisory lock, so every restore point within the backup retention still
/// finds its blobs. A tombstoned key that a row references again (the same content fetched or uploaded since, a cache row
/// re-created) is <b>never purged</b>: its tombstone is dropped. Otherwise the blob is deleted (idempotent) and then its row.
/// The reference checks by area: <c>raw/</c> a document of that level and content hash (soft-deleted ones count: they may be
/// revived), <c>stages/</c> and <c>parse/</c> the <c>NodeOutputs</c> row of the cache key at that level (a parse output's key is a
/// prefix: its ranges go with it), <c>uploads/</c> the live slot, or a document of it, with that hash, <c>quarantine/</c> its
/// <c>QuarantinedFiles</c> row. For the last two a copy that names a level (<see cref="LevelBlobKeys"/>) is used while its slot,
/// document or row has that level, and the blob without one while one of them has a level no copy is stored at.
/// </summary>
public sealed partial class BlobPurgeSweep(JobDatabase database, IBlobStore blobs, EngineSettings settings, ILogger<BlobPurgeSweep> logger)
{
    public const int BatchSize = 1000;

    private const long LockKey = 0x5241_4731_0003;

    private const string BatchSql = """
        SELECT "Key" FROM content."BlobTombstones" WHERE "DeletedAt" < now() - make_interval(days => $1)
        ORDER BY "DeletedAt" LIMIT $2 FOR UPDATE SKIP LOCKED
        """;

    private const string DeleteRowsSql = """DELETE FROM content."BlobTombstones" WHERE "Key" = ANY($1)""";

    public async Task<PurgeResult> RunAsync(CancellationToken cancellationToken)
    {
        var days = (await settings.GetAsync(cancellationToken)).BlobPurgeDelayDays;
        long purged = 0, kept = 0;
        while (true)
        {
            await using var connection = await database.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock($1)", connection, transaction) { Parameters = { Db.P(LockKey) } })
            {
                if (await lockCommand.ExecuteScalarAsync(cancellationToken) is not true)
                {
                    return new PurgeResult(purged, kept);
                }
            }

            var keys = new List<string>();
            await using (var batch = new NpgsqlCommand(BatchSql, connection, transaction) { Parameters = { Db.P(days), Db.P(BatchSize) } })
            await using (var reader = await batch.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    keys.Add(reader.GetString(0));
                }
            }

            foreach (var key in keys)
            {
                if (await ReferencedAsync(connection, transaction, key, cancellationToken))
                {
                    kept++;
                    LogKept(logger, key);
                }
                else
                {
                    if (BlobKey.TryCreate(key, out var blob) && blob.IsBlob)
                    {
                        await DeleteAsync(blob, cancellationToken);
                    }

                    purged++;
                }
            }

            await using (var delete = new NpgsqlCommand(DeleteRowsSql, connection, transaction) { Parameters = { Db.P(keys.ToArray()) } })
            {
                await delete.ExecuteNonQueryAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            if (keys.Count < BatchSize)
            {
                return new PurgeResult(purged, kept);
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
        var parts = key.Split('/');
        (string Sql, NpgsqlParameter[] Parameters)? check = parts switch
        {
            ["raw", var level, var file] when Hash(file) is { } hash =>
                ("""SELECT EXISTS (SELECT 1 FROM content."Documents" WHERE "Classification" = $1 AND "ContentHash" = $2)""", [Db.P(level), Db.P(hash)]),
            ["stages", var level, _, var file] when Hash(file) is { } cacheKey =>
                ("""SELECT EXISTS (SELECT 1 FROM content."NodeOutputs" WHERE "CacheKey" = $1 AND "Classification" = $2)""", [Db.P(cacheKey), Db.P(level)]),
            ["parse", var level, var prefix, ..] when Hash(prefix) is { } cacheKey =>
                ("""SELECT EXISTS (SELECT 1 FROM content."NodeOutputs" WHERE "CacheKey" = $1 AND "Classification" = $2)""", [Db.P(cacheKey), Db.P(level)]),
            _ => null,
        };
        (string Sql, NpgsqlParameter[] Parameters)? levels = parts switch
        {
            // The identity's hash is its document's index; an upload's identity is upload:{slot}.
            ["uploads", var source, var slot, var file] when Guid.TryParse(source, out var sourceId) && Guid.TryParse(slot, out var slotId) && Hash(file) is { } sha =>
                ("""
                    SELECT "Classification" FROM content."Uploads" WHERE "Id" = $1 AND "SourceId" = $2 AND "Sha256" = $3 AND "DeletedAt" IS NULL
                    UNION
                    SELECT "Classification" FROM content."Documents"
                     WHERE "SourceId" = $2 AND "IdentityKind" = 'upload' AND "IdentityHash" = $4 AND "ContentHash" = $3
                    """, [Db.P(slotId), Db.P(sourceId), Db.P(sha), Db.P(EngineText.IdentityHash($"upload:{slotId:D}"))]),
            ["quarantine", var source, var file] when Guid.TryParse(source, out var sourceId) && Hash(file) is { } sha =>
                ("""SELECT DISTINCT "Classification" FROM content."QuarantinedFiles" WHERE "SourceId" = $1 AND "Sha256" = $2""", [Db.P(sourceId), Db.P(sha)]),
            _ => null,
        };
        if (levels is { } used)
        {
            var found = new List<string>();
            await using (var read = new NpgsqlCommand(used.Sql, connection, transaction))
            {
                read.Parameters.AddRange(used.Parameters);
                await using var reader = await read.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    found.Add(reader.GetString(0));
                }
            }

            if (LevelBlobKeys.LevelOf(parts[^1]) is { } named)
            {
                return found.Contains(named);
            }

            foreach (var level in found)
            {
                if (!await blobs.ExistsAsync(LevelBlobKeys.At(new BlobKey(key), level), cancellationToken))
                {
                    return true;
                }
            }

            return false;
        }

        if (check is not { } query)
        {
            return false;
        }

        await using var command = new NpgsqlCommand(query.Sql, connection, transaction);
        command.Parameters.AddRange(query.Parameters);
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    /// <summary>The 32-byte hash a key segment starts with (<c>{hex}</c>, <c>{hex}.json.gz</c>, <c>{hex}.links.json.gz</c>), or null.</summary>
    private static byte[]? Hash(string segment)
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
}
