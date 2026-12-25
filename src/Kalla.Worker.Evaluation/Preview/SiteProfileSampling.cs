using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.SiteProfiles;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Engine;
using Kalla.Worker.Processing.Html;

namespace Kalla.Worker.Preview;

/// <summary>
/// How long a sampling may take, from its creation: no further request is started once <paramref name="limit"/> has passed.
/// <paramref name="stop"/> also ends the step in progress, a wait for the host's slot among them; what was sampled until then
/// is kept.
/// </summary>
internal sealed class SamplingLimit(TimeProvider time, TimeSpan limit, CancellationToken stop = default)
{
    private readonly long _started = time.GetTimestamp();

    public CancellationToken Stop => stop;

    /// <summary>What is left; zero or less once the limit has passed.</summary>
    public TimeSpan Left => limit - time.GetElapsedTime(_started);

    public bool Reached => stop.IsCancellationRequested || time.GetElapsedTime(_started) > limit;
}

/// <summary>What sampling a host gave.</summary>
/// <param name="Pages">The HTML pages read, one per canonical final URL.</param>
/// <param name="Listed">URLs of the host its listing gave.</param>
/// <param name="Fetched">Listed URLs requested.</param>
/// <param name="ListingFailure">The first <c>robots.*</c> or <c>sitemap.*</c> failure of the listing, if any.</param>
/// <param name="Learned">The profile derived from the pages; null under <see cref="SiteProfileLearner.MinPages"/> pages.</param>
internal sealed record SiteProfileSampled(IReadOnlyList<SiteProfileSampleInput> Pages, int Listed, int Fetched, string? ListingFailure, LearnedSiteProfile? Learned);

/// <summary>
/// Samples a host and derives its site profile (connectors design §5.6 <i>Learning</i>), storing nothing: one implementation
/// for the <c>site-profile</c> job (<see cref="SiteProfileLearning"/>) and the source preview
/// (<see cref="PreviewProfileLearning"/>). The host's listing (the URL, the given sitemaps, the origin's robots.txt
/// <c>Sitemap:</c> lines, <c>/sitemap.xml</c> and <c>/sitemap_index.xml</c>, as a crawl lists them) is spread over its path
/// sections (<see cref="SiteProfileLearner.Spread{T}"/>); up to <see cref="SiteProfileLearner.MaxFetches"/> pages are fetched,
/// one at a time and each after its slot in the host budget (<c>CrawlHosts</c>, §6.3), until
/// <see cref="SiteProfileLearner.TargetPages"/> are HTML. The preset's identity rule is verified on id-only URLs (at least two
/// answered, all with the full URL's output hash), and two sampled pages are fetched again for their noise parameters.
/// For a closed source only pages that the source itself takes in are asked for: what its admin left out, such as personal pages, is
/// left out of the sample, whose addresses are kept with the version.
/// </summary>
internal sealed partial class SiteProfileSampling(
    HttpFetcher fetcher,
    PageFetcher pages,
    RobotsCache robots,
    IBlobStore blobs,
    HostBudget budget,
    SiteProfileLearner learner,
    TimeProvider time,
    ILogger<SiteProfileSampling> logger)
{
    /// <summary>The listing reads at most this many sitemap URLs of the host.</summary>
    public const int ListingCap = 5000;

    private const int IdentityTries = 10;
    private const int NoiseRefetches = 2;

    /// <summary>
    /// Samples <paramref name="host"/> from <paramref name="url"/>, a page of it, and <paramref name="sitemaps"/> within
    /// <paramref name="limit"/>. <paramref name="jobId"/> is the preview job the listing runs as, <paramref name="source"/> the source it is for,
    /// null for nobody's.
    /// </summary>
    public async Task<SiteProfileSampled> RunAsync(Guid jobId, SourceContext? source, string level, string host, string url, IReadOnlyList<string> sitemaps, SamplingLimit limit,
        CancellationToken cancellationToken)
    {
        var crawl = source is { Closed: true, Type: SourceTypes.Crawl }
            ? await Connector(level, jobId).SourceAsync(source.SourceId, level, source.Settings, cancellationToken)
            : null;
        var run = new Run(host, source?.Asker ?? Asker.NoSource, crawl);
        await UntilAsync(limit, token => ListAsync(run, jobId, level, url, sitemaps, token), cancellationToken);
        await UntilAsync(limit, token => FetchSampleAsync(run, limit, token), cancellationToken);
        if (run.Pages.Count < SiteProfileLearner.MinPages)
        {
            return new SiteProfileSampled(run.Pages, run.Listed.Count, run.Fetched, run.ListingFailure, null);
        }

        var learned = learner.Learn(host, run.Pages, run.Listed.Count);
        await UntilAsync(limit, async token => learned = await VerifyIdentityAsync(run, learned, limit, token), cancellationToken);
        await UntilAsync(limit, async token => learned = await NoiseAsync(run, learned, limit, token), cancellationToken);
        return new SiteProfileSampled(run.Pages, run.Listed.Count, run.Fetched, run.ListingFailure, learned);
    }

    /// <summary>Runs <paramref name="step"/> until the limit's <see cref="SamplingLimit.Stop"/>, which ends it without an error.</summary>
    private static async Task UntilAsync(SamplingLimit limit, Func<CancellationToken, Task> step, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Stop);
        try
        {
            await step(linked.Token);
        }
        catch (OperationCanceledException) when (limit.Stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // What the step gathered until now stays in the run.
        }
    }

    private async Task FetchSampleAsync(Run run, SamplingLimit limit, CancellationToken cancellationToken)
    {
        var sampled = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (url, lastmod) in SiteProfileLearner.Spread(run.Listed, l => l.Url, SiteProfileLearner.MaxFetches))
        {
            if (run.Pages.Count >= SiteProfileLearner.TargetPages || limit.Reached)
            {
                break;
            }

            run.Fetched++;
            // Listed URLs that redirect to one page (a login, a moved section) are one page of the sample.
            if (await FetchHtmlAsync(run, url, cancellationToken) is { } page && sampled.Add(page.Identity))
            {
                run.Pages.Add(new SiteProfileSampleInput(page.Url, SiteProfileLearner.Section(url), page.Html, lastmod));
            }
        }
    }

    /// <summary>The host's seeds as a crawl of the URL would list them: the URL first, then the sitemaps' URLs on the host.</summary>
    private async Task ListAsync(Run run, Guid jobId, string level, string url, IReadOnlyList<string> sitemaps, CancellationToken cancellationToken)
    {
        var settings = ContractJson.ToElement(new CrawlSettings { StartUrls = [url], Sitemaps = sitemaps, MaxPages = ListingCap, Exclude = [] });
        await foreach (var item in Connector(level, jobId).ListAsync(new ListingContext(jobId, run.For, level, jobId, settings), new CrawlCheckpoint(), cancellationToken))
        {
            switch (item)
            {
                case ListingEvent<CrawlCheckpoint>.Item { Work: { Url: { } listed } work } when run.Takes(listed):
                    run.Listed.Add((listed, work.Hints.SitemapLastMod));
                    break;
                case ListingEvent<CrawlCheckpoint>.Failure { Reason: var reason } when reason == CrawlConnector.RobotsUnreachable
                    || reason.StartsWith(CrawlConnector.SitemapReasonPrefix, StringComparison.Ordinal):
                    run.ListingFailure ??= reason;
                    break;
            }
        }
    }

    /// <summary>
    /// One GET after the host's slot; the final URL, its canonical form and the body when the answer is HTML and no sign-in page, else null. A
    /// redirect is followed only while it stays on the sampled host, on any scheme and port (<see cref="SiteProfileHost"/>):
    /// another host's page, <c>www.</c> and the bare domain among them, has a profile of its own and is not requested.
    /// </summary>
    private async Task<(Uri Url, string Identity, byte[] Html)?> FetchHtmlAsync(Run run, Uri url, CancellationToken cancellationToken)
    {
        if (!run.Takes(url))
        {
            return null;
        }

        var (lease, _) = await PreviewHosts.SlotAsync(budget, url.Authority, time, cancellationToken);
        if (lease is null)
        {
            return null;
        }

        HttpFetchResult result;
        using (lease)
        {
            var fetchStarted = time.GetTimestamp();
            result = await fetcher.FetchAsync(new HttpFetchRequest(url, run.For, EgressPurpose.Preview, null, MediaTypes.DocumentFormats, new CanonicalizerOptions(), robots.For(run.For),
                    InScope: run.Takes),
                cancellationToken);
            var outcome = result is HttpFetchResult.Ok ? null : FetchOutcomes.From(result);
            await lease.CompleteAsync(outcome is null
                ? new HostResponse(HostResponseKind.Success, time.GetElapsedTime(fetchStarted))
                : PreviewHosts.Response(outcome, time.GetElapsedTime(fetchStarted)), cancellationToken);
        }

        if (result is not HttpFetchResult.Ok ok)
        {
            LogNotFetched(logger, url, FetchOutcomes.From(result).ToString());
            return null;
        }

        await using (ok.Body)
        {
            if (!MediaTypes.IsHtml(ok.Body.MediaType))
            {
                return null;
            }

            await using var stream = ok.Body.OpenRead();
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            // A sign-in page says nothing of how the site's pages are built.
            return await SignInPage.KindAsync(ok, null, cancellationToken) == PageKind.SignIn ? null : (ok.FinalUrl, ok.FinalIdentity, buffer.ToArray());
        }
    }

    /// <summary>
    /// The preset's identity rule kept, verified, only when at least two id-only URLs of sampled pages answered HTML and every
    /// one extracted to its full URL's output hash (connectors design §5.6 <c>identityRule</c>); otherwise no rule.
    /// </summary>
    private async Task<LearnedSiteProfile> VerifyIdentityAsync(Run run, LearnedSiteProfile learned, SamplingLimit limit, CancellationToken cancellationToken)
    {
        if (learned.IdentityCandidate is not { } rule)
        {
            return learned;
        }

        var (answered, matched, tries) = (0, 0, 0);
        foreach (var page in run.Pages)
        {
            if (answered >= SiteProfileLearner.IdentityChecks || tries >= IdentityTries || limit.Reached)
            {
                break;
            }

            if (SiteProfileLearner.IdOnlyPath(rule, page.Url.AbsolutePath) is not { } path)
            {
                continue;
            }

            tries++;
            if (await FetchHtmlAsync(run, new UriBuilder(page.Url) { Path = path, Query = string.Empty }.Uri, cancellationToken) is { } idOnly)
            {
                answered++;
                matched += learner.SameOutput(run.Host, page.Html, idOnly.Html, learned.Profile) ? 1 : 0;
            }
        }

        var verified = answered >= SiteProfileLearner.MinIdentityAnswers && matched == answered;
        return learned with
        {
            Profile = learned.Profile with { IdentityRule = verified ? rule with { Verified = true } : null },
            Sample = learned.Sample with { Identity = new SiteProfileIdentityCheck { Answered = answered, Matched = matched } },
        };
    }

    /// <summary>The preset's parameters plus those whose values differ between two fetches of the first sampled pages.</summary>
    private async Task<LearnedSiteProfile> NoiseAsync(Run run, LearnedSiteProfile learned, SamplingLimit limit, CancellationToken cancellationToken)
    {
        var noisy = new SortedSet<string>(learned.Profile.IgnoreQueryParams, StringComparer.Ordinal);
        foreach (var page in run.Pages.Take(NoiseRefetches))
        {
            if (limit.Reached)
            {
                break;
            }

            if (await FetchHtmlAsync(run, page.Url, cancellationToken) is { } again)
            {
                noisy.UnionWith(SiteProfileLearner.NoisyParameters(page.Url, page.Html, again.Html));
            }
        }

        return learned with { Profile = learned.Profile with { IgnoreQueryParams = [.. noisy.Take(50)] } };
    }

    private CrawlConnector Connector(string level, Guid jobId) => new(fetcher, pages, robots, new PreviewBlobs(blobs.ForLevel(level), jobId), time);

    /// <summary>The sampling so far.</summary>
    private sealed class Run(string host, Asker asker, CrawlSource? closed)
    {
        public string Host => host;

        /// <summary>Whether the address may be sampled: on the host, and for a closed source one of its own pages.</summary>
        public bool Takes(Uri url) => SiteProfileHost.Of(url) == host && closed?.Admits(url) != false;

        public Asker For => asker;

        public List<(Uri Url, DateTimeOffset? LastMod)> Listed { get; } = [];

        public List<SiteProfileSampleInput> Pages { get; } = [];

        public int Fetched { get; set; }

        public string? ListingFailure { get; set; }
    }

    [LoggerMessage(LogLevel.Debug, "Site-profile learning: {Url} not sampled ({Outcome})")]
    private static partial void LogNotFetched(ILogger logger, Uri url, string outcome);
}
