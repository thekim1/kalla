using System.Globalization;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Processing;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>
/// An e-mail's attachments as child documents, written in the e-mail's fenced document-stage commit (connectors design §10
/// step 2), so a superseded execution never creates children:
/// <list type="bullet">
/// <item>each attachment with bytes is upserted as a <c>Documents</c> row of kind <c>attachment</c>
/// (<c>&lt;parent identity&gt;#att/&lt;ordinal&gt;</c>, the parent's source, level and part of the raw content, <c>ParentDocumentId</c>,
/// <c>AttachmentOrdinal</c>, <c>Depth</c> = the parent's + 1, the sanitised name as <c>DisplayName</c>) and gets one
/// <c>fetch</c> job when it is new, its bytes changed, it was deleted or it, its answering copy or an attachment of its own is not at the e-mail's level yet (§15); an unchanged child gets an <c>unchanged</c> run item;</item>
/// <item>children whose ordinal is gone (or now has no bytes) are soft-deleted with theirs, chunks included;</item>
/// <item>past depth 2 (the e-mail, an e-mail attached to it, and that one's attachments) no document is made: each
/// attachment is a run item <c>skipped</c> <c>attachment.depth</c>; a reference is <c>skipped</c> <c>attachment.reference</c>,
/// one past the parser's embedded-message limit <c>skipped</c> <c>attachment.limit</c>.</item>
/// </list>
/// A child's content hash is left as it was: the child's own <c>fetch</c> sets it, so its pipeline runs as new content.
/// </summary>
internal static class AttachmentChildren
{
    public const short MaxDepth = 2;
    public const string DepthReason = "attachment.depth";
    public const string ReferenceReason = "attachment.reference";
    public const string LimitReason = "attachment.limit";
    public const string RemovedReason = "attachment.removed";

    private const string DepthSql = """SELECT "Depth" FROM content."Documents" WHERE "Id" = $1""";

    // A revived child (soft-deleted before) is fetched again; its row comes back with the fetch's upsert.
    private const string UpsertSql = """
        INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion",
                                        "DisplayName", "ParentDocumentId", "AttachmentOrdinal", "Depth", "LastRunId", "FirstSeenAt", "LastSeenAt", "Partitioned")
        VALUES ($1, $2, $3, 'attachment', $4, $5, 1, $6, $7, $8, $9, $10, $11, $11, $12)
        ON CONFLICT ("SourceId", "IdentityKind", "IdentityHash") DO UPDATE
           SET "DisplayName" = EXCLUDED."DisplayName", "LastRunId" = EXCLUDED."LastRunId", "LastSeenAt" = EXCLUDED."LastSeenAt",
               "Classification" = CASE WHEN content."Documents"."ContentHash" IS NULL THEN EXCLUDED."Classification" ELSE content."Documents"."Classification" END,
               "Partitioned" = CASE WHEN content."Documents"."ContentHash" IS NULL THEN EXCLUDED."Partitioned" ELSE content."Documents"."Partitioned" END
        RETURNING "Id", "ContentHash", "DeletedAt" IS NOT NULL
        """;

    private const string BehindSql = $"SELECT EXISTS ({SourceLevels.BehindTree})";

    // The other levels the source has had runs at, and whether as a closed one: an earlier parse of the e-mail may have stored its parts there.
    // A closed source's runs say so where they keep its level (SourceContext.Place); a run that kept none is left out for it.
    private const string EarlierPlacesSql = $"""
        SELECT DISTINCT r."Classification", s."Closed" AND r."SettingsHashes" ->> 'level' = r."Classification" || '{SourceContext.ClosedPlace}'
          FROM content."Runs" r JOIN config."Sources" s ON s."Id" = r."SourceId"
         WHERE r."SourceId" = $1 AND (NOT s."Closed" OR r."SettingsHashes" ->> 'level' <> '')
        """;

    private const string GoneSql = """
        SELECT "Id", "CanonicalIdentity" FROM content."Documents"
         WHERE "ParentDocumentId" = $1 AND "DeletedAt" IS NULL AND NOT ("AttachmentOrdinal" = ANY($2))
        """;

    // The documents and every descendant (an attached e-mail's children), for a soft delete that follows the parent.
    private const string SoftDeleteChunksSql = """
        WITH RECURSIVE tree AS (
            SELECT unnest($1::uuid[]) AS "Id"
            UNION
            SELECT d."Id" FROM content."Documents" d JOIN tree t ON d."ParentDocumentId" = t."Id")
        UPDATE content."Chunks" SET "DeletedAt" = $2
         WHERE "ChunkSetId" IN (SELECT "LiveChunkSetId" FROM content."Documents" WHERE "Id" IN (SELECT "Id" FROM tree) AND "DeletedAt" IS NULL)
           AND "DeletedAt" IS NULL
        """;

    private const string SoftDeleteSql = """
        WITH RECURSIVE tree AS (
            SELECT unnest($1::uuid[]) AS "Id"
            UNION
            SELECT d."Id" FROM content."Documents" d JOIN tree t ON d."ParentDocumentId" = t."Id")
        UPDATE content."Documents" SET "DeletedAt" = $2, "PurgeAfter" = $3 WHERE "Id" IN (SELECT "Id" FROM tree) AND "DeletedAt" IS NULL
        """;

    public static async Task WriteAsync(EngineCommit commit, IJobQueue queue, SourceContext source, Guid runId, Guid pipelineVersionId, DocumentRow parent,
        IReadOnlyList<DocAttachment> attachments, DateTimeOffset now, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(commit);
        ArgumentNullException.ThrowIfNull(parent);
        ArgumentNullException.ThrowIfNull(attachments);
        short depth;
        await using (var read = new NpgsqlCommand(DepthSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(parent.Id) } })
        {
            depth = (short)(await read.ExecuteScalarAsync(cancellationToken) ?? (short)0);
        }

        var childDepth = (short)(depth + 1);
        var kept = new List<short>();
        var jobs = new List<JobRequest>();
        foreach (var attachment in attachments)
        {
            var identity = Identity(parent.CanonicalIdentity, attachment.Ordinal);
            var skipped = childDepth > MaxDepth ? DepthReason
                : attachment.Skipped switch
                {
                    null when attachment.Sha256 is not null => null,
                    "limit" => LimitReason,
                    _ => ReferenceReason,
                };
            if (skipped is not null)
            {
                await commit.AddRunItemAsync(new RunItemRow(runId, parent.Classification, null, identity, Outcome.Skipped)
                {
                    Reason = skipped,
                    PipelineVersionId = pipelineVersionId,
                }, cancellationToken);
                continue;
            }

            var ordinal = (short)attachment.Ordinal;
            kept.Add(ordinal);
            Guid id;
            byte[]? contentHash;
            bool deleted;
            await using (var upsert = new NpgsqlCommand(UpsertSql, commit.Connection, commit.Transaction)
            {
                Parameters =
                {
                    Db.P(Guid.CreateVersion7()), Db.P(parent.SourceId), Db.P(parent.Classification), Db.P(identity), Db.P(EngineText.IdentityHash(identity)),
                    Db.P(EngineText.Cut(attachment.Name, 500)), Db.P(parent.Id), Db.P(ordinal), Db.P(childDepth), Db.P(runId), Db.P(now.ToUniversalTime()),
                    Db.P(parent.Partitioned),
                },
            })
            await using (var reader = await upsert.ExecuteReaderAsync(cancellationToken))
            {
                await reader.ReadAsync(cancellationToken);
                id = reader.GetGuid(0);
                contentHash = reader.IsDBNull(1) ? null : (byte[])reader.GetValue(1);
                deleted = reader.GetBoolean(2);
            }

            bool behind;
            await using (var ask = new NpgsqlCommand(BehindSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(id), Db.P(parent.Classification), Db.P(parent.Partitioned) } })
            {
                behind = await ask.ExecuteScalarAsync(cancellationToken) is true;
            }

            var sha = Convert.FromHexString(attachment.Sha256!);
            if (contentHash is null || deleted || !contentHash.AsSpan().SequenceEqual(sha) || behind)
            {
                jobs.Add(SyncJobs.FetchAttachment(source, runId, new AttachmentFetch
                {
                    DocumentId = id,
                    Sha256 = attachment.Sha256!,
                    Name = attachment.Name,
                    MediaTypeDeclared = attachment.MediaTypeDeclared,
                }));
            }
            else
            {
                await commit.AddRunItemAsync(new RunItemRow(runId, parent.Classification, id, identity, Outcome.Unchanged)
                {
                    PipelineVersionId = pipelineVersionId,
                    ContentHash = contentHash,
                }, cancellationToken);
            }
        }

        var gone = new List<(Guid Id, string Identity)>();
        await using (var select = new NpgsqlCommand(GoneSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(parent.Id), Db.P(kept.ToArray()) } })
        await using (var reader = await select.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                gone.Add((reader.GetGuid(0), reader.GetString(1)));
            }
        }

        if (gone.Count > 0)
        {
            await SoftDeleteAsync(commit.Connection, commit.Transaction, [.. gone.Select(g => g.Id)], now, cancellationToken);
            foreach (var (id, identity) in gone)
            {
                await commit.AddRunItemAsync(new RunItemRow(runId, parent.Classification, id, identity, Outcome.Deleted)
                {
                    Reason = RemovedReason,
                    PipelineVersionId = pipelineVersionId,
                }, cancellationToken);
            }
        }

        if (jobs.Count > 0)
        {
            await commit.EnqueueAsync(queue, jobs, cancellationToken);
        }

        await LeavePartsAsync(commit, parent, attachments, now, cancellationToken);
    }

    /// <summary>
    /// The parts of the e-mail at the levels its source had before, and in the shared part when the source was marked closed since (engine design
    /// §15): stored again where the e-mail is by the parse that has just ended, and tombstoned there, also those that never became documents.
    /// </summary>
    private static async Task LeavePartsAsync(EngineCommit commit, DocumentRow parent, IReadOnlyList<DocAttachment> attachments, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        string[] parts = [.. attachments.Where(a => a.Sha256 is not null).Select(a => a.Sha256!)];
        if (parts.Length == 0)
        {
            return;
        }

        var places = new List<RawPlace>();
        await using (var read = new NpgsqlCommand(EarlierPlacesSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(parent.SourceId) } })
        await using (var reader = await read.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                places.Add(new RawPlace(reader.GetString(0), reader.GetBoolean(1) ? parent.SourceId : null));
            }
        }

        places.Remove(parent.Raw);

        await SourceLevels.TombstoneAsync(commit.Connection, commit.Transaction, [.. places.SelectMany(l => parts.Select(p => l.Content(p).Value))],
            SourceLevels.Reclassified, now, cancellationToken);
    }

    /// <summary>Soft-deletes <paramref name="documentIds"/> and every descendant, their live sets' chunks with them (§10: deletion follows the parent).</summary>
    public static async Task<int> SoftDeleteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, Guid[] documentIds, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var at = now.ToUniversalTime();
        await using (var chunks = new NpgsqlCommand(SoftDeleteChunksSql, connection, transaction) { Parameters = { Db.P(documentIds), Db.P(at) } })
        {
            await chunks.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var documents = new NpgsqlCommand(SoftDeleteSql, connection, transaction)
        {
            Parameters = { Db.P(documentIds), Db.P(at), Db.P((now + DocumentLifecycle.Grace).ToUniversalTime()) },
        };
        return await documents.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>How deep in e-mails the document of <paramref name="identity"/> lies: 0 for an uploaded or crawled one.</summary>
    public static int DepthOf(string identity) => identity.Split("#att/").Length - 1;

    public static string Identity(string parentIdentity, int ordinal) =>
        string.Create(CultureInfo.InvariantCulture, $"{parentIdentity}#att/{ordinal}");
}
