using System.Security.Cryptography;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Infrastructure.Security;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Malware;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Jobs;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>One <c>fetch</c> job's document: the source, run and pinned version, the job, and where the outcome goes.</summary>
/// <param name="Source">The source.</param>
/// <param name="Run">The run the job serves.</param>
/// <param name="Pipeline">The run's pipeline version (engine design §15: carried, not re-resolved).</param>
/// <param name="Job">The leased job (completed in the commit, or only held: <see cref="CompletesJob"/>).</param>
/// <param name="IdentityKind"><c>url</c> or <c>upload</c>.</param>
/// <param name="Identity">The listed identity (the frontier URL or <c>upload:&lt;slot&gt;</c>); a fetched page's final URL replaces it.</param>
/// <param name="FrontierUrlHash">The source's frontier row the fetch completes in its commit (URL lists, crawls), or null.</param>
internal sealed record FetchCase(SourceContext Source, RunRow Run, PipelineRun Pipeline, LeasedJob Job, string IdentityKind, string Identity, byte[]? FrontierUrlHash)
{
    public string? DisplayName { get; init; }

    /// <summary>The frontier row's completion as the crawl decided it (facts, redirect, failed seed); null: from the outcome.</summary>
    public FrontierCompletion? Frontier { get; init; }

    /// <summary>The reason of an <c>unchanged</c> item (<c>crawl.lastmod_skip</c>), when the fetch says why.</summary>
    public string? UnchangedReason { get; init; }

    /// <summary>The crawl frontier row's sitemap <c>lastmod</c>, stored on the document with a 200.</summary>
    public DateTimeOffset? SitemapLastMod { get; init; }

    /// <summary>
    /// False when the job serves more claims than this one (one <c>fetch</c> job per URL, connectors design §6.2 step 4): the
    /// commit holds the job's lease instead of completing the job, and the dispatcher completes it after the last claim.
    /// </summary>
    public bool CompletesJob { get; init; } = true;

    /// <summary>
    /// The bytes the fetch is for when they are known before it (an upload slot's SHA-256): its terminal items carry them, not
    /// the known document's earlier content (<see cref="RunItemRow.ContentHash"/>).
    /// </summary>
    public byte[]? ContentHash { get; init; }

    /// <summary>Whether the fetch stores in its source's own part (<see cref="DocumentRow.Partitioned"/>): when the source is closed; an attachment, where its e-mail is.</summary>
    public bool Partitioned { get; init; } = Source.Closed;
}

/// <summary>What <see cref="DocumentIngest.EnsureCurrentAsync"/> did with a document.</summary>
internal enum EnsureOutcome
{
    /// <summary>The live set has the wanted key: nothing written (the caller records <c>unchanged</c>).</summary>
    Current,

    /// <summary>The segment ran from the caches and its continuation, or its end, was committed.</summary>
    Committed,
}

/// <summary>
/// The engine side of a fetch (connectors design §2.2; engine design §2.3, §7.4–§7.6): new or changed content commits the
/// document with a new execution id and runs its processing segment; the same content (or a 304) runs
/// <c>EnsureCurrent</c> (<see cref="Reconciler"/>), which answers <c>unchanged</c> when the live set already has the wanted
/// key and otherwise re-runs the segment from the caches (a kept set with the wanted key is swapped back by the
/// <c>embed</c> continuation, which completes with the fetch's frontier row). The segment's outputs, the document facts, the continuation (<c>embed</c>, or
/// <c>parse</c> for parser-bound documents), the frontier row and the job's completion commit in one fenced transaction;
/// every other outcome is a run item committed with the job. Run items are written only at a terminal outcome.
/// </summary>
internal sealed partial class DocumentIngest(
    JobDatabase database,
    IJobQueue queue,
    DocumentStore documents,
    ChunkSetSwap swaps,
    Reconciler reconciler,
    ProcessingSegment segment,
    IQuarantineStore quarantine,
    ScanWait scanWait,
    EngineSettings settings,
    IBlobStore blobs,
    ILoggerFactory loggers,
    TimeProvider time,
    ILogger<DocumentIngest> logger)
{
    private const string ForceExecutionSql = """
        UPDATE content."Documents" SET "CurrentExecutionId" = $2 WHERE "Id" = $1 AND "ContentHash" = $3 AND "DeletedAt" IS NULL
        """;

    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);

    public async Task<JobResult> HandleAsync(FetchCase fetch, FetchOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        var now = time.GetUtcNow();
        var known = await documents.FindAsync(fetch.Source.SourceId, fetch.IdentityKind, fetch.Identity, cancellationToken);
        switch (outcome)
        {
            case FetchOutcome.Content content:
                var fetched = new FetchedDocument(fetch.Source.SourceId, fetch.Source.Classification, fetch.IdentityKind, content.Facts.CanonicalIdentity,
                    Convert.FromHexString(content.Raw.ContentHash), (short)content.Raw.ContentHashVersion, content.Facts.FinalUrl?.AbsoluteUri,
                    fetch.DisplayName, content.Facts.CanonicalHint)
                {
                    HttpLastModified = content.Validators.LastModifiedDate,
                    SitemapLastMod = fetch.SitemapLastMod,
                    FetchMode = content.Facts.FetchMode,
                    Partitioned = fetch.Partitioned,
                };
                DocumentUpsert? upsert;
                try
                {
                    upsert = await documents.UpsertFetchedAsync(fetched, fetch.Run.Id, fetch.Job, now, cancellationToken);
                }
                catch (SourceReclassifiedException)
                {
                    // Stored before the commit that was refused (engine design §15): nothing at that level uses it, or the purge keeps it.
                    await SourceLevels.TombstoneAsync(database, [.. SourceLevels.Written(content.Raw.Key.Value)], SourceLevels.Reclassified, now, cancellationToken);
                    throw;
                }

                if (upsert is null)
                {
                    // The lease is gone (engine design §7.5): nothing is written; the dispatcher records the loss. What was stored is whoever's
                    // took the job over, if it is anyone's.
                    await SourceLevels.TombstoneAsync(database, [.. SourceLevels.Written(content.Raw.Key.Value)], "lease.lost", now, cancellationToken);
                    return new JobResult.Success();
                }

                // New or changed content may have been in the store already, waiting for the purge. The document has it from here on, so a purge
                // that comes later leaves it; one that was taking it has done so when its tombstone is free, and the file is fetched again.
                if (upsert.ContentChanged && content.Raw.Key.Area == RawPlace.Area)
                {
                    await SourceLevels.ReclaimAsync(database, upsert.Document.Raw.Keys(fetched.ContentHash), cancellationToken);
                    if (!await blobs.ExistsAsync(content.Raw.Key, cancellationToken))
                    {
                        return new JobResult.TransientError("raw.purged", TimeSpan.FromSeconds(1), CountsAttempt: false);
                    }
                }

                var frontier = Frontier(fetch, 200, content.Validators, fetched.ContentHash);
                return await ProcessAsync(fetch, upsert.Document, content.Raw.Key, content.Raw.MediaType, upsert.ContentChanged, frontier, cancellationToken);

            case FetchOutcome.NotModified notModified when known is { DeletedAt: null, ContentHash: not null }:
                if (!await documents.SeenAsync(known.Id, fetch.Run.Id, fetch.Job, now, notModified.FinalUrl?.AbsoluteUri, cancellationToken))
                {
                    return new JobResult.Success();
                }

                return await ProcessAsync(fetch, known, null, known.MediaType, changed: false,
                    Frontier(fetch, 304, notModified.Validators, null), cancellationToken);

            case FetchOutcome.NotModified notModified:
                // A 304 for a URL with no live document (validators outlived it): fetched again in full at the next run.
                return await TerminalAsync(fetch, known, Outcome.Unchanged, "http.304_without_document", Frontier(fetch, 304, notModified.Validators, null), cancellationToken);

            case FetchOutcome.Gone gone:
                return await TerminalAsync(fetch, known, Outcome.Failed, gone.Reason, Frontier(fetch, StatusOf(gone.Reason), null, null), cancellationToken);

            case FetchOutcome.Skipped skipped:
                return await TerminalAsync(fetch, known, Outcome.Skipped, skipped.Reason, Frontier(fetch, null, null, null, keepFacts: SignInWall.Is(skipped)),
                    countsFailure: SignInWall.Counts(skipped),
                    cancellationToken);

            case FetchOutcome.Refused refused:
                return await TerminalAsync(fetch, known, refused.Outcome switch
                {
                    RunItemOutcome.TooLarge => Outcome.TooLarge,
                    RunItemOutcome.Blocked => Outcome.Blocked,
                    _ => Outcome.Unsupported,
                }, refused.Reason, Frontier(fetch, null, null, null, keepFacts: SignInWall.Is(refused)), countsFailure: SignInWall.Is(refused), cancellationToken);

            case FetchOutcome.Quarantined finding:
                var context = new FetchContext(fetch.Source.SourceId, fetch.Source.Asker, fetch.Source.Classification, fetch.Run.Id, fetch.Source.Settings, false);
                // Settings.QuarantineRetentionDays (data-model §8) sets a new row's purge date; rows already written keep theirs.
                var retentionDays = (await settings.GetAsync(cancellationToken)).QuarantineRetentionDays;
                var record = QuarantineRecord.For(finding, context, fetch.DisplayName, fetch.IdentityKind == IdentityKinds.Url ? new Uri(fetch.Identity) : null, now,
                    retentionDays);
                await quarantine.AddAsync(record, cancellationToken);
                SecurityEvents.MalwareDetected(_security, finding.Signature, finding.Sha256, record.Origin, fetch.Source.SourceId, fetch.Run.Id, known?.Id,
                    fetch.Source.Classification);
                return await TerminalAsync(fetch, known, Outcome.Malware, finding.Reason, Frontier(fetch, 200, null, null), cancellationToken);

            case FetchOutcome.Transient transient when (transient.CountsAttempt && fetch.Job.Attempts >= fetch.Job.MaxAttempts) ||
                                                       scanWait.Expired(transient.Reason, fetch.Job):
                // The last attempt, or 24 h without a ClamAV verdict: the document fails for the run instead of dying
                // without a run item or waiting forever. A known document counts one more failure, in the fenced commit.
                return await TerminalAsync(fetch, known, Outcome.Failed, transient.Reason, Frontier(fetch, null, null, null), countsFailure: true, cancellationToken);

            case FetchOutcome.Transient transient:
                return new JobResult.TransientError(transient.Reason, transient.RetryAfter, transient.CountsAttempt);

            case FetchOutcome.Failed failed:
                return await TerminalAsync(fetch, known, Outcome.Failed, failed.Reason, Frontier(fetch, StatusOf(failed.Reason), null, null, keepFacts: SignInWall.Is(failed)),
                    countsFailure: true, cancellationToken);

            default:
                throw new InvalidOperationException($"Unexpected fetch outcome {outcome.GetType().Name}.");
        }
    }

    /// <summary>
    /// <c>EnsureCurrent</c> and the processing segment of one document (engine design §2.3, §7.4): unchanged when the live set
    /// already has the wanted key, else the stages from the caches, committed with the continuation.
    /// </summary>
    public async Task<JobResult> ProcessAsync(FetchCase fetch, DocumentRow document, BlobKey? rawKey, string? declaredMediaType, bool changed,
        FrontierCompletion? frontier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        ArgumentNullException.ThrowIfNull(document);
        var reconciliation = await reconciler.ReconcileAsync(fetch.Source, document, fetch.Pipeline.VersionId, cancellationToken);
        // Seen without its content (a removal check of an incremental run) and not at the source's level yet, or not in a closed source's own
        // part: nothing is written where it is (engine design §15); the next fetch of the page brings it over.
        var behind = !string.Equals(document.Classification, fetch.Source.Classification, StringComparison.Ordinal) || document.Partitioned != fetch.Partitioned;
        if (!changed && (behind || (reconciliation.Action == ReconcileAction.Current && !await documents.AttachmentsBehindAsync(document, cancellationToken))))
        {
            return await TerminalAsync(fetch, document, Outcome.Unchanged, fetch.UnchangedReason, frontier, cancellationToken);
        }

        var executionId = document.CurrentExecutionId ?? throw new InvalidOperationException("A fetched document has an execution id.");
        var input = new SegmentInput(document, fetch.Pipeline, fetch.Source.CollectionClassification)
        {
            RawKey = rawKey,
            DeclaredMediaType = declaredMediaType,
            SiteProfile = reconciliation.SiteProfile,
        };
        var result = await segment.RunAsync(input, JobClasses.Fetch, null, cancellationToken);
        return await CommitSegmentAsync(fetch.Source, fetch.Run.Id, fetch.Pipeline.VersionId, fetch.Job, document, executionId, result, frontier, fetch.CompletesJob,
            cancellationToken);
    }

    /// <summary>
    /// <c>EnsureCurrent</c> of a <c>reprocess</c> run (engine design §2.3, §9.2, §12.2, §12.3): one live document against
    /// <paramref name="pipeline"/> and its host's current site-profile version, without a fetch, decided by
    /// <see cref="Reconciler"/>. A current live set is left alone; a <c>superseded</c> set with the wanted key (kept 14 days:
    /// a rollback of the pipeline or of the host's site profile) is swapped back here (<see cref="SwapBackAsync"/>), with no
    /// <c>parse</c> or <c>embed</c> job; otherwise the segment runs from the
    /// first stage without cached output and its continuation (<c>parse</c> or <c>embed</c>, where a set differing only by
    /// label is re-keyed) commits fenced. Neither completes the <c>sync</c> job that iterates the documents.
    /// </summary>
    public async Task<EnsureOutcome> EnsureCurrentAsync(SourceContext source, Guid runId, PipelineRun pipeline, DocumentRow document, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(document);
        var reconciliation = await reconciler.ReconcileAsync(source, document, pipeline.VersionId, cancellationToken);
        switch (reconciliation.Action)
        {
            case ReconcileAction.Current:
                return EnsureOutcome.Current;
            case ReconcileAction.SwapBack:
                await SwapBackAsync(source, runId, pipeline.VersionId, document, reconciliation, cancellationToken);
                return EnsureOutcome.Committed;
        }

        var executionId = document.CurrentExecutionId ?? throw new InvalidOperationException("A fetched document has an execution id.");
        var input = new SegmentInput(document, pipeline, source.CollectionClassification)
        {
            DeclaredMediaType = document.MediaType,
            SiteProfile = reconciliation.SiteProfile,
        };
        var result = await segment.RunAsync(input, JobClasses.Fetch, null, cancellationToken);
        await CommitSegmentAsync(source, runId, pipeline.VersionId, null, document, executionId, result, null, completeJob: true, cancellationToken);
        return EnsureOutcome.Committed;
    }

    /// <summary>
    /// A forced <c>reprocess</c> of one live document (engine design §7.5, §8): a new execution id supersedes any work in
    /// flight for it, and the segment runs with the output cache bypassed from <paramref name="bypassFrom"/> on
    /// (<see cref="StageBypass"/>), the stages before it served from the cache, and commits fenced with its continuation
    /// (<c>parse</c> carrying the bypass, or <c>embed</c>). The wanted set is not consulted: a current document is
    /// re-processed too. The execution id is derived from the run and the document (<see cref="ForcedExecutionId"/>), so a
    /// retried iteration keeps it and finds what it already stored. A document whose content changed or that was deleted
    /// since it was listed is left to its own execution. Never completes the <c>sync</c> job.
    /// </summary>
    public async Task ForceAsync(SourceContext source, Guid runId, PipelineRun pipeline, DocumentRow document, string bypassFrom, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(pipeline);
        ArgumentNullException.ThrowIfNull(document);
        var contentHash = document.ContentHash ?? throw new InvalidOperationException("The document has no content yet.");
        var executionId = ForcedExecutionId(runId, document.Id);
        if (document.CurrentExecutionId != executionId)
        {
            await using var connection = await database.OpenAsync(cancellationToken);
            await using var command = new NpgsqlCommand(ForceExecutionSql, connection)
            {
                Parameters = { Db.P(document.Id), Db.P(executionId), Db.P(contentHash) },
            };
            if (await command.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                return;
            }
        }

        var forced = document with { CurrentExecutionId = executionId };
        var reconciliation = await reconciler.ReconcileAsync(source, forced, pipeline.VersionId, cancellationToken);
        var input = new SegmentInput(forced, pipeline, source.CollectionClassification)
        {
            DeclaredMediaType = forced.MediaType,
            SiteProfile = reconciliation.SiteProfile,
            BypassFrom = bypassFrom,
        };
        var result = await segment.RunAsync(input, JobClasses.Fetch, null, cancellationToken);
        await CommitSegmentAsync(source, runId, pipeline.VersionId, null, forced, executionId, result, null, completeJob: true, cancellationToken);
    }

    /// <summary>The execution id of a forced reprocess of <paramref name="documentId"/> in run <paramref name="runId"/>: a version-8 UUID from SHA-256 of both ids.</summary>
    public static Guid ForcedExecutionId(Guid runId, Guid documentId)
    {
        Span<byte> ids = stackalloc byte[32];
        runId.TryWriteBytes(ids, bigEndian: true, out _);
        documentId.TryWriteBytes(ids[16..], bigEndian: true, out _);
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(ids, hash);
        hash[6] = (byte)((hash[6] & 0x0F) | 0x80);
        hash[8] = (byte)((hash[8] & 0x3F) | 0x80);
        return new Guid(hash[..16], bigEndian: true);
    }

    /// <summary>
    /// Swaps <paramref name="reconciliation"/>'s kept set back (engine design §2.3, §12.3, §14 rule 1) in run
    /// <paramref name="runId"/>, with no <c>parse</c> or <c>embed</c> job and no job to complete: an <c>updated</c> item
    /// (<see cref="ChunkSetSwap.SwappedBackReason"/>) on success, a <c>superseded</c> one when the execution or the published
    /// version moved on meanwhile.
    /// </summary>
    public async Task<SwapResult> SwapBackAsync(SourceContext source, Guid runId, Guid pipelineVersionId, DocumentRow document, Reconciliation reconciliation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(reconciliation);
        var kept = reconciliation.Kept ?? throw new InvalidOperationException("Only a kept set is swapped back.");
        var executionId = document.CurrentExecutionId ?? throw new InvalidOperationException("A fetched document has an execution id.");
        var swap = new SwapRequest(source, document, executionId, reconciliation.Wanted.ContentHash, pipelineVersionId, runId, kept, reconciliation.Live,
            SwappedBack: true, Job: null);
        var result = await swaps.SwapAsync(swap, cancellationToken);
        var reason = result switch
        {
            SwapResult.Fenced => "execution.superseded",
            SwapResult.Republished => EmbedJobHandler.Republished,
            _ => null,
        };
        if (reason is not null)
        {
            await TerminalAsync(source, runId, null, document, document.CanonicalIdentity, Outcome.Superseded, reason, pipelineVersionId, null, null,
                completeJob: true, cancellationToken);
        }

        return result;
    }

    /// <summary>
    /// The segment commit (engine design §7.4–§7.6), shared by the <c>fetch</c> and <c>parse</c> jobs and a
    /// <c>reprocess</c> run's iteration (<paramref name="job"/> null: nothing completes): fenced on the execution, else a
    /// <c>superseded</c> item (the newer execution records the real outcome). With <paramref name="completeJob"/> false the job's
    /// lease is held, not completed (<see cref="FetchCase.CompletesJob"/>).
    /// </summary>
    /// <exception cref="SourceReclassifiedException">
    /// The source has another level now (engine design §15): nothing is committed, and the blobs the segment stored are tombstoned.
    /// </exception>
    public async Task<JobResult> CommitSegmentAsync(SourceContext source, Guid runId, Guid pipelineVersionId, LeasedJob? job, DocumentRow document,
        Guid executionId, SegmentResult result, FrontierCompletion? frontier, bool completeJob, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(result);
        try
        {
            return await CommitSegmentCoreAsync(source, runId, pipelineVersionId, job, document, executionId, result, frontier, completeJob, cancellationToken);
        }
        catch (SourceReclassifiedException)
        {
            await TombstoneOutputsAsync(database, document, result, time.GetUtcNow(), cancellationToken);
            throw;
        }
    }

    /// <summary>Tombstones what a segment stored before its commit was refused: its new outputs, and an e-mail's parts.</summary>
    internal static Task TombstoneOutputsAsync(JobDatabase database, DocumentRow document, SegmentResult result, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var parts = result.Attachments?.Where(a => a.Sha256 is not null).Select(a => document.Raw.Content(a.Sha256!).Value) ?? [];
        return SourceLevels.TombstoneAsync(database, [.. result.Outputs.Select(o => o.BlobPath), .. parts], SourceLevels.Reclassified, now, cancellationToken);
    }

    private async Task<JobResult> CommitSegmentCoreAsync(SourceContext source, Guid runId, Guid pipelineVersionId, LeasedJob? job, DocumentRow document,
        Guid executionId, SegmentResult result, FrontierCompletion? frontier, bool completeJob, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        await using (var commit = await EngineCommit.BeginAsync(database, cancellationToken))
        {
            await commit.HoldSourceAsync(document, cancellationToken);
            if (await commit.FenceAsync(document.Id, document.Classification, executionId, document.ContentHash!, cancellationToken))
            {
                await commit.AddOutputsAsync(result.Outputs, cancellationToken);
                switch (result)
                {
                    case SegmentResult.Embed embed:
                        await commit.SetFactsAsync(document.Id, embed.Facts, cancellationToken);
                        if (embed.Observation(document, time.GetUtcNow()) is { } observation)
                        {
                            await commit.AddObservationAsync(observation, cancellationToken);
                        }

                        if (embed.Attachments is { } attachments)
                        {
                            // An e-mail's attachments become its child documents in this fenced commit (connectors §10 step 2).
                            await AttachmentChildren.WriteAsync(commit, queue, source, runId, pipelineVersionId, document, attachments, time.GetUtcNow(),
                                cancellationToken);
                        }

                        await commit.EnqueueAsync(queue, [SyncJobs.Embed(source, document, executionId, pipelineVersionId, runId, embed.PersonalDataKey,
                            embed.ParseRuleKey)], cancellationToken);
                        break;
                    case SegmentResult.Parse parse:
                        await commit.SetFactsAsync(document.Id, parse.Facts, cancellationToken);
                        await commit.EnqueueAsync(queue, [SyncJobs.Parse(source, document, executionId, pipelineVersionId, runId, parse.DetectKey,
                            bypassFrom: parse.BypassFrom)], cancellationToken);
                        break;
                    case SegmentResult.Ended ended:
                        await commit.SetParseOutcomeAsync(document.Id, EngineText.Outcome(ended.Outcome), cancellationToken);
                        await commit.AddRunItemAsync(Item(runId, document, document.CanonicalIdentity, ended.Outcome, ended.Reason, pipelineVersionId), cancellationToken);
                        break;
                }

                if (frontier is not null)
                {
                    await commit.CompleteFrontierAsync(frontier, cancellationToken);
                }

                if (job is null || await JobAsync(commit, job, completeJob, cancellationToken))
                {
                    await commit.CommitAsync(cancellationToken);
                    return new JobResult.Committed();
                }

                return new JobResult.Success();
            }
        }

        LogSuperseded(logger, document.Id, executionId);
        return await TerminalAsync(source, runId, job, document, document.CanonicalIdentity, Outcome.Superseded, "execution.superseded", pipelineVersionId,
            frontier, null, completeJob, cancellationToken);
    }

    /// <summary>A terminal outcome without a segment: the run item, the frontier row and the job's completion (when given) in one transaction.</summary>
    public Task<JobResult> TerminalAsync(FetchCase fetch, DocumentRow? document, Outcome outcome, string? reason, FrontierCompletion? frontier,
        CancellationToken cancellationToken) =>
        TerminalAsync(fetch, document, outcome, reason, frontier, countsFailure: false, cancellationToken);

    /// <summary>
    /// A terminal outcome without a segment; with <paramref name="countsFailure"/> a known <paramref name="document"/>'s
    /// <c>ConsecutiveFailures</c> goes one up in the same fenced transaction (connectors design §13.1, #1505): only a page's, since a file
    /// that can't be read, scanned or processed was taken away by nobody.
    /// </summary>
    private Task<JobResult> TerminalAsync(FetchCase fetch, DocumentRow? document, Outcome outcome, string? reason, FrontierCompletion? frontier,
        bool countsFailure, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fetch);
        var item = TerminalItem(fetch.Source, fetch.Run.Id, document, document?.CanonicalIdentity ?? fetch.Identity, outcome, reason, fetch.Pipeline.VersionId);
        return CommitTerminalAsync(fetch.Job, fetch.ContentHash is null ? item : item with { ContentHash = fetch.ContentHash }, frontier, null, fetch.CompletesJob,
            countsFailure && fetch.IdentityKind == IdentityKinds.Url ? document?.Id : null, cancellationToken);
    }

    /// <summary>
    /// A terminal outcome of a document outside a segment; with <paramref name="usage"/> (an <c>embed</c> job's calls) the item's
    /// <c>CostUsd</c> is their cost and they are added to <c>CollectionDailyUsage</c> in the same transaction (engine design §10.6).
    /// </summary>
    public Task<JobResult> TerminalAsync(SourceContext source, Guid runId, LeasedJob? job, DocumentRow? document, string identityText, Outcome outcome,
        string? reason, Guid? pipelineVersionId, FrontierCompletion? frontier, JobUsage? usage, bool completeJob, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CommitTerminalAsync(job, TerminalItem(source, runId, document, identityText, outcome, reason, pipelineVersionId), frontier, usage, completeJob,
            null, cancellationToken);
    }

    /// <summary>
    /// A <c>failed</c> item of a page whose fetch failed for good outside <see cref="HandleAsync"/> (a URL list's or a crawl's
    /// give-up, a crawl fetch whose attempts ran out; connectors design §5.4): as
    /// <see cref="TerminalAsync(SourceContext, Guid, LeasedJob?, DocumentRow?, string, Outcome, string?, Guid?, FrontierCompletion?, JobUsage?, bool, CancellationToken)"/>,
    /// and a known <paramref name="document"/>'s <c>ConsecutiveFailures</c> one higher in the same fenced transaction, so an
    /// execution whose commit is refused counts nothing (#1505).
    /// </summary>
    public Task<JobResult> FailedAsync(SourceContext source, Guid runId, LeasedJob job, DocumentRow? document, string identityText, string reason,
        Guid? pipelineVersionId, FrontierCompletion? frontier, bool completeJob, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return CommitTerminalAsync(job, TerminalItem(source, runId, document, identityText, Outcome.Failed, reason, pipelineVersionId), frontier, null, completeJob,
            document?.Id, cancellationToken);
    }

    /// <summary>The job's completion in the commit, or only its lease held (<see cref="FetchCase.CompletesJob"/>): false when the lease was lost.</summary>
    private Task<bool> JobAsync(EngineCommit commit, LeasedJob job, bool complete, CancellationToken cancellationToken) =>
        complete ? commit.CompleteJobAsync(queue, job, null, cancellationToken) : commit.HoldJobAsync(job, cancellationToken);

    private static RunItemRow TerminalItem(SourceContext source, Guid runId, DocumentRow? document, string identityText, Outcome outcome, string? reason,
        Guid? pipelineVersionId) =>
        new(runId, source.Classification, document?.Id, identityText, outcome)
        {
            Reason = reason,
            Strategy = document?.ParseStrategy,
            PipelineVersionId = pipelineVersionId,
            ExecutionId = document?.CurrentExecutionId,
            ContentHash = document?.ContentHash,
        };

    private async Task<JobResult> CommitTerminalAsync(LeasedJob? job, RunItemRow item, FrontierCompletion? frontier, JobUsage? usage, bool completeJob,
        Guid? failedDocumentId, CancellationToken cancellationToken)
    {
        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        await commit.AddRunItemAsync(item with { CostUsd = usage?.PendingCostUsd }, cancellationToken);
        if (failedDocumentId is { } documentId)
        {
            await commit.DocumentFailedAsync(documentId, cancellationToken);
        }

        if (frontier is not null)
        {
            await commit.CompleteFrontierAsync(frontier, cancellationToken);
        }

        if (job is not null && !await JobAsync(commit, job, completeJob, cancellationToken))
        {
            // The lease is gone: nothing is written; the dispatcher records the loss.
            return new JobResult.Success();
        }

        if (usage is not null)
        {
            await commit.AddUsageAsync(usage, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
        return new JobResult.Committed();
    }

    private static RunItemRow Item(Guid runId, DocumentRow document, string identityText, Outcome outcome, string? reason, Guid pipelineVersionId) =>
        new(runId, document.Classification, document.Id, identityText, outcome)
        {
            Reason = reason,
            Strategy = document.ParseStrategy,
            PipelineVersionId = pipelineVersionId,
            ExecutionId = document.CurrentExecutionId,
            ContentHash = document.ContentHash,
        };

    /// <summary>The frontier's completion; with <paramref name="keepFacts"/> (<see cref="SignInWall"/>) the last good answer's facts stay.</summary>
    private FrontierCompletion? Frontier(FetchCase fetch, short? status, Validators? validators, byte[]? contentHash, bool keepFacts = false) =>
        fetch.Frontier ?? (fetch.FrontierUrlHash is { } urlHash
            ? new FrontierCompletion(fetch.Source.SourceId, fetch.Source.Classification, urlHash, fetch.Run.Id, time.GetUtcNow(), status,
                validators?.ETag, validators?.LastModified, contentHash)
            {
                KeepFacts = keepFacts,
            }
            : null);

    private static short? StatusOf(string reason) =>
        reason.StartsWith("http.", StringComparison.Ordinal) &&
        short.TryParse(reason.AsSpan(5), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var code)
            ? code
            : null;

    [LoggerMessage(LogLevel.Information, "Document {DocumentId}: execution {ExecutionId} was superseded before its commit")]
    private static partial void LogSuperseded(ILogger logger, Guid documentId, Guid executionId);
}
