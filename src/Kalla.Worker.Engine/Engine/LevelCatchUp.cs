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
/// document, or the e-mail it is attached to, has the level and its processing ended for good there (<c>unsupported</c>,
/// <c>encrypted</c>, …);</item>
/// <item>no sync going on (one behind another run waits for it), and no such nightly sync in the last 12 hours.</item>
/// </list>
/// Part of the nightly <c>MaintenanceService</c> (the host's), after <see cref="LeftLevelSweep"/>.
/// </summary>
public sealed class LevelCatchUp(JobDatabase database, IJobQueue queue, TimeProvider time)
{
    private static readonly TimeSpan OncePerNight = TimeSpan.FromHours(12);

    /// <summary>
    /// What the upload source <c>s</c> has at another level: its live slots, and its documents that are there themselves. The levels are
    /// named, so that the index on a source's live documents by level answers. <c>ended</c>: an attachment whose e-mail has the level and
    /// ended for good there, so that nothing reads the attachment out of it again.
    /// </summary>
    internal const string Left = $"""
        (SELECT 'upload:' || u."Id"::text AS identity, u."Reason" AS reason, false AS ended FROM content."Uploads" u
         WHERE u."SourceId" = s."Id" AND u."DeletedAt" IS NULL AND u."Classification" <> s."Classification"
        UNION ALL
        SELECT d."CanonicalIdentity", NULL, {EndedAbove}
          FROM (VALUES ('public'), ('internal'), ('sensitive')) o(level)
          JOIN content."Documents" d ON d."SourceId" = s."Id" AND d."Classification" = o.level AND d."DeletedAt" IS NULL
          LEFT JOIN content."Documents" p ON p."Id" = d."ParentDocumentId"
          LEFT JOIN content."Documents" g ON g."Id" = p."ParentDocumentId"
         WHERE o.level <> s."Classification")
        """;

    /// <summary>Its documents at the level whose answering copy is not there yet; <c>ended</c> also when the document itself did.</summary>
    private const string Copies = $"""
        (SELECT d."CanonicalIdentity", NULL, coalesce(d."ParseOutcome", 'pending') NOT IN {Going} OR {EndedAbove}
          FROM content."Documents" d JOIN content."ChunkSets" c ON c."Id" = d."LiveChunkSetId"
          LEFT JOIN content."Documents" p ON p."Id" = d."ParentDocumentId"
          LEFT JOIN content."Documents" g ON g."Id" = p."ParentDocumentId"
         WHERE d."SourceId" = s."Id" AND d."Classification" = s."Classification" AND d."DeletedAt" IS NULL AND c."Classification" <> s."Classification")
        """;

    // Documents.ParseOutcome of a document that did not end at a stage (the drift sweep's rule).
    private const string Going = "('pending', 'success')";

    private const string EndedAbove = $"""
        (coalesce(p."Classification" = s."Classification" AND coalesce(p."ParseOutcome", 'pending') NOT IN {Going}, false)
                OR coalesce(g."Classification" = s."Classification" AND coalesce(g."ParseOutcome", 'pending') NOT IN {Going}, false))
        """;

    private const string UnreadableReasons = $"('{UploadConnector.BlobMissing}', '{UploadConnector.BlobDamaged}', '{UploadConnector.HashMismatch}', "
        + $"'{UploadConnector.TooLarge}', '{AttachmentIntake.Missing}', '{AttachmentIntake.HashMismatch}', '{AttachmentIntake.TooLarge}')";

    /// <summary>
    /// The last word on <c>l</c>, a row of <see cref="Left"/>, or on an e-mail it came with, in the source's last ended sync of all its
    /// files (<c>last</c>, <see cref="LastSync"/>), when it is that the bytes can't be read at any level.
    /// </summary>
    internal const string Unreadable = $"""
        LEFT JOIN LATERAL (
            SELECT w.* FROM (
                SELECT DISTINCT ON (i."Identity") i."Identity" AS identity, i."Reason" AS reason, i."DocumentId" AS document FROM content."RunItems" i
                 WHERE i."RunId" = last."Id" AND i."Outcome" <> 'superseded'
                   AND i."Identity" IN (l.identity, regexp_replace(l.identity, '#att/[0-9]+$', ''), split_part(l.identity, '#', 1))
                 ORDER BY i."Identity", i."CreatedAt" DESC, i."Id" DESC) w
             WHERE w.reason IN {UnreadableReasons} LIMIT 1) w ON true
        """;

    internal const string LastSync = """
        LEFT JOIN LATERAL (SELECT x."Id" FROM content."Runs" x WHERE x."SourceId" = s."Id" AND x."Kind" = 'sync' AND x."Trigger" <> 'upload' AND x."State" <> 'running'
                            ORDER BY x."StartedAt" DESC LIMIT 1) last ON true
        """;

    /// <summary>Whether <c>l</c> can be moved, as far as is known.</summary>
    internal const string Movable = $"""NOT l.ended AND w.reason IS NULL AND coalesce(l.reason, '') NOT IN {UnreadableReasons}""";

    private const string BehindSql = $"""
        SELECT s."Id", c."DepartmentId", s."Classification"
          FROM config."Sources" s
          JOIN config."Collections" c ON c."Id" = s."CollectionId"
          JOIN config."Pipelines" p ON p."Id" = s."PipelineId"
          {LastSync}
         WHERE s."Type" = 'upload' AND s."State" = 'active' AND s."DeletedAt" IS NULL AND c."DeletedAt" IS NULL AND p."PublishedVersionId" IS NOT NULL
           AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."SourceId" = s."Id" AND r."Kind" = 'sync'
                              AND (r."State" = 'running' OR (r."Trigger" = 'schedule' AND r."StartedAt" > $1)))
           AND EXISTS (SELECT 1 FROM ({Left} UNION ALL {Copies}) l {Unreadable} WHERE {Movable})
         ORDER BY s."Id"
        """;

    // One source's: the files that can be moved, by their slot's identity, and those that can't be read, as the last sync's report has them.
    private const string OfSql = $"""
        SELECT DISTINCT split_part(l.identity, '#', 1), NULL::uuid, NULL::text
          FROM config."Sources" s {LastSync} CROSS JOIN LATERAL ({Left} UNION ALL {Copies}) l {Unreadable} WHERE s."Id" = $1 AND {Movable}
        UNION ALL
        SELECT DISTINCT w.identity, w.document, w.reason
          FROM config."Sources" s {LastSync} CROSS JOIN LATERAL ({Left} UNION ALL {Copies}) l {Unreadable} WHERE s."Id" = $1 AND w.reason IS NOT NULL
        """;

    /// <summary>
    /// The files of <paramref name="sourceId"/> that have something to move, by their slot's identity, and what the last sync of all its
    /// files could not read.
    /// </summary>
    internal async Task<(IReadOnlySet<string> Movable, IReadOnlyList<UnreadableFile> Unreadable)> OfAsync(Guid sourceId, CancellationToken cancellationToken)
    {
        var movable = new HashSet<string>(StringComparer.Ordinal);
        var unreadable = new List<UnreadableFile>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OfSql, connection) { Parameters = { Db.P(sourceId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (Db.String(reader, 2) is { } reason)
            {
                unreadable.Add(new UnreadableFile(reader.GetString(0), Db.Nullable<Guid>(reader, 1), reason));
            }
            else
            {
                movable.Add(reader.GetString(0));
            }
        }

        return (movable, unreadable);
    }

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

/// <summary>A file whose bytes the store could not give when they were last asked for: its identity, its document and the reason.</summary>
internal sealed record UnreadableFile(string Identity, Guid? DocumentId, string Reason);
