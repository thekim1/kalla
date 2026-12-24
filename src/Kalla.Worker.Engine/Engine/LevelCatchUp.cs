using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Connectors.Uploads;

namespace Kalla.Worker.Engine;

/// <summary>
/// The nightly sync of an upload source that has something its level has not reached (engine design §15). A website and an address list
/// meet such a document in their scheduled sync; an upload source has no schedule, so a file whose processing failed when the level
/// changed, in the embedding or for the budget, would stay where it was until the next change. One sync (trigger <c>schedule</c>,
/// without an occurrence) for each active upload source with
/// <list type="bullet">
/// <item>a slot, or a document of a file or of an e-mail's attachment, at another level, or a document whose answering copy is;</item>
/// <item>that can be moved: not when the source's last sync of all its files could not read the file at any level, and not when the
/// document itself has the level and its processing ended for good there (<c>unsupported</c>, <c>encrypted</c>, …);</item>
/// <item>no run going on, and no such nightly sync in the last 12 hours.</item>
/// </list>
/// Part of the nightly <c>MaintenanceService</c> (the host's), after <see cref="LeftLevelSweep"/>.
/// </summary>
public sealed class LevelCatchUp(JobDatabase database, IJobQueue queue, TimeProvider time)
{
    private static readonly TimeSpan OncePerNight = TimeSpan.FromHours(12);

    /// <summary>
    /// What the upload source <c>s</c> has at another level: its live slots, and its documents that are there themselves. The levels are
    /// named, so that the index on a source's live documents by level answers.
    /// </summary>
    internal const string Left = """
        (SELECT 'upload:' || u."Id"::text AS identity, u."Reason" AS reason, NULL AS ended FROM content."Uploads" u
         WHERE u."SourceId" = s."Id" AND u."DeletedAt" IS NULL AND u."Classification" <> s."Classification"
        UNION ALL
        SELECT d."CanonicalIdentity", NULL, NULL
          FROM (VALUES ('public'), ('internal'), ('sensitive')) o(level)
          JOIN content."Documents" d ON d."SourceId" = s."Id" AND d."Classification" = o.level AND d."DeletedAt" IS NULL
         WHERE o.level <> s."Classification")
        """;

    /// <summary>Its documents at the level whose answering copy is not there yet.</summary>
    private const string Copies = """
        (SELECT d."CanonicalIdentity", NULL, d."ParseOutcome"
          FROM content."Documents" d JOIN content."ChunkSets" c ON c."Id" = d."LiveChunkSetId"
         WHERE d."SourceId" = s."Id" AND d."Classification" = s."Classification" AND d."DeletedAt" IS NULL AND c."Classification" <> s."Classification")
        """;

    private const string UnreadableReasons =
        $"('{UploadConnector.BlobMissing}', '{UploadConnector.BlobDamaged}', '{UploadConnector.HashMismatch}', '{UploadConnector.TooLarge}')";

    /// <summary>
    /// Whether <c>l</c>, a row of <see cref="Left"/>, can be moved, as far as is known: the slot does not say that its bytes can't be
    /// read, nor does the last word on the file, or on the e-mail an attachment came with, in the source's last sync of all its files.
    /// </summary>
    internal const string Movable = $"""
        coalesce(l.ended, 'pending') IN ('pending', 'success') AND coalesce(l.reason, '') NOT IN {UnreadableReasons}
          AND NOT EXISTS (
            SELECT 1 FROM (
                SELECT DISTINCT ON (i."Identity") i."Reason" FROM content."RunItems" i
                 WHERE i."RunId" = (SELECT x."Id" FROM content."Runs" x WHERE x."SourceId" = s."Id" AND x."Kind" = 'sync' AND x."Trigger" <> 'upload'
                                     ORDER BY x."StartedAt" DESC LIMIT 1)
                   AND i."Identity" IN (l.identity, split_part(l.identity, '#', 1)) AND i."Outcome" <> 'superseded'
                 ORDER BY i."Identity", i."CreatedAt" DESC, i."Id" DESC) last
             WHERE last."Reason" IN {UnreadableReasons})
        """;

    private const string BehindSql = $"""
        SELECT s."Id", c."DepartmentId", s."Classification"
          FROM config."Sources" s
          JOIN config."Collections" c ON c."Id" = s."CollectionId"
          JOIN config."Pipelines" p ON p."Id" = s."PipelineId"
         WHERE s."Type" = 'upload' AND s."State" = 'active' AND s."DeletedAt" IS NULL AND c."DeletedAt" IS NULL AND p."PublishedVersionId" IS NOT NULL
           AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."SourceId" = s."Id"
                              AND (r."State" = 'running' OR (r."Kind" = 'sync' AND r."Trigger" = 'schedule' AND r."StartedAt" > $1)))
           AND EXISTS (SELECT 1 FROM ({Left} UNION ALL {Copies}) l WHERE {Movable})
         ORDER BY s."Id"
        """;

    /// <summary>Queues the syncs (dedup <c>sync:{sourceId}</c>); returns how many.</summary>
    public async Task<int> RunAsync(CancellationToken cancellationToken)
    {
        var jobs = new List<JobRequest>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(BehindSql, connection) { Parameters = { Db.P(Db.Utc(time.GetUtcNow() - OncePerNight)) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var sourceId = reader.GetGuid(0);
                var payload = new SyncPayload { SourceId = sourceId, Kind = SyncKind.Sync, Trigger = RunTrigger.Schedule };
                jobs.Add(new JobRequest(JobClasses.Sync, Db.Nullable<Guid>(reader, 1), reader.GetString(2), ContractJson.Serialize(payload))
                {
                    DedupKey = JobDedupKeys.Sync(sourceId),
                });
            }
        }

        return jobs.Count == 0 ? 0 : (await queue.EnqueueAsync(jobs, null, cancellationToken)).Count;
    }
}
