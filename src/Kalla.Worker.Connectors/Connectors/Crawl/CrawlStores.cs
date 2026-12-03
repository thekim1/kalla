namespace Kalla.Worker.Connectors.Crawl;

/// <summary>
/// <c>CrawlFrontier.State</c> and <c>CrawlClaims.State</c> (connectors design §6.1, §6.2). On the frontier: <c>pending</c> a
/// request is needed, <c>released</c> a <c>fetch</c> job holds the request, <c>idle</c> nothing to do. On a claim:
/// <c>pending</c> waiting in its run, <c>released</c> a <c>fetch</c> job of the source holds it, <c>idle</c> served for the run.
/// </summary>
public enum FrontierState
{
    Idle,
    Pending,
    Released,
}

/// <summary>One crawl run of one source: the key of its claims (§6.2) and its <c>CrawlRuns</c> row.</summary>
/// <param name="SourceId">The source.</param>
/// <param name="Classification">The source's level, the frontier's partition.</param>
/// <param name="RunId">The run.</param>
public sealed record CrawlRunKey(Guid SourceId, string Classification, Guid RunId)
{
    /// <summary>
    /// The run's freshness window (<c>Settings.Crawl.FreshnessHours</c>, §6.2): a claim whose URL was fetched within it is served
    /// from the frontier's last response without a request. Zero for manual and revalidating runs.
    /// </summary>
    public TimeSpan Freshness { get; init; }
}

/// <summary>
/// One source's claim on a URL (<c>content."CrawlClaims"</c>) with the URL's shared frontier row (<c>content."CrawlFrontier"</c>,
/// keyed (<c>Classification</c>, <c>UrlHash</c>): the last response's facts; data-model §2.2, connectors design §6.1, §6.2).
/// Hashes are lower-case hex here; the Npgsql store maps them to the <c>bytea</c> columns.
/// </summary>
public sealed record FrontierRow
{
    public required string Classification { get; init; }

    /// <summary>The claim's source.</summary>
    public required Guid SourceId { get; init; }

    /// <summary>SHA-256 (hex) of <see cref="Url"/>.</summary>
    public required string UrlHash { get; init; }

    /// <summary>The canonical URL (§3.1).</summary>
    public required string Url { get; init; }

    /// <summary>
    /// The URL as this source found it: canonical but for the site profile's identity rule
    /// (<see cref="Urls.UrlCanonicalizer.PathForm"/>, §3.1 rule 10); null when it equals <see cref="Url"/> or is not known (a
    /// redirect target). The claim's (§6.2, <i>The URL as found</i>).
    /// </summary>
    public string? FetchUrl { get; init; }

    /// <summary>The URL a fetch for this claim requests: <see cref="FetchUrl"/>, else <see cref="Url"/>.</summary>
    public string RequestUrl => FetchUrl ?? Url;

    /// <summary>The URL's authority: host, with <c>:port</c> when not the default (the <c>CrawlHosts</c> key).</summary>
    public required string Host { get; init; }

    /// <summary>The claim's state in its run.</summary>
    public FrontierState State { get; init; } = FrontierState.Pending;

    /// <summary>The URL's request (<c>CrawlFrontier.State</c>), shared by every claim.</summary>
    public FrontierState Request { get; init; } = FrontierState.Pending;

    /// <summary>The run that last claimed the URL for the source; a claim of this run is not admitted again (the page counter stays exact).</summary>
    public Guid? RunId { get; init; }

    public short Depth { get; init; }

    /// <summary>Off-site: fetched, its links never followed (§5.2).</summary>
    public bool Leaf { get; init; }

    /// <summary>The source's last complete listing held the URL with a <c>lastmod</c> (§6.2, <i>Removal checks</i>).</summary>
    public bool Listed { get; init; }

    /// <summary>When the run claimed it: a response at or after it (or within the run's freshness window) serves it (§6.2).</summary>
    public DateTimeOffset? ClaimedAt { get; init; }

    public DateTimeOffset? LastFetchedAt { get; init; }

    public short? LastStatus { get; init; }

    public string? RedirectTo { get; init; }

    public string? ETag { get; init; }

    public string? LastModified { get; init; }

    /// <summary>The last response's content hash (hex): its outlinks blob serves a 304 (§5.4), and canonical folding compares it (§3.3).</summary>
    public string? ContentHash { get; init; }

    public DateTimeOffset? SitemapLastMod { get; init; }

    /// <summary>
    /// A removal check (§5.4, §6.2): a URL that left the source's sitemap, admitted at depth 0 for one <c>HEAD</c> (then
    /// <c>GET</c> if refused) and not counted as a seed. Its links, when a <c>GET</c> follows, are admitted at depth 1.
    /// </summary>
    public bool RemovalCheck { get; init; }

    /// <summary>
    /// The frontier's last response can serve the claim without a request (§6.2): it came at or after the claim, or within the
    /// run's freshness window, and it was a 200 or 304 with content, or a 404 or 410, without a redirect. The store's release
    /// statement decides by the same rule (<see cref="ICrawlFrontierStore.ReleaseAsync"/>).
    /// </summary>
    public bool ServableBy(TimeSpan freshness) =>
        LastFetchedAt is { } fetched && ClaimedAt is { } claimed && fetched >= claimed - freshness && RedirectTo is null
        && (LastStatus is 404 or 410 || (LastStatus is 200 or 304 && ContentHash is not null));
}

/// <summary>
/// A URL to admit: canonical, in scope, below the depth limit, not a trap; <c>RemovalCheck</c> admits it for the removal
/// check (<see cref="FrontierRow.RemovalCheck"/>). <c>FetchUrl</c> is the URL's path form as found
/// (<see cref="FrontierRow.FetchUrl"/>), null when not known.
/// </summary>
public sealed record FrontierAdmission(string Url, string Host, short Depth, bool Leaf, DateTimeOffset? SitemapLastMod = null, bool RemovalCheck = false,
    string? FetchUrl = null)
{
    /// <summary>The length of <c>CrawlClaims.FetchUrl</c> (data-model §2.2).</summary>
    public const int MaxFetchUrlLength = 2048;

    public string UrlHash => Convert.ToHexStringLower(Urls.UrlCanonicalizer.IdentityHash(Url));

    /// <summary>
    /// <c>CrawlClaims.FetchUrl</c> as written: <see cref="FetchUrl"/>, null when it equals <see cref="Url"/> or is longer
    /// than the column (the claim then fetches its identity).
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
            if (!index.TryGetValue(url.UrlHash, out var at))
            {
                index[url.UrlHash] = distinct.Count;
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

/// <param name="Admitted">The claims new to the run, now <c>pending</c>.</param>
/// <param name="LimitHit">A new URL was refused because the run reached <c>maxPages</c>.</param>
public sealed record AdmitResult(IReadOnlyList<FrontierRow> Admitted, bool LimitHit);

/// <summary>The facts of a response, written to the frontier row with <c>State = idle</c>.</summary>
public sealed record FrontierFacts(DateTimeOffset FetchedAt, short? LastStatus, string? ETag, string? LastModified, string? ContentHash, string? RedirectTo);

/// <summary>A host's open claims of a run: waiting, and held by a <c>fetch</c> job of the source.</summary>
public sealed record HostLoad(string Host, int Pending, int Released);

/// <summary>An open claim on a URL (not yet served, its run <c>running</c>): what one request serves (§6.2).</summary>
public sealed record OpenClaim(Guid SourceId, Guid RunId, short Depth, bool RemovalCheck, string? FetchUrl, DateTimeOffset ClaimedAt, FrontierState State);

/// <summary>
/// The shared frontier and its claims (connectors design §6.1, §6.2): admission is the claims upsert, which returns only the
/// claims new to the run; a URL's request serves every open claim on it, the others from the frontier's last response. Until
/// the releaser (A-51) each run releases its own claims per host in batches (§6.0's top-up). Every method is one statement
/// or transaction.
/// </summary>
public interface ICrawlFrontierStore
{
    /// <summary>
    /// Upserts the run's claims: a claim not yet of this run becomes <c>pending</c> with the run, depth, leaf and removal-check
    /// flag (and <c>FetchUrl</c> when given: the latest path form found wins, an admission without one keeps the stored one;
    /// a seed with a sitemap <c>lastmod</c> sets <c>Listed</c>, a removal check clears it); a claim already of this run is left
    /// as it is. The URL's frontier row is inserted <c>pending</c>, or an <c>idle</c> one goes back to <c>pending</c> unless it
    /// was fetched within the run's freshness window (<see cref="CrawlRunKey.Freshness"/>); the sitemap <c>lastmod</c>, when
    /// given, is stored on it (a removal check clears it). Of several URLs with one identity in a call, the first with a path
    /// form is admitted (else the first). New claims are admitted in order while <c>CrawlRuns.Admitted</c> is below
    /// <c>MaxPages</c>, which counts them (depth 0 also counts <c>Seeds</c>, a removal check does not); the first refused
    /// one sets <c>LimitHit</c>.
    /// </summary>
    Task<AdmitResult> AdmitAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> urls, CancellationToken cancellationToken);

    /// <summary>The source's claim on the URL with the URL's frontier row; null when the source has no claim.</summary>
    Task<FrontierRow?> GetAsync(Guid sourceId, string classification, string urlHash, CancellationToken cancellationToken);

    /// <summary>
    /// An incremental run's listing (§5.4): the seeds that need no fetch are marked listed for the run (the claim's
    /// <c>RunId</c> set, <c>Listed</c> set when a <c>lastmod</c> is given and its removal check cleared, the frontier's
    /// <c>SitemapLastMod</c> updated, nothing admitted or counted) and their hashes returned. A seed needs no fetch when its
    /// claim is <c>idle</c>, its URL was fetched, and its sitemap <c>lastmod</c> is absent or not newer than
    /// <c>LastFetchedAt</c>; every other seed is left for <see cref="AdmitAsync"/>. A listed seed's path form refreshes
    /// <c>FetchUrl</c> as in <see cref="AdmitAsync"/>.
    /// </summary>
    Task<IReadOnlySet<string>> MarkListedAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> seeds, CancellationToken cancellationToken);

    /// <summary>
    /// After a complete listing: the source's <c>idle</c> claims not listed in this run that have <c>Listed</c>, i.e. the URLs
    /// that left the source's sitemap since they were listed (the removal check, §5.4, §6.2).
    /// </summary>
    Task<IReadOnlyList<FrontierRow>> LeftSitemapAsync(CrawlRunKey run, CancellationToken cancellationToken);

    /// <summary>Hosts with <c>pending</c> or <c>released</c> claims of the run.</summary>
    Task<IReadOnlyList<HostLoad>> HostLoadAsync(CrawlRunKey run, CancellationToken cancellationToken);

    /// <summary>
    /// Marks up to <paramref name="max"/> <c>pending</c> claims of the run on the host <c>released</c>, removal checks first,
    /// then lowest depth (BFS), and returns them: a claim the frontier's last response can serve
    /// (<see cref="FrontierRow.ServableBy"/>) leaves the URL's request alone; any other takes the request (the frontier row
    /// <c>pending</c> or <c>idle</c>, or <c>released</c> with no live claim holding it, goes <c>released</c>). A claim whose
    /// URL's request another run's job holds waits for its response.
    /// </summary>
    Task<IReadOnlyList<FrontierRow>> ReleaseAsync(CrawlRunKey run, string host, int max, CancellationToken cancellationToken);

    /// <summary>
    /// The claim's job takes the URL's request: the frontier row goes <c>released</c> when it is <c>pending</c> or <c>idle</c>,
    /// or <c>released</c> with no other live claim holding it, and the claim <c>released</c>. False: another run's job holds it.
    /// </summary>
    Task<bool> TryTakeRequestAsync(CrawlRunKey run, string urlHash, CancellationToken cancellationToken);

    /// <summary>The URL's open claims (not <c>idle</c>, of <c>running</c> runs), lowest depth then earliest claim first.</summary>
    Task<IReadOnlyList<OpenClaim>> OpenClaimsAsync(string classification, string urlHash, CancellationToken cancellationToken);

    /// <summary>
    /// The claim is done for the run (<c>idle</c>) and so is the URL's request: <paramref name="facts"/> are written to the
    /// frontier row; null (no request was made: an abandoned fetch, a host not reached) keeps the last response's facts.
    /// </summary>
    Task CompleteAsync(CrawlRunKey run, string urlHash, FrontierFacts? facts, CancellationToken cancellationToken);

    /// <summary>
    /// A redirect target fetched for the run: its frontier row gets the response's facts (inserted <c>idle</c>), and the
    /// source's claim on it is upserted <c>idle</c> with the run (with the removal-check flag of the claim that redirected),
    /// so a later link to it is not fetched again.
    /// </summary>
    Task RecordTargetAsync(CrawlRunKey run, FrontierAdmission target, FrontierFacts facts, CancellationToken cancellationToken);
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

    public CrawlRunKey Key => new(SourceId, Classification, RunId);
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
