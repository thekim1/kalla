using Npgsql;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>
/// The purge of quarantined files (data-model §8, §9; connectors design §11; #1636): every
/// <c>content."QuarantinedFiles"</c> row whose <c>PurgeAfter</c> has passed (<c>Settings.QuarantineRetentionDays</c> after its
/// detection) is deleted, in batches of 1,000. Its blob <c>quarantine/{sourceId}/{sha256}.{level}</c>, or the one without a level that a
/// file quarantined before the level was in the key has, is tombstoned
/// (<c>retention.quarantine</c>) when no other row has it (the same file found again in the source has a later date of its own),
/// so <see cref="BlobPurgeSweep"/> removes it after the blob purge delay and a restored backup still finds it. Part of the
/// nightly <c>MaintenanceService</c> (the host's), before the sweep.
/// </summary>
public sealed class QuarantinePurge(JobDatabase database, TimeProvider time)
{
    public const int BatchSize = 1000;

    /// <summary>The tombstone reason of a purged quarantined file's blob.</summary>
    public const string TombstoneReason = "retention.quarantine";

    // The statement's reads see the rows before its delete, so the batch's own rows are left out of the "other row" check: two
    // rows of one file purged together tombstone it. A tombstone the file already has (purged before, found again since) gets
    // the new date: with the old one the sweep of the same night would take the blob without its delay.
    private const string PurgeSql = """
        WITH gone AS (
            DELETE FROM content."QuarantinedFiles" WHERE "Id" IN (
                SELECT "Id" FROM content."QuarantinedFiles"
                 WHERE "PurgeAfter" <= $1
                 ORDER BY "PurgeAfter"
                 LIMIT $2
                 FOR UPDATE SKIP LOCKED)
            RETURNING "Id", "SourceId", "Sha256", "Classification"),
        tombstoned AS (
            INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason")
            SELECT DISTINCT 'quarantine/' || g."SourceId"::text || '/' || encode(g."Sha256", 'hex') || s.suffix, $1, $3
              FROM gone g CROSS JOIN LATERAL (VALUES (''), ('.' || g."Classification")) AS s(suffix)
             WHERE NOT EXISTS (SELECT 1 FROM content."QuarantinedFiles" q
                                WHERE q."SourceId" = g."SourceId" AND q."Sha256" = g."Sha256" AND q."Classification" = g."Classification"
                                  AND NOT EXISTS (SELECT 1 FROM gone x WHERE x."Id" = q."Id"))
            ON CONFLICT ("Key") DO UPDATE SET "DeletedAt" = EXCLUDED."DeletedAt", "Reason" = EXCLUDED."Reason")
        SELECT count(*)::int FROM gone
        """;

    /// <summary>Purges every due file, batch by batch; the number of rows removed.</summary>
    public async Task<long> RunAsync(CancellationToken cancellationToken)
    {
        long purged = 0;
        while (true)
        {
            await using var connection = await database.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(PurgeSql, connection)
            {
                Parameters = { Db.P(time.GetUtcNow().ToUniversalTime()), Db.P(BatchSize), Db.P(TombstoneReason) },
            };
            var batch = (int)(await command.ExecuteScalarAsync(cancellationToken) ?? 0);
            purged += batch;
            if (batch < BatchSize)
            {
                return purged;
            }
        }
    }
}
