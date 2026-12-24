using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Definitions;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Connectors.UrlList;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>
/// <c>sync</c> jobs (engine design §9.2, §10; connectors design §2.2, §13). The first job of a run (no <c>runId</c>) waits
/// while another run of the source is running, resolves the source's published pipeline version (fail closed) and opens
/// the run under its own job id with the payload's kind and trigger; continuations carry the run. Phase <c>list</c> runs
/// the connector's listing (<c>sync</c>), the failed identities (<c>retry-failed</c>), the live documents
/// (<c>reprocess</c>) or the rows a crawl run left (<c>continue</c>, crawl only; <see cref="SourceReruns"/>); <c>fetch</c> tops the run's fetches up again; <c>reconcile</c> (enqueued
/// by the <see cref="RunFinalizer"/> or a crawl's fetch phase) applies deletions through the guard, for a crawl after its
/// completeness and with its report. A paused or deleted source cancels the run, and so does a closed one without an approval in force (<see cref="ApprovalGate"/>). A <c>reprocess</c> with <c>force</c>
/// bypasses the output cache from <c>fromStage</c> on (default <c>parse</c>; engine design §8, <see cref="StageBypass"/>);
/// <c>fromStage</c> <c>fetch</c> is refused, since a reprocess never fetches.
/// </summary>
internal sealed partial class SyncJobHandler(
    SourceContexts sources,
    RunStore runs,
    UrlListSource urlLists,
    UploadSource uploads,
    CrawlSourceRunner crawls,
    SourceReruns reruns,
    UrlListConnector urlListConnector,
    UploadConnector uploadConnector,
    DocumentStore documents,
    IndexWriter index,
    IDeletionProposalStore proposals,
    EngineSettings settings,
    IJobQueue queue,
    JobDatabase database,
    ConfigVersionState config,
    LeftLevelSweep leftLevels,
    ApprovalGate approvals,
    TimeProvider time,
    ILogger<SyncJobHandler> logger) : IJobHandler
{
    public const string InvalidPayload = "sync.invalid_payload";
    public const string Unsupported = "sync.unsupported";
    public const string RunInProgress = "sync.run_in_progress";

    private static readonly TimeSpan RunInProgressDelay = TimeSpan.FromMinutes(1);

    /// <summary>How long what follows a sync's last commit may take; the claims it leaves, the nightly maintenance removes.</summary>
    private static readonly TimeSpan AfterCommit = TimeSpan.FromMinutes(1);

    // Each document's latest answer. A blocked item is a redirect whose target could not be asked (robots.disallow of another
    // page, often the sign-in host's), so it says nothing of the page itself.
    private const string ExplicitSql = """
        SELECT DISTINCT ON ("DocumentId") "DocumentId", CASE WHEN "Outcome" <> 'blocked' THEN "Reason" END FROM content."RunItems"
        WHERE "RunId" = $1 AND "DocumentId" IS NOT NULL
        ORDER BY "DocumentId", "CreatedAt" DESC, "Id" DESC
        """;

    private const string OtherRunSql = """
        SELECT EXISTS (SELECT 1 FROM content."Runs" WHERE "SourceId" = $1 AND "State" = 'running' AND "Id" <> $2)
        """;

    private const string LockRunSql = """SELECT 1 FROM content."Runs" WHERE "Id" = $1 FOR UPDATE""";

    private const string DegradeSql = """
        UPDATE content."Runs" SET "State" = 'degraded' WHERE "Id" = $1 AND "State" = 'awaiting-deletion-confirmation'
        """;

    public string JobClass => JobClasses.Sync;

    public async Task<JobResult> ExecuteAsync(JobContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        config.EnsureConfirmed();
        var job = context.Job;
        if (SyncJobs.Read<SyncPayload>(job) is not { } payload)
        {
            return new JobResult.FatalError(InvalidPayload);
        }

        if (await sources.GetAsync(payload.SourceId, cancellationToken) is not { } source)
        {
            return new JobResult.FatalError("source.unknown");
        }

        var runId = payload.RunId ?? job.Id;
        if (!source.Active)
        {
            await runs.CancelAsync(runId, cancellationToken);
            return new JobResult.Success("""{"cancelled":"source.paused"}""");
        }

        // A reprocess fetches nothing: what a closed source has goes on being kept in order without an approval.
        if (payload.Kind != SyncKind.Reprocess && await approvals.StopAsync(source, runId, cancellationToken) is { } stopped)
        {
            return stopped;
        }

        var bypassFrom = payload.Kind == SyncKind.Reprocess && payload.Force ? payload.FromStage ?? StageNames.Parse : null;
        if (bypassFrom is not null && !StageBypass.IsStage(bypassFrom))
        {
            return new JobResult.FatalError(InvalidPayload);
        }

        if (bypassFrom == StageNames.Fetch)
        {
            return new JobResult.FatalError(StageBypass.FetchUnsupported);
        }

        if (payload is { Kind: SyncKind.Continue, Phase: SyncPhase.List, ContinuesRunId: null })
        {
            return new JobResult.FatalError(InvalidPayload);
        }

        if (source.Type is not (SourceTypes.UrlList or SourceTypes.Upload or SourceTypes.Crawl)
            || (payload.Kind == SyncKind.Continue && source.Type != SourceTypes.Crawl))
        {
            LogUnsupported(logger, source.SourceId, source.Type, RunStore.Text(payload.Kind));
            return new JobResult.FatalError(Unsupported);
        }

        RunRow? run;
        if (payload.RunId is null)
        {
            if (await OtherRunAsync(source.SourceId, runId, cancellationToken))
            {
                return new JobResult.TransientError(RunInProgress, RunInProgressDelay, CountsAttempt: false);
            }

            if (source.PublishedVersionId is not { } versionId)
            {
                return new JobResult.FatalError("pipeline.unpublished");
            }

            try
            {
                await sources.VersionAsync(versionId, source.Type, cancellationToken);
            }
            catch (PipelineRefusedException refused)
            {
                return new JobResult.FatalError(refused.Reason);
            }

            run = await runs.OpenAsync(runId, source, payload, versionId, cancellationToken);
            if (source.Type != SourceTypes.Upload && !SourceLevels.IsStale(run, source))
            {
                // Before the listing, which names each page by its host's profile (engine design §15). Nothing to do but after a change of the level.
                await SiteProfileLevels.CarryAsync(database, source.SourceId, source.Classification, time.GetUtcNow(), cancellationToken);
            }
        }
        else
        {
            run = await runs.GetAsync(runId, cancellationToken);
        }

        if (run is not { State: RunStates.Running })
        {
            return new JobResult.Success();
        }

        // An upload's listing goes on: it only writes the batch's slots, which no later sync would find (SettingsEffects.EndStaleRunsAsync).
        if (SourceLevels.IsStale(run, source) && !(source.Type == SourceTypes.Upload && payload.Phase == SyncPhase.List))
        {
            return await ReclassifiedAsync(run, cancellationToken);
        }

        try
        {
            return (payload.Kind, payload.Phase) switch
            {
                (SyncKind.Reprocess, _) => await reruns.ReprocessAsync(source, run, job, bypassFrom, cancellationToken),
                (SyncKind.RetryFailed, SyncPhase.List) => await reruns.RetryFailedAsync(source, run, cancellationToken),
                (SyncKind.Continue, SyncPhase.List) => await reruns.ContinueAsync(source, run, payload.ContinuesRunId!.Value, cancellationToken),
                (_, SyncPhase.List) when source.Type == SourceTypes.UrlList => await urlLists.ListAsync(source, run, payload, job, cancellationToken),
                (_, SyncPhase.List) when source.Type == SourceTypes.Crawl => await crawls.ListAsync(source, run, payload, job, cancellationToken),
                (_, SyncPhase.List) => await uploads.ListAsync(source, run, payload, cancellationToken),
                (_, SyncPhase.Fetch) when source.Type == SourceTypes.UrlList => await RequeueReleasedAsync(source, run, cancellationToken),
                (_, SyncPhase.Fetch) when source.Type == SourceTypes.Crawl => await crawls.FetchPhaseAsync(source, run, job, cancellationToken),
                (_, SyncPhase.Fetch) => new JobResult.Success(),
                _ => await ReconcileAsync(source, run, job, cancellationToken),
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
            // A reprocess's segment: the retried job resumes from the run's checkpoint.
            return StageResults.From(transient);
        }
    }

    /// <summary>The source has another level now (engine design §15): the run ends, and the scheduler starts a sync at that one.</summary>
    private async Task<JobResult> ReclassifiedAsync(RunRow run, CancellationToken cancellationToken)
    {
        await runs.ReclassifiedAsync(run.Id, cancellationToken);
        return new JobResult.Success(SourceLevels.CancelledResult);
    }

    private async Task<JobResult> RequeueReleasedAsync(SourceContext source, RunRow run, CancellationToken cancellationToken)
    {
        await urlLists.RequeueReleasedAsync(source, run.Id, cancellationToken);
        return new JobResult.Success();
    }

    /// <summary>
    /// Connectors design §13: candidates from this run's explicit answers (<c>http.404</c>, …) and repeated failures (of pages: a file
    /// is a candidate only as <c>upload.deleted</c>), plus
    /// the identities the complete listing no longer has (<c>removed-from-list</c>, after a URL list's identity change
    /// <c>identity-changed</c> (<see cref="SettingsCandidates.UrlList"/>), <c>upload.deleted</c>, all exempt), or for
    /// a crawl the documents a complete traversal did not reach (<c>not-seen</c>); the guard decides; an older waiting
    /// proposal of the source is superseded (its run's <c>deletions</c> section rewritten); applied deletions are soft deletes
    /// with a <c>deleted</c> run item; a crawl's report sections, the run's <c>deletions</c> section (connectors design §5.5)
    /// and the run's phase <c>done</c> commit with the job's completion.
    /// </summary>
    private async Task<JobResult> ReconcileAsync(SourceContext source, RunRow run, LeasedJob job, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var values = await settings.GetAsync(cancellationToken);
        var all = await documents.SourceDocumentsAsync(source.SourceId, cancellationToken);
        var explicitGone = await ExplicitAsync(run.Id, cancellationToken);
        List<DeletionCandidate> candidates;
        bool emptyListing;
        string? crawlReport = null;
        IReadOnlySet<Guid> redirectFailures = new HashSet<Guid>();
        if (source.Type == SourceTypes.Crawl)
        {
            // Counted below with the job's completion, and already in this run's decision.
            redirectFailures = await crawls.RedirectFailuresAsync(source, run.Id, cancellationToken);
            all = [.. all.Select(d => redirectFailures.Contains(d.Id) ? d with { ConsecutiveFailures = (short)Math.Min(d.ConsecutiveFailures + 1, short.MaxValue) } : d)];
            var crawl = await crawls.PrepareReconcileAsync(source, run, all, explicitGone, cancellationToken);
            candidates = [.. crawl.Candidates];
            emptyListing = crawl.EmptyListing;
            crawlReport = crawl.Report;
        }
        else
        {
            var context = new ListingContext(source.SourceId, source.Asker, source.Classification, run.Id, source.Settings);
            var listed = new HashSet<string>(StringComparer.Ordinal);
            var identities = source.Type == SourceTypes.UrlList
                ? urlListConnector.ListIdentitiesAsync(context, cancellationToken)
                : uploadConnector.ListIdentitiesAsync(context, cancellationToken);
            await foreach (var listedIdentity in identities)
            {
                listed.Add(listedIdentity);
            }

            // A file is gone when an administrator deleted it, and for no other reason: what its fetches met says nothing of that.
            candidates = source.Type == SourceTypes.UrlList
                // Kept here too: a page that isn't a failure for its host's sake can still be one its admin took off the list.
                ? [.. approvals.Kept(source, all, DeletionCandidates.FromTraversal(run.Id, all, new TraversalVerdict(false, [], null, null), explicitGone, new HashSet<Guid>(), now), now)]
                : [];
            var unlisted = source.Type == SourceTypes.UrlList
                ? SettingsCandidates.UrlList(all, listed, UrlListConnector.Settings(source.Settings).Canonicalizer(),
                    (await SettingsEffects.SinceAppliedAsync(database, source.SourceId, run.Id, cancellationToken)).Identity)
                : DeletionCandidates.FromListing(all, listed, listingComplete: true, DeletionReasons.UploadDeleted);
            candidates.AddRange(unlisted.Where(c => candidates.All(x => x.DocumentId != c.DocumentId)));
            emptyListing = listed.Count == 0;
        }

        candidates = [.. approvals.Kept(source, all, candidates, now)];
        var decision = DeletionGuard.Evaluate(candidates, DeletionCandidates.Live(all), emptyListing, values.Guard);

        if (await proposals.WaitingRunAsync(source.SourceId, cancellationToken) is { } waiting && waiting != run.Id)
        {
            // One transaction, the older run's row locked first as the confirm and reject commands lock it: its proposals are read,
            // superseded and written, the run degrades and its deletions section is rewritten together, so a decision taken in
            // between is never overwritten and a crash leaves either all of it or none.
            await using var supersede = await EngineCommit.BeginAsync(database, cancellationToken);
            await using (var lockRun = new NpgsqlCommand(LockRunSql, supersede.Connection, supersede.Transaction) { Parameters = { Db.P(waiting) } })
            {
                await lockRun.ExecuteNonQueryAsync(cancellationToken);
            }

            var superseded = DeletionProposalLifecycle.Supersede(await proposals.ListAsync(waiting, supersede.Transaction, cancellationToken), now);
            await proposals.WriteAsync(superseded.Proposals, supersede.Transaction, cancellationToken);
            await using (var degrade = new NpgsqlCommand(DegradeSql, supersede.Connection, supersede.Transaction) { Parameters = { Db.P(waiting) } })
            {
                await degrade.ExecuteNonQueryAsync(cancellationToken);
            }

            await DeletionReport.WriteAsync(waiting, superseded.Proposals, supersede.Transaction, cancellationToken);
            await supersede.CommitAsync(cancellationToken);
        }

        var outcome = DeletionProposalLifecycle.Reconcile(run.Id, source.SourceId, source.Classification, decision, now);
        await proposals.WriteAsync(outcome.Proposals, cancellationToken);
        await index.SoftDeleteDocumentsAsync(outcome.Delete, now, cancellationToken);
        if (decision.Tripped)
        {
            LogGuardTripped(logger, run.Id, decision.Rule.ToString(), decision.NonExempt, decision.Live);
        }

        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        var byId = all.ToDictionary(d => d.Id);
        var reasons = candidates.ToDictionary(c => c.DocumentId, c => c.Reason);
        foreach (var deleted in outcome.Delete)
        {
            await commit.AddRunItemAsync(new RunItemRow(run.Id, source.Classification, deleted, byId[deleted].CanonicalIdentity, Outcome.Deleted)
            {
                Reason = reasons.GetValueOrDefault(deleted),
            }, cancellationToken);
        }

        foreach (var failed in redirectFailures)
        {
            await commit.DocumentFailedAsync(failed, cancellationToken);
        }

        if (crawlReport is not null)
        {
            await RunStore.AddReportAsync(run.Id, crawlReport, commit.Transaction, cancellationToken);
        }

        await approvals.ReportAsync(run.Id, commit.Transaction, cancellationToken);
        await DeletionReport.WriteAsync(run.Id, outcome.Proposals, commit.Transaction, cancellationToken);
        await runs.SetPhaseAsync(run.Id, RunPhases.Done, commit.Transaction, cancellationToken);
        if (!await commit.CompleteJobAsync(queue, job, null, cancellationToken))
        {
            return new JobResult.Success();
        }

        await commit.CommitAsync(cancellationToken);
        // The job is completed, so the next heartbeat finds no lease to renew and cancels the job's token; what follows goes on without it.
        using var after = new CancellationTokenSource(AfterCommit, time);
        if (crawlReport is not null)
        {
            // Only a crawl's report has a completeness section; a URL list's or an upload's holds its deletions alone.
            await crawls.RecordIncompleteRunsAsync(after.Token);
        }

        if (source.Type != SourceTypes.Upload)
        {
            // What the source claimed at a level it had before: the run has claimed its addresses at this one.
            await leftLevels.ClaimsAsync(source.SourceId, after.Token);
        }

        return new JobResult.Committed();
    }

    private async Task<IReadOnlyDictionary<Guid, string>> ExplicitAsync(Guid runId, CancellationToken cancellationToken)
    {
        var reasons = new Dictionary<Guid, string>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ExplicitSql, connection) { Parameters = { Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            if (Db.String(reader, 1) is { } reason)
            {
                reasons[reader.GetGuid(0)] = reason;
            }
        }

        return reasons;
    }

    private async Task<bool> OtherRunAsync(Guid sourceId, Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OtherRunSql, connection) { Parameters = { Db.P(sourceId), Db.P(runId) } };
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    [LoggerMessage(LogLevel.Warning, "Source {SourceId} ({SourceType}): sync kind {Kind} is not run by this build")]
    private static partial void LogUnsupported(ILogger logger, Guid sourceId, string sourceType, string kind);

    [LoggerMessage(LogLevel.Warning, "Run {RunId}: the deletion guard tripped ({Rule}: {Candidates} of {Live} live documents); proposals wait for a decision")]
    private static partial void LogGuardTripped(ILogger logger, Guid runId, string rule, int candidates, int live);
}
