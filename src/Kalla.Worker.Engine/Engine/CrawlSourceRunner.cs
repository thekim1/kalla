using System.Text.Json;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Jobs;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>What a crawl run's reconcile phase decides on (connectors design §5.4, §5.5, §13).</summary>
/// <param name="Verdict">The traversal's completeness.</param>
/// <param name="Candidates">The deletion candidates.</param>
/// <param name="EmptyListing">The traversal was complete and reached no document.</param>
/// <param name="Report">The crawl report's sections, a JSON object merged into <c>Runs.Report</c> in the reconcile commit.</param>
internal sealed record CrawlReconcile(TraversalVerdict Verdict, IReadOnlyList<DeletionCandidate> Candidates, bool EmptyListing, string Report);

/// <summary>
/// The crawl report's renderer counts (connectors design §8.6): pages rendered (every ready render whose content was stored,
/// with or without main text), of those the pages whose main text was empty (<c>parse.empty</c>, e.g. ready before the
/// content loaded), render failures, and of those the pages kept from their last good content.
/// </summary>
internal sealed record RenderSection(int Rendered, int Empty, int Failures, int KeptFromLastGood);

/// <summary>
/// The engine's part of a <c>crawl</c> source (connectors design §5, §6.0; engine design §9.2). Listing: the run's mode
/// (incremental only on hosts whose profile marks <c>lastmod</c> reliable, <c>revalidateEvery</c>) is fixed in
/// <c>Runs.Report</c>; seeds from start URLs and sitemaps are admitted per checkpoint and the listing yields after 1,000
/// items or 2 minutes; at its end the removal checks are admitted, and the frontier releaser (connectors design §6.3)
/// releases the claims as <c>fetch</c> jobs. Fetch: the traversal fetches one released claim and admits its links; the
/// document, its run item and the claim's completion commit together (<see cref="DocumentIngest"/>), so a worker that dies
/// between the fetch and the commit leaves the claim released for the reclaimed job. A <c>fetch</c>-phase continuation (the
/// finalizer's, or the night window's) enqueues again what lost its job and waits for the window; when nothing can move any
/// more (the claims of hosts the run ended, §6.4) the run goes on to its reconcile. Reconcile: completeness, deletion candidates and the crawl report's sections.
/// </summary>
internal sealed class CrawlSourceRunner(
    CrawlConnector connector,
    CrawlTraversal traversal,
    FrontierReleaser releaser,
    ICrawlFrontierStore frontier,
    ICrawlRunStore crawlRuns,
    IConnectorCheckpointStore checkpoints,
    ICrawlPolicySource policy,
    RunStore runs,
    DocumentStore documents,
    DocumentIngest ingest,
    ScanWait scanWait,
    ConnectorMetrics metrics,
    IJobQueue queue,
    JobDatabase database,
    IOptions<CrawlOptions> options,
    TimeProvider time)
{
    /// <summary>A listing yields at the next checkpoint after this many items (engine design §9.2).</summary>
    public const int ListingItems = 1000;

    private static readonly HashSet<string> GoneReasons = new(StringComparer.Ordinal)
    {
        DeletionReasons.Http404, DeletionReasons.Http410, DeletionReasons.MovedOutOfScope,
    };

    // The run's released claims, and whether the URL's fetch failed for good (CrawlSql.FetchFailedForGood): such a claim is
    // the releaser's to give up (FetchPayload.GiveUp), not to fetch again.
    private const string ReleasedSql = $"""
        SELECT c."UrlHash", EXISTS (SELECT 1 FROM content."Jobs" j WHERE {CrawlSql.FetchFailedForGood}) AS failed
        FROM content."CrawlClaims" c
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3 AND c."State" = 'released'
        """;

    // An item (i) that stands behind a sign-in, or may.
    private const string Walled = $"""(i."Outcome" || ' ' || coalesce(i."Reason", '')) LIKE ANY (string_to_array('{SignInWall.Items}', '|'))""";

    // Documents not seen in the run whose own URL had no item in it, and that a failed or walled URL of the run last led to: the
    // failure is theirs, once however many URLs lead there (§13.1). A URL with a document of its own counts on that one.
    private const string RedirectFailuresSql = $"""
        SELECT DISTINCT d."Id" FROM content."CrawlClaims" c
        JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
        JOIN content."Documents" d ON d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url' AND d."IdentityHash" = sha256(convert_to(f."RedirectTo", 'UTF8'))
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3
          AND d."DeletedAt" IS NULL AND d."LastRunId" IS DISTINCT FROM $3
          AND NOT EXISTS (SELECT 1 FROM content."Documents" o WHERE o."SourceId" = $2 AND o."IdentityKind" = 'url' AND o."IdentityHash" = {CrawlSql.Identity} AND o."DeletedAt" IS NULL)
          AND NOT EXISTS (SELECT 1 FROM content."RunItems" i WHERE i."RunId" = $3 AND i."DocumentId" = d."Id" AND i."Outcome" <> 'superseded')
          AND (SELECT (i."Outcome" = 'failed' OR {Walled}) AND coalesce(i."Reason", '') NOT LIKE '{SignInWall.NotCounted}' FROM content."RunItems" i
               WHERE i."RunId" = $3 AND i."Identity" = f."Url" AND i."Outcome" <> 'superseded'
               ORDER BY i."CreatedAt" DESC, i."Id" DESC LIMIT 1)
        """;

    // URLs of the run whose document the run did not see because they failed: a seed (whatever its outcome), or a URL at
    // any depth whose latest item of the run is failed (401/403, a sign-in page, TLS, 5xx after retries, http.soft_404) or may
    // stand behind a sign-in (SignInWall). They are
    // never not-seen candidates; their failures count toward persistent-failure (§3.2, §5.4, §13.1). A URL skipped by a trap or
    // the page limit has no failed item and stays a candidate. A removal check (the URL left the sitemap) is one only for a wall:
    // a section that closes leaves the sitemap too. The document is the URL's own or that of the page it last led to.
    private const string FailedInRunSql = $"""
        SELECT d."Id" FROM content."CrawlClaims" c
        JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
        JOIN content."Documents" d ON d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url'
          AND d."IdentityHash" IN ({CrawlSql.Identity}, sha256(convert_to(f."RedirectTo", 'UTF8')))
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3
          AND d."DeletedAt" IS NULL AND d."LastRunId" IS DISTINCT FROM $3
          AND ((c."Depth" = 0 AND NOT c."RemovalCheck") OR (
              SELECT (i."Outcome" = 'failed' AND NOT c."RemovalCheck") OR {Walled} FROM content."RunItems" i
              WHERE i."RunId" = $3 AND i."Identity" = f."Url" AND i."Outcome" <> 'superseded'
              ORDER BY i."CreatedAt" DESC, i."Id" DESC LIMIT 1))
        """;

    private const string MediaTypesSql = """
        SELECT "Id", "MediaType" FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "MediaType" IS NOT NULL
        """;

    // Live documents last reached deeper than the current maxDepth (a lowered limit, connectors design §12.3): by the source's claim at
    // its level, or, for a document the source's new level has not reached (engine design §15), by the one at the level it has; and likewise in
    // the part of the frontier the document is in.
    private const string BeyondDepthSql = $"""
        SELECT d."Id" FROM content."CrawlClaims" c
        JOIN content."Documents" d ON d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url' AND c."UrlHash" = {CrawlSql.KeyOfDocument}
        WHERE c."Classification" IN ($1, d."Classification") AND c."SourceId" = $2 AND c."Depth" > $3 AND d."DeletedAt" IS NULL
        """;

    // The run's removal checks and the latest item of each.
    private const string RemovalSql = """
        SELECT DISTINCT ON (i."Identity") i."Outcome", i."Reason"
        FROM content."CrawlClaims" c
        JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
        JOIN content."RunItems" i ON i."RunId" = c."RunId" AND i."Identity" = f."Url"
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3 AND c."RemovalCheck" AND i."Outcome" <> 'superseded'
        ORDER BY i."Identity", i."CreatedAt" DESC, i."Id" DESC
        """;

    // The run's rendered pages (a fetched item whose document's content is the rendered DOM, including a page whose main
    // text was empty, skipped parse.empty; a lastmod skip renders nothing), those with an empty main text, its render
    // failures (attempts used up, or a readySelector refused or never found), and those of them whose document kept its
    // last good content.
    private const string RenderSql = """
        SELECT count(*) FILTER (WHERE (i."Outcome" IN ('added', 'updated', 'unchanged', 'degraded') OR (i."Outcome" = 'skipped' AND i."Reason" = 'parse.empty'))
                                  AND d."FetchMode" = 'browser' AND i."Reason" IS DISTINCT FROM 'crawl.lastmod_skip')::int,
               count(*) FILTER (WHERE i."Outcome" = 'skipped' AND i."Reason" = 'parse.empty' AND d."FetchMode" = 'browser')::int,
               count(*) FILTER (WHERE i."Outcome" = 'failed' AND i."Reason" LIKE 'render.%')::int,
               count(*) FILTER (WHERE i."Outcome" = 'failed' AND i."Reason" LIKE 'render.%' AND d."Id" IS NOT NULL AND d."ContentHash" IS NOT NULL)::int
        FROM content."RunItems" i LEFT JOIN content."Documents" d ON d."Id" = i."DocumentId"
        WHERE i."RunId" = $1
        """;

    // rag.crawl.incomplete_runs: the most consecutive incomplete traversals of any active crawl source (its latest report).
    private const string IncompleteRunsSql = """
        SELECT coalesce(max(c), 0)::int FROM (
            SELECT DISTINCT ON (r."SourceId") (r."Report" -> 'completeness' ->> 'consecutiveIncomplete')::int AS c
            FROM content."Runs" r JOIN config."Sources" s ON s."Id" = r."SourceId"
            WHERE s."Type" = 'crawl' AND s."State" = 'active' AND s."DeletedAt" IS NULL AND (r."Report" -> 'completeness') IS NOT NULL
            ORDER BY r."SourceId", r."StartedAt" DESC) latest
        """;

    // A row without an applied version is a first learning that failed: it holds the next try off until its NextLearnAfter.
    private const string HasProfileSql = """
        SELECT EXISTS (SELECT 1 FROM content."SiteProfiles"
                       WHERE "Classification" = $1 AND "Host" = $2 AND ("AppliedVersionId" IS NOT NULL OR "NextLearnAfter" > $3))
        """;

    /// <summary>The context the run's jobs share, from the mode its listing fixed.</summary>
    public async Task<CrawlRunContext> ContextAsync(SourceContext source, RunRow run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        return Context(source, run, await runs.CrawlModeAsync(run.Id, cancellationToken) ?? new CrawlRunMode(false, false));
    }

    /// <summary>
    /// Opens the run's <c>CrawlRuns</c> row and fixes its mode once: an incremental run stays incremental only when every
    /// scope host's profile marks <c>lastmod</c> reliable; every <c>revalidateEvery</c>-th full traversal and a forced run
    /// revalidate. A <c>retry-failed</c> run is a full, non-revalidating fetch of its rows. The fixed mode's incremental flag
    /// is written to <c>CrawlRuns.Incremental</c> on every start, so a listing resumed after a crash between the two writes
    /// still records it.
    /// </summary>
    public async Task<CrawlRunContext> StartAsync(SourceContext source, RunRow run, bool incremental, bool force, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        var mode = await runs.CrawlModeAsync(run.Id, cancellationToken) ?? await FixModeAsync(source, run, incremental, force, cancellationToken);
        await crawlRuns.SetIncrementalAsync(run.Id, mode.Incremental, cancellationToken);
        return Context(source, run, mode);
    }

    private async Task<CrawlRunMode> FixModeAsync(SourceContext source, RunRow run, bool incremental, bool force, CancellationToken cancellationToken)
    {
        // A site profile applied just before this run (a site-profile follow-up) is read now, not from this instance's cache.
        await connector.SourceAsync(source.SourceId, source.Classification, source.Settings, fresh: true, cancellationToken);
        var started = await traversal.StartAsync(Context(source, run, new CrawlRunMode(incremental && run.Kind == RunKinds.Sync, false)), cancellationToken);
        var revalidate = run.Kind == RunKinds.Sync && CrawlFreshness.Revalidates(await runs.TraversalsBeforeAsync(source.SourceId, run.Id, cancellationToken),
            ContractJson.Deserialize<CrawlSettings>(source.Settings).RevalidateEvery, force, started.Incremental);
        return await runs.SetCrawlModeAsync(run.Id, new CrawlRunMode(started.Incremental, revalidate), cancellationToken);
    }

    /// <summary>
    /// Phase <c>list</c> of a <c>sync</c> run. When the run's identity settings differ from the last applied ones
    /// (<see cref="SettingsEffects"/>), it is a full revalidating traversal: every URL re-canonicalised and fetched; so it is
    /// when <c>fetchMode</c>, <c>readySelector</c> or <c>scrollToLoad</c> changed (every page fetched again in the new mode,
    /// no validators, no <c>lastmod</c> skip; §12.3).
    /// </summary>
    public async Task<JobResult> ListAsync(SourceContext source, RunRow run, SyncPayload payload, LeasedJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(payload);
        if (!payload.ResumeFromCheckpoint && run.Kind == RunKinds.Sync && options.Value.LearnSiteProfiles)
        {
            await LearnProfilesAsync(source, run, cancellationToken);
        }

        var change = await SettingsEffects.SinceAppliedAsync(database, source.SourceId, run.Id, cancellationToken);
        var full = change.Identity || change.Fetch;
        var context = await StartAsync(source, run, payload.Incremental && !full, payload.Force || full, cancellationToken);
        var from = payload.ResumeFromCheckpoint
            ? await checkpoints.GetAsync<CrawlCheckpoint>(source.SourceId, CheckpointKind.Run, run.Id, cancellationToken) ?? new CrawlCheckpoint()
            : new CrawlCheckpoint();
        var started = time.GetTimestamp();
        var items = 0;
        var batch = new List<ListingEvent<CrawlCheckpoint>>();
        var refused = new List<RunItemRow>();
        var listing = new ListingContext(source.SourceId, source.Asker, source.Classification, run.Id, source.Settings);
        await foreach (var listed in connector.ListAsync(listing, from, cancellationToken))
        {
            switch (listed)
            {
                case ListingEvent<CrawlCheckpoint>.Checkpoint checkpoint:
                    await traversal.AdmitSeedsAsync(context, batch, cancellationToken);
                    await AddItemsAsync(refused, cancellationToken);
                    await checkpoints.SaveAsync(source.SourceId, source.Classification, CheckpointKind.Run, run.Id, checkpoint.State, cancellationToken);
                    batch.Clear();
                    refused.Clear();
                    if (items >= ListingItems || time.GetElapsedTime(started) > UrlListSource.ListingSlice)
                    {
                        // Yield: the continuation resumes from the checkpoint just saved (no attempt, engine design §9.2).
                        return await runs.ContinueAsync(queue, job, SyncJobs.Continuation(source.SourceId, run.Id, source.DepartmentId,
                            source.Classification, run.Kind, run.Trigger, SyncPhase.List, resumeFromCheckpoint: true), run.Id, null, cancellationToken);
                    }

                    break;
                case ListingEvent<CrawlCheckpoint>.Done done:
                    await traversal.AdmitSeedsAsync(context, batch, cancellationToken);
                    await traversal.ListingDoneAsync(context, done.Completeness, cancellationToken);
                    await runs.SetPhaseAsync(run.Id, RunPhases.Fetch, null, cancellationToken);
                    await AwaitWindowAsync(context, cancellationToken);
                    return new JobResult.Success();
                case ListingEvent<CrawlCheckpoint>.Item:
                    items++;
                    batch.Add(listed);
                    break;
                case ListingEvent<CrawlCheckpoint>.Failure failure:
                    batch.Add(listed);
                    if (failure.Reason != CrawlConnector.RobotsUnreachable && !HostRefusals.Is(failure.Reason) && !failure.Reason.StartsWith(CrawlConnector.SitemapReasonPrefix, StringComparison.Ordinal))
                    {
                        // An invalid or out-of-scope start URL: a failed seed with its item (sitemap and robots failures, and another source's reserved host, pause their host).
                        refused.Add(new RunItemRow(run.Id, source.Classification, null, failure.Identity, Outcome.Failed) { Reason = failure.Reason });
                    }

                    break;
            }
        }

        return new JobResult.Success();
    }

    /// <summary>
    /// A crawl's first sync on a (level, host) without a site profile (connectors design §5.6 <i>Learning</i>): for each start
    /// URL's host that has no <c>SiteProfiles</c> row at the source's level, or one without an applied version whose
    /// <c>NextLearnAfter</c> has passed (a first learning that failed), a <c>preview</c> <c>site-profile</c> is enqueued
    /// (dedup <see cref="JobDedupKeys.SiteProfileLearn"/>) with the run as <c>LearnedFromRunId</c>. The sync does not wait:
    /// previews are dispatched first, and pages the run stores before the profile is applied are re-processed by the
    /// learning's follow-up sync (or, later, the drift sweep).
    /// </summary>
    private async Task LearnProfilesAsync(SourceContext source, RunRow run, CancellationToken cancellationToken)
    {
        var settings = ContractJson.Deserialize<CrawlSettings>(source.Settings);
        var jobs = new List<JobRequest>();
        foreach (var start in settings.StartUrls.GroupBy(u => SiteProfileHost.Of(u)).Where(g => g.Key is not null))
        {
            var host = start.Key!;
            await using (var connection = await database.OpenAsync(cancellationToken))
            await using (var command = new NpgsqlCommand(HasProfileSql, connection)
            {
                Parameters = { Db.P(source.Classification), Db.P(host), Db.P(time.GetUtcNow().ToUniversalTime()) },
            })
            {
                if (await command.ExecuteScalarAsync(cancellationToken) is true)
                {
                    continue;
                }
            }

            jobs.Add(new JobRequest(JobClasses.Preview, source.DepartmentId, source.Classification, ContractJson.Serialize(new SiteProfileLearnPayload
            {
                Url = start.First(),
                Sitemaps = [.. settings.Sitemaps.Where(m => SiteProfileHost.Of(m) == host)],
                SourceId = source.SourceId,
                RunId = run.Id,
            }))
            {
                DedupKey = JobDedupKeys.SiteProfileLearn(source.Classification, host),
            });
        }

        if (jobs.Count > 0)
        {
            await queue.EnqueueAsync(jobs, null, cancellationToken);
        }
    }

    /// <summary>
    /// Phase <c>fetch</c> (the night window opened, or the finalizer found open claims with no job): while the closed window
    /// holds claims back, the continuation waits for its opening; while the releaser has claims to release, nothing more is
    /// needed (it releases them within a tick, or when a host's pause ends); released claims whose job was lost are enqueued
    /// again. When nothing can move, a <c>sync</c> or <c>continue</c> run goes on to its reconcile and a <c>retry-failed</c>
    /// run ends.
    /// </summary>
    public async Task<JobResult> FetchPhaseAsync(SourceContext source, RunRow run, LeasedJob job, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        var context = await ContextAsync(source, run, cancellationToken);
        var outlook = await releaser.OutlookAsync(context, cancellationToken);
        if (outlook.WindowOpensAt is { } opens)
        {
            return await runs.ContinueAsync(queue, job, releaser.Continuation(context, opens), run.Id, null, cancellationToken);
        }

        if (await RequeueReleasedAsync(source, run.Id, cancellationToken) > 0 || outlook.Releasable)
        {
            return new JobResult.Success();
        }

        if (run.Kind is not (RunKinds.Sync or RunKinds.Continue))
        {
            await runs.SetPhaseAsync(run.Id, RunPhases.Done, null, cancellationToken);
            return new JobResult.Success();
        }

        return await runs.ContinueAsync(queue, job, SyncJobs.Continuation(source.SourceId, run.Id, source.DepartmentId,
            source.Classification, run.Kind, run.Trigger, SyncPhase.Reconcile), run.Id, RunPhases.Reconcile, cancellationToken);
    }

    /// <summary>
    /// The claim of a URL whose fetch failed for good (<see cref="FetchPayload.GiveUp"/>), ended as a fetch whose attempts ran
    /// out (a failed seed, a <c>failed</c> item of the reason, and the URL's document's <c>ConsecutiveFailures</c> one higher)
    /// in one commit holding the job's lease; nothing fetched, and no pipeline read, so a refused version cannot fail it. A
    /// second execution after that commit finds the claim no longer released and counts nothing.
    /// </summary>
    public async Task<JobResult> GiveUpAsync(SourceContext source, RunRow run, FetchPayload payload, LeasedJob job, string reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(payload);
        var urlHash = payload.UrlHash ?? throw new ArgumentException("A crawl fetch has a frontier row.", nameof(payload));
        var row = await frontier.GetAsync(source.SourceId, source.Classification, urlHash, cancellationToken);
        if (row is null || row.RunId != run.Id || row.State != FrontierState.Released)
        {
            return new JobResult.Success();
        }

        // The claim's end (its facts kept: no request was made), a failed seed, the failed item and the document's failure count
        // commit together, holding the lease (§5.4, §13.1 persistent-failure; #1505).
        var completion = new FrontierCompletion(source.SourceId, source.Classification, Db.Bytes(row.UrlHash), run.Id, time.GetUtcNow(), null, null, null, null)
        {
            KeepFacts = true,
            SeedFailed = row.Depth == 0 && !row.RemovalCheck,
        };
        return await ingest.FailedAsync(source, run.Id, job, await KnownAsync(source, row.Url, cancellationToken), row.Url, reason,
            run.PipelineVersionId, completion, completeJob: false, cancellationToken);
    }

    /// <summary>
    /// A <c>fetch</c> job of a crawl row. Transient outcomes requeue (the last attempt, or 24 h without a ClamAV verdict
    /// (<see cref="ScanWait"/>), abandons the row with a <c>failed</c> item); a host that cannot be reached for the run
    /// leaves a <c>skipped</c> item; a fetched URL goes through <see cref="DocumentIngest"/> with the row's completion in the
    /// document's commit (a verified alias as <c>skipped</c> <c>identity.folded</c>). With <paramref name="completeJob"/> false the
    /// commit holds the job's lease and leaves the job to the caller (<see cref="FetchCase.CompletesJob"/>).
    /// </summary>
    /// <exception cref="SourceReclassifiedException">The source was marked closed after the run claimed the page (<see cref="CrawlRunKey.Owns"/>): nothing is asked for.</exception>
    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job, bool completeJob,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(payload);
        ArgumentNullException.ThrowIfNull(job);
        var urlHash = payload.UrlHash ?? throw new ArgumentException("A crawl fetch has a frontier row.", nameof(payload));
        var context = await ContextAsync(source, run, cancellationToken);
        var row = await frontier.GetAsync(source.SourceId, source.Classification, urlHash, cancellationToken);
        if (row is not null && !context.Run.Owns(row))
        {
            throw new SourceReclassifiedException();
        }

        switch (await traversal.ProcessAsync(context, urlHash, cancellationToken))
        {
            case CrawlFetchResult.Requeue requeue when (requeue.CountsAttempt && job.Attempts >= job.MaxAttempts) || scanWait.Expired(requeue.Reason, job):
                // The attempts are used up (a 5xx or a time-out to the end): the page failed for good, so its document counts one
                // more failure in the fenced terminal commit, as a URL list's does (§5.4, §13.1 persistent-failure; #1505), and the
                // claim's end and a failed seed commit with it, as the give-up's do: a stale execution writes nothing (§7.5, #1519).
                return await ingest.FailedAsync(source, run.Id, job, await KnownAsync(source, row!.Url, cancellationToken), row.Url, requeue.Reason,
                    run.PipelineVersionId, await AbandonedAsync(source, run, urlHash, cancellationToken), completeJob, cancellationToken);
            case CrawlFetchResult.Requeue requeue:
                return new JobResult.TransientError(requeue.Reason, requeue.Delay, requeue.CountsAttempt);
            case CrawlFetchResult.NotReached notReached:
                return await ingest.TerminalAsync(source, run.Id, job, await KnownAsync(source, row!.Url, cancellationToken), row.Url, Outcome.Skipped,
                    notReached.Reason, run.PipelineVersionId, null, null, completeJob, cancellationToken);
            case CrawlFetchResult.Done done:
                var outcome = done.Fold.Kind == CanonicalFoldKind.Folded ? new FetchOutcome.Skipped(CrawlTraversal.Folded) : done.Outcome;
                var fetched = done.Frontier.Row;
                var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Url,
                    outcome is FetchOutcome.NotModified ? fetched.RedirectTo ?? fetched.Url : fetched.Url, Db.Bytes(fetched.UrlHash))
                {
                    Frontier = Completion(source, run, done.Frontier) with { CheckAgain = fetched is { RemovalCheck: true, SourceContentHash: not null } && SignInWall.Is(outcome) },
                    UnchangedReason = done.Facts.Contains(CrawlTraversal.LastmodSkip) ? CrawlTraversal.LastmodSkip
                        : done.Facts.Contains(CrawlTraversal.Shared) ? CrawlTraversal.Shared : null,
                    SitemapLastMod = fetched.SitemapLastMod,
                    CompletesJob = completeJob,
                };
                JobResult result;
                try
                {
                    result = await ingest.HandleAsync(fetch, outcome, cancellationToken);
                }
                catch when (done.Frontier.Facts is not null)
                {
                    // The response was not committed: the URL's request lease goes now, not when it expires (§6.2).
                    await frontier.ReleaseRequestAsync(context.Run, urlHash, CancellationToken.None);
                    throw;
                }

                if (result is not JobResult.Committed && done.Frontier.Facts is not null)
                {
                    await frontier.ReleaseRequestAsync(context.Run, urlHash, cancellationToken);
                }

                return result;
            default:
                return new JobResult.Success();
        }
    }

    /// <summary>
    /// The claim's end for a fetch whose attempts ran out, for its fenced terminal commit: idle with the last response's facts
    /// kept, and a seed counted as failed; null when the run's claim is no longer open.
    /// </summary>
    private async Task<FrontierCompletion?> AbandonedAsync(SourceContext source, RunRow run, string urlHash, CancellationToken cancellationToken)
    {
        var row = await frontier.GetAsync(source.SourceId, source.Classification, urlHash, cancellationToken);
        return row is null || row.RunId != run.Id || row.State == FrontierState.Idle
            ? null
            : new FrontierCompletion(source.SourceId, source.Classification, Db.Bytes(row.UrlHash), run.Id, time.GetUtcNow(), null, null, null, null)
            {
                KeepFacts = true,
                SeedFailed = row.Depth == 0 && !row.RemovalCheck,
            };
    }

    /// <summary>
    /// Before the reconcile: the traversal's completeness (stored on <c>CrawlRuns</c>), the candidates (explicit answers
    /// in any run, <c>persistent-failure</c>, <c>not-seen</c> only after a complete traversal and never for a URL that
    /// failed in the run, and the settings-change effects of <see cref="SettingsCandidates"/>: <c>scope-narrowed</c>, <c>identity-changed</c>,
    /// nothing beyond a lowered <c>maxDepth</c>), and the report's sections: completeness with the incomplete-traversal
    /// count and alert, the run's verdict (the traversal's degradation, else <c>render.mostly_empty</c> for a
    /// <c>browser</c> source whose ready renders ended <c>parse.empty</c> at least half the time), the removal checks, the
    /// <c>demote</c> patterns with the live documents they match, the scope hosts crawled with a non-default politeness
    /// profile (connectors design §6.6), for a <c>browser</c> source the renderer counts (§8.6), and from the run's latest items
    /// and <c>CrawlRuns</c> the failures by outcome and reason with the broken links apart, the traps (<c>TrapStats</c> as
    /// stored, when the run met one) and the summary's <c>lastmod</c> skips (§5.5, <see cref="RunItemReport"/>).
    /// </summary>
    public async Task<CrawlReconcile> PrepareReconcileAsync(SourceContext source, RunRow run, IReadOnlyList<SourceDocument> all,
        IReadOnlyDictionary<Guid, string> explicitGone, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(all);
        var context = await ContextAsync(source, run, cancellationToken);
        var verdict = await traversal.EvaluateAsync(context, cancelled: false, cancellationToken);
        var failedInRun = await FailedInRunAsync(source, run.Id, cancellationToken);
        var crawl = await connector.SourceAsync(source.SourceId, source.Classification, source.Settings, fresh: true, cancellationToken);
        var change = await SettingsEffects.SinceAppliedAsync(database, source.SourceId, run.Id, cancellationToken);
        var candidates = SettingsCandidates.Crawl(run.Id, all, verdict, explicitGone, failedInRun, time.GetUtcNow(), crawl,
            await MediaTypesAsync(source.SourceId, cancellationToken), await BeyondDepthAsync(source, crawl.Settings.MaxDepth, cancellationToken), change.Identity);
        var record = await crawlRuns.GetAsync(run.Id, cancellationToken) ?? throw new InvalidOperationException("The crawl run has no CrawlRuns row.");
        var history = (await runs.CrawlHistoryAsync(source.SourceId, run.Id, cancellationToken)).Select(h => new TraversalHistoryEntry(h.Complete, h.Incremental));
        var completeness = CrawlReportSections.Completeness(record, verdict, options.Value.CompletenessRule, context.Incremental, failedInRun.Count, history,
            policy.Current.IncompleteRunsAlert, continued: context.Kind == SyncKind.Continue);
        var settings = crawl.Settings;
        // Demote counts over Documents.Url, the URL retrieval matches demote on (the path form on an identity-rule host, #228).
        var live = all.Where(d => d.DeletedAt is null && d.Url is not null).Select(d => d.Url!).ToList();
        var render = settings.FetchMode == FetchMode.Browser ? await RenderSectionAsync(run.Id, cancellationToken) : null;
        // Most ready renders without main text: the pages were probably ready before their content loaded (#490).
        var degradation = verdict.RunDegradation ?? (render is not null && RenderReasons.IsMostlyEmpty(render.Rendered, render.Empty) ? RenderReasons.MostlyEmpty : null);
        var report = new Dictionary<string, object>
        {
            ["completeness"] = completeness,
            ["verdict"] = new { verdict.RunFailure, RunDegradation = degradation },
            ["removalChecks"] = RemovalSection.From(await RemovalOutcomesAsync(source, run.Id, cancellationToken)),
            ["demote"] = settings.Demote.Select(d => new { d.Pattern, d.Factor, Documents = live.Count(UrlPattern.Parse(d.Pattern).Matches) }).ToList(),
            ["politeness"] = PolitenessReportEntry.For(crawl.Scope.Hosts, policy.Current),
        };
        if (render is not null)
        {
            report["render"] = render;
        }

        var (failures, summary) = await RunItemReport.ReadAsync(database, run.Id, cancellationToken);
        report["failures"] = failures;
        report["summary"] = summary;
        if (record.TrapStats.Count > 0)
        {
            report["traps"] = record.TrapStats;
        }

        var empty = verdict.Complete && !all.Any(d => d.DeletedAt is null && d.LastRunId == run.Id);
        return new CrawlReconcile(verdict, candidates, empty, JsonSerializer.Serialize(report, JsonSerializerOptions.Web));
    }

    /// <summary>Records <c>rag.crawl.incomplete_runs</c> after a crawl report was written.</summary>
    public async Task RecordIncompleteRunsAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(IncompleteRunsSql, connection);
        metrics.IncompleteRuns(await command.ExecuteScalarAsync(cancellationToken) is int count ? count : 0);
    }

    /// <summary>A closed night window that holds the run's claims back enqueues the run's continuation for its opening (§6.5).</summary>
    public async Task AwaitWindowAsync(CrawlRunContext context, CancellationToken cancellationToken)
    {
        if ((await releaser.OutlookAsync(context, cancellationToken)).WindowOpensAt is { } opens)
        {
            await queue.EnqueueAsync([releaser.Continuation(context, opens)], null, cancellationToken);
        }
    }

    private static CrawlRunContext Context(SourceContext source, RunRow run, CrawlRunMode mode) =>
        new(new CrawlRunKey(source.SourceId, source.Classification, run.Id, source.Asker.Partition), source.Asker, source.DepartmentId, SyncJobs.Parse<SyncKind>(run.Kind),
            SyncJobs.Parse<RunTrigger>(run.Trigger), source.Settings, mode.Revalidate, mode.Incremental);

    private FrontierCompletion Completion(SourceContext source, RunRow run, FrontierDone done) =>
        new(source.SourceId, source.Classification, Db.Bytes(done.Row.UrlHash), run.Id, done.Facts?.FetchedAt ?? time.GetUtcNow(), done.Facts?.LastStatus,
            done.Facts?.ETag, done.Facts?.LastModified, done.Facts?.ContentHash is { } hash ? Db.Bytes(hash) : null)
        {
            RedirectTo = done.Facts?.RedirectTo,
            KeepFacts = done.Facts is null,
            SharedRunId = done.SharedRunId,
            SeedFailed = done.SeedFailed,
        };

    private Task<DocumentRow?> KnownAsync(SourceContext source, string url, CancellationToken cancellationToken) =>
        documents.FindAsync(source.SourceId, IdentityKinds.Url, url, cancellationToken);

    /// <summary>
    /// Released rows of the run enqueued again; a row whose job is still open is dropped by its dedup key, and a row whose URL's
    /// fetch failed for good is left to the releaser, which gives it up (FrontierReleaser.GiveUpReason) rather than fetching it
    /// again. Returns the released rows: each has a queued or running fetch now, or (while its source is active) a give-up within
    /// the releaser's next tick.
    /// </summary>
    private async Task<int> RequeueReleasedAsync(SourceContext source, Guid runId, CancellationToken cancellationToken)
    {
        var released = 0;
        var fetch = new List<string>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(ReleasedSql, connection) { Parameters = { Db.P(source.Classification), Db.P(source.SourceId), Db.P(runId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                released++;
                if (!reader.GetBoolean(1))
                {
                    fetch.Add(Db.Hex(reader.GetFieldValue<byte[]>(0)));
                }
            }
        }

        if (fetch.Count > 0)
        {
            await queue.EnqueueAsync([.. fetch.Select(h => SyncJobs.FetchUrl(source, runId, h))], null, cancellationToken);
        }

        return released;
    }

    private async Task<RenderSection> RenderSectionAsync(Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RenderSql, connection) { Parameters = { Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        return new RenderSection(reader.GetInt32(0), reader.GetInt32(1), reader.GetInt32(2), reader.GetInt32(3));
    }

    private Task<IReadOnlySet<Guid>> FailedInRunAsync(SourceContext source, Guid runId, CancellationToken cancellationToken) =>
        DocumentsOfRunAsync(FailedInRunSql, source, runId, cancellationToken);

    /// <summary>
    /// The documents one failure more is counted on for the run because only failing URLs led to them (<see cref="RedirectFailuresSql"/>):
    /// no fetch of the run could count it, since the URL that failed has no document. The caller counts it, once, as it commits the reconcile.
    /// </summary>
    public Task<IReadOnlySet<Guid>> RedirectFailuresAsync(SourceContext source, Guid runId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(source);
        return DocumentsOfRunAsync(RedirectFailuresSql, source, runId, cancellationToken);
    }

    private async Task<IReadOnlySet<Guid>> DocumentsOfRunAsync(string sql, SourceContext source, Guid runId, CancellationToken cancellationToken)
    {
        var documents = new HashSet<Guid>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection) { Parameters = { Db.P(source.Classification), Db.P(source.SourceId), Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            documents.Add(reader.GetGuid(0));
        }

        return documents;
    }

    private async Task<IReadOnlyDictionary<Guid, string>> MediaTypesAsync(Guid sourceId, CancellationToken cancellationToken)
    {
        var types = new Dictionary<Guid, string>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(MediaTypesSql, connection) { Parameters = { Db.P(sourceId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            types[reader.GetGuid(0)] = reader.GetString(1);
        }

        return types;
    }

    private async Task<IReadOnlySet<Guid>> BeyondDepthAsync(SourceContext source, int maxDepth, CancellationToken cancellationToken)
    {
        var documents = new HashSet<Guid>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(BeyondDepthSql, connection)
        {
            Parameters = { Db.P(source.Classification), Db.P(source.SourceId), Db.P((short)maxDepth) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            documents.Add(reader.GetGuid(0));
        }

        return documents;
    }

    /// <summary>The removal checks' items as the outcomes <see cref="RemovalSection"/> tallies: live (kept), gone, or another answer.</summary>
    private async Task<IReadOnlyList<FetchOutcome>> RemovalOutcomesAsync(SourceContext source, Guid runId, CancellationToken cancellationToken)
    {
        var outcomes = new List<FetchOutcome>();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RemovalSql, connection) { Parameters = { Db.P(source.Classification), Db.P(source.SourceId), Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            var outcome = reader.GetString(0);
            var reason = Db.String(reader, 1);
            outcomes.Add(outcome switch
            {
                "added" or "updated" or "unchanged" or "degraded" => new FetchOutcome.NotModified(new Validators(null, null)),
                _ when reason is not null && GoneReasons.Contains(reason) => new FetchOutcome.Gone(reason),
                _ => new FetchOutcome.Failed(reason ?? outcome),
            });
        }

        return outcomes;
    }

    private async Task AddItemsAsync(List<RunItemRow> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        foreach (var item in items)
        {
            await commit.AddRunItemAsync(item, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }
}
