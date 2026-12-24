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
/// change of the level cut short: their files are written again at the level and processed from <c>detect</c>.
/// </summary>
internal sealed class UploadSource(
    UploadConnector connector,
    IUploadSlotReader slots,
    IUploadSlotWriter writer,
    RunStore runs,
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

    private const string LevelSql = """UPDATE content."Uploads" SET "Classification" = $2 WHERE "Id" = $1 AND "Classification" <> $2""";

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
    /// The slot's file is stored at the source's level now, under <paramref name="key"/>: the slot says so, and the file as it was stored
    /// at another level is tombstoned. The old copy is read until its document takes the level too, well within the purge's delay.
    /// </summary>
    private async Task AtLevelAsync(SourceContext source, UploadSlot slot, BlobKey key, CancellationToken cancellationToken)
    {
        var original = UploadConnector.BlobKeyOf(source.SourceId, slot.Id, slot.Sha256);
        if (slot.Classification == source.Classification && key == original)
        {
            return;
        }

        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        await using (var level = new NpgsqlCommand(LevelSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(slot.Id), Db.P(source.Classification) } })
        {
            await level.ExecuteNonQueryAsync(cancellationToken);
        }

        string[] left = [.. Domain.Classification.All.Where(l => l != source.Classification).Select(l => LevelBlobKeys.At(original, l).Value).Append(original.Value)
            .Where(k => k != key.Value)];
        await SourceLevels.TombstoneAsync(commit.Connection, commit.Transaction, left, SourceLevels.Reclassified, time.GetUtcNow(), cancellationToken);
        await commit.CommitAsync(cancellationToken);
    }

    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job, CancellationToken cancellationToken)
    {
        var slot = (await slots.ListAsync(source.SourceId, cancellationToken)).FirstOrDefault(s => s.Id == payload.UploadId);
        if (slot is null || slot.DeletedAt is not null)
        {
            return new JobResult.Success();
        }

        var item = new WorkItem(IdentityKind.Upload, slot.Identity, null, 0,
            new WorkHints(Upload: new UploadHint(slot.Id, slot.Sha256, slot.FileName, slot.DeclaredMediaType)));
        var outcome = await connector.FetchAsync(new FetchContext(source.SourceId, source.Classification, run.Id, source.Settings, false), item, cancellationToken);
        if (outcome is FetchOutcome.Content { Facts.ScannedAt: var scannedAt } content)
        {
            await AtLevelAsync(source, slot, content.Raw.Key, cancellationToken);
            await writer.SetStateAsync(slot.Id, slot.Sha256, scannedAt is null ? UploadState.Unscanned : UploadState.Clean, scannedAt, null, null, null,
                cancellationToken);
        }

        var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Upload, slot.Identity, null)
        {
            DisplayName = slot.FileName,
            ContentHash = Convert.FromHexString(slot.Sha256),
        };
        return await ingest.HandleAsync(fetch, outcome, cancellationToken);
    }
}
