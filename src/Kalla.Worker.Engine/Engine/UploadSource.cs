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
    FileLevels levels,
    LevelCatchUp catchUp,
    IBlobStore blobs,
    IJobQueue queue,
    JobDatabase database,
    TimeProvider time)
{
    private const string LevelSql = """UPDATE content."Uploads" SET "Classification" = $2 WHERE "Id" = $1 AND "Sha256" = $3 AND "Classification" <> $2""";

    private const string ReclaimSql = """DELETE FROM content."BlobTombstones" WHERE "Key" = $1""";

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
    /// A sync without a batch: one <c>fetch</c> job for each live slot that has something to move (<see cref="LevelCatchUp"/>), or is not
    /// processed to its end. A file that the last such sync could not read is not tried again: it is in this run's report as it was in that one's.
    /// An earlier version of a file and a deleted one are not moved: they go when nothing uses them (<see cref="UnusedUploads"/>).
    /// </summary>
    private async Task<JobResult> ListBehindAsync(SourceContext source, RunRow run, CancellationToken cancellationToken)
    {
        var all = await slots.ListAsync(source.SourceId, cancellationToken);
        var (behind, unreadable) = await catchUp.OfAsync(source.SourceId, cancellationToken);
        await using (var commit = await EngineCommit.BeginAsync(database, cancellationToken))
        {
            await using (var deleted = new NpgsqlCommand(DeletedLevelSql, commit.Connection, commit.Transaction) { Parameters = { Db.P(source.SourceId), Db.P(source.Classification) } })
            {
                await deleted.ExecuteNonQueryAsync(cancellationToken);
            }

            foreach (var file in unreadable)
            {
                await commit.AddRunItemAsync(new RunItemRow(run.Id, source.Classification, file.DocumentId, file.Identity, Outcome.Failed) { Reason = file.Reason }, cancellationToken);
            }

            await commit.CommitAsync(cancellationToken);
        }

        var jobs = all.Where(s => s.DeletedAt is null && (Unfinished.Contains(s.State) || behind.Contains(s.Identity)))
            .Select(s => SyncJobs.FetchUpload(source, run.Id, s.Id)).ToList();
        if (jobs.Count > 0)
        {
            await queue.EnqueueAsync(jobs, null, cancellationToken);
        }

        await runs.SetPhaseAsync(run.Id, RunPhases.Fetch, null, cancellationToken);
        return new JobResult.Success();
    }

    /// <summary>
    /// A slot's file. One that is not at the source's level yet (engine design §15), or whose document is not, moves whatever comes of it:
    /// its bytes are stored at the level when they can be read, a refused and an infected file's too. Bytes that passed the scan, or that
    /// already answer, are not scanned again, and a known finding stands without a new one. The document follows (<see cref="FileLevels"/>).
    /// </summary>
    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job, CancellationToken cancellationToken)
    {
        var slot = (await slots.ListAsync(source.SourceId, cancellationToken)).FirstOrDefault(s => s.Id == payload.UploadId);
        if (slot is null || slot.DeletedAt is not null)
        {
            return new JobResult.Success();
        }

        var document = await levels.OfAsync(await documents.FindAsync(source.SourceId, IdentityKinds.Upload, slot.Identity, cancellationToken), source.Classification,
            cancellationToken);
        var sha = Convert.FromHexString(slot.Sha256);
        var moves = document.Behind || slot.Classification != source.Classification;
        var bytes = new FileBytes(StoreAsync, version => ReadAsync(version, false, null));
        var finding = moves && slot.State == UploadState.Malware ? slot.Reason ?? string.Empty : null;
        var passed = moves && document.Has(sha) && document.Row!.MediaType is not null && (slot.State == UploadState.Indexed || slot.ScannedAt is not null);
        var outcome = finding is not null || passed ? await StoreAsync(sha, document.Row?.MediaType) : await bytes.FetchAsync(sha);
        if (finding is null && !passed && outcome is FetchOutcome.Content { Facts.ScannedAt: var scannedAt })
        {
            await writer.SetStateAsync(slot.Id, slot.Sha256, scannedAt is null ? UploadState.Unscanned : UploadState.Clean, scannedAt, null, null, null,
                cancellationToken);
        }

        var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Upload, slot.Identity, null) { DisplayName = slot.FileName, ContentHash = sha };
        return await levels.HandleAsync(fetch, outcome, outcome is FetchOutcome.Content ? finding : null, document, bytes, cancellationToken);

        Task<FetchOutcome> StoreAsync(byte[] version, string? mediaType) => ReadAsync(version, true, mediaType);

        // Whatever comes of it: a file that is refused, infected or waits for its scan was read too, and so it is stored at the level.
        async Task<FetchOutcome> ReadAsync(byte[] version, bool known, string? mediaType)
        {
            while (true)
            {
                var (read, stored) = await ReadOnceAsync(version, known, mediaType);
                if (stored is null)
                {
                    return read;
                }

                if (await ReclaimAsync(stored, cancellationToken))
                {
                    await AtLevelAsync(source, slot, Convert.ToHexStringLower(version), stored, cancellationToken);
                    return read;
                }
            }
        }

        async Task<(FetchOutcome Read, BlobKey? Stored)> ReadOnceAsync(byte[] version, bool known, string? mediaType)
        {
            var current = version.AsSpan().SequenceEqual(sha);
            var hint = new UploadHint(slot.Id, Convert.ToHexStringLower(version), slot.FileName, current ? slot.DeclaredMediaType : null);
            var read = known
                ? await connector.StoreAsync(source.SourceId, hint, source.Classification, mediaType, cancellationToken)
                : await connector.FetchAsync(new FetchContext(source.SourceId, source.Classification, run.Id, source.Settings, false),
                    new WorkItem(IdentityKind.Upload, slot.Identity, null, 0, new WorkHints(Upload: hint)), cancellationToken);
            var stored = known || read is FetchOutcome.Content ? read : await connector.StoreAsync(source.SourceId, hint, source.Classification, null, cancellationToken);
            return (read, stored is FetchOutcome.Content { Raw.Key: var key } ? key : null);
        }
    }

    /// <summary>
    /// Takes the tombstone from a stored file that is about to be used, an earlier copy found in the store, which the blob purge may be
    /// removing: the row is what the two wait for each other on. False when the purge came first; the file is then stored again from another copy.
    /// </summary>
    private async Task<bool> ReclaimAsync(BlobKey key, CancellationToken cancellationToken)
    {
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(ReclaimSql, connection) { Parameters = { Db.P(key.Value) } })
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        return await blobs.ExistsAsync(key, cancellationToken);
    }

    /// <summary>
    /// A version of the slot's file is stored at the source's level now, under <paramref name="key"/>: the slot says so when it is its own,
    /// and the file as it was stored at another level is tombstoned. The old copy is read until its document takes the level too, well
    /// within the purge's delay.
    /// </summary>
    private async Task AtLevelAsync(SourceContext source, UploadSlot slot, string sha256, BlobKey key, CancellationToken cancellationToken)
    {
        var original = UploadConnector.BlobKeyOf(source.SourceId, slot.Id, sha256);
        if (slot.Classification == source.Classification && key == original)
        {
            return;
        }

        try
        {
            await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
            await using (var level = new NpgsqlCommand(LevelSql, commit.Connection, commit.Transaction)
            {
                Parameters = { Db.P(slot.Id), Db.P(source.Classification), Db.P(Convert.FromHexString(sha256)) },
            })
            {
                await level.ExecuteNonQueryAsync(cancellationToken);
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
