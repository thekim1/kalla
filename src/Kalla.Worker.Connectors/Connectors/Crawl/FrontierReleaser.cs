using System.Text.Json;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Crawl;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Hosts;

namespace Kalla.Worker.Connectors.Crawl;

/// <summary>What the runner knows about the crawl run a job serves.</summary>
/// <param name="Run">The source, level and run.</param>
/// <param name="For">The source as who asks for its pages.</param>
/// <param name="DepartmentId">The source's department (the jobs' fairness key).</param>
/// <param name="Kind">The run's kind, carried into continuations.</param>
/// <param name="Trigger">Manual runs ignore the night window (§6.5).</param>
/// <param name="Settings">The source's settings.</param>
/// <param name="Revalidate">
/// Every <c>revalidateEvery</c>-th traversal and forced runs send no validators (§4) and make no <c>lastmod</c> skip
/// (§5.4); see <see cref="CrawlFreshness.Revalidates"/>.
/// </param>
/// <param name="Incremental">
/// An incremental run (<c>sync</c> payload <c>incremental</c>, §5.4): only seeds with a newer sitemap <c>lastmod</c> and new
/// sitemap URLs are fetched, links are expanded only from changed pages, the traversal is never complete. Kept only when
/// every scope host's site profile marks <c>lastmod</c> reliable (<see cref="CrawlTraversal.StartAsync"/>).
/// </param>
public sealed record CrawlRunContext(CrawlRunKey Run, Asker For, Guid? DepartmentId, SyncKind Kind, RunTrigger Trigger, JsonElement Settings, bool Revalidate, bool Incremental = false)
{
    public FetchContext FetchContext => new(Run.SourceId, For, Run.Classification, Run.RunId, Settings, Revalidate);
}

/// <summary>A running run whose claims the releaser may release (connectors design §6.3).</summary>
/// <param name="RunId">The run.</param>
/// <param name="SourceId">Its source.</param>
/// <param name="DepartmentId">The source's department (the jobs' fairness key).</param>
/// <param name="Manual">A manual run: released before the others (§6.3).</param>
/// <param name="Window">
/// The night window the run keeps to (a <c>crawlWindow</c> setting, §6.5); null for any time (a manual run, a URL list);
/// <see cref="Unreadable"/> when its settings cannot be read: the run sends no request of its own (outside every window) and
/// its claims are served with the other sources' requests.
/// </param>
public sealed record ReleaseRun(Guid RunId, Guid SourceId, Guid? DepartmentId, bool Manual, string? Window)
{
    /// <summary>The window of a run whose settings cannot be read: never open.</summary>
    public const string Unreadable = "unreadable";
}

/// <summary>The running runs among the ones asked for; a run that is not running is left out.</summary>
public interface IReleaseRuns
{
    Task<IReadOnlyList<ReleaseRun>> RunningAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken);
}

/// <param name="Releasable">The run has pending claims the releaser will release (now, or when a pause ends).</param>
/// <param name="WindowOpensAt">
/// Set when the closed night window holds back pending claims: the run's <c>sync</c> continuation (phase <c>fetch</c>,
/// <see cref="FrontierReleaser.Continuation"/>) waits until then so the run stays <c>running</c> and shows "waiting for
/// crawl window" (§6.5). Hosts whose politeness profile says <c>crawlWindow: any</c> are released all the same.
/// </param>
public sealed record ReleaseOutlook(bool Releasable, DateTimeOffset? WindowOpensAt);

/// <summary>
/// The frontier releaser (connectors design §6.3): each tick, for each host with <c>pending</c> claims of running runs whose
/// <c>NextAllowedAt</c> is within <see cref="Horizon"/> and that is not paused, it releases
/// <c>max(0, ⌈rate × 2 s⌉ − released-but-unfinished)</c> URLs as <c>fetch</c> jobs spaced by the host's interval, in the
/// order removal checks, manual runs, depth, <c>ClaimedAt</c>; one job per URL serves every source's open claim of it
/// (§6.2 step 4), the claims of a run outside its window included. A run releases only inside its night window (§6.5) unless
/// the host's profile says <c>crawlWindow: any</c> (§6.6); a host the run paused three times (§6.4) gets no more of its
/// claims. Every member of the host budget is shared by all sources and levels, so the queue holds about 2 s of work per
/// host. It keeps no state between ticks: claims, hosts and runs are all in the stores. The slot each fetch takes still paces
/// the requests (§6.3).
/// </summary>
public sealed partial class FrontierReleaser(
    ICrawlFrontierStore frontier, ICrawlRunStore runs, IReleaseRuns open, HostBudget budget, ICrawlPolicySource policy, IJobQueue queue,
    TimeProvider time, ConnectorMetrics? metrics = null, ILogger<FrontierReleaser>? logger = null)
{
    /// <summary>How long a URL whose job was lost waits for its new one: a few ticks, so a slow enqueue is not met by a second.</summary>
    public static readonly TimeSpan OrphanDelay = TimeSpan.FromSeconds(30);

    /// <summary>The failed item's reason for a claim whose URL's fetch failed for good (as a fetch whose attempts ran out).</summary>
    public const string GiveUpReason = "fetch.abandoned";

    /// <summary>Pauses after which a host's part of the run ends (§6.4).</summary>
    public const int MaxPausesPerRun = 3;

    /// <summary>The work released ahead per host: <c>⌈rate × 2 s⌉</c> fetches (§6.3).</summary>
    public static readonly TimeSpan Horizon = TimeSpan.FromSeconds(2);

    /// <summary>One tick: releases and enqueues; returns the <c>fetch</c> jobs enqueued.</summary>
    public async Task<int> TickAsync(CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        try
        {
            return await ReleaseAsync(cancellationToken);
        }
        finally
        {
            metrics?.ReleaserTick(time.GetElapsedTime(started));
        }
    }

    private async Task<int> ReleaseAsync(CancellationToken cancellationToken)
    {
        var load = await frontier.OpenLoadAsync(cancellationToken);
        var loads = load.Runs;
        if (loads.Count == 0)
        {
            return 0;
        }

        var known = (await open.RunningAsync([.. loads.Select(l => l.RunId).Distinct()], cancellationToken)).ToDictionary(r => r.RunId);
        var ended = new Dictionary<Guid, IReadOnlySet<string>>();
        foreach (var runId in known.Keys)
        {
            ended[runId] = await EndedHostsAsync(runId, cancellationToken);
        }

        var now = time.GetUtcNow();
        var current = policy.Current;
        var enqueued = await OrphansAsync(known, cancellationToken);
        foreach (var host in loads.Where(l => known.ContainsKey(l.RunId)).GroupBy(l => l.Host, StringComparer.Ordinal))
        {
            // One host's failure (a store error, a run it cannot read) leaves the other hosts' releases alone; its claims
            // released before the failure are enqueued again by a later tick (OrphansAsync).
            try
            {
                enqueued += await ReleaseHostAsync(host, load, known, ended, current, now, cancellationToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                if (logger is not null)
                {
                    LogHostFailed(logger, host.Key, exception);
                }
            }
        }

        return enqueued;
    }

    private async Task<int> ReleaseHostAsync(IGrouping<string, RunHostLoad> host, ReleaserLoad load, Dictionary<Guid, ReleaseRun> known,
        Dictionary<Guid, IReadOnlySet<string>> ended, CrawlPolicy current, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var profile = current.ProfileOf(host.Key);
        // The runs whose claims are served with a URL's request (§6.2 step 4), and among them those that may have one sent now:
        // a run outside its night window is served by a request another run's claim sends, but sends none itself (§6.5).
        var serve = host.Where(l => l.Pending > 0 && !ended[l.RunId].Contains(host.Key)).Select(l => l.RunId).ToList();
        var eligible = serve.Where(r => IsOpen(known[r], profile, now)).ToList();
        if (eligible.Count == 0)
        {
            return 0;
        }

        var state = await budget.EnsureHostAsync(host.Key, cancellationToken);
        // A blocked host's claims are released all the same: their fetches make no request and end them as not reached.
        if (state.BlockedAt is null && ((state.PausedUntil is { } paused && paused >= now) || state.NextAllowedAt >= now + Horizon))
        {
            return 0;
        }

        var interval = HostBudgetPolicy.Interval(state, profile);
        var released = load.ReleasedUrls.GetValueOrDefault(host.Key);
        var want = (int)Math.Ceiling(Horizon / interval) - released;
        if (want <= 0)
        {
            return 0;
        }

        var manual = eligible.Where(r => known[r].Manual).ToHashSet();
        // Spaced after the host's next free time and the released fetches still queued (their slots come first): a new job
        // that started beside one of them would only find no slot and be requeued. A running fetch has taken its slot,
        // which NextAllowedAt already holds.
        var first = state.NextAllowedAt > now ? state.NextAllowedAt - now : TimeSpan.Zero;
        var position = (load.QueuedUrls ?? load.ReleasedUrls).GetValueOrDefault(host.Key);
        var jobs = new List<JobRequest>();
        foreach (var claim in await frontier.ReleaseHostAsync(host.Key, eligible, serve, manual, want, cancellationToken))
        {
            var payload = new FetchPayload { SourceId = claim.SourceId, RunId = claim.RunId, UrlHash = claim.UrlHash };
            jobs.Add(new JobRequest(JobClasses.Fetch, known[claim.RunId].DepartmentId, claim.Classification, ContractJson.Serialize(payload))
            {
                DedupKey = JobDedupKeys.FetchUrl(claim.Classification, claim.UrlHash),
                RunId = claim.RunId,
                Delay = first + (interval * position++),
            });
        }

        if (jobs.Count > 0)
        {
            // Enqueued per host, right after its release; a lost enqueue leaves the claims released, and a later tick finds them.
            await queue.EnqueueAsync(jobs, null, cancellationToken);
        }

        return jobs.Count;
    }

    /// <summary>Enqueues again the URLs whose claims are released with no job (<see cref="ICrawlFrontierStore.OrphanedAsync"/>).</summary>
    /// <remarks>
    /// A URL whose fetch failed for good (its job ended <c>failed</c> or <c>dead</c>) is not fetched again: the attempts bound
    /// the work. It gets one job that fetches nothing (<see cref="FetchPayload.GiveUp"/>) and ends each running run's claim the
    /// way a fetch whose attempts ran out does: a <c>failed</c> item, a failed seed. The run can then finish, the URL's
    /// document is never a not-seen candidate (§13.1), and the host's budget is not held by it. Should that job fail for good
    /// too, the claims are ended here without an item, so nothing is enqueued for the URL again.
    /// </remarks>
    private async Task<int> OrphansAsync(Dictionary<Guid, ReleaseRun> known, CancellationToken cancellationToken)
    {
        var orphaned = await frontier.OrphanedAsync(cancellationToken);
        foreach (var claim in orphaned.Where(o => o.GaveUp).Select(o => o.Claim))
        {
            // By the claim's own key: no address is looked up, so its partition isn't asked for.
            await frontier.CompleteAsync(new CrawlRunKey(claim.SourceId, claim.Classification, claim.RunId, null), claim.UrlHash, null, cancellationToken);
        }

        var jobs = orphaned
            .Where(o => !o.GaveUp && known.ContainsKey(o.Claim.RunId))
            .GroupBy(o => (o.Claim.Classification, o.Claim.UrlHash))
            .Select(url => url.First())
            .Select(o => new JobRequest(JobClasses.Fetch, known[o.Claim.RunId].DepartmentId, o.Claim.Classification,
                ContractJson.Serialize(new FetchPayload
                {
                    SourceId = o.Claim.SourceId, RunId = o.Claim.RunId, UrlHash = o.Claim.UrlHash, GiveUp = o.Failed ? GiveUpReason : null,
                }))
            {
                DedupKey = JobDedupKeys.FetchUrl(o.Claim.Classification, o.Claim.UrlHash),
                RunId = o.Claim.RunId,
                Delay = o.Failed ? TimeSpan.Zero : OrphanDelay,
            })
            .ToList();
        if (jobs.Count > 0)
        {
            await queue.EnqueueAsync(jobs, null, cancellationToken);
        }

        return jobs.Count;
    }

    [LoggerMessage(EventId = 0x5241_0701, Level = LogLevel.Warning, Message = "The frontier releaser skipped host {Host} this tick")]
    private static partial void LogHostFailed(ILogger logger, string host, Exception exception);

    /// <summary>
    /// Whether the releaser has pending claims of the run to release, and when the night window holds some back, when it
    /// opens. Hosts the run paused three times are left out: their claims stay pending and the traversal is incomplete.
    /// </summary>
    public async Task<ReleaseOutlook> OutlookAsync(CrawlRunContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var settings = ContractJson.Deserialize<CrawlSettings>(context.Settings);
        var now = time.GetUtcNow();
        var window = CrawlWindow.Parse(settings.CrawlWindow);
        var closed = context.Trigger != RunTrigger.Manual && !window.IsOpen(now);
        var ended = await EndedHostsAsync(context.Run.RunId, cancellationToken);
        var current = policy.Current;
        var releasable = false;
        var waiting = false;
        foreach (var load in await frontier.HostLoadAsync(context.Run, cancellationToken))
        {
            if (load.Pending == 0 || ended.Contains(load.Host))
            {
                continue;
            }

            if (closed && !current.ProfileOf(load.Host).AnyTime)
            {
                waiting = true;
                continue;
            }

            releasable = true;
        }

        return new ReleaseOutlook(releasable, waiting ? window.NextOpening(now) : null);
    }

    /// <summary>The run's <c>sync</c> continuation in phase <c>fetch</c>, ready at <paramref name="at"/> (the window's opening).</summary>
    public JobRequest Continuation(CrawlRunContext context, DateTimeOffset at)
    {
        ArgumentNullException.ThrowIfNull(context);
        var payload = new SyncPayload
        {
            SourceId = context.Run.SourceId,
            RunId = context.Run.RunId,
            Kind = context.Kind,
            Trigger = context.Trigger,
            Phase = SyncPhase.Fetch,
            Incremental = context.Incremental,
        };
        var delay = at - time.GetUtcNow();
        return new JobRequest(JobClasses.Sync, context.DepartmentId, context.Run.Classification, ContractJson.Serialize(payload))
        {
            DedupKey = JobDedupKeys.Sync(context.Run.SourceId),
            RunId = context.Run.RunId,
            Delay = delay > TimeSpan.Zero ? delay : TimeSpan.Zero,
        };
    }

    private static bool IsOpen(ReleaseRun run, PolitenessProfile profile, DateTimeOffset now)
    {
        if (run.Window is not { } window || profile.AnyTime)
        {
            return true;
        }

        try
        {
            return CrawlWindow.Parse(window).IsOpen(now);
        }
        catch (Exception exception) when (exception is FormatException or ArgumentException)
        {
            // A window that cannot be read (Unreadable, or a setting saved before its check): the run sends no request, and the
            // host goes on for the other sources.
            return false;
        }
    }

    private async Task<IReadOnlySet<string>> EndedHostsAsync(Guid runId, CancellationToken cancellationToken)
    {
        var record = await runs.GetAsync(runId, cancellationToken);
        return record?.PausedHosts.Where(p => p.Value.Count >= MaxPausesPerRun).Select(p => p.Key).ToHashSet(StringComparer.Ordinal)
            ?? (IReadOnlySet<string>)new HashSet<string>(StringComparer.Ordinal);
    }
}
