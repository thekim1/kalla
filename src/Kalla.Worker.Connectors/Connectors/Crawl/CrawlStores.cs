using Kalla.Infrastructure.Blobs;

namespace Kalla.Worker.Connectors.Crawl;

/// <summary>
/// <c>CrawlClaims.State</c> (connectors design §6.0, §6.2): <c>pending</c> admitted and waiting, <c>released</c> a <c>fetch</c>
/// job of the source holds it, <c>idle</c> served for the run.
/// </summary>
public enum FrontierState
{
    Idle,
    Pending,
    Released,
}

/// <summary>One crawl run of one source: the key of its claims (§6.2) and its <c>CrawlRuns</c> row.</summary>
/// <param name="SourceId">The source.</param>
/// <param name="Classification">Its level.</param>
/// <param name="RunId">The run.</param>
/// <param name="Partition">The source when it is closed, whose frontier rows and raw content are its own; null: what open sources share.</param>
public sealed record CrawlRunKey(Guid SourceId, string Classification, Guid RunId, Guid? Partition)
{
    /// <summary>Where the run's raw content and links are.</summary>
    public RawPlace Raw => new(Classification, Partition);

    /// <summary>The key of an address's frontier row and claim for this run (<see cref="FrontierKey"/>).</summary>
    public string KeyOf(string canonicalUrl) => FrontierKey.Of(Partition, canonicalUrl);

    /// <summary>
    /// Whether <paramref name="row"/> is in the part of the frontier the run fetches in. A source marked closed while a run of it was going
    /// has claims of that run in the shared part: nothing is fetched for them.
    /// </summary>
    public bool Owns(FrontierRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.Equals(KeyOf(row.Url), row.UrlHash, StringComparison.Ordinal);
    }
}

/// <summary>
/// A source's claim on a URL with the shared frontier row's facts (data-model §2.2; connectors design §6.1, §6.2): the
/// source, run, depth, leaf, removal check, path form and state are the claim's (<c>content."CrawlClaims"</c>), the URL,
/// host and the last response's facts the frontier's (<c>content."CrawlFrontier"</c>, one row per level and URL, and one more
/// for each closed source of the URL). Hashes are lower-case hex here; the Npgsql store maps them to the <c>bytea</c> columns.
/// </summary>
public sealed record FrontierRow
{
    public required string Classification { get; init; }

    public required Guid SourceId { get; init; }

    /// <summary>The row's key (hex, <see cref="FrontierKey"/>).</summary>
    public required string UrlHash { get; init; }

    /// <summary>The canonical URL (§3.1).</summary>
    public required string Url { get; init; }

    /// <summary>
    /// The URL as found: canonical but for the site profile's identity rule (<see cref="Urls.UrlCanonicalizer.PathForm"/>,
    /// §3.1 rule 10); null when it equals <see cref="Url"/> or is not known (a redirect target). The fetch requests it.
    /// </summary>
    public string? FetchUrl { get; init; }

    /// <summary>The URL a fetch requests: <see cref="FetchUrl"/>, else <see cref="Url"/>.</summary>
    public string RequestUrl => FetchUrl ?? Url;

    /// <summary>The URL's authority: host, with <c>:port</c> when not the default (the <c>CrawlHosts</c> key).</summary>
    public required string Host { get; init; }

    public FrontierState State { get; init; } = FrontierState.Pending;

    /// <summary>The run that last admitted the row; a row of this run is not admitted again (the page counter stays exact).</summary>
    public Guid? RunId { get; init; }

    public short Depth { get; init; }

    /// <summary>Off-site: fetched, its links never followed (§5.2).</summary>
    public bool Leaf { get; init; }

    public DateTimeOffset? LastFetchedAt { get; init; }

    public short? LastStatus { get; init; }

    public string? RedirectTo { get; init; }

    public string? ETag { get; init; }

    public string? LastModified { get; init; }

    /// <summary>The last response's content hash (hex): its outlinks blob serves a 304 (§5.4), and canonical folding compares it (§3.3).</summary>
    public string? ContentHash { get; init; }

    public DateTimeOffset? SitemapLastMod { get; init; }

    /// <summary>
    /// A removal check (§5.4): a URL that left the sitemap, admitted at depth 0 for one <c>HEAD</c> (then <c>GET</c> if
    /// refused) and not counted as a seed. Its links, when a <c>GET</c> follows, are admitted at depth 1.
    /// </summary>
    public bool RemovalCheck { get; init; }

    /// <summary>The source's last complete listing held the URL with a <c>lastmod</c> (<c>CrawlClaims.Listed</c>, §6.2 <i>Removal checks</i>).</summary>
    public bool Listed { get; init; }

    /// <summary>When the run claimed the URL: a response the frontier got since then serves the claim without a request (§6.2).</summary>
    public DateTimeOffset? ClaimedAt { get; init; }

    /// <summary>The run whose request got the frontier's last response.</summary>
    public Guid? LastRunId { get; init; }

    /// <summary>
    /// The content hash (hex) of the source's own live document for the URL (its redirect target's when it redirected); null
    /// when it has none. The frontier's facts are the URL's last response, which may be another source's.
    /// </summary>
    public string? SourceContentHash { get; init; }

    /// <summary>
    /// The frontier's last response is what the source's own document holds, so its validators, its fetch time and its
    /// content hash speak for the source too (conditional requests, <c>lastmod</c> skips, "changed").
    /// </summary>
    public bool FactsAreTheSources => ContentHash is not null && string.Equals(ContentHash, SourceContentHash, StringComparison.Ordinal);

    /// <summary>
    /// The frontier's last response was fetched for a source that is closed now, before it was marked, or for one that is gone: nothing of it is in
    /// this row, which reads as one without a response, and the claim is served by a request of its own (<see cref="ICrawlFrontierStore.GetAsync"/>).
    /// </summary>
    public bool AnsweredForClosed { get; init; }

    /// <summary>The frontier got a response since the run claimed the URL (another source's request, or this one's).</summary>
    public bool AnsweredSinceClaim => LastFetchedAt is { } fetched && ClaimedAt is { } claimed && fetched >= claimed;
}

/// <summary>
/// A URL to admit: canonical, in scope, below the depth limit, not a trap; <c>RemovalCheck</c> admits it for the removal
/// check (<see cref="FrontierRow.RemovalCheck"/>). <c>FetchUrl</c> is the URL's path form as found
/// (<see cref="FrontierRow.FetchUrl"/>), null when not known.
/// </summary>
public sealed record FrontierAdmission(string Url, string Host, short Depth, bool Leaf, DateTimeOffset? SitemapLastMod = null, bool RemovalCheck = false,
    string? FetchUrl = null)
{
    /// <summary>The length of <c>CrawlFrontier.FetchUrl</c> (data-model §2.2).</summary>
    public const int MaxFetchUrlLength = 2048;

    /// <summary>
    /// <c>CrawlFrontier.FetchUrl</c> as written: <see cref="FetchUrl"/>, null when it equals <see cref="Url"/> or is longer
    /// than the column (the row then fetches its identity).
    /// </summary>
    public string? StoredFetchUrl => FetchUrl is null || FetchUrl.Length > MaxFetchUrlLength || string.Equals(FetchUrl, Url, StringComparison.Ordinal) ? null : FetchUrl;

    /// <summary>One admission per identity, in the order of first appearance: the first with a stored path form, else the first.</summary>
    public static IReadOnlyList<FrontierAdmission> OnePerIdentity(IEnumerable<FrontierAdmission> urls)
    {
        ArgumentNullException.ThrowIfNull(urls);
        var index = new Dictionary<string, int>(StringComparer.Ordinal);
        var distinct = new List<FrontierAdmission>();
        foreach (var url in urls)
        {
            if (!index.TryGetValue(url.Url, out var at))
            {
                index[url.Url] = distinct.Count;
                distinct.Add(url);
            }
            else if (distinct[at].StoredFetchUrl is null && url.StoredFetchUrl is not null)
            {
                distinct[at] = url;
            }
        }

        return distinct;
    }
}

/// <param name="Admitted">The rows new to the run, now <c>pending</c>.</param>
/// <param name="LimitHit">A new URL was refused because the run reached <c>maxPages</c>.</param>
public sealed record AdmitResult(IReadOnlyList<FrontierRow> Admitted, bool LimitHit);

/// <summary>The facts of a response, written to the shared frontier row (<c>State = idle</c>) with the run that requested it.</summary>
public sealed record FrontierFacts(DateTimeOffset FetchedAt, short? LastStatus, string? ETag, string? LastModified, string? ContentHash, string? RedirectTo);

/// <summary>A host's open claims of a run: waiting and held by a <c>fetch</c> job.</summary>
public sealed record HostLoad(string Host, int Pending, int Released);

/// <summary>A run's open claims on one host (the releaser's view, connectors design §6.3): waiting and held by a <c>fetch</c> job.</summary>
public sealed record RunHostLoad(Guid RunId, string Host, int Pending, int Released);

/// <summary>
/// A URL the releaser released, every open claim of it with it: its <c>fetch</c> job's identity, the source and run of the claim
/// it serves first (lowest depth, then earliest <c>ClaimedAt</c>, §6.2 <i>The URL as found</i>).
/// </summary>
public sealed record ReleasedClaim(string Classification, Guid SourceId, Guid RunId, string UrlHash);

/// <summary>A released claim with no live <c>fetch</c> job (<see cref="ICrawlFrontierStore.OrphanedAsync"/>).</summary>
/// <param name="Claim">The released claim.</param>
/// <param name="Failed">The URL's fetch failed for good (its job ended <c>failed</c> or <c>dead</c>).</param>
/// <param name="GaveUp">The job that failed was itself one that gave the claims up (<c>FetchPayload.GiveUp</c>).</param>
public sealed record OrphanedClaim(ReleasedClaim Claim, bool Failed, bool GaveUp);

/// <summary>
/// The releaser's view: each run's open claims by host, each host's URLs released and not yet finished, and among those the
/// ones whose job is still queued (null: all of them). A running job has taken its slot already, so only the queued ones
/// come before a new job's.
/// </summary>
public sealed record ReleaserLoad(IReadOnlyList<RunHostLoad> Runs, IReadOnlyDictionary<string, int> ReleasedUrls,
    IReadOnlyDictionary<string, int>? QueuedUrls = null);

/// <summary>An open claim on a URL (<c>pending</c> or <c>released</c>): which source and run, and whether it is a removal check.</summary>
public sealed record OpenClaim(Guid SourceId, Guid RunId, bool RemovalCheck);

/// <summary>
/// What the document the frontier's last response produced says about it (<see cref="ICrawlFrontierStore.ResponseOfAsync"/>):
/// enough to serve another source's claim from the stored raw content without a request.
/// </summary>
public sealed record StoredResponse(string MediaType, int ContentHashVersion, string? CanonicalHint, string FetchMode)
{
    /// <summary>The settings (<c>jsonb</c>) of the source whose request got the response: how it was fetched.</summary>
    public string? SourceSettings { get; init; }
}

/// <summary>What <see cref="ICrawlFrontierStore.AcquireRequestAsync"/> found.</summary>
public enum RequestLeaseResult
{
    /// <summary>The claim's fetch holds the URL's request (<c>CrawlFrontier.State = released</c> until the lease ends).</summary>
    Acquired,

    /// <summary>The frontier got a response since the claim was admitted: serve the claim from it, without a request.</summary>
    Answered,

    /// <summary>Another claim's fetch holds the request: wait for its response.</summary>
    Busy,
}

/// <summary>
/// The shared frontier with each source's claims (connectors design §6.1, §6.2), released per source as in §6.0 until the
/// releaser : admission upserts the frontier row and the source's claim, <c>sync</c> releases a run's
/// <c>pending</c> claims per host in batches as <c>fetch</c> jobs, and one request at a time per URL (the request lease)
/// answers every claim on it. Every method is one statement or transaction.
/// </summary>
public interface ICrawlFrontierStore
{
    /// <summary>
    /// Upserts the URLs for the run: the frontier row is inserted when absent (its sitemap <c>lastmod</c> refreshed
    /// when given) and goes <c>pending</c> from <c>idle</c>; the source's claim not yet of this run becomes
    /// <c>pending</c> with the run, depth, leaf and removal-check flag, <c>Listed</c> when a sitemap <c>lastmod</c> is
    /// given (always cleared for a removal check: the URL left the source's sitemap), and the <c>FetchUrl</c> when
    /// given (the latest path form found wins, an admission without one keeps the stored one); a claim already of this
    /// run is left as it is (§6.2 step 1). Of several URLs with one identity in a call, the first with a path form is
    /// admitted (else the first). New rows are admitted in order while <c>CrawlRuns.Admitted</c> is below
    /// <c>MaxPages</c>, which counts them (depth 0 also counts <c>Seeds</c>, a removal check does not); the first
    /// refused one sets <c>LimitHit</c>.
    /// </summary>
    Task<AdmitResult> AdmitAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> urls, CancellationToken cancellationToken);

    /// <summary>
    /// The source's claim on the key with its frontier row; a last response that was fetched for another source which is closed now is left out
    /// (<see cref="FrontierRow.AnsweredForClosed"/>).
    /// </summary>
    Task<FrontierRow?> GetAsync(Guid sourceId, string classification, string urlHash, CancellationToken cancellationToken);

    /// <summary>
    /// An incremental run's listing (§5.4): the seeds that need no fetch are marked listed for the run (the claim's
    /// <c>RunId</c> set, its removal check cleared, <c>Listed</c> and the frontier's <c>SitemapLastMod</c> set when a
    /// <c>lastmod</c> is given, nothing admitted or counted) and their hashes returned. A seed needs no fetch when its claim
    /// is <c>idle</c>, the URL was fetched, and its sitemap <c>lastmod</c> is absent or not newer than
    /// <c>LastFetchedAt</c>; every other seed is left for <see cref="AdmitAsync"/>. A listed seed's path form refreshes
    /// <c>FetchUrl</c> as in <see cref="AdmitAsync"/>.
    /// </summary>
    Task<IReadOnlySet<string>> MarkListedAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> seeds, CancellationToken cancellationToken);

    /// <summary>
    /// After a complete listing: the source's <c>idle</c> claims not listed in this run that are <c>Listed</c>, i.e. the
    /// URLs that left the source's sitemap since it listed them (the removal check, §5.4, §6.2 <i>Removal checks</i>).
    /// </summary>
    Task<IReadOnlyList<FrontierRow>> LeftSitemapAsync(CrawlRunKey run, CancellationToken cancellationToken);

    /// <summary>Hosts with <c>pending</c> or <c>released</c> claims of the run.</summary>
    Task<IReadOnlyList<HostLoad>> HostLoadAsync(CrawlRunKey run, CancellationToken cancellationToken);

    /// <summary>
    /// Every run's open claims (<c>pending</c> or <c>released</c>) by host, of every level, and each host's released URLs; a run
    /// whose <c>Runs</c> row has ended is left out (connectors design §6.3).
    /// </summary>
    Task<ReleaserLoad> OpenLoadAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The released claims of running runs whose URL has no <c>fetch</c> job queued or running, by URL, lowest depth then
    /// earliest <c>ClaimedAt</c> first (connectors design §6.3). <see cref="OrphanedClaim.Failed"/>: a fetch job of the URL
    /// ended <c>failed</c> or <c>dead</c> for a run that holds a released claim of it now, so the claim's fetch failed for good; otherwise its job was
    /// lost (a tick cut short, a failed enqueue, a job cancelled by hand).
    /// </summary>
    Task<IReadOnlyList<OrphanedClaim>> OrphanedAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Releases up to <paramref name="max"/> URLs on the host with a <c>pending</c> claim of a run in <paramref name="eligible"/>, in
    /// the releaser's order (§6.3): a URL with a removal-check claim first, then one with a claim of a run in
    /// <paramref name="manual"/>, then by its claims' lowest depth, then their earliest <c>ClaimedAt</c>. Every pending claim of
    /// such a URL of a run in <paramref name="serve"/> is released with it: one request serves them all (§6.2 step 4).
    /// </summary>
    Task<IReadOnlyList<ReleasedClaim>> ReleaseHostAsync(string host, IReadOnlyList<Guid> eligible, IReadOnlyList<Guid> serve, IReadOnlySet<Guid> manual,
        int max, CancellationToken cancellationToken);

    /// <summary>
    /// The claim is done for the run (<c>idle</c>); a claim the source's next run has admitted since is left open, with
    /// the frontier row. With <paramref name="facts"/> (a request was made) the frontier row takes the response's facts
    /// with the run, and its request lease ends (<c>idle</c>); null keeps the last response's facts (an abandoned
    /// fetch, or a claim served without a request), and the frontier goes <c>idle</c> from <c>pending</c> when no other
    /// claim is open.
    /// </summary>
    Task CompleteAsync(CrawlRunKey run, string urlHash, FrontierFacts? facts, CancellationToken cancellationToken);

    /// <summary>
    /// A redirect target fetched for the run: the frontier row takes the response's facts (<c>idle</c>, unless a request on it
    /// is in flight) and the source's claim is upserted <c>idle</c> with the run, so a later link to it is not fetched again.
    /// </summary>
    Task RecordTargetAsync(CrawlRunKey run, FrontierAdmission target, FrontierFacts facts, CancellationToken cancellationToken);

    /// <summary>The open claims (<c>pending</c> or <c>released</c>) of every source on the URL (§6.2 <i>Removal checks</i>).</summary>
    Task<IReadOnlyList<OpenClaim>> OpenClaimsAsync(string classification, string urlHash, CancellationToken cancellationToken);

    /// <summary>
    /// Takes the URL's request for the run's claim (§6.2: one request for every source): <see cref="RequestLeaseResult.Acquired"/>
    /// when no other fetch holds it (or its lease ended) and the frontier got no response since the claim;
    /// <see cref="RequestLeaseResult.Answered"/> when it got one (unless <paramref name="evenIfAnswered"/>: the response
    /// could not serve the claim); <see cref="RequestLeaseResult.Busy"/> otherwise.
    /// </summary>
    Task<RequestLeaseResult> AcquireRequestAsync(CrawlRunKey run, string urlHash, TimeSpan lease, bool evenIfAnswered, CancellationToken cancellationToken);

    /// <summary>
    /// The live document of the run whose request got the frontier's last response (<see cref="FrontierRow.LastRunId"/>), for
    /// the URL's identity (its redirect target when it redirected) and that response's content hash; null when there is none, or when it is
    /// another source's that is closed.
    /// </summary>
    Task<StoredResponse?> ResponseOfAsync(FrontierRow row, CancellationToken cancellationToken);

    /// <summary>
    /// Ends the run's request lease without a response (a transient outcome): <c>pending</c> when a claim is still open, else
    /// <c>idle</c>. A lease another run holds (this one's expired and was taken over) is left alone.
    /// </summary>
    Task ReleaseRequestAsync(CrawlRunKey run, string urlHash, CancellationToken cancellationToken);
}

/// <summary>A host paused for the run (<c>CrawlRuns.PausedHosts</c> by host): how often, why last, until when.</summary>
public sealed record HostPause(int Count, string Reason, DateTimeOffset? Until);

/// <summary>A trap kind's count and one example URL (<c>CrawlRuns.TrapStats</c> by kind, shown in the crawl report).</summary>
public sealed record TrapStat(int Count, string Example);

/// <summary>A <c>content."CrawlRuns"</c> row (data-model §2.2): the run's limits and the facts its completeness is decided from.</summary>
public sealed record CrawlRunRecord
{
    public required Guid RunId { get; init; }

    public required string Classification { get; init; }

    public required Guid SourceId { get; init; }

    public int Admitted { get; init; }

    public required int MaxPages { get; init; }

    public required int MaxDepth { get; init; }

    public bool LimitHit { get; init; }

    public int Seeds { get; init; }

    public int SeedsFailed { get; init; }

    public IReadOnlyDictionary<string, HostPause> PausedHosts { get; init; } = new Dictionary<string, HostPause>(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, TrapStat> TrapStats { get; init; } = new Dictionary<string, TrapStat>(StringComparer.Ordinal);

    public bool Complete { get; init; }

    /// <summary>The run's fixed mode is incremental (<see cref="ICrawlRunStore.SetIncrementalAsync"/>).</summary>
    public bool Incremental { get; init; }

}

/// <summary><c>content."CrawlRuns"</c>; <c>PausedHosts</c> and <c>TrapStats</c> are <c>jsonb</c> objects of <see cref="HostPause"/> and <see cref="TrapStat"/>.</summary>
public interface ICrawlRunStore
{
    /// <summary>Inserts the run's row; an existing row (a resumed listing) is kept.</summary>
    Task StartAsync(CrawlRunRecord run, CancellationToken cancellationToken);

    Task<CrawlRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Counts a seed (a start URL, sitemap entry or a sitemap itself) that could not be resolved.</summary>
    Task SeedFailedAsync(Guid runId, CancellationToken cancellationToken);

    /// <summary>Records a pause of the host for the run and returns how many the run has seen for it.</summary>
    Task<int> PauseHostAsync(Guid runId, string host, string reason, DateTimeOffset? until, CancellationToken cancellationToken);

    /// <summary>Adds trap counts by kind, keeping the first example.</summary>
    Task RecordTrapsAsync(Guid runId, IReadOnlyDictionary<string, TrapStat> traps, CancellationToken cancellationToken);

    Task SetCompleteAsync(Guid runId, bool complete, CancellationToken cancellationToken);

    /// <summary>Records the run's fixed mode (<c>CrawlRuns.Incremental</c>), which later runs' incomplete-traversal count reads.</summary>
    Task SetIncrementalAsync(Guid runId, bool incremental, CancellationToken cancellationToken);
}
