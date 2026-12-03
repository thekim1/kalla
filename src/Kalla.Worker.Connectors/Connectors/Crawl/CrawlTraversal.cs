using System.Collections.Concurrent;
using Microsoft.Extensions.Options;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Deletion;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Connectors.Crawl;

/// <summary>How a page relates to its declared <c>rel=canonical</c> (§3.3).</summary>
public enum CanonicalFoldKind
{
    /// <summary>No canonical, or the page's own identity.</summary>
    None,

    /// <summary>Folded: the canonical is in scope on the same host and its content hash in this run equals the page's; no document of its own (<c>identity.folded</c>).</summary>
    Folded,

    /// <summary>Kept: "canonical elsewhere, not verified" in the crawl report.</summary>
    Unverified,
}

public sealed record CanonicalFold(CanonicalFoldKind Kind, string? Canonical)
{
    public static CanonicalFold None { get; } = new(CanonicalFoldKind.None, null);
}

/// <summary>What a crawl <c>fetch</c> job does next.</summary>
public abstract record CrawlFetchResult
{
    private CrawlFetchResult()
    {
    }

    /// <summary>
    /// The URL is done for the run: the runner writes the document and run item from <paramref name="Outcome"/> (skipped
    /// when <paramref name="Fold"/> folded it) and, in the same commit, <paramref name="Frontier"/>; then it calls
    /// <see cref="CrawlTraversal.CommittedAsync"/>. <paramref name="Facts"/> are run item facts such as <c>robots.noindex_ignored</c>.
    /// </summary>
    public sealed record Done(FetchOutcome Outcome, CanonicalFold Fold, int Admitted, IReadOnlyList<string> Facts, FrontierDone Frontier) : CrawlFetchResult;

    /// <summary>Requeue the job after <paramref name="Delay"/> (null: the queue's back-off); the frontier row stays <c>released</c>.</summary>
    public sealed record Requeue(TimeSpan? Delay, string Reason, bool CountsAttempt) : CrawlFetchResult;

    /// <summary>Not fetched in this run (the host paused or blocked for it): no document change, the traversal is incomplete.</summary>
    public sealed record NotReached(string Reason) : CrawlFetchResult;

    /// <summary>The row is not released for this run (a duplicate or cancelled job): nothing to do.</summary>
    internal sealed record Stale : CrawlFetchResult;
}

/// <summary>
/// The frontier row of a <see cref="CrawlFetchResult.Done"/>, still <c>released</c>: the engine marks it <c>idle</c> in the
/// commit of the URL's document (engine design §7.6), so a worker that dies between the fetch and that commit leaves the
/// row to the reclaimed job, which fetches it again.
/// </summary>
/// <param name="Row">The row as the fetch found it.</param>
/// <param name="Facts">The response's facts; null when no request was made (a <c>lastmod</c> skip keeps the last fetch's).</param>
/// <param name="SeedFailed">A seed that failed: <c>CrawlRuns.SeedsFailed</c> counts it in the same commit.</param>
/// <param name="AllHosts">The page admitted links: every host is topped up after the commit, not only the row's.</param>
public sealed record FrontierDone(FrontierRow Row, FrontierFacts? Facts, bool SeedFailed, bool AllHosts);

/// <summary>
/// The crawl's part of the <c>sync</c> and <c>fetch</c> jobs (connectors design §5, §6.0): seeds admitted to the source's
/// frontier, each released URL fetched within its host's budget, the outcome written to the frontier row, links
/// admitted by scope, depth, traps and <c>maxPages</c> (BFS by depth), canonical aliases folded only when verified,
/// <c>noindex</c>/<c>nofollow</c> honoured on external hosts and recorded on municipal ones, and the host topped up.
/// Per host and run (§5.3): the first fetch sends the soft-404 probe in its slot (<see cref="SoftNotFound"/>), and a
/// repeated challenge page ends the host's part of the run (<c>http.challenge</c>, the host paused for the run).
/// A <c>browser</c> source's row takes a render slot before its host slot (§8.3; none free: <c>render.busy</c>, requeued
/// without an attempt), sends no soft-404 probe, and a failed render admits the links of the page's last good content
/// before it is requeued (§8.4).
/// Freshness (§5.4, weakness review §3): on hosts whose site profile marks <c>lastmod</c> reliable a URL whose sitemap
/// <c>lastmod</c> is not newer than its last fetch is skipped without a request (not in a revalidating run) and its
/// stored outlinks expanded; incremental runs fetch only changed and new seeds; after a complete listing the URLs that
/// left the sitemap get the removal check. Documents, run items and the completion of a fetched row are the engine's: it
/// calls <see cref="ListingDoneAsync"/> when the listing ends, commits a <see cref="CrawlFetchResult.Done"/>'s row with its
/// document and then calls <see cref="CommittedAsync"/>, calls <see cref="AbandonAsync"/> when a fetch's attempts run out
/// and <see cref="EvaluateAsync"/> before the reconcile phase.
/// </summary>
public sealed class CrawlTraversal(
    CrawlConnector connector,
    RobotsCache robots,
    HostBudget budget,
    RenderSlots renders,
    ICrawlPolicySource policy,
    ICrawlFrontierStore frontier,
    ICrawlRunStore runs,
    FetchTopUp topUp,
    IBlobStore blobs,
    IJobQueue queue,
    LastmodReliability lastmod,
    IOptions<CrawlOptions> options,
    TimeProvider time)
{
    public const string NoIndex = "robots.noindex";
    public const string NoIndexIgnored = "robots.noindex_ignored";
    public const string NoFollowIgnored = "robots.nofollow_ignored";
    public const string Folded = "identity.folded";

    /// <summary>Run item fact: no request, the sitemap <c>lastmod</c> is not newer than the last fetch (§5.4).</summary>
    public const string LastmodSkip = "crawl.lastmod_skip";

    /// <summary>Run item fact: the URL left the sitemap and was re-requested (§5.4).</summary>
    public const string RemovalCheck = "crawl.removal_check";

    /// <summary>Run item fact: served from another request's response, or one within the freshness window (§6.2).</summary>
    public const string FetchShared = "fetch.shared";

    /// <summary>The nav-link claim cache's size per run and instance (performance pass §3.6).</summary>
    public const int ClaimCacheSize = 100_000;

    /// <summary>Challenge pages from one host in a run before its part of the run ends (§5.3): the first only backs off.</summary>
    public const int ChallengesBeforePause = 2;

    private readonly ConcurrentDictionary<Guid, TrapDetector> _traps = new();
    private readonly SoftNotFoundFingerprints _softNotFound = new();
    private readonly ConcurrentDictionary<(Guid Run, string Host), int> _challenges = new();
    private readonly ConcurrentDictionary<Guid, ClaimCache> _claimed = new();

    /// <summary>
    /// Opens the run's <c>CrawlRuns</c> row with the source's limits (kept when it exists: a resumed listing) and returns
    /// the context the run continues with: an incremental run stays incremental only when every scope host's site profile
    /// marks <c>lastmod</c> reliable, otherwise it runs as a full traversal (weakness review §3).
    /// </summary>
    public async Task<CrawlRunContext> StartAsync(CrawlRunContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var source = await connector.SourceAsync(context.Run.SourceId, context.Run.Classification, context.Settings, cancellationToken);
        await runs.StartAsync(new CrawlRunRecord
        {
            RunId = context.Run.RunId,
            Classification = context.Run.Classification,
            SourceId = context.Run.SourceId,
            MaxPages = source.Settings.MaxPages,
            MaxDepth = source.Settings.MaxDepth,
        }, cancellationToken);
        if (!context.Incremental)
        {
            return context;
        }

        foreach (var host in source.Scope.Hosts)
        {
            if (!await lastmod.IsReliableAsync(context.Run.Classification, host, cancellationToken))
            {
                return context with { Incremental = false };
            }
        }

        return context;
    }

    /// <summary>
    /// One committed batch of the listing (the events since the last checkpoint): seeds admitted at depth 0 (in an
    /// incremental run only the changed and new ones, the rest marked listed); an unreachable robots.txt pauses its host
    /// for the run; a sitemap that could not be read pauses its host once (its seeds are unknown, so the ratio of resolved
    /// seeds cannot be trusted and nothing may become <c>not-seen</c>); every other failure (an invalid or out-of-scope
    /// start URL) is a failed seed. Returns the seeds admitted.
    /// </summary>
    public async Task<int> AdmitSeedsAsync(CrawlRunContext context, IReadOnlyList<ListingEvent<CrawlCheckpoint>> events, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(events);
        var admissions = new List<FrontierAdmission>();
        foreach (var e in events)
        {
            switch (e)
            {
                case ListingEvent<CrawlCheckpoint>.Item { Work: var work }:
                    // The connector's seed URL is its path form (FetchUrl, #228).
                    admissions.Add(new FrontierAdmission(work.CanonicalIdentity, work.Url!.Authority, 0, false, work.Hints.SitemapLastMod,
                        FetchUrl: work.Url.OriginalString));
                    break;
                case ListingEvent<CrawlCheckpoint>.Failure { Reason: CrawlConnector.RobotsUnreachable, Identity: var robotsUrl }:
                    await runs.PauseHostAsync(context.Run.RunId, new Uri(robotsUrl).Authority, CrawlConnector.RobotsUnreachable, null, cancellationToken);
                    break;
                case ListingEvent<CrawlCheckpoint>.Failure { Reason: var reason, Identity: var identity } when reason.StartsWith(CrawlConnector.SitemapReasonPrefix, StringComparison.Ordinal):
                    var host = new Uri(identity).Authority;
                    if ((await runs.GetAsync(context.Run.RunId, cancellationToken))?.PausedHosts.ContainsKey(host) != true)
                    {
                        await runs.PauseHostAsync(context.Run.RunId, host, reason, null, cancellationToken);
                    }

                    break;
                case ListingEvent<CrawlCheckpoint>.Failure:
                    await runs.SeedFailedAsync(context.Run.RunId, cancellationToken);
                    break;
            }
        }

        if (admissions.Count > 0 && context.Incremental)
        {
            var listed = await frontier.MarkListedAsync(context.Run, admissions, cancellationToken);
            admissions = [.. admissions.Where(a => !listed.Contains(a.UrlHash))];
        }

        return admissions.Count == 0 ? 0 : (await frontier.AdmitAsync(context.Run, admissions, cancellationToken)).Admitted.Count;
    }

    /// <summary>
    /// The listing ended with <paramref name="listing"/>. When it saw every sitemap, the URLs that left the sitemap since
    /// they were listed are admitted for the removal check (in incremental runs and full traversals alike, weakness review
    /// §3) and their <c>SitemapLastMod</c> cleared. A URL the scope no longer admits is not checked: the listing dropped it
    /// for that, and the reconcile removes its document without a request (<c>scope-narrowed</c>, §12.3). A partial listing
    /// checks nothing: a URL missing from it may still be listed. Returns the removal checks admitted.
    /// </summary>
    public async Task<int> ListingDoneAsync(CrawlRunContext context, Completeness listing, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(listing);
        if (!listing.Complete)
        {
            return 0;
        }

        var source = await connector.SourceAsync(context.Run.SourceId, context.Run.Classification, context.Settings, cancellationToken);
        var left = (await frontier.LeftSitemapAsync(context.Run, cancellationToken))
            .Where(r => source.Scope.CheckStored(r.Url, r.FetchUrl, source.Canonicalizer).Admitted).ToList();
        if (left.Count == 0)
        {
            return 0;
        }

        // The claims upsert clears the claims' Listed and the URLs' sitemap lastmod (§6.2, Removal checks).
        var admitted = await frontier.AdmitAsync(context.Run, [.. left.Select(r => new FrontierAdmission(r.Url, r.Host, 0, r.Leaf, RemovalCheck: true, FetchUrl: r.FetchUrl))],
            cancellationToken);
        return admitted.Admitted.Count;
    }

    /// <summary>
    /// The <c>fetch</c> job of a released claim whose job holds the URL's request (§6.2): one request for every open claim on
    /// the URL, to the path form of the claim it serves first (lowest depth, then earliest claim), a <c>HEAD</c> only when every
    /// open claim is a removal check. The other claims are served from its response by their own jobs.
    /// </summary>
    public async Task<CrawlFetchResult> ProcessAsync(CrawlRunContext context, string urlHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var run = context.Run;
        var row = await frontier.GetAsync(run.SourceId, run.Classification, urlHash, cancellationToken);
        if (row is null || row.RunId != run.RunId || row.State != FrontierState.Released)
        {
            return new CrawlFetchResult.Stale();
        }

        var open = await frontier.OpenClaimsAsync(run.Classification, urlHash, cancellationToken);
        var first = open.Count > 0 ? open[0] : null;
        var plan = new RequestPlan(
            new Uri(first is { FetchUrl: { } path } && first.SourceId != run.SourceId ? path : row.RequestUrl),
            Head: row.RemovalCheck && open.All(c => c.RemovalCheck || (c.SourceId == run.SourceId && c.RunId == run.RunId)));
        var url = plan.Url;
        var robotsEntry = await robots.GetAsync(url, cancellationToken);
        await budget.RecordRobotsAsync(row.Host, robotsEntry, cancellationToken);
        if (robotsEntry.Status == RobotsStatus.Unreachable && !robotsEntry.Ignored)
        {
            // An unreachable robots.txt pauses the host for the run (weakness review §3): its seeds fail, nothing is not-seen.
            // Not on a host whose profile ignores robots.txt (§6.6).
            await runs.PauseHostAsync(run.RunId, row.Host, CrawlConnector.RobotsUnreachable, null, cancellationToken);
            return await NotReachedAsync(context, row, CrawlConnector.RobotsUnreachable, cancellationToken);
        }

        if (await LastmodSkipAsync(context, row, url, cancellationToken) is { } skipped)
        {
            return await FinishAsync(context, row, skipped, [LastmodSkip], requested: false, null, cancellationToken);
        }

        if (_challenges.GetValueOrDefault((run.RunId, row.Host)) >= ChallengesBeforePause)
        {
            // As a blocked host: every row recorded as a pause, so the top-up stops releasing the host's rows.
            await runs.PauseHostAsync(run.RunId, row.Host, FetchOutcomes.Challenge, null, cancellationToken);
            return await NotReachedAsync(context, row, FetchOutcomes.Challenge, cancellationToken);
        }

        // A browser source's page takes a render slot first, before its host slot and its request (§8.3): none free, the job
        // goes back to the queue without an attempt and without spending the host's budget.
        var source = await connector.SourceAsync(run.SourceId, run.Classification, context.Settings, cancellationToken);
        var browser = source.Settings.FetchMode == FetchMode.Browser;
        RenderLease? render = null;
        if (browser)
        {
            switch (renders.TryAcquire(row.Host))
            {
                case RenderSlot.Granted granted:
                    render = granted.Lease;
                    break;
                case RenderSlot.Refused refused:
                    return new CrawlFetchResult.Requeue(refused.Delay, refused.Reason, CountsAttempt: false);
            }
        }

        using (render)
        {
            return await FetchInSlotAsync(context, row, plan, browser, cancellationToken);
        }
    }

    /// <summary>
    /// A claim served from the frontier's last response without a request (§6.2: another run's request, or one within the
    /// freshness window), with the run item fact <c>fetch.shared</c>: the outcome the engine built from that response, the
    /// page's stored outlinks admitted under this source's scope and depth (an HTML page without them is not served: null,
    /// the claim's job requests it instead), a canonical folded when verified. Nothing is written to the frontier row.
    /// </summary>
    public async Task<CrawlFetchResult.Done?> ServeAsync(CrawlRunContext context, FrontierRow row, FetchOutcome outcome, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(outcome);
        var hash = outcome switch
        {
            FetchOutcome.Content content => content.Raw.ContentHash,
            FetchOutcome.NotModified => row.ContentHash,
            _ => null,
        };
        PageLinks? links = null;
        if (hash is not null)
        {
            links = await PageLinks.LoadAsync(blobs, context.Run.Classification, hash, cancellationToken);
            if (links is null && outcome is FetchOutcome.Content { Raw.MediaType: var mediaType } && mediaType.Contains("html", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return await FinishAsync(context, row, new CrawlPage(outcome, links), [FetchShared], requested: false, null, cancellationToken) as CrawlFetchResult.Done;
    }

    /// <summary>Where the one request for a URL goes, and whether it is a removal check's <c>HEAD</c> (§6.2).</summary>
    private sealed record RequestPlan(Uri Url, bool Head);

    /// <summary>The host slot and the fetch of a released row (the soft-404 probe first, once per host and run, on HTTP sources).</summary>
    private async Task<CrawlFetchResult> FetchInSlotAsync(CrawlRunContext context, FrontierRow row, RequestPlan plan, bool browser, CancellationToken cancellationToken)
    {
        var run = context.Run;
        while (true)
        {
            switch (await budget.AcquireAsync(row.Host, cancellationToken))
            {
                case HostSlot.Later later:
                    return new CrawlFetchResult.Requeue(later.Delay, later.Reason, CountsAttempt: false);
                case HostSlot.Refused { Reason: HostBudget.Blocked }:
                    await runs.PauseHostAsync(run.RunId, row.Host, HostBudget.Blocked, null, cancellationToken);
                    return await NotReachedAsync(context, row, HostBudget.Blocked, cancellationToken);
                case HostSlot.Refused refused:
                    var record = await runs.GetAsync(run.RunId, cancellationToken);
                    var pauses = record?.PausedHosts.GetValueOrDefault(row.Host)?.Count ?? 0;
                    if (pauses >= FetchTopUp.MaxPausesPerRun || refused.Until is not { } until)
                    {
                        return await NotReachedAsync(context, row, HostBudget.Paused, cancellationToken);
                    }

                    return new CrawlFetchResult.Requeue(until - time.GetUtcNow(), HostBudget.Paused, CountsAttempt: false);
                case HostSlot.Granted granted:
                    using (granted.Lease)
                    {
                        // A rendered page is never compared with the raw fingerprint, so a browser source sends no probe.
                        if (!browser && _softNotFound.Claim(run.RunId, row.Host))
                        {
                            // The host's first fetch in the run sends the soft-404 probe in this slot, then asks for its own.
                            await ProbeNotFoundAsync(context, row, plan.Url, granted.Lease, cancellationToken);
                            continue;
                        }

                        return await FetchAsync(context, row, plan, granted.Lease, browser, cancellationToken);
                    }

                default:
                    throw new InvalidOperationException("Unexpected host slot.");
            }
        }
    }

    /// <summary>After the engine committed a <see cref="CrawlFetchResult.Done"/>'s row with its document: the hosts are topped up.</summary>
    public Task CommittedAsync(CrawlRunContext context, CrawlFetchResult.Done done, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(done);
        // Every host, not only this one: the page may have admitted links to other hosts (extra hosts, off-site leaves).
        return TopUpAsync(context, done.Frontier.AllHosts ? null : done.Frontier.Row.Host, cancellationToken);
    }

    /// <summary>The fetch's attempts ran out (5xx, timeouts): the row is done for the run, a seed counts as failed.</summary>
    public async Task AbandonAsync(CrawlRunContext context, string urlHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var row = await frontier.GetAsync(context.Run.SourceId, context.Run.Classification, urlHash, cancellationToken);
        if (row is null || row.RunId != context.Run.RunId || row.State == FrontierState.Idle)
        {
            return;
        }

        await NotReachedAsync(context, row, "fetch.abandoned", cancellationToken);
    }

    /// <summary>
    /// Before the reconcile phase: decides the traversal's completeness from the run's facts and its open frontier rows
    /// by the configured rule (<c>Crawl:CompletenessRule</c>, P1b's ratio by default; an incremental run is never
    /// complete, <see cref="TraversalCompleteness"/>), stores it on <c>CrawlRuns.Complete</c> and drops the run's trap counters.
    /// </summary>
    public async Task<TraversalVerdict> EvaluateAsync(CrawlRunContext context, bool cancelled, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var run = context.Run;
        var record = await runs.GetAsync(run.RunId, cancellationToken) ?? throw new InvalidOperationException("The crawl run has no CrawlRuns row.");
        var open = (await frontier.HostLoadAsync(run, cancellationToken)).Sum(l => l.Pending + l.Released);
        var verdict = TraversalCompleteness.Evaluate(record, open, cancelled, options.Value.CompletenessRule, context.Incremental,
            continued: context.Kind == SyncKind.Continue);
        await runs.SetCompleteAsync(run.RunId, verdict.Complete, cancellationToken);
        _traps.TryRemove(run.RunId, out _);
        _claimed.TryRemove(run.RunId, out _);
        _softNotFound.Drop(run.RunId);
        foreach (var key in _challenges.Keys.Where(k => k.Run == run.RunId))
        {
            _challenges.TryRemove(key, out _);
        }

        return verdict;
    }

    /// <summary>
    /// The <c>lastmod</c> skip (§5.4): no request when the run does not revalidate, the host's site profile marks
    /// <c>lastmod</c> reliable, the URL's sitemap <c>lastmod</c> is not newer than its last fetch, robots.txt still allows
    /// it and the outlinks of its stored content exist (they are expanded as for a 304). Null: fetch it.
    /// </summary>
    private async Task<CrawlPage?> LastmodSkipAsync(CrawlRunContext context, FrontierRow row, Uri url, CancellationToken cancellationToken)
    {
        if (context.Revalidate || row.RemovalCheck || row.SitemapLastMod is not { } sitemapLastMod || row.LastFetchedAt is not { } fetchedAt
            || sitemapLastMod > fetchedAt || row.ContentHash is not { } hash
            || !await lastmod.IsReliableAsync(context.Run.Classification, row.Host, cancellationToken)
            || await robots.CheckAsync(url, cancellationToken) is not null)
        {
            return null;
        }

        return await PageLinks.LoadAsync(blobs, context.Run.Classification, hash, cancellationToken) is { } links
            ? new CrawlPage(new FetchOutcome.NotModified(new Validators(row.ETag, row.LastModified), KnownPathForm(row)), links)
            : null;
    }

    /// <summary>
    /// The soft-404 probe of the row's host (§5.3), in the slot of <paramref name="lease"/>: its answer feeds the host budget
    /// like any response, and its fingerprint (or none) is kept for the run. A probe that throws is released.
    /// </summary>
    private async Task ProbeNotFoundAsync(CrawlRunContext context, FrontierRow row, Uri url, HostLease lease, CancellationToken cancellationToken)
    {
        var run = context.Run;
        try
        {
            var started = time.GetTimestamp();
            var (fingerprint, outcome) = await connector.ProbeNotFoundAsync(context.FetchContext, url, cancellationToken);
            var latency = time.GetElapsedTime(started);
            var verdict = await lease.CompleteAsync(outcome is null ? new HostResponse(HostResponseKind.Success, latency) : Response(outcome, latency), cancellationToken);
            _softNotFound.Set(run.RunId, row.Host, fingerprint);
            if (verdict.PausedUntil is { } until)
            {
                await runs.PauseHostAsync(run.RunId, row.Host, verdict.Reason!, until, cancellationToken);
            }
        }
        catch
        {
            _softNotFound.Release(run.RunId, row.Host);
            throw;
        }
    }

    private async Task<CrawlFetchResult> FetchAsync(CrawlRunContext context, FrontierRow row, RequestPlan plan, HostLease lease, bool browser,
        CancellationToken cancellationToken)
    {
        var run = context.Run;
        var softNotFound = browser ? null : await _softNotFound.GetAsync(run.RunId, row.Host, cancellationToken);
        var hasValidators = row.ETag is not null || row.LastModified is not null;
        // A 304 expands the stored outlinks; without them the page is fetched in full so its links are not lost.
        var conditional = hasValidators && row.ContentHash is { } stored && await blobs.ExistsAsync(PageLinks.KeyOf(run.Classification, stored), cancellationToken);
        // The request goes to the path form as found (#228); the identity, and so the document, stays the row's.
        var item = new WorkItem(IdentityKind.Url, row.Url, plan.Url, row.Depth,
            new WorkHints(conditional ? new Validators(row.ETag, row.LastModified) : null, row.ContentHash, row.SitemapLastMod));

        var started = time.GetTimestamp();
        var runFacts = new List<string>();
        short? status = null;
        CrawlPage page;
        if (row.RemovalCheck)
        {
            runFacts.Add(RemovalCheck);
        }

        if (plan.Head)
        {
            // The removal check (§5.4): HEAD, GET when refused. A live URL is kept; a full traversal fetches it as usual
            // so its content stays current, an incremental run only records it as reached. Only when every open claim on the
            // URL is a removal check: any other claim needs the GET, which answers the removal checks too (§6.2).
            var probe = await connector.ProbeAsync(context.FetchContext, item, softNotFound, cancellationToken);
            if (probe is null && context.Incremental)
            {
                page = new CrawlPage(new FetchOutcome.NotModified(new Validators(row.ETag, row.LastModified), KnownPathForm(row)), null);
                status = 200;
            }
            else
            {
                page = probe ?? await connector.FetchPageAsync(context.FetchContext, item, softNotFound, cancellationToken);
            }
        }
        else
        {
            page = await connector.FetchPageAsync(context.FetchContext, item, softNotFound, cancellationToken);
        }

        var verdict = await lease.CompleteAsync(Response(page.Outcome, PageLatency.Of(page.Outcome, time.GetElapsedTime(started))), cancellationToken);
        if (verdict.PausedUntil is { } until)
        {
            await runs.PauseHostAsync(run.RunId, row.Host, verdict.Reason!, until, cancellationToken);
        }

        if (page.Outcome is FetchOutcome.Transient { Reason: FetchOutcomes.Challenge }
            && _challenges.AddOrUpdate((run.RunId, row.Host), 1, (_, n) => n + 1) >= ChallengesBeforePause)
        {
            // Repeated in the run (§5.3): the host is paused for the run and says why; the last good content stays.
            await runs.PauseHostAsync(run.RunId, row.Host, FetchOutcomes.Challenge, null, cancellationToken);
            return await NotReachedAsync(context, row, FetchOutcomes.Challenge, cancellationToken);
        }

        return await FinishAsync(context, row, page, runFacts, requested: true, status, cancellationToken);
    }

    /// <summary>
    /// The outcome of one URL for the run: requeued when transient (a failed render first admits the links of the
    /// document's last good content, §8.4, as a 304 would, and so does a permanent one before it completes); otherwise the frontier row's completion for the engine's
    /// commit (its facts kept when no request was made, a failed seed counted there), links admitted (in an incremental run
    /// only from a changed page; a repeated admission is a no-op) and a canonical folded when verified.
    /// </summary>
    private async Task<CrawlFetchResult> FinishAsync(
        CrawlRunContext context, FrontierRow row, CrawlPage page, List<string> runFacts, bool requested, short? status, CancellationToken cancellationToken)
    {
        var run = context.Run;
        if (page.Outcome is FetchOutcome.Transient transient)
        {
            if (page.Links is { } lastGood && row.ContentHash is { } lastHash && !context.Incremental)
            {
                // The pages below a page that failed to render are neither missed nor proposed for deletion.
                await AdmitAsync(context, row, lastGood, lastHash, runFacts, cancellationToken);
            }

            return new CrawlFetchResult.Requeue(transient.RetryAfter, transient.Reason, transient.CountsAttempt);
        }

        var now = time.GetUtcNow();
        var contentHash = page.Outcome switch
        {
            FetchOutcome.Content content => content.Raw.ContentHash,
            FetchOutcome.NotModified => row.ContentHash,
            _ => null,
        };
        var validators = page.Outcome switch
        {
            FetchOutcome.Content content => content.Validators,
            FetchOutcome.NotModified notModified => notModified.Validators,
            _ => new Validators(row.ETag, row.LastModified),
        };
        var redirectTo = page.Outcome is FetchOutcome.Content { Facts.Redirects.Count: > 0 } redirected ? redirected.Facts.CanonicalIdentity : null;
        var facts = new FrontierFacts(now, status ?? StatusOf(page.Outcome), validators.ETag, validators.LastModified, contentHash ?? row.ContentHash, redirectTo);
        if (redirectTo is not null && page.Outcome is FetchOutcome.Content final)
        {
            await frontier.RecordTargetAsync(run, new FrontierAdmission(redirectTo, final.Facts.FinalUrl!.Authority, row.Depth, row.Leaf,
                RemovalCheck: row.RemovalCheck), facts with { RedirectTo = null }, cancellationToken);
        }

        var seedFailed = row.Depth == 0 && !row.RemovalCheck && page.Outcome is FetchOutcome.Failed or FetchOutcome.Refused { Outcome: RunItemOutcome.Blocked };
        var outcome = page.Outcome;
        var changed = outcome is FetchOutcome.Content changedContent && !string.Equals(changedContent.Raw.ContentHash, row.ContentHash, StringComparison.Ordinal);
        var admitted = 0;
        if (RenderReasons.Of(outcome) is not null && page.Links is { } kept && row.ContentHash is { } keptHash && !context.Incremental)
        {
            // A permanent render failure (a readySelector refused or never found) keeps the pages below too, as a transient one does.
            admitted = await AdmitAsync(context, row, kept, keptHash, runFacts, cancellationToken);
        }
        else if (page.Links is { } links && contentHash is not null)
        {
            if (links.NoIndex && policy.Current.KindOf(row.Host) != HostKind.Municipal && outcome is FetchOutcome.Content)
            {
                outcome = new FetchOutcome.Skipped(NoIndex);
            }

            // An incremental run expands links only from changed pages (§5.4).
            if (!context.Incremental || changed)
            {
                admitted = await AdmitAsync(context, row, links, contentHash, runFacts, cancellationToken);
            }
            else
            {
                Directives(row, links, runFacts);
            }
        }

        var fold = outcome is FetchOutcome.Content page200 ? await FoldAsync(context, page200, cancellationToken) : CanonicalFold.None;
        if (fold.Kind == CanonicalFoldKind.Folded)
        {
            runFacts.Add(Folded);
        }

        // A lastmod skip made no request: LastFetchedAt stays the last real fetch, which later lastmod values are compared with.
        return new CrawlFetchResult.Done(outcome, fold, admitted, runFacts, new FrontierDone(row, requested ? facts : null, seedFailed, admitted > 0));
    }

    /// <summary>
    /// The page's links admitted under its robots directives (<c>nofollow</c> honoured on external hosts, recorded on
    /// municipal ones; a leaf row admits none); returns the links admitted.
    /// </summary>
    private async Task<int> AdmitAsync(CrawlRunContext context, FrontierRow row, PageLinks links, string contentHash, List<string> runFacts,
        CancellationToken cancellationToken)
    {
        var follow = Directives(row, links, runFacts);
        return follow && !row.Leaf ? await AdmitLinksAsync(context, row, links.Links, contentHash, cancellationToken) : 0;
    }

    /// <summary>Records the directives a municipal host's page carries but we ignore (§5.2); returns whether its links are followed.</summary>
    private bool Directives(FrontierRow row, PageLinks links, List<string> runFacts)
    {
        var municipal = policy.Current.KindOf(row.Host) == HostKind.Municipal;
        if (links.NoIndex && municipal)
        {
            runFacts.Add(NoIndexIgnored);
        }

        if (links.NoFollow && municipal)
        {
            runFacts.Add(NoFollowIgnored);
        }

        return !links.NoFollow || municipal;
    }

    private async Task<int> AdmitLinksAsync(CrawlRunContext context, FrontierRow row, IReadOnlyList<string> links, string contentHash, CancellationToken cancellationToken)
    {
        var source = await connector.SourceAsync(context.Run.SourceId, context.Run.Classification, context.Settings, cancellationToken);
        var traps = _traps.GetOrAdd(context.Run.RunId, _ => new TrapDetector(time));
        // A removal check sits at depth 0, so its links are admitted at depth 1 although it was not reached from a seed.
        if (row.Depth >= source.Settings.MaxDepth || !traps.ShouldExpand(contentHash))
        {
            return 0;
        }

        var admissions = new List<FrontierAdmission>();
        var found = new Dictionary<string, TrapStat>(StringComparer.Ordinal);
        foreach (var link in links)
        {
            if (UrlCanonicalizer.Canonicalize(link, source.Canonicalizer).Value is not { } canonical)
            {
                continue;
            }

            // The patterns match the path the link names, the frontier keeps its identity (§3.1 rule 10) and the path to fetch (#228).
            var path = UrlCanonicalizer.PathForm(link, source.Canonicalizer).Value!;
            var scope = source.Scope.Check(path);
            if (!scope.Admitted)
            {
                continue;
            }

            var uri = new Uri(canonical);
            if (traps.Check(uri) is { } trap)
            {
                found[trap] = found.TryGetValue(trap, out var stat) ? stat with { Count = stat.Count + 1 } : new TrapStat(1, canonical);
                continue;
            }

            admissions.Add(new FrontierAdmission(canonical, uri.Authority, (short)(row.Depth + 1), scope.Leaf, FetchUrl: path));
        }

        if (found.Count > 0)
        {
            await runs.RecordTrapsAsync(context.Run.RunId, found, cancellationToken);
        }

        if (admissions.Count == 0)
        {
            return 0;
        }

        // The nav-link claim cache (§6.2): a URL this instance already admitted in the run skips the claims upsert; the upsert
        // stays the authority for the first sighting on each instance, so the page counter stays exact.
        var cache = _claimed.GetOrAdd(context.Run.RunId, _ => new ClaimCache(ClaimCacheSize));
        admissions = [.. admissions.Where(a => !cache.Contains(a.UrlHash))];
        if (admissions.Count == 0)
        {
            return 0;
        }

        var result = await frontier.AdmitAsync(context.Run, admissions, cancellationToken);
        foreach (var admitted in result.Admitted)
        {
            traps.Admitted(new Uri(admitted.Url));
            cache.Add(admitted.UrlHash);
        }

        return result.Admitted.Count;
    }

    /// <summary>
    /// §3.3: fold only into a canonical in scope (on the path form its frontier row keeps, <see cref="CrawlScope.CheckStored"/>)
    /// on the same host whose content hash, fetched in this run, equals the page's.
    /// </summary>
    private async Task<CanonicalFold> FoldAsync(CrawlRunContext context, FetchOutcome.Content content, CancellationToken cancellationToken)
    {
        if (content.Facts.CanonicalHint is not { } hint || string.Equals(hint, content.Facts.CanonicalIdentity, StringComparison.Ordinal))
        {
            return CanonicalFold.None;
        }

        var source = await connector.SourceAsync(context.Run.SourceId, context.Run.Classification, context.Settings, cancellationToken);
        var sameHost = string.Equals(new Uri(hint).Authority, content.Facts.FinalUrl!.Authority, StringComparison.OrdinalIgnoreCase);
        if (sameHost)
        {
            var hash = Convert.ToHexStringLower(UrlCanonicalizer.IdentityHash(hint));
            var target = await frontier.GetAsync(context.Run.SourceId, context.Run.Classification, hash, cancellationToken);
            if (target is { LastFetchedAt: not null } && target.RunId == context.Run.RunId
                && string.Equals(target.ContentHash, content.Raw.ContentHash, StringComparison.Ordinal)
                && source.Scope.CheckStored(hint, target.FetchUrl, source.Canonicalizer).Admitted)
            {
                return new CanonicalFold(CanonicalFoldKind.Folded, hint);
            }
        }

        return new CanonicalFold(CanonicalFoldKind.Unverified, hint);
    }

    private async Task<CrawlFetchResult> NotReachedAsync(CrawlRunContext context, FrontierRow row, string reason, CancellationToken cancellationToken)
    {
        await frontier.CompleteAsync(context.Run, row.UrlHash, null, cancellationToken);
        if (row.Depth == 0 && !row.RemovalCheck)
        {
            await runs.SeedFailedAsync(context.Run.RunId, cancellationToken);
        }

        await TopUpAsync(context, row.Host, cancellationToken);
        return new CrawlFetchResult.NotReached(reason);
    }

    private async Task TopUpAsync(CrawlRunContext context, string? host, CancellationToken cancellationToken)
    {
        var result = await topUp.TopUpAsync(context, host, null, cancellationToken);
        if (result.WindowOpensAt is { } opens)
        {
            // Keeps the run running through the day: the sync continuation releases the rest when the window opens.
            await queue.EnqueueAsync([topUp.Continuation(context, opens)], null, cancellationToken);
        }
    }

    /// <summary>
    /// The row's kept path form for a document touched without a full response (a <c>lastmod</c> skip, a removal check's
    /// <c>HEAD</c>): it becomes <c>Documents.Url</c> (#228); null keeps the stored one. A row that redirected has none: its
    /// document is the target's.
    /// </summary>
    private static Uri? KnownPathForm(FrontierRow row) => row is { FetchUrl: { } path, RedirectTo: null } ? new Uri(path) : null;

    private static HostResponse Response(FetchOutcome outcome, TimeSpan? latency) => outcome switch
    {
        FetchOutcome.Content or FetchOutcome.NotModified => new HostResponse(HostResponseKind.Success, latency),
        FetchOutcome.Transient { Reason: "rate_limited" or FetchOutcomes.Challenge, RetryAfter: var retryAfter } => new HostResponse(HostResponseKind.RateLimited, latency, retryAfter),
        FetchOutcome.Transient { Reason: "http.5xx" or "net.timeout" } or FetchOutcome.Gone { Reason: "http.404" } or FetchOutcome.Failed { Reason: SoftNotFound.Reason } =>
            new HostResponse(HostResponseKind.Failure, latency),
        _ => new HostResponse(HostResponseKind.Neutral, latency),
    };

    /// <summary><c>CrawlFrontier.LastStatus</c> from the outcome: 200, 304, or the HTTP code in an <c>http.NNN</c> reason.</summary>
    private static short? StatusOf(FetchOutcome outcome)
    {
        var reason = outcome switch
        {
            FetchOutcome.Content => "http.200",
            FetchOutcome.NotModified => "http.304",
            FetchOutcome.Gone { Reason: "http.moved_out_of_scope" } => "http.301",
            FetchOutcome.Gone gone => gone.Reason,
            FetchOutcome.Failed failed => failed.Reason,
            _ => null,
        };
        return reason is not null && reason.StartsWith("http.", StringComparison.Ordinal)
            && short.TryParse(reason.AsSpan(5), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var code)
            ? code
            : null;
    }
}
