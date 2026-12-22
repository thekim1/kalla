using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.SiteProfiles;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Commands;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Html;
using AppliedSiteProfile = Kalla.Worker.Commands.AppliedSiteProfile;

namespace Kalla.Worker.Preview;

/// <summary>
/// <c>preview</c> <c>site-profile</c> (connectors design §5.6 <i>Learning</i>; admin design §4.7): learns the profile of a
/// (level, host) without one and applies it (<see cref="LearnedSiteProfiles"/>). The host's listing (the URL, the payload's
/// sitemaps, the origin's robots.txt <c>Sitemap:</c> lines, <c>/sitemap.xml</c> and <c>/sitemap_index.xml</c>, as a crawl
/// lists them) is spread over its path sections (<see cref="SiteProfileLearner.Spread{T}"/>); up to
/// <see cref="SiteProfileLearner.MaxFetches"/> pages are fetched, each after its slot in the host budget
/// (<c>CrawlHosts</c>, §6.3), until <see cref="SiteProfileLearner.TargetPages"/> are HTML. The preset's identity rule is
/// verified on id-only URLs (at least two answered, all with the full URL's output hash), and two sampled pages are fetched
/// again for their noise parameters. A host that already has a profile is reported as it is (outcome <c>exists</c>), unless
/// the payload asks for a <b>re-learning</b> (§5.6 <i>Re-learning</i>, set off by a run report's quality drop): then, once the
/// host is due (<c>NextLearnAfter</c>), the host is sampled the same way, the new version is checked against the applied one
/// on the sample (<see cref="SiteProfileLearner.Check"/>) and stored applied or proposed (<see cref="LearnedSiteProfiles.RelearnAsync"/>);
/// before then nothing runs (outcome <c>notDue</c>). What the sample cannot tell is kept from the applied version first
/// (<see cref="SiteProfileLearner.KeepFrom"/>). A sample under <see cref="SiteProfileLearner.MinPages"/> HTML pages fails the
/// learning (<see cref="NoSample"/>, <see cref="SmallSample"/>): the host stays on its preset or applied version and waits a week
/// (<see cref="LearnedSiteProfiles.FailedAsync"/>), as after a job whose last attempt threw. Fetching stops <see cref="Margin"/> before the preview deadline.
/// </summary>
internal sealed partial class SiteProfileLearning(
    HttpFetcher fetcher,
    PageFetcher pages,
    RobotsCache robots,
    IBlobStore blobs,
    HostBudget budget,
    SiteProfileLearner learner,
    LearnedSiteProfiles store,
    TimeProvider time,
    ILogger<SiteProfileLearning> logger)
{
    public const string NoSample = "site_profile.no_sample";
    public const string SmallSample = "site_profile.small_sample";

    /// <summary>The listing reads at most this many sitemap URLs of the host.</summary>
    public const int ListingCap = 5000;

    /// <summary>Fetching stops this long before the preview deadline, leaving time to derive and apply.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(15);

    private const int IdentityTries = 10;
    private const int NoiseRefetches = 2;

    public async Task<JobResult> RunAsync(LeasedJob job, SiteProfileLearnPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(payload);
        if (!Uri.TryCreate(payload.Url, UriKind.Absolute, out var start) || SiteProfileHost.Of(start) is not { } host)
        {
            return new JobResult.FatalError(PreviewJobHandler.InvalidPayload);
        }

        var level = job.Classification;
        var applied = payload.Relearn ? await store.AppliedAsync(level, host, cancellationToken) : null;
        if (applied is { Due: false })
        {
            LogNotDue(logger, job.Id, host);
            return new JobResult.Success(ContractJson.Serialize(new SiteProfileLearnResult
            {
                Host = host, Outcome = SiteProfileLearnOutcome.NotDue, SiteProfileId = applied.SiteProfileId, VersionId = applied.VersionId, Version = applied.Number,
            }));
        }

        if (applied is null && await store.ExistingAsync(level, host, cancellationToken) is { } existing)
        {
            LogExists(logger, job.Id, host);
            return new JobResult.Success(ContractJson.Serialize(existing));
        }

        var relearnedForRunId = applied is null ? null : payload.RunId;
        try
        {
            return await LearnAsync(job, level, host, payload, applied, relearnedForRunId, cancellationToken);
        }
        catch (Exception) when (job.Attempts >= job.MaxAttempts && !cancellationToken.IsCancellationRequested)
        {
            // The job dies with this attempt: the host waits a week like one that could not be sampled, not until its next sync.
            try
            {
                await store.FailedAsync(job, level, host, applied, relearnedForRunId, cancellationToken);
            }
#pragma warning disable CA1031 // The write is beside the failure: whatever stops it, the job's own exception is the one to report.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                LogNotDeferred(logger, ex, job.Id, host);
            }

            throw;
        }
    }

    private async Task<JobResult> LearnAsync(LeasedJob job, string level, string host, SiteProfileLearnPayload payload, AppliedSiteProfile? applied,
        Guid? relearnedForRunId, CancellationToken cancellationToken)
    {
        var started = time.GetTimestamp();
        var listed = await ListAsync(job.Id, level, host, payload, cancellationToken);
        var sample = new List<SiteProfileSampleInput>();
        var sampled = new HashSet<string>(StringComparer.Ordinal);
        var fetched = 0;
        foreach (var (url, lastmod) in SiteProfileLearner.Spread(listed, l => l.Url, SiteProfileLearner.MaxFetches))
        {
            if (sample.Count >= SiteProfileLearner.TargetPages || time.GetElapsedTime(started) > StagePreview.Deadline - Margin)
            {
                break;
            }

            fetched++;
            // Listed URLs that redirect to one page (a login, a moved section) are one page of the sample.
            if (await FetchHtmlAsync(host, url, cancellationToken) is { } page && sampled.Add(page.Identity))
            {
                sample.Add(new SiteProfileSampleInput(page.Url, SiteProfileLearner.Section(url), page.Html, lastmod));
            }
        }

        if (sample.Count < SiteProfileLearner.MinPages)
        {
            LogTooSmall(logger, job.Id, host, sample.Count, SiteProfileLearner.MinPages, listed.Count, fetched);
            // At most weekly per host, also when the host could not be sampled.
            await store.FailedAsync(job, level, host, applied, relearnedForRunId, cancellationToken);
            return new JobResult.FatalError(sample.Count == 0 ? NoSample : SmallSample);
        }

        var learned = learner.Learn(host, sample, listed.Count);
        learned = await VerifyIdentityAsync(host, learned, sample, started, cancellationToken);
        learned = await NoiseAsync(host, learned, sample, started, cancellationToken);
        LogLearned(logger, job.Id, host, sample.Count, fetched, learned.PresetId ?? "none", learned.Sample.FellToBody);
        if (applied is not null)
        {
            learned = SiteProfileLearner.KeepFrom(applied.Profile, learned);
            var check = learner.Check(host, sample, applied.Profile, applied.Number, learned.Profile);
            LogChecked(logger, job.Id, host, applied.Number, check.Passed, check.LargestLoss, check.EmptyPages, check.BoilerplateBefore, check.BoilerplateAfter);
            return await store.RelearnAsync(job, level, host, learned with { Sample = learned.Sample with { Check = check } }, relearnedForRunId, cancellationToken);
        }

        return await store.ApplyNewAsync(job, level, host, learned, payload.RunId, cancellationToken);
    }

    /// <summary>The host's seeds as a crawl of the URL would list them: the URL first, then the sitemaps' URLs on the host.</summary>
    private async Task<List<(Uri Url, DateTimeOffset? LastMod)>> ListAsync(Guid jobId, string level, string host, SiteProfileLearnPayload payload,
        CancellationToken cancellationToken)
    {
        var connector = new CrawlConnector(fetcher, pages, robots, new PreviewBlobs(blobs.ForLevel(level), jobId), time);
        var settings = ContractJson.ToElement(new CrawlSettings { StartUrls = [payload.Url], Sitemaps = payload.Sitemaps, MaxPages = ListingCap, Exclude = [] });
        var listed = new List<(Uri, DateTimeOffset?)>();
        await foreach (var item in connector.ListAsync(new ListingContext(jobId, level, jobId, settings), new CrawlCheckpoint(), cancellationToken))
        {
            if (item is ListingEvent<CrawlCheckpoint>.Item { Work: { Url: { } url } work } && SiteProfileHost.Of(url) == host)
            {
                listed.Add((url, work.Hints.SitemapLastMod));
            }
        }

        return listed;
    }

    /// <summary>
    /// One GET after the host's slot; the final URL, its canonical form and the body when the answer is HTML, else null. A
    /// redirect is followed only while it stays on <paramref name="host"/>, on any scheme and port (<see cref="SiteProfileHost"/>):
    /// another host's page, <c>www.</c> and the bare domain among them, has a profile of its own and is not requested.
    /// </summary>
    private async Task<(Uri Url, string Identity, byte[] Html)?> FetchHtmlAsync(string host, Uri url, CancellationToken cancellationToken)
    {
        var (lease, _) = await PreviewHosts.SlotAsync(budget, url.Authority, time, cancellationToken);
        if (lease is null)
        {
            return null;
        }

        HttpFetchResult result;
        using (lease)
        {
            var fetchStarted = time.GetTimestamp();
            result = await fetcher.FetchAsync(new HttpFetchRequest(url, EgressPurpose.Preview, null, MediaTypes.DocumentFormats, new CanonicalizerOptions(), robots.CheckAsync,
                    InScope: target => SiteProfileHost.Of(target) == host),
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
            return (ok.FinalUrl, ok.FinalIdentity, buffer.ToArray());
        }
    }

    /// <summary>
    /// The preset's identity rule kept, verified, only when at least two id-only URLs of sampled pages answered HTML and every
    /// one extracted to its full URL's output hash (connectors design §5.6 <c>identityRule</c>); otherwise no rule.
    /// </summary>
    private async Task<LearnedSiteProfile> VerifyIdentityAsync(string host, LearnedSiteProfile learned, List<SiteProfileSampleInput> sample, long started,
        CancellationToken cancellationToken)
    {
        if (learned.IdentityCandidate is not { } rule)
        {
            return learned;
        }

        var (answered, matched, tries) = (0, 0, 0);
        foreach (var page in sample)
        {
            if (answered >= SiteProfileLearner.IdentityChecks || tries >= IdentityTries || time.GetElapsedTime(started) > StagePreview.Deadline - Margin)
            {
                break;
            }

            if (SiteProfileLearner.IdOnlyPath(rule, page.Url.AbsolutePath) is not { } path)
            {
                continue;
            }

            tries++;
            if (await FetchHtmlAsync(host, new UriBuilder(page.Url) { Path = path, Query = string.Empty }.Uri, cancellationToken) is { } idOnly)
            {
                answered++;
                matched += learner.SameOutput(host, page.Html, idOnly.Html, learned.Profile) ? 1 : 0;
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
    private async Task<LearnedSiteProfile> NoiseAsync(string host, LearnedSiteProfile learned, List<SiteProfileSampleInput> sample, long started, CancellationToken cancellationToken)
    {
        var noisy = new SortedSet<string>(learned.Profile.IgnoreQueryParams, StringComparer.Ordinal);
        foreach (var page in sample.Take(NoiseRefetches))
        {
            if (time.GetElapsedTime(started) > StagePreview.Deadline - Margin)
            {
                break;
            }

            if (await FetchHtmlAsync(host, page.Url, cancellationToken) is { } again)
            {
                noisy.UnionWith(SiteProfileLearner.NoisyParameters(page.Url, page.Html, again.Html));
            }
        }

        return learned with { Profile = learned.Profile with { IgnoreQueryParams = [.. noisy.Take(50)] } };
    }

    [LoggerMessage(LogLevel.Warning, "Site-profile learning {JobId}: {Pages} HTML pages of {Host} answered, {Needed} are needed ({Listed} listed, {Fetched} fetched)")]
    private static partial void LogTooSmall(ILogger logger, Guid jobId, string host, int pages, int needed, int listed, int fetched);

    [LoggerMessage(LogLevel.Error, "Site-profile learning {JobId}: the failure of {Host} could not be recorded; its next learning is not held off")]
    private static partial void LogNotDeferred(ILogger logger, Exception exception, Guid jobId, string host);

    [LoggerMessage(LogLevel.Debug, "Site-profile learning: {Url} not sampled ({Outcome})")]
    private static partial void LogNotFetched(ILogger logger, Uri url, string outcome);

    [LoggerMessage(LogLevel.Information, "Site-profile re-learning {JobId}: {Host} is not due yet; nothing learned")]
    private static partial void LogNotDue(ILogger logger, Guid jobId, string host);

    [LoggerMessage(LogLevel.Information, "Site-profile re-learning {JobId}: {Host} checked against version {Applied}: passed {Passed}, largest loss {Loss}, {Empty} empty, boilerplate {Before} -> {After}")]
    private static partial void LogChecked(ILogger logger, Guid jobId, string host, int applied, bool passed, double loss, int empty, double before, double after);

    [LoggerMessage(LogLevel.Information, "Site-profile learning {JobId}: {Host} has a profile; nothing learned")]
    private static partial void LogExists(ILogger logger, Guid jobId, string host);

    [LoggerMessage(LogLevel.Information, "Site-profile learning {JobId}: {Host} learned from {Pages} pages ({Fetched} fetched), preset {Preset}, {FellToBody} fell through to body")]
    private static partial void LogLearned(ILogger logger, Guid jobId, string host, int pages, int fetched, string preset, int fellToBody);
}
