using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Jobs;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>
/// The engine's part of an <c>upload</c> source (connectors design §9): the commit's <c>sync</c> plans the batch (slots
/// written, skips as run items, one <c>fetch</c> job per changed slot, dedup <c>fetch:{sourceId}:upload:{uploadId}</c>);
/// the <c>fetch</c> job scans and sniffs the slot's blob, which is the document's raw content, and marks a clean file
/// <c>clean</c> with its <c>ScannedAt</c> before its processing, or <c>unscanned</c> without one when the scan is off
/// (<c>ClamAv:Mode = off</c>). The slot's final state follows the run item that ends the processing of its bytes
/// (<see cref="EngineCommit.AddRunItemAsync"/>: <c>indexed</c>, <c>refused</c> or <c>malware</c>, carried by
/// <see cref="FetchCase.ContentHash"/> at the fetch). Deleted slots become <c>upload.deleted</c> candidates in the reconcile phase.
/// A sync without a batch brings the slots over that are not at the source's level yet (engine design §15), or whose processing a
/// change of the level cut short: their files are written again at the level and processed from <c>detect</c>. The change starts one
/// (<see cref="SettingsEffects"/>), and the nightly maintenance one for what it left (<see cref="LevelCatchUp"/>).
/// </summary>
internal sealed class UploadSource(
    UploadConnector connector,
    IUploadSlotReader slots,
    IUploadSlotWriter writer,
    RunStore runs,
    DocumentStore documents,
    DocumentIngest ingest,
    IBlobStore blobs,
    IJobQueue queue,
    JobDatabase database,
    TimeProvider time)
{
    // The slots with a document at another level than the source's, or whose answering copy is: the file's own, or an attachment of the
    // e-mail in it.
    private const string BehindSql = """
        SELECT d."CanonicalIdentity" FROM content."Documents" d
         WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL AND d."CanonicalIdentity" LIKE 'upload:%'
           AND (d."Classification" <> $2 OR EXISTS (SELECT 1 FROM content."ChunkSets" s WHERE s."Id" = d."LiveChunkSetId" AND s."Classification" <> $2))
        """;

    // As BehindSql, of one document and its attachments; and the content of its answering copy.
    private const string DocumentBehindSql = """
        SELECT EXISTS (SELECT 1 FROM content."Documents" d LEFT JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId"
                        WHERE (d."Id" = $1 OR d."ParentDocumentId" = $1) AND d."DeletedAt" IS NULL AND (d."Classification" <> $2 OR s."Classification" <> $2)),
               (SELECT s."ContentHash" FROM content."Documents" d JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" WHERE d."Id" = $1)
        """;

    // A document that never got a copy that answers, of bytes that are none: there is nothing of it to store again.
    private const string EmptyDocumentSql = """
        UPDATE content."Documents" SET "Classification" = $2 WHERE "Id" = $1 AND "LiveChunkSetId" IS NULL AND "Classification" <> $2
        """;

    private const string LevelSql = """UPDATE content."Uploads" SET "Classification" = $2 WHERE "Id" = $1 AND "Sha256" = $3 AND "Classification" <> $2""";

    private const string DeletedLevelSql = """
        UPDATE content."Uploads" SET "Classification" = $2 WHERE "SourceId" = $1 AND "DeletedAt" IS NOT NULL AND "Classification" <> $2
        """;

    private static readonly UploadState[] Unfinished = [UploadState.Received, UploadState.Clean, UploadState.Unscanned];

    public async Task<JobResult> ListAsync(SourceContext source, RunRow run, SyncPayload payload, CancellationToken cancellationToken)
    {
        if (payload.BatchId is null)
        {
            return await ListBehindAsync(source, run, cancellationToken);
        }

        var context = new ListingContext(source.SourceId, source.Classification, run.Id, source.Settings) { BatchId = payload.BatchId };
        var plan = await connector.PlanAsync(context, cancellationToken);
        await using (var commit = await EngineCommit.BeginAsync(database, cancellationToken))
        {
            if (plan is null)
            {
                await commit.AddRunItemAsync(new RunItemRow(run.Id, source.Classification, null, payload.BatchId?.ToString("D") ?? "batch", Outcome.Failed)
                {
                    Reason = UploadConnector.ManifestMissing,
                }, cancellationToken);
            }
            else
            {
                foreach (var skip in plan.Skipped)
                {
                    await commit.AddRunItemAsync(new RunItemRow(run.Id, source.Classification, null, UploadConnector.IdentityOf(skip.UploadId), Outcome.Skipped)
                    {
                        Reason = skip.Reason,
                    }, cancellationToken);
                }
            }

            await commit.CommitAsync(cancellationToken);
        }

        if (plan is not null)
        {
            await writer.WriteAsync(plan.Writes, cancellationToken);
            var jobs = plan.Fetches.Select(f => f.Hints.Upload!.UploadId).Distinct().Select(id => SyncJobs.FetchUpload(source, run.Id, id)).ToList();
            if (jobs.Count > 0)
            {
                await queue.EnqueueAsync(jobs, null, cancellationToken);
            }
        }

        await runs.SetPhaseAsync(run.Id, RunPhases.Fetch, null, cancellationToken);
        return new JobResult.Success();
    }

    /// <summary>
    /// A sync without a batch: one <c>fetch</c> job for each live slot that is not at the source's level, or not processed to its end.
    /// What the store has of the source and no live slot holds, an earlier version of a file or a deleted one, is tombstoned: it was
    /// stored at a level the source may have left. A file restored meanwhile is there for longer than it can be restored.
    /// </summary>
    private async Task<JobResult> ListBehindAsync(SourceContext source, RunRow run, CancellationToken cancellationToken)
    {
        var all = await slots.ListAsync(source.SourceId, cancellationToken);
        var behind = new HashSet<string>(StringComparer.Ordinal);
        await using (var connection = await database.OpenAsync(cancellationToken))
        {
            await using (var command = new NpgsqlCommand(BehindSql, connection) { Parameters = { Db.P(source.SourceId), Db.P(source.Classification) } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    behind.Add(reader.GetString(0).Split('#')[0]);
                }
            }

            await using var deleted = new NpgsqlCommand(DeletedLevelSql, connection) { Parameters = { Db.P(source.SourceId), Db.P(source.Classification) } };
            await deleted.ExecuteNonQueryAsync(cancellationToken);
        }

        var jobs = all.Where(s => s.DeletedAt is null && (s.Classification != source.Classification || Unfinished.Contains(s.State) || behind.Contains(s.Identity)))
            .Select(s => SyncJobs.FetchUpload(source, run.Id, s.Id)).ToList();
        if (jobs.Count > 0)
        {
            await queue.EnqueueAsync(jobs, null, cancellationToken);
        }

        await LeaveUnheldAsync(source, all, cancellationToken);
        await runs.SetPhaseAsync(run.Id, RunPhases.Fetch, null, cancellationToken);
        return new JobResult.Success();
    }

    private async Task LeaveUnheldAsync(SourceContext source, IReadOnlyList<UploadSlot> all, CancellationToken cancellationToken)
    {
        var held = all.Where(s => s.DeletedAt is null).Select(s => $"{s.Id:D}/{s.Sha256}").ToHashSet(StringComparer.Ordinal);
        var left = new List<string>();
        await foreach (var blob in blobs.ListAsync(new BlobKey($"uploads/{source.SourceId:D}"), cancellationToken))
        {
            if (blob.Key.Value.Split('/') is [_, _, var slot and not "batches", var file] && !held.Contains($"{slot}/{file.Split('.')[0]}"))
            {
                left.Add(blob.Key.Value);
            }
        }

        await SourceLevels.TombstoneAsync(database, left, SourceLevels.Reclassified, time.GetUtcNow(), cancellationToken);
    }

    /// <summary>
    /// A slot's file. One that is not at the source's level yet (engine design §15), or whose document is not, moves whatever comes of it:
    /// its bytes are stored at the level when they can be read, a refused and an infected file's too. The level changes how a file is stored
    /// and not what it is: bytes that passed the scan, or that already answer, are not scanned again, and a known finding stands without a new
    /// one. When the slot's own bytes don't become a document, the document is brought over with the earlier version of the file it has.
    /// </summary>
    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job, CancellationToken cancellationToken)
    {
        var slot = (await slots.ListAsync(source.SourceId, cancellationToken)).FirstOrDefault(s => s.Id == payload.UploadId);
        if (slot is null || slot.DeletedAt is not null)
        {
            return new JobResult.Success();
        }

        var known = await documents.FindAsync(source.SourceId, IdentityKinds.Upload, slot.Identity, cancellationToken) is { DeletedAt: null, ContentHash: not null } live
            ? live
            : null;
        var (documentBehind, answering) = known is null ? (false, null) : await DocumentBehindAsync(known.Id, source.Classification, cancellationToken);
        var moves = documentBehind || slot.Classification != source.Classification;
        var ownBytes = known is not null && Convert.ToHexStringLower(known.ContentHash!) == slot.Sha256;
        var hint = new UploadHint(slot.Id, slot.Sha256, slot.FileName, slot.DeclaredMediaType);

        var finding = moves && slot.State == UploadState.Malware;
        var passed = moves && ownBytes && known!.MediaType is not null && (slot.State == UploadState.Indexed || slot.ScannedAt is not null);
        FetchOutcome outcome;
        if (finding || passed)
        {
            outcome = await connector.StoreAsync(source.SourceId, hint, source.Classification, known?.MediaType, cancellationToken);
        }
        else
        {
            outcome = await connector.FetchAsync(new FetchContext(source.SourceId, source.Classification, run.Id, source.Settings, false),
                new WorkItem(IdentityKind.Upload, slot.Identity, null, 0, new WorkHints(Upload: hint)), cancellationToken);
        }

        var ends = finding || outcome is not FetchOutcome.Content;

        // A file that is refused, infected or waits for its scan was read too, and so it is stored at the level (none that can't be read).
        var stored = outcome is FetchOutcome.Content ? outcome
            : await connector.StoreAsync(source.SourceId, hint, source.Classification, null, cancellationToken);
        if (stored is FetchOutcome.Content { Raw.Key: var key })
        {
            await AtLevelAsync(source, slot, key, ends && ownBytes ? known!.Id : null, cancellationToken);
        }

        if (!finding && !passed && outcome is FetchOutcome.Content { Facts.ScannedAt: var scannedAt })
        {
            await writer.SetStateAsync(slot.Id, slot.Sha256, scannedAt is null ? UploadState.Unscanned : UploadState.Clean, scannedAt, null, null, null,
                cancellationToken);
        }

        // The version the document has, or answers with, when it isn't the slot's.
        var version = !documentBehind || !ends ? null : ownBytes ? answering : known!.ContentHash;
        var earlier = version is not null && Convert.ToHexStringLower(version) != slot.Sha256 ? version : null;
        var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Upload, slot.Identity, null)
        {
            DisplayName = slot.FileName,
            ContentHash = Convert.FromHexString(slot.Sha256),
            CompletesJob = earlier is null,
        };
        var result = finding && outcome is FetchOutcome.Content
            ? await ingest.TerminalAsync(fetch, known, Outcome.Malware, slot.Reason, null, cancellationToken)
            : await ingest.HandleAsync(fetch, outcome, cancellationToken);
        return earlier is null || result is JobResult.TransientError
            ? result
            : await EarlierVersionAsync(fetch with { DisplayName = null, ContentHash = earlier, CompletesJob = true }, slot, ownBytes ? null : known!.MediaType,
                cancellationToken);
    }

    /// <summary>An earlier version of the slot's file (the case's content), which the document has: stored and processed at the level.</summary>
    private async Task<JobResult> EarlierVersionAsync(FetchCase fetch, UploadSlot slot, string? mediaType, CancellationToken cancellationToken)
    {
        var sha = Convert.ToHexStringLower(fetch.ContentHash!);
        var outcome = await connector.StoreAsync(fetch.Source.SourceId, new UploadHint(slot.Id, sha, slot.FileName, null), fetch.Source.Classification,
            mediaType, cancellationToken);
        if (outcome is FetchOutcome.Content { Raw.Key: var key })
        {
            await SourceLevels.TombstoneAsync(database, OtherCopies(UploadConnector.BlobKeyOf(fetch.Source.SourceId, slot.Id, sha), key), SourceLevels.Reclassified,
                time.GetUtcNow(), cancellationToken);
        }

        return await ingest.HandleAsync(fetch, outcome, cancellationToken);
    }

    private async Task<(bool Behind, byte[]? Answering)> DocumentBehindAsync(Guid documentId, string level, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(DocumentBehindSql, connection) { Parameters = { Db.P(documentId), Db.P(level) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return (reader.GetBoolean(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<byte[]>(1));
    }

    /// <summary>
    /// The slot's file is stored at the source's level now, under <paramref name="key"/>: the slot says so, and the file as it was stored
    /// at another level is tombstoned. The old copy is read until its document takes the level too, well within the purge's delay.
    /// <paramref name="document"/> is one these bytes will not be processed for: with no copy that answers, it takes the level here.
    /// </summary>
    private async Task AtLevelAsync(SourceContext source, UploadSlot slot, BlobKey key, Guid? document, CancellationToken cancellationToken)
    {
        var original = UploadConnector.BlobKeyOf(source.SourceId, slot.Id, slot.Sha256);
        if (slot.Classification == source.Classification && key == original && document is null)
        {
            return;
        }

        try
        {
            await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
            await using (var level = new NpgsqlCommand(LevelSql, commit.Connection, commit.Transaction)
            {
                Parameters = { Db.P(slot.Id), Db.P(source.Classification), Db.P(Convert.FromHexString(slot.Sha256)) },
            })
            {
                await level.ExecuteNonQueryAsync(cancellationToken);
            }

            if (document is { } documentId)
            {
                await using var empty = new NpgsqlCommand(EmptyDocumentSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(documentId), Db.P(source.Classification) } };
                await empty.ExecuteNonQueryAsync(cancellationToken);
            }

            await SourceLevels.TombstoneAsync(commit.Connection, commit.Transaction, OtherCopies(original, key), SourceLevels.Reclassified, time.GetUtcNow(), cancellationToken);
            await SourceLevels.HoldAsync(commit.Connection, commit.Transaction, source.SourceId, source.Classification, cancellationToken);
            await commit.CommitAsync(cancellationToken);
        }
        catch (SourceReclassifiedException)
        {
            // Changed again since the job started: what it stored is at a level the source has left.
            await SourceLevels.TombstoneAsync(database, [.. SourceLevels.Written(key.Value)], SourceLevels.Reclassified, time.GetUtcNow(), cancellationToken);
            throw;
        }
    }

    /// <summary>The upload as the admin wrote it and its copies at the levels, but the one under <paramref name="key"/>.</summary>
    private static string[] OtherCopies(BlobKey original, BlobKey key) =>
        [.. Domain.Classification.All.Select(l => LevelBlobKeys.At(original, l).Value).Append(original.Value).Where(k => k != key.Value)];
}
