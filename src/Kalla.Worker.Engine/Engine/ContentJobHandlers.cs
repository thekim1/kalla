using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Processing;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Embedding;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Processing.Persistence;
using Kalla.Worker.Processing.Pii;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>Maps a stage's transient refusal to the queue (engine design §7.3).</summary>
public static class StageResults
{
    public static JobResult From(StageTransientException transient) => new JobResult.TransientError(transient.Code, transient.RetryAfter, transient.CountsAttempt);
}

/// <summary>
/// <c>fetch</c> jobs (engine design §7.4, §9.1): one URL of the shared crawl frontier, or one upload slot or e-mail attachment,
/// fetched within the run's pinned pipeline version; the document path runs <c>detect</c> to <c>personal-data</c> inline and
/// commits the continuation. A URL's job serves every source's released claim of it (connectors design §6.2 step 4): the claim
/// the releaser named first (its request goes out), then the others of running runs, by depth and <c>ClaimedAt</c>, each
/// answered by that response or, when it cannot be, by a request of its own; each claim commits holding the job's lease, and
/// the dispatcher completes the job after the last. When the first claim has to wait (no host slot yet, a transient answer) the
/// job is requeued at once; when a later one has to, the job is requeued after the others, without counting an attempt, and
/// serves what is still open. The job's attempts are its first claim's. A job of
/// a run that is no longer running, or of a paused source, ends without effect. A job that starts after its URL's fetch failed
/// for good (CrawlSql.FetchFailedForGood) makes no request: it gives every claim up, as the releaser's give-up job does (#1584).
/// </summary>
internal sealed class FetchJobHandler(SourceContexts sources, RunStore runs, UrlListSource urlLists, UploadSource uploads, CrawlSourceRunner crawls,
    AttachmentSource attachments, JobDatabase database, ApprovalGate approvals, ConfigVersionState config) : IJobHandler
{
    // The job's lease (owner and lease number, engine design §7.5), read before each claim after the first: one lost partway,
    // reclaimed even while this instance still runs it, sends no more requests for the others.
    private const string LeaseHeldSql = """
        SELECT 1 FROM content."Jobs" WHERE "Id" = $1 AND "State" = 'running' AND "LeaseOwner" = $2 AND "LeaseNumber" = $3
        """;

    // The URL's released claims of running runs, by depth and ClaimedAt (connectors design §6.2: the request's FetchUrl is the first's).
    private const string ReleasedClaimsSql = """
        SELECT c."SourceId", c."RunId" FROM content."CrawlClaims" c
        JOIN content."Runs" r ON r."Id" = c."RunId" AND r."State" = 'running'
        WHERE c."Classification" = $1 AND c."UrlHash" = $2 AND c."State" = 'released'
        ORDER BY c."Depth", c."ClaimedAt"
        """;

    // Whether the URL's fetch failed for good (CrawlSql.FetchFailedForGood): c stands for a claim of the URL, as the rule reads
    // only its classification and URL hash. The job's own row is queued or running, so it never matches itself.
    private const string FailedForGoodSql = $"""
        SELECT EXISTS (SELECT 1 FROM content."Jobs" j WHERE {CrawlSql.FetchFailedForGood})
        FROM (SELECT $1::varchar AS "Classification", $2::bytea AS "UrlHash") c
        """;

    // The give-up kept in the job's payload while its lease is held, as the releaser's give-up job carries it: a retry or
    // another worker that takes the job over gives the rest up too, and the orphan pass knows the job gave the claims up.
    private const string MarkGiveUpSql = """
        UPDATE content."Jobs" SET "Payload" = jsonb_set("Payload", '{giveUp}', to_jsonb($4::text))
        WHERE "Id" = $1 AND "State" = 'running' AND "LeaseOwner" = $2 AND "LeaseNumber" = $3
        """;

    public string JobClass => JobClasses.Fetch;

    public async Task<JobResult> ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        config.EnsureConfirmed();
        if (SyncJobs.Read<FetchPayload>(context.Job) is not { } payload)
        {
            return new JobResult.FatalError("fetch.invalid_payload");
        }

        if (payload.UrlHash is { } urlHash && payload.Attachment is null)
        {
            return await UrlAsync(context.Job, payload, urlHash, cancellationToken);
        }

        var source = await sources.GetAsync(payload.SourceId, cancellationToken);
        var run = await runs.GetAsync(payload.RunId, cancellationToken);
        if (source is not { Active: true } || run is not { State: RunStates.Running, PipelineVersionId: { } versionId })
        {
            return new JobResult.Success();
        }

        if (SourceLevels.IsStale(run, source))
        {
            return await ReclassifiedAsync(run, cancellationToken);
        }

        try
        {
            var pipeline = await sources.VersionAsync(versionId, source.Type, cancellationToken);
            return source.Type switch
            {
                // An e-mail's attachment, whatever the source type (connectors §10).
                _ when payload.Attachment is not null => await attachments.FetchAsync(source, run, pipeline, payload, context.Job, cancellationToken),
                SourceTypes.Upload when payload.UploadId is not null => await uploads.FetchAsync(source, run, pipeline, payload, context.Job, cancellationToken),
                _ => new JobResult.FatalError(SyncJobHandler.Unsupported),
            };
        }
        catch (SourceReclassifiedException)
        {
            return await ReclassifiedAsync(run, cancellationToken);
        }
        catch (PipelineRefusedException refused)
        {
            return new JobResult.FatalError(refused.Reason);
        }
        catch (StageTransientException transient)
        {
            return StageResults.From(transient);
        }
    }

    /// <summary>The run's source has another level now (engine design §15): the run ends, and this job of it without effect.</summary>
    private async Task<JobResult> ReclassifiedAsync(RunRow run, CancellationToken cancellationToken)
    {
        await runs.ReclassifiedAsync(run.Id, cancellationToken);
        return new JobResult.Success(SourceLevels.CancelledResult);
    }

    /// <summary>One URL's job: every released claim of it, the payload's first (see the class remarks).</summary>
    private async Task<JobResult> UrlAsync(LeasedJob job, FetchPayload payload, string urlHash, CancellationToken cancellationToken)
    {
        // A job enqueued after the URL's job died (a run's fetch phase that read it as not failed just before, #1584) does not
        // fetch it again: it gives the claims up as the releaser's would (connectors design §6.3). Read once, before any claim
        // ends, since the rule holds only while the failed job's run has a released claim; kept in the payload (MarkGiveUpSql).
        if (payload.GiveUp is null && await FailedForGoodAsync(job.Classification, urlHash, cancellationToken))
        {
            if (!await MarkGiveUpAsync(job, cancellationToken))
            {
                // The lease is gone (another worker has the job): the rest is that worker's; the dispatcher records the loss.
                return new JobResult.Success();
            }

            payload = payload with { GiveUp = FrontierReleaser.GiveUpReason };
        }

        var claims = await ReleasedClaimsAsync(job.Classification, urlHash, cancellationToken);
        var first = claims.FindIndex(c => c.SourceId == payload.SourceId && c.RunId == payload.RunId);
        if (first > 0)
        {
            var named = claims[first];
            claims.RemoveAt(first);
            claims.Insert(0, named);
        }

        JobResult.TransientError? retry = null;
        JobResult.FatalError? fatal = null;
        JobResult.FatalError? leadFatal = null;
        // The lead is the first claim served: a claim whose source is paused or whose run ended is passed over, so the next one
        // leads, with the job's attempts, and its transient answer counts one.
        var lead = true;
        var reclassified = false;
        for (var i = 0; i < claims.Count; i++)
        {
            if (i > 0 && !await LeaseHeldAsync(database, job, cancellationToken))
            {
                // The lease is gone (another worker has the job): the rest is that worker's; the dispatcher records the loss.
                return new JobResult.Success();
            }

            var claimJob = lead ? job : LaterClaim(job);
            var result = await ClaimAsync(claimJob, payload with { SourceId = claims[i].SourceId, RunId = claims[i].RunId }, cancellationToken);
            if (result is null or JobResult.Success { ResultJson: SourceLevels.CancelledResult })
            {
                reclassified |= result is not null;
                continue;
            }

            var wasLead = lead;
            lead = false;
            switch (result)
            {
                case JobResult.TransientError transient when wasLead:
                    // The request has not gone out: nothing to serve the others with yet.
                    return transient;
                case JobResult.TransientError transient:
                    retry = LaterRetry(retry, transient);
                    break;
                case JobResult.FatalError error when wasLead:
                    // The lead's claim stays released: a later claim's retry would bring it back to lead and fail again, with
                    // no attempt ever counted. The job fails instead, and the releaser ends every claim of the URL (GiveUp).
                    leadFatal = error;
                    break;
                case JobResult.FatalError error:
                    fatal ??= error;
                    break;
            }
        }

        return (JobResult?)leadFatal ?? (JobResult?)retry ?? (JobResult?)fatal ?? new JobResult.Success(reclassified ? SourceLevels.CancelledResult : null);
    }

    /// <summary>One claim of the URL, committed holding the job's lease; null (passed over) when its source is paused or its run ended, <see cref="SourceLevels.CancelledResult"/> (passed over too) when its source has another level now, which ends the run.</summary>
    private async Task<JobResult?> ClaimAsync(LeasedJob job, FetchPayload payload, CancellationToken cancellationToken)
    {
        var source = await sources.GetAsync(payload.SourceId, cancellationToken);
        var run = await runs.GetAsync(payload.RunId, cancellationToken);
        if (source is not { Active: true } || run is not { State: RunStates.Running })
        {
            return null;
        }

        if (await approvals.StopAsync(source, run.Id, cancellationToken) is { } stopped)
        {
            // Passed over, its run ended; a source the reservations are still to hear of comes back in a moment.
            return stopped is JobResult.TransientError ? stopped : null;
        }

        if (SourceLevels.IsStale(run, source))
        {
            return await ReclassifiedAsync(run, cancellationToken);
        }

        if (payload.GiveUp is { } reason)
        {
            // The URL's fetch failed for good (FrontierReleaser): the claim ends with a failed item, nothing is fetched, and no
            // pipeline is read (a refused version would fail this job too), so a run without one is not passed over.
            return source.Type switch
            {
                SourceTypes.UrlList => await urlLists.GiveUpAsync(source, run, payload, job, reason, cancellationToken),
                SourceTypes.Crawl => await crawls.GiveUpAsync(source, run, payload, job, reason, cancellationToken),
                _ => new JobResult.FatalError(SyncJobHandler.Unsupported),
            };
        }

        if (run.PipelineVersionId is not { } versionId)
        {
            return null;
        }

        try
        {
            var pipeline = await sources.VersionAsync(versionId, source.Type, cancellationToken);
            return source.Type switch
            {
                SourceTypes.UrlList => await urlLists.FetchAsync(source, run, pipeline, payload, job, completeJob: false, cancellationToken),
                SourceTypes.Crawl => await crawls.FetchAsync(source, run, pipeline, payload, job, completeJob: false, cancellationToken),
                _ => new JobResult.FatalError(SyncJobHandler.Unsupported),
            };
        }
        catch (SourceReclassifiedException)
        {
            // Passed over: another claim of the URL, of a source that has its level still, is served by a request of its own.
            return await ReclassifiedAsync(run, cancellationToken);
        }
        catch (PipelineRefusedException refused)
        {
            return new JobResult.FatalError(refused.Reason);
        }
        catch (StageTransientException transient)
        {
            return StageResults.From(transient);
        }
    }

    /// <summary>
    /// The job as a later claim sees it: the job's attempts are the first claim's, so a later claim is never abandoned on them
    /// (<c>Attempts ≥ MaxAttempts</c>). The next attempt serves what is still released, with the first of those in front.
    /// </summary>
    internal static LeasedJob LaterClaim(LeasedJob job) => job with { Attempts = 1 };

    /// <summary>A later claim's transient answer: the job is requeued at the earliest of them, without counting an attempt.</summary>
    internal static JobResult.TransientError LaterRetry(JobResult.TransientError? retry, JobResult.TransientError transient) =>
        retry is null || (transient.RetryAfter ?? TimeSpan.Zero) < (retry.RetryAfter ?? TimeSpan.Zero)
            ? transient with { CountsAttempt = false }
            : retry;

    /// <summary>Whether <paramref name="job"/>'s execution still holds its lease: its owner and lease number are the job's.</summary>
    internal static async Task<bool> LeaseHeldAsync(JobDatabase database, LeasedJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        ArgumentNullException.ThrowIfNull(job);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(LeaseHeldSql, connection)
        {
            Parameters = { Db.P(job.Id), Db.P(job.LeaseOwner), Db.P(job.LeaseNumber) },
        };
        return await command.ExecuteScalarAsync(cancellationToken) is not null;
    }

    private async Task<bool> FailedForGoodAsync(string classification, string urlHash, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(FailedForGoodSql, connection) { Parameters = { Db.P(classification), Db.P(Db.Bytes(urlHash)) } };
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    private async Task<bool> MarkGiveUpAsync(LeasedJob job, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(MarkGiveUpSql, connection)
        {
            Parameters = { Db.P(job.Id), Db.P(job.LeaseOwner), Db.P(job.LeaseNumber), Db.P(FrontierReleaser.GiveUpReason) },
        };
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    private async Task<List<(Guid SourceId, Guid RunId)>> ReleasedClaimsAsync(string classification, string urlHash, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ReleasedClaimsSql, connection) { Parameters = { Db.P(classification), Db.P(Db.Bytes(urlHash)) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var claims = new List<(Guid, Guid)>();
        while (await reader.ReadAsync(cancellationToken))
        {
            claims.Add((reader.GetGuid(0), reader.GetGuid(1)));
        }

        return claims;
    }
}

/// <summary>
/// <c>parse</c> jobs (engine design §7.4, §9.5): the parser-bound segment (<c>parse</c> to <c>personal-data</c>) of one
/// document from its cached <c>detect</c> output, committed with the <c>embed</c> continuation. The route stores each
/// completed range, so a reclaimed job resumes at the next range; after <c>Worker:Parse:SliceSeconds</c> (10 minutes) the
/// job yields at a range boundary: in one fenced transaction it completes and re-enqueues itself with <c>slice + 1</c> (a
/// new job, so no attempt is used). A URL document gets its host's applied site profile, as in the fetch path, so the
/// set's key matches what <c>EnsureCurrent</c> wants. A forced reprocess's bypass (<see cref="ParsePayload.BypassFrom"/>)
/// goes to the segment and to a yielded job's continuation.
/// </summary>
internal sealed partial class ParseJobHandler(
    SourceContexts sources,
    DocumentStore documents,
    ProcessingSegment segment,
    DocumentIngest ingest,
    RunStore runs,
    SiteProfiles siteProfiles,
    IJobQueue queue,
    JobDatabase database,
    JobMetrics metrics,
    IOptions<ParseOptions> parseOptions,
    ConfigVersionState config,
    TimeProvider time,
    ILogger<ParseJobHandler> logger) : IJobHandler
{
    /// <summary><c>rag.jobs.requeued</c> reason of a yielded job (engine design §17).</summary>
    public const string SliceReason = "slice";

    /// <summary>The payload's upper bound for <c>slice</c> (<see cref="ParsePayload.Slice"/>); a job there runs to the end.</summary>
    public const int MaxSlice = 10_000;

    public string JobClass => JobClasses.Parse;

    public async Task<JobResult> ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        config.EnsureConfirmed();
        var job = context.Job;
        if (SyncJobs.Read<ParsePayload>(job) is not { } payload || job.RunId is not { } runId)
        {
            return new JobResult.FatalError("parse.invalid_payload");
        }

        var document = await documents.GetAsync(payload.DocumentId, cancellationToken);
        var source = document is null ? null : await sources.GetAsync(document.SourceId, cancellationToken);
        if (document is null || source is null)
        {
            return new JobResult.Success();
        }

        if (document.CurrentExecutionId != payload.ExecutionId)
        {
            return await ingest.TerminalAsync(source, runId, job, document, document.CanonicalIdentity, Outcome.Superseded, "execution.superseded",
                payload.PipelineVersionId, null, null, completeJob: true, cancellationToken);
        }

        if (!string.Equals(document.Classification, source.Classification, StringComparison.Ordinal))
        {
            return await ReclassifiedAsync(runId, cancellationToken);
        }

        try
        {
            var pipeline = await sources.VersionAsync(payload.PipelineVersionId, source.Type, cancellationToken);
            var profile = document.IdentityKind == IdentityKinds.Url
                ? await siteProfiles.AppliedAsync(document.Classification, document.Url, cancellationToken)
                : null;
            var input = new SegmentInput(document, pipeline, source.CollectionClassification)
            {
                DeclaredMediaType = document.MediaType,
                SiteProfile = profile,
                Slice = payload.Slice < MaxSlice ? new ParseSliceClock(time, TimeSpan.FromSeconds(parseOptions.Value.SliceSeconds)) : null,
                BypassFrom = payload.BypassFrom,
            };
            var inputKey = Convert.FromHexString(payload.InputKey);
            var result = await segment.RunAsync(input, JobClasses.Parse, inputKey, cancellationToken);
            return result is SegmentResult.Yielded yielded
                ? await YieldAsync(source, runId, payload, job, document, inputKey, yielded, cancellationToken)
                : await ingest.CommitSegmentAsync(source, runId, payload.PipelineVersionId, job, document, payload.ExecutionId, result, null, completeJob: true, cancellationToken);
        }
        catch (SourceReclassifiedException)
        {
            return await ReclassifiedAsync(runId, cancellationToken);
        }
        catch (PipelineRefusedException refused)
        {
            return new JobResult.FatalError(refused.Reason);
        }
        catch (StageTransientException transient)
        {
            return StageResults.From(transient);
        }
    }

    /// <summary>The document's source has another level now (engine design §15): the run ends, and this job of it without effect.</summary>
    private async Task<JobResult> ReclassifiedAsync(Guid runId, CancellationToken cancellationToken)
    {
        await runs.ReclassifiedAsync(runId, cancellationToken);
        return new JobResult.Success(SourceLevels.CancelledResult);
    }

    /// <summary>
    /// The slice's end (engine design §9.5): the outputs reached, the job's completion and its <c>slice + 1</c> continuation
    /// in one fenced transaction. The completion goes first, so the continuation can take the same dedup key.
    /// </summary>
    private async Task<JobResult> YieldAsync(SourceContext source, Guid runId, ParsePayload payload, LeasedJob job, DocumentRow document, byte[] inputKey,
        SegmentResult.Yielded yielded, CancellationToken cancellationToken)
    {
        await using (var commit = await EngineCommit.BeginAsync(database, cancellationToken))
        {
            await commit.HoldSourceAsync(document, cancellationToken);
            if (await commit.FenceAsync(document.Id, document.Classification, payload.ExecutionId, document.ContentHash!, cancellationToken))
            {
                await commit.AddOutputsAsync(yielded.Outputs, cancellationToken);
                if (!await commit.CompleteJobAsync(queue, job, null, cancellationToken))
                {
                    return new JobResult.Success();
                }

                var next = SyncJobs.Parse(source, document, payload.ExecutionId, payload.PipelineVersionId, runId, inputKey, payload.Slice + 1, payload.BypassFrom) with
                {
                    Priority = job.Priority,
                };
                await commit.EnqueueAsync(queue, [next], cancellationToken);
                await commit.CommitAsync(cancellationToken);
                metrics.Requeued(JobClasses.Parse, SliceReason);
                LogYielded(logger, document.Id, payload.Slice + 1);
                return new JobResult.Committed();
            }
        }

        return await ingest.TerminalAsync(source, runId, job, document, document.CanonicalIdentity, Outcome.Superseded, "execution.superseded",
            payload.PipelineVersionId, null, null, completeJob: true, cancellationToken);
    }

    [LoggerMessage(LogLevel.Information, "Document {DocumentId}: the parse slice is used up; slice {Slice} continues at the next range")]
    private static partial void LogYielded(ILogger logger, Guid documentId, int slice);
}

/// <summary>
/// <c>embed</c> jobs: the <c>embed</c> and <c>index</c> stages of one document (engine design §7.4, §14; processing design
/// §11). The wanted set (document, pipeline version, site-profile version, the collection's embedding profile, content
/// hash, and the salt the segment computed, <see cref="EmbedPayload.ParseRuleKey"/>) that the live one already meets
/// (<see cref="ChunkSetKey.IsMetBy"/>) is <c>unchanged</c>; a <c>superseded</c> one is swapped back; when the live set was
/// built from the same chunks (a noise-only change, a version change no stage noticed, or a parse-rule change that left the
/// chunks as they were) it is re-keyed in one row, except for a forced reprocess, which always writes its own set; else the
/// chunks are embedded (cache first), written invisible, and swapped in one fenced transaction with the run item and the
/// job's completion. The swap re-checks that the source's published version is still the one written, so a slow write of
/// an old version never overtakes a newer one; a set of a <c>public</c> collection that personal data flagged goes in
/// <c>held</c>. The attempt's embedding calls (<see cref="JobContext.Usage"/>, counted under the source's collection, run as
/// its gateway key and carrying the run's id) give the run item its <c>CostUsd</c> and go to <c>CollectionDailyUsage</c> in the
/// transaction that writes the item (engine design §7.7, §10.6). A spent budget or an unusable key waits until the next full
/// hour; on the job's last attempt the document ends <c>failed</c> with that reason (§7.3).
/// </summary>
internal sealed partial class EmbedJobHandler(
    SourceContexts sources,
    DocumentStore documents,
    IndexWriter index,
    INodeOutputStore nodeOutputs,
    StageOutputs outputs,
    EmbedStage embed,
    IEmbeddingProfileStore profiles,
    IChunkSetStore chunkSets,
    ChunkSetSwap swaps,
    EngineSettings settings,
    DocumentIngest ingest,
    RunStore runs,
    IJobQueue queue,
    JobDatabase database,
    ConfigVersionState config,
    TimeProvider time,
    ILogger<EmbedJobHandler> logger) : IJobHandler
{
    public const string Republished = "pipeline.republished";

    public string JobClass => JobClasses.Embed;

    public async Task<JobResult> ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        config.EnsureConfirmed();
        var job = context.Job;
        var usage = context.Usage;
        if (SyncJobs.Read<EmbedPayload>(job) is not { } payload)
        {
            return new JobResult.FatalError("embed.invalid_payload");
        }

        var document = await documents.GetAsync(payload.DocumentId, cancellationToken);
        var source = document is null ? null : await sources.GetAsync(document.SourceId, cancellationToken);
        if (document is not { ContentHash: { } contentHash } || source is null)
        {
            return new JobResult.Success();
        }

        if (document.CurrentExecutionId != payload.ExecutionId)
        {
            return await Terminal(source, payload, job, document, Outcome.Superseded, "execution.superseded", usage, cancellationToken);
        }

        if (!string.Equals(document.Classification, source.Classification, StringComparison.Ordinal))
        {
            // Its source has another level now (engine design §15): nothing is embedded for the old one, whose set answers on.
            await runs.ReclassifiedAsync(payload.RunId, cancellationToken);
            return new JobResult.Success(SourceLevels.CancelledResult);
        }

        try
        {
            return await EmbedAsync(source, payload, job, document, contentHash, usage, cancellationToken);
        }
        catch (SourceReclassifiedException)
        {
            await runs.ReclassifiedAsync(payload.RunId, cancellationToken);
            return new JobResult.Success(SourceLevels.CancelledResult);
        }
        catch (PipelineRefusedException refused)
        {
            return new JobResult.FatalError(refused.Reason);
        }
        catch (StageTransientException transient) when (GatewayRefusals.Waits(transient.Code) && job.Attempts >= job.MaxAttempts)
        {
            // A spent budget or an unusable key on the last attempt (engine design §7.3): the document fails with the reason
            // instead of the job dying without a run item.
            return await Terminal(source, payload, job, document, Outcome.Failed, transient.Code, usage, cancellationToken);
        }
        catch (StageTransientException transient)
        {
            return StageResults.From(transient);
        }
        catch (StageFatalException fatal)
        {
            return await Terminal(source, payload, job, document, fatal.Outcome, fatal.Reason, usage, cancellationToken);
        }
    }

    private async Task<JobResult> EmbedAsync(SourceContext source, EmbedPayload payload, LeasedJob job, DocumentRow document, byte[] contentHash,
        JobUsage usage, CancellationToken cancellationToken)
    {
        await sources.VersionAsync(payload.PipelineVersionId, source.Type, cancellationToken);
        var inputKey = Convert.FromHexString(payload.InputKey);
        if (await nodeOutputs.FindAsync(document.Classification, inputKey, cancellationToken) is not { } inputRow ||
            await outputs.GetAsync<ChunkSetDraft>(document.Classification, inputKey, cancellationToken) is not { } input)
        {
            return await Terminal(source, payload, job, document, Outcome.Failed, "embed.input_missing", usage, cancellationToken);
        }

        var draft = input.Value;
        var key = new ChunkSetKey(document.Id, payload.PipelineVersionId, document.SiteProfileVersionId, source.EmbeddingProfileId, contentHash,
            payload.ParseRuleKey);
        var live = await index.LiveAsync(document.Id, cancellationToken);
        if (live is not null && live.Meets(key, document.Classification))
        {
            return await Terminal(source, payload, job, document, Outcome.Unchanged, null, usage, cancellationToken);
        }

        var existing = await index.FindAsync(key, document.Classification, cancellationToken);

        if (existing is { State: ChunkSetStates.Superseded })
        {
            // Rollback within 14 days (engine design §12.3, §14 rule 1): swapped back, nothing written.
            var stored = await chunkSets.GetAsync(existing.Id, cancellationToken) ?? throw new InvalidOperationException("The set vanished.");
            return await SwapAsync(source, payload, job, document, contentHash, stored, live, swappedBack: true, usage, cancellationToken);
        }

        if (existing is { State: ChunkSetStates.Writing })
        {
            // Left by an attempt that died between its batches and its swap: invisible, so it is replaced.
            await index.DeleteWritingAsync(existing.Id, cancellationToken);
        }

        if (existing is null && live is not null && string.Equals(live.Classification, document.Classification, StringComparison.Ordinal) &&
            !ChunkSetSalt.IsForced(key.ParseRuleKey) && live.Key.EmbeddingProfileId == key.EmbeddingProfileId &&
            live.InputHash.AsSpan().SequenceEqual(inputRow.InputHash))
        {
            return await ReKeyAsync(source, payload, job, document, contentHash, live, key, usage, cancellationToken);
        }

        var profile = await profiles.GetAsync(source.EmbeddingProfileId, cancellationToken)
            ?? throw new StageFatalException(Outcome.Failed, "embed.profile_unknown");
        var embedded = await embed.RunAsync(draft, document.Classification, profile.Id, new EmbeddingCall(payload.RunId, new UsageSink(usage, source.UsageOwner)),
            cancellationToken);
        var values = await settings.GetAsync(cancellationToken);
        var counts = draft.Pii ?? new PiiCounts();
        var set = new ChunkSetRecord(Guid.CreateVersion7(), key, document.Classification, source.CollectionId, inputRow.InputHash)
        {
            StageKeys = System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object>
            {
                ["personal-data"] = new { key = payload.InputKey, inputHash = Convert.ToHexStringLower(inputRow.InputHash) },
            }),
            PiiFlagged = PiiFlagPolicy.Fired(counts, values.PiiFlagRules).Count > 0,
            PiiCounts = counts,
            ChunkCount = draft.Chunks.Count,
        };
        var now = time.GetUtcNow();
        var rows = draft.Chunks.Select((c, i) => new ChunkRecord(Guid.CreateVersion7(), set.Id, document.Id, source.CollectionId, document.Classification, c.Ordinal, c,
            profile.Id, embedded.Vectors[i]) { DeletedAt = now }).ToList();
        if (rows.Count <= IndexWriter.BatchSize)
        {
            // Rule 2a (#501): the swap transaction inserts the set and its chunks once, after the profile guard.
            return await SwapAsync(source, payload, job, document, contentHash, set, live, swappedBack: false, usage, cancellationToken, new SetWrite(rows, profile));
        }

        // Guarded: an admin may have changed the profile while this document was embedded (B-30, #554 review).
        await index.WriteInvisibleAsync(document.SourceId, set, rows, profile, cancellationToken);
        return await SwapAsync(source, payload, job, document, contentHash, set, live, swappedBack: false, usage, cancellationToken);
    }

    private async Task<JobResult> SwapAsync(SourceContext source, EmbedPayload payload, LeasedJob job, DocumentRow document, byte[] contentHash,
        ChunkSetRecord set, ChunkSetRow? live, bool swappedBack, JobUsage usage, CancellationToken cancellationToken, SetWrite? write = null) =>
        await swaps.SwapAsync(new SwapRequest(source, document, payload.ExecutionId, contentHash, payload.PipelineVersionId, payload.RunId, set, live,
            swappedBack, job, write) { Usage = usage }, cancellationToken) switch
        {
            SwapResult.Swapped => new JobResult.Committed(),
            SwapResult.LeaseLost => new JobResult.Success(),
            SwapResult.Fenced => await Terminal(source, payload, job, document, Outcome.Superseded, "execution.superseded", usage, cancellationToken),
            _ => await Terminal(source, payload, job, document, Outcome.Superseded, Republished, usage, cancellationToken),
        };

    private async Task<JobResult> ReKeyAsync(SourceContext source, EmbedPayload payload, LeasedJob job, DocumentRow document, byte[] contentHash, ChunkSetRow live,
        ChunkSetKey key, JobUsage usage, CancellationToken cancellationToken)
    {
        await using (var commit = await EngineCommit.BeginAsync(database, cancellationToken))
        {
            await commit.HoldSourceAsync(document, cancellationToken);
            if (await commit.FenceAsync(document.Id, document.Classification, payload.ExecutionId, contentHash, cancellationToken) &&
                await ChunkSetSwap.IsPublishedAsync(commit, source.PipelineId, payload.PipelineVersionId, cancellationToken))
            {
                await IndexWriter.ReKeyAsync(commit.Connection, commit.Transaction, live.Id, key, cancellationToken);
                await commit.AddRunItemAsync(new RunItemRow(payload.RunId, document.Classification, document.Id, document.CanonicalIdentity, Outcome.Unchanged)
                {
                    Reason = ReKeyReason(live.Key, key),
                    Strategy = document.ParseStrategy,
                    PipelineVersionId = payload.PipelineVersionId,
                    ExecutionId = payload.ExecutionId,
                    ContentHash = contentHash,
                }, cancellationToken);
                if (!await commit.CompleteJobAsync(queue, job, null, cancellationToken))
                {
                    return new JobResult.Success();
                }

                await commit.AddUsageAsync(usage, cancellationToken);
                await commit.CommitAsync(cancellationToken);
                LogSwapped(logger, document.Id, live.Id, "rekeyed", live.State);
                return new JobResult.Committed();
            }
        }

        return await Terminal(source, payload, job, document, Outcome.Superseded, Republished, usage, cancellationToken);
    }

    private Task<JobResult> Terminal(SourceContext source, EmbedPayload payload, LeasedJob job, DocumentRow document, Outcome outcome, string? reason,
        JobUsage usage, CancellationToken cancellationToken) =>
        ingest.TerminalAsync(source, payload.RunId, job, document, document.CanonicalIdentity, outcome, reason, payload.PipelineVersionId, null, usage,
            completeJob: true, cancellationToken);

    /// <summary>A re-key's reason: another version (<c>version.unaffected</c>), only another rule part (<c>rule.unaffected</c>), else new content (<c>change.noise</c>).</summary>
    private static string ReKeyReason(ChunkSetKey live, ChunkSetKey key) =>
        live.PipelineVersionId != key.PipelineVersionId ? "version.unaffected"
        : live.ContentHash.AsSpan().SequenceEqual(key.ContentHash) && live.SiteProfileVersionId == key.SiteProfileVersionId &&
          !string.Equals(live.ParseRuleKey, key.ParseRuleKey, StringComparison.Ordinal) ? "rule.unaffected"
        : "change.noise";

    [LoggerMessage(LogLevel.Information, "Document {DocumentId}: set {ChunkSetId} {Kind}, now {State}")]
    private static partial void LogSwapped(ILogger logger, Guid documentId, Guid chunkSetId, string kind, string state);
}
