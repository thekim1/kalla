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
    /// when <paramref name="Fold"/> folded it) and, in the same commit, <paramref name="Frontier"/>. <paramref name="Facts"/> are run item facts such as <c>robots.noindex_ignored</c>.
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
/// <param name="Facts">The response's facts; null when the last fetch's stay: no request was made (a <c>lastmod</c> skip), or the page asked for a sign-in (<see cref="SignInWall"/>).</param>
/// <param name="SeedFailed">A seed that failed: <c>CrawlRuns.SeedsFailed</c> counts it in the same commit, when that commit ends the run's claim.</param>
/// <param name="SharedRunId">The other run whose request answered the claim (<c>fetch.shared</c>, connectors design §6.2 step 5).</param>
public sealed record FrontierDone(FrontierRow Row, FrontierFacts? Facts, bool SeedFailed, Guid? SharedRunId = null);

/// <summary>
/// The crawl's part of the <c>sync</c> and <c>fetch</c> jobs (connectors design §5, §6.0): seeds admitted to the source's
/// frontier, each released URL fetched within its host's budget, the outcome written to the frontier row, links
/// admitted by scope, depth, traps and <c>maxPages</c> (BFS by depth), canonical aliases folded only when verified,
/// <c>noindex</c>/<c>nofollow</c> honoured on external hosts and recorded on municipal ones; the claims it admits wait for the frontier releaser (§6.3).
/// Per host and run (§5.3): the first fetch sends the soft-404 probe in its slot (<see cref="SoftNotFound"/>), and a
/// repeated challenge page ends the host's part of the run (<c>http.challenge</c>, the host paused for the run).
/// A <c>browser</c> source's row takes a render slot before its host slot (§8.3; none free: <c>render.busy</c>, requeued
/// without an attempt), sends no soft-404 probe, and a failed render admits the links of the page's last good content
/// before it is requeued (§8.4). So does a page that asks for a sign-in (<see cref="SignInWall"/>), whose last good answer keeps
/// its facts on the frontier.
/// Freshness (§5.4, weakness review §3): on hosts whose site profile marks <c>lastmod</c> reliable a URL whose sitemap
/// <c>lastmod</c> is not newer than its last fetch is skipped without a request (not in a revalidating run) and its
/// stored outlinks expanded; incremental runs fetch only changed and new seeds; after a complete listing the URLs that
/// left the sitemap get the removal check. Documents, run items and the completion of a fetched row are the engine's: it
/// calls <see cref="ListingDoneAsync"/> when the listing ends, commits a <see cref="CrawlFetchResult.Done"/>'s row with its
/// document, commits the claim's end with its failed item when a fetch's attempts run out, and calls
/// <see cref="EvaluateAsync"/> before the reconcile phase.
/// </summary>
public sealed class CrawlTraversal(
    CrawlConnector connector,
    RobotsCache robots,
    HostBudget budget,
    RenderSlots renders,
    ICrawlPolicySource policy,
    ICrawlFrontierStore frontier,
    ICrawlRunStore runs,
    IBlobStore blobs,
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

    /// <summary>Run item fact: served by another run's request, from the frontier's last response (§6.2 step 5).</summary>
    public const string Shared = "fetch.shared";

    /// <summary>Requeue reason: another claim's fetch holds the URL's request; its response will serve this claim (§6.2).</summary>
    public const string SharedWait = "fetch.shared_wait";

    /// <summary>How long a fetch holds a URL's request before another claim's fetch may take it over (a worker that died).</summary>
    public static readonly TimeSpan RequestLease = TimeSpan.FromMinutes(10);

    /// <summary>How soon a claim waiting for another fetch's response looks again.</summary>
    public static readonly TimeSpan SharedWaitDelay = TimeSpan.FromSeconds(5);

    /// <summary>The nav-link claim cache's size per run and instance (performance pass §3.6).</summary>
    public const int ClaimCacheSize = 100_000;

    /// <summary>A run's claim cache unused this long is dropped (its run ended, or went on on other instances).</summary>
    public static readonly TimeSpan ClaimCacheIdle = TimeSpan.FromMinutes(30);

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
                case ListingEvent<CrawlCheckpoint>.Failure { Reason: var refusal, Identity: var robotsUrl } when HostRefusals.Is(refusal):
                    // What the host's sitemaps list is not known, so nothing the run doesn't reach is taken as removed.
                    await runs.PauseHostAsync(context.Run.RunId, new Uri(robotsUrl).Authority, refusal, null, cancellationToken);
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
    /// §3), which clears their claims' <c>Listed</c>. A URL the scope no longer admits is not checked: the listing
    /// dropped it for that, and the reconcile removes its document without a request (<c>scope-narrowed</c>, §12.3). A
    /// partial listing checks nothing: a URL missing from it may still be listed. Returns the removal checks admitted.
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

        var admitted = await frontier.AdmitAsync(context.Run, [.. left.Select(r => new FrontierAdmission(r.Url, r.Host, 0, r.Leaf, RemovalCheck: true, FetchUrl: r.FetchUrl))],
            cancellationToken);
        return admitted.Admitted.Count;
    }

    /// <summary>The <c>fetch</c> job of one released frontier row.</summary>
    public async Task<CrawlFetchResult> ProcessAsync(CrawlRunContext context, string urlHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var run = context.Run;
        var row = await frontier.GetAsync(run.SourceId, run.Classification, urlHash, cancellationToken);
        if (row is null || row.RunId != run.RunId || row.State != FrontierState.Released)
        {
            return new CrawlFetchResult.Stale();
        }

        var url = new Uri(row.RequestUrl);
        if (connector.Reserved(context.FetchContext, url) is { } reserved)
        {
            // Before anything answers for the page: neither a request, nor robots.txt, nor what another source's fetch of it stored.
            return await FinishAsync(context, row, new CrawlPage(new FetchOutcome.Skipped(reserved), null), [], requested: false, null, cancellationToken);
        }

        var robotsEntry = await robots.GetAsync(url, context.For, cancellationToken);
        await budget.RecordRobotsAsync(row.Host, robotsEntry, cancellationToken);
        if (robotsEntry.Status == RobotsStatus.Unreachable && !robotsEntry.Ignored)
        {
            // An unreachable robots.txt pauses the host for the run (weakness review §3): its seeds fail, nothing is not-seen.
            // Not on a host whose profile ignores robots.txt (§6.6).
            await runs.PauseHostAsync(run.RunId, row.Host, CrawlConnector.RobotsUnreachable, null, cancellationToken);
            return await NotReachedAsync(context, row, CrawlConnector.RobotsUnreachable, cancellationToken);
        }

        if (await ServedAsync(context, row, url, cancellationToken) is { } served)
        {
            return served;
        }

        if (await LastmodSkipAsync(context, row, url, cancellationToken) is { } skipped)
        {
            return await FinishAsync(context, row, skipped, [LastmodSkip], requested: false, null, cancellationToken);
        }

        if (_challenges.GetValueOrDefault((run.RunId, row.Host)) >= ChallengesBeforePause)
        {
            // As a blocked host: every row recorded as a pause, so the releaser stops releasing the host's claims for the run.
            await runs.PauseHostAsync(run.RunId, row.Host, FetchOutcomes.Challenge, null, cancellationToken);
            return await NotReachedAsync(context, row, FetchOutcomes.Challenge, cancellationToken);
        }

        // One request for every source (§6.2): the claim's fetch takes the URL's request, or waits for the fetch that holds it,
        // or is answered by the response that fetch got.
        switch (await frontier.AcquireRequestAsync(run, urlHash, RequestLease, evenIfAnswered: false, cancellationToken))
        {
            case RequestLeaseResult.Busy:
                return new CrawlFetchResult.Requeue(SharedWaitDelay, SharedWait, CountsAttempt: false);
            case RequestLeaseResult.Answered:
                var answered = await frontier.GetAsync(run.SourceId, run.Classification, urlHash, cancellationToken);
                if (answered is not null && await ServedAsync(context, answered, url, cancellationToken) is { } fromResponse)
                {
                    return fromResponse;
                }

                // The response cannot serve this source (another fetch mode, no stored content, a failure): its own request.
                if (await frontier.AcquireRequestAsync(run, urlHash, RequestLease, evenIfAnswered: true, cancellationToken) != RequestLeaseResult.Acquired)
                {
                    return new CrawlFetchResult.Requeue(SharedWaitDelay, SharedWait, CountsAttempt: false);
                }

                row = answered ?? row;
                break;
        }

        CrawlFetchResult result;
        try
        {
            result = await RequestAsync(context, row, url, cancellationToken);
        }
        catch
        {
            await frontier.ReleaseRequestAsync(run, urlHash, CancellationToken.None);
            throw;
        }

        if (result is not CrawlFetchResult.Done { Frontier.Facts: not null })
        {
            // No response to record: the next claim's fetch (or this one's retry) takes the request.
            await frontier.ReleaseRequestAsync(run, urlHash, cancellationToken);
        }

        return result;
    }

    /// <summary>The claim's request, holding the URL's request lease: the render slot, the host slot and the fetch.</summary>
    private async Task<CrawlFetchResult> RequestAsync(CrawlRunContext context, FrontierRow row, Uri url, CancellationToken cancellationToken)
    {
        var run = context.Run;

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
            return await FetchInSlotAsync(context, row, url, browser, cancellationToken);
        }
    }

    /// <summary>The host slot and the fetch of a released row (the soft-404 probe first, once per host and run, on HTTP sources).</summary>
    private async Task<CrawlFetchResult> FetchInSlotAsync(CrawlRunContext context, FrontierRow row, Uri url, bool browser, CancellationToken cancellationToken)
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
                    if (pauses >= FrontierReleaser.MaxPausesPerRun || refused.Until is not { } until)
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
                            await ProbeNotFoundAsync(context, row, url, granted.Lease, cancellationToken);
                            continue;
                        }

                        return await FetchAsync(context, row, granted.Lease, browser, cancellationToken);
                    }

                default:
                    throw new InvalidOperationException("Unexpected host slot.");
            }
        }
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
        _softNotFound.Drop(run.RunId);
        _claimed.TryRemove(run.RunId, out _);
        foreach (var key in _challenges.Keys.Where(k => k.Run == run.RunId))
        {
            _challenges.TryRemove(key, out _);
        }

        return verdict;
    }

    /// <summary>
    /// The claim served from the frontier's last response, without a request (§6.2 steps 2 and 4): when the frontier got a
    /// response since the run claimed the URL (another source's request), or fetched the URL within the freshness window
    /// (<c>Settings.Crawl.FreshnessHours</c>; none in a manual or revalidating run). A 200 or 304 serves the stored content when
    /// it was fetched in the source's fetch mode (and, for HTML, its outlinks are stored), a 404 or 410 serves as gone; any
    /// other response, or none, is fetched. A response from another run carries <c>fetch.shared</c>.
    /// </summary>
    private async Task<CrawlFetchResult?> ServedAsync(CrawlRunContext context, FrontierRow row, Uri url, CancellationToken cancellationToken)
    {
        if (row.LastFetchedAt is not { } fetchedAt)
        {
            return null;
        }

        var hours = context.Trigger == RunTrigger.Manual || context.Revalidate ? 0 : policy.Current.FreshnessHours;
        var fresh = hours > 0 && fetchedAt > time.GetUtcNow() - TimeSpan.FromHours(hours);
        if (!row.AnsweredSinceClaim && !fresh)
        {
            return null;
        }

        var page = row.LastStatus switch
        {
            404 or 410 => new CrawlPage(new FetchOutcome.Gone($"http.{row.LastStatus}"), null),
            200 or 304 => await StoredContentAsync(context, row, cancellationToken),
            _ => null,
        };
        if (page is null || await robots.CheckAsync(url, context.For, cancellationToken) is not null)
        {
            return null;
        }

        var shared = row.LastRunId is { } by && by != context.Run.RunId ? by : (Guid?)null;
        var facts = new List<string>();
        if (shared is not null)
        {
            facts.Add(Shared);
        }

        if (row.RemovalCheck)
        {
            facts.Add(RemovalCheck);
        }

        return await FinishAsync(context, row, page, facts, requested: false, null, cancellationToken, shared);
    }

    /// <summary>
    /// The frontier's last 200 as the page it stored (<c>raw/{level}/{contentHash}</c>, write-once): its media type, hash
    /// version and declared canonical from the document that response produced, its outlinks from the stored links; null
    /// when that document is gone, its fetch mode is not the source's, or an HTML page's outlinks are not stored.
    /// </summary>
    private async Task<CrawlPage?> StoredContentAsync(CrawlRunContext context, FrontierRow row, CancellationToken cancellationToken)
    {
        if (row.ContentHash is not { } hash || await frontier.ResponseOfAsync(row, cancellationToken) is not { } stored)
        {
            return null;
        }

        var source = await connector.SourceAsync(context.Run.SourceId, context.Run.Classification, context.Settings, cancellationToken);
        var mode = source.Settings.FetchMode == FetchMode.Browser ? Domain.Entities.FetchModes.Browser : Domain.Entities.FetchModes.Http;
        if (!string.Equals(stored.FetchMode, mode, StringComparison.Ordinal) || !SameFetch(source.Settings, stored.SourceSettings))
        {
            return null;
        }

        // A redirect is followed only into this source's scope (§3.2): its own request would answer one out of scope as gone.
        // The target is the other source's identity: served only when this source's rules name it the same (its document's identity).
        if (row.RedirectTo is { } target && (!string.Equals(UrlCanonicalizer.Canonicalize(target, source.Canonicalizer).Value, target, StringComparison.Ordinal)
            || !source.Scope.CheckIdentity(target, source.Canonicalizer).Admitted || await robots.CheckAsync(new Uri(target), context.For, cancellationToken) is not null))
        {
            return null;
        }

        var links = await PageLinks.LoadAsync(blobs, context.Run.Classification, hash, cancellationToken);
        if (links is null && stored.MediaType is "text/html" or "application/xhtml+xml")
        {
            return null;
        }

        var identity = row.RedirectTo ?? row.Url;
        var content = new FetchOutcome.Content(
            new RawContentRef(new BlobKey($"raw/{context.Run.Classification}/{hash}"), hash, stored.ContentHashVersion, stored.MediaType, 0),
            new Validators(row.ETag, row.LastModified),
            new FetchFacts(new Uri(row.RedirectTo ?? row.RequestUrl), identity, [], stored.CanonicalHint) { FetchMode = stored.FetchMode });
        return new CrawlPage(content, links);
    }

    /// <summary>
    /// Whether a response fetched for the source with <paramref name="otherSettings"/> is what this source's own request would
    /// have stored: the same fetch mode, noise selectors (they feed the content hash, §12.2), ready selector and scrolling (§8.3).
    /// </summary>
    private static bool SameFetch(Pipelines.Sources.CrawlSettings settings, string? otherSettings)
    {
        if (otherSettings is null)
        {
            return false;
        }

        // Any source's settings (a URL list's too): only the four members are read, absent ones at their defaults.
        try
        {
            using var document = System.Text.Json.JsonDocument.Parse(otherSettings);
            var root = document.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object)
            {
                return false;
            }

            string? Text(string name) => root.TryGetProperty(name, out var value) && value.ValueKind == System.Text.Json.JsonValueKind.String ? value.GetString() : null;
            var mode = Text("fetchMode") ?? "http";
            var noise = root.TryGetProperty("noiseSelectors", out var selectors) && selectors.ValueKind == System.Text.Json.JsonValueKind.Array
                ? selectors.EnumerateArray().Select(s => s.GetString() ?? string.Empty).ToList()
                : [];
            var scroll = root.TryGetProperty("scrollToLoad", out var scrolls) && scrolls.ValueKind == System.Text.Json.JsonValueKind.True;
            var ownMode = settings.FetchMode == FetchMode.Browser ? "browser" : "http";
            return string.Equals(mode, ownMode, StringComparison.OrdinalIgnoreCase) && noise.SequenceEqual(settings.NoiseSelectors, StringComparer.Ordinal)
                && string.Equals(Text("readySelector"), settings.ReadySelector, StringComparison.Ordinal) && scroll == settings.ScrollToLoad;
        }
        catch (System.Text.Json.JsonException)
        {
            return false;
        }
    }

    /// <summary>
    /// The <c>lastmod</c> skip (§5.4): no request when the run does not revalidate, the host's site profile marks
    /// <c>lastmod</c> reliable, the URL's sitemap <c>lastmod</c> is not newer than its last fetch, robots.txt still allows
    /// it and the outlinks of its stored content exist (they are expanded as for a 304). Null: fetch it.
    /// </summary>
    private async Task<CrawlPage?> LastmodSkipAsync(CrawlRunContext context, FrontierRow row, Uri url, CancellationToken cancellationToken)
    {
        if (context.Revalidate || row.RemovalCheck || !row.FactsAreTheSources || row.SitemapLastMod is not { } sitemapLastMod || row.LastFetchedAt is not { } fetchedAt
            || sitemapLastMod > fetchedAt || row.ContentHash is not { } hash
            || !await lastmod.IsReliableAsync(context.Run.Classification, row.Host, cancellationToken)
            || await robots.CheckAsync(url, context.For, cancellationToken) is not null)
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

    private async Task<CrawlFetchResult> FetchAsync(CrawlRunContext context, FrontierRow row, HostLease lease, bool browser, CancellationToken cancellationToken)
    {
        var run = context.Run;
        var softNotFound = browser ? null : await _softNotFound.GetAsync(run.RunId, row.Host, cancellationToken);
        // Validators only when the frontier's last response is what this source's document holds: another source's 304 would
        // leave this source without the content (a new source) or with an older one.
        var hasValidators = row.FactsAreTheSources && (row.ETag is not null || row.LastModified is not null);
        // A 304 expands the stored outlinks; without them the page is fetched in full so its links are not lost.
        var conditional = hasValidators && row.ContentHash is { } stored && await blobs.ExistsAsync(PageLinks.KeyOf(run.Classification, stored), cancellationToken);
        // The request goes to the path form as found (#228); the identity, and so the document, stays the row's.
        var item = new WorkItem(IdentityKind.Url, row.Url, new Uri(row.RequestUrl), row.Depth,
            new WorkHints(conditional ? new Validators(row.ETag, row.LastModified) : null, row.ContentHash, row.SitemapLastMod));

        var started = time.GetTimestamp();
        var runFacts = new List<string>();
        short? status = null;
        var requested = true;
        CrawlPage page;
        if (row.RemovalCheck)
        {
            runFacts.Add(RemovalCheck);
        }

        // The removal check (§5.4): HEAD, GET when refused, only when every open claim on the URL is one (§6.2 Removal
        // checks); with an ordinary claim open the normal GET answers this one too.
        if (row.RemovalCheck && (await frontier.OpenClaimsAsync(run.Classification, row.UrlHash, cancellationToken)).All(c => c.RemovalCheck))
        {
            // A live page with content is fetched as usual (ProbeAsync); of one without, an incremental run only records that it
            // was reached.
            var probe = await connector.ProbeAsync(context.FetchContext, item, softNotFound, cancellationToken);
            if (probe is null && context.Incremental)
            {
                page = new CrawlPage(new FetchOutcome.NotModified(new Validators(row.ETag, row.LastModified), KnownPathForm(row)), null);
                status = 200;
                // A HEAD is no response to the shared frontier: other sources must not take the stored content as fetched now.
                requested = false;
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

        var verdict = await lease.CompleteAsync(Response(page.Outcome, PageLatency.Of(page.Outcome, time.GetElapsedTime(started) - page.Elsewhere)), cancellationToken);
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

        return await FinishAsync(context, row, page, runFacts, requested, status, cancellationToken);
    }

    /// <summary>
    /// The outcome of one URL for the run: requeued when transient (a failed render first admits the links of the
    /// document's last good content, §8.4, as a 304 would, and so does a permanent one before it completes); otherwise the frontier row's completion for the engine's
    /// commit (its facts kept when no request was made, a failed seed counted there), links admitted (in an incremental run
    /// only from a changed page; a repeated admission is a no-op) and a canonical folded when verified.
    /// </summary>
    private async Task<CrawlFetchResult> FinishAsync(CrawlRunContext context, FrontierRow row, CrawlPage page, List<string> runFacts, bool requested, short? status,
        CancellationToken cancellationToken, Guid? sharedRunId = null)
    {
        var run = context.Run;
        if (page.Outcome is FetchOutcome.Transient transient)
        {
            if (page.Links is { } lastGood && row.ContentHash is { } lastHash && !context.Incremental)
            {
                // The pages below a page that failed to render are neither missed nor proposed for deletion.
                await AdmitAsync(context, row, lastGood, lastHash, runFacts, cancellationToken);
            }
            else if (page.Elsewhere > TimeSpan.Zero && !context.Incremental && await LastGoodLinksAsync(run, row, own: false, cancellationToken) is var (links, hash))
            {
                // Nor those below a page whose redirect could not be looked at, should its attempts run out.
                await AdmitAsync(context, row, links, hash, runFacts, cancellationToken);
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
        var redirectTo = page.Outcome switch
        {
            FetchOutcome.Content { Facts: { Redirects.Count: > 0 } to } => to.CanonicalIdentity,
            // Unchanged, or nothing learnt: the URL still leads where its last content came from, and that document is its own.
            FetchOutcome.NotModified or FetchOutcome.Failed => row.RedirectTo,
            _ => null,
        };
        var facts = new FrontierFacts(now, status ?? StatusOf(page.Outcome), validators.ETag, validators.LastModified, contentHash ?? row.ContentHash, redirectTo);
        if (page.Outcome is FetchOutcome.Content final && redirectTo is not null)
        {
            await frontier.RecordTargetAsync(run, new FrontierAdmission(redirectTo, final.Facts.FinalUrl!.Authority, row.Depth, row.Leaf,
                RemovalCheck: row.RemovalCheck), facts with { RedirectTo = null }, cancellationToken);
        }

        // The page asks for a sign-in, or may (§3.2): nothing was learnt about it, so the last good answer's facts stay, a seed
        // whose document stays unseen is not resolved, and the pages below are reached from its last good links.
        var walled = SignInWall.Is(page.Outcome) && row.ContentHash is not null;
        var seedFailed = row.Depth == 0 && !row.RemovalCheck
            && (page.Outcome is FetchOutcome.Failed or FetchOutcome.Refused { Outcome: RunItemOutcome.Blocked } || (walled && row.SourceContentHash is not null));
        var outcome = page.Outcome;
        // Changed for this source: against its own document, not the URL's last response (another source's, maybe).
        var changed = outcome is FetchOutcome.Content changedContent && !string.Equals(changedContent.Raw.ContentHash, row.SourceContentHash, StringComparison.Ordinal);
        var admitted = 0;
        if (RenderReasons.Of(outcome) is not null && page.Links is { } kept && row.ContentHash is { } keptHash && !context.Incremental)
        {
            // A permanent render failure (a readySelector refused or never found) keeps the pages below too, as a transient one does.
            admitted = await AdmitAsync(context, row, kept, keptHash, runFacts, cancellationToken);
        }
        else if (walled && !context.Incremental && await LastGoodLinksAsync(run, row, own: outcome is FetchOutcome.Skipped { Reason: var why } && HostRefusals.Is(why), cancellationToken) is var (goodLinks, goodHash))
        {
            admitted = await AdmitAsync(context, row, goodLinks, goodHash, runFacts, cancellationToken);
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
        return new CrawlFetchResult.Done(outcome, fold, admitted, runFacts, new FrontierDone(row, requested && !walled ? facts : null, seedFailed, sharedRunId));
    }

    /// <summary>
    /// The links stored with the content the source's own document holds, else, unless only its <paramref name="own"/> count, with the
    /// frontier's last good answer; null when neither is stored.
    /// </summary>
    private async Task<(PageLinks Links, string ContentHash)?> LastGoodLinksAsync(CrawlRunKey run, FrontierRow row, bool own, CancellationToken cancellationToken)
    {
        // A reserved host's last answer is the closed source's: its links name pages that only that source may know of.
        foreach (var hash in new[] { row.SourceContentHash, own ? null : row.ContentHash }.OfType<string>().Distinct(StringComparer.Ordinal))
        {
            if (await PageLinks.LoadAsync(blobs, run.Classification, hash, cancellationToken) is { } links)
            {
                return (links, hash);
            }
        }

        return null;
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

        // The nav-link claim cache (performance pass §3.6): a URL this instance already saw admitted in the run skips the upsert;
        // the upsert stays the authority for each instance's first sighting, so the page counter stays exact.
        var claimed = ClaimCacheOf(context.Run.RunId);
        admissions = [.. admissions.Where(a => !claimed.Contains(a.UrlHash))];
        if (admissions.Count == 0)
        {
            return 0;
        }

        var result = await frontier.AdmitAsync(context.Run, admissions, cancellationToken);
        foreach (var admitted in result.Admitted)
        {
            traps.Admitted(new Uri(admitted.Url));
        }

        // Every URL of the call is in the run now, unless the page limit refused some: then only the ones admitted are known.
        foreach (var hash in result.LimitHit ? result.Admitted.Select(r => r.UrlHash) : admissions.Select(a => a.UrlHash))
        {
            claimed.Add(hash);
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

    /// <summary>
    /// The run's claim cache on this instance. A run evaluated on another instance never drops this one's, so caches not used
    /// for <see cref="ClaimCacheIdle"/> go when another run's is created.
    /// </summary>
    private ClaimCache ClaimCacheOf(Guid runId)
    {
        if (_claimed.TryGetValue(runId, out var cache))
        {
            cache.Touch(time.GetUtcNow());
            return cache;
        }

        var now = time.GetUtcNow();
        foreach (var (id, _) in _claimed.Where(c => now - c.Value.LastUsed > ClaimCacheIdle).ToList())
        {
            _claimed.TryRemove(id, out _);
        }

        cache = _claimed.GetOrAdd(runId, _ => new ClaimCache(ClaimCacheSize));
        cache.Touch(now);
        return cache;
    }

    private async Task<CrawlFetchResult> NotReachedAsync(CrawlRunContext context, FrontierRow row, string reason, CancellationToken cancellationToken)
    {
        await frontier.CompleteAsync(context.Run, row.UrlHash, null, cancellationToken);
        if (row.Depth == 0 && !row.RemovalCheck)
        {
            await runs.SeedFailedAsync(context.Run.RunId, cancellationToken);
        }

        return new CrawlFetchResult.NotReached(reason);
    }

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
