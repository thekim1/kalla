using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Engine;
using Kalla.Worker.Processing.Html;
using SiteProfile = Kalla.Pipelines.SiteProfiles.SiteProfile;

namespace Kalla.Worker.Preview;

/// <summary>What a preview found for a crawl host without a site profile: the profile it learned, which no table holds, or why it learned none.</summary>
internal sealed record PreviewProfile
{
    /// <summary>The learned profile under an id of its own (derived from its content), so its extraction shares no stage key with the preset's.</summary>
    public (Guid Id, HtmlProfileVersion Profile)? Version { get; private init; }

    /// <summary>The pages it was learned from.</summary>
    public int? Pages { get; private init; }

    public SiteProfileFallback? Fallback { get; private init; }

    public static PreviewProfile Learned(string host, SiteProfile profile, int pages)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(host + "\n" + ContractJson.Serialize(profile)));
        return new PreviewProfile { Version = (new Guid(hash.AsSpan(0, 16)), new HtmlProfileVersion(host, 0, profile)), Pages = pages };
    }

    public static PreviewProfile None(SiteProfileFallback reason) => new() { Fallback = reason };
}

/// <summary>
/// The site-profile learning of a source preview (connectors design §5.6 <i>Learning</i>; admin design §6.4): for each host of
/// the previewed pages that is a start-URL host of the crawl and has no applied profile at the level, the host is sampled and
/// its profile derived as the <c>site-profile</c> job does it (<see cref="SiteProfileSampling"/>). It has no profile store, so
/// it cannot write one: the crawl's first <c>sync</c> learns the host again. A preview samples a host at most once, also when
/// it runs again after a requeue: its own prefix gets a copy of the profile, which a preview on top of this one reads too, or
/// the reason there is none, which stays this preview's own. A run that was stopped while it sampled leaves only the mark that
/// it began, and the next one reports <see cref="SiteProfileFallback.Error"/>. Several hosts are learned side by
/// side, each paced by its own host budget, in the same time.
/// </summary>
internal sealed partial class PreviewProfileLearning(
    SiteProfileSampling sampling,
    SiteProfiles applied,
    RobotsCache robots,
    HostBudget budget,
    IOptions<CrawlOptions> options,
    TimeProvider time,
    ILogger<PreviewProfileLearning> logger)
{
    private const string CopyStage = "site-profile";
    private const string Begun = "begun";
    private const string Ended = "ended";

    /// <summary>
    /// The learned profile, or the reason there is none, per host of <paramref name="contents"/> that would be learned; nothing
    /// for a host with an applied profile, or for a preview that is not a crawl's. Sampling ends after <paramref name="left"/>.
    /// </summary>
    public async Task<IReadOnlyDictionary<string, PreviewProfile>> LearnAsync(Guid jobId, PreviewStore store, SourceContext? source, StagePreviewPayload payload,
        string level, IReadOnlyList<PreviewContent> contents, TimeSpan left, CancellationToken cancellationToken)
    {
        var found = new Dictionary<string, PreviewProfile>(StringComparer.Ordinal);
        // The personal-data highlights show a document as it was processed, not as a profile to come would leave it.
        if (payload.PiiSpans || Crawl(source, payload) is not { } crawl)
        {
            return found;
        }

        // An unknown media type may be HTML: detect decides later.
        var hosts = contents.Where(c => c.MediaType is null || MediaTypes.IsHtml(c.MediaType)).Select(c => SiteProfileHost.Of(c.Url)).OfType<string>()
            .Distinct(StringComparer.Ordinal).ToList();
        using var stop = new CancellationTokenSource(left > TimeSpan.Zero ? left : TimeSpan.Zero, time);
        var limit = new SamplingLimit(time, left, stop.Token);
        var starts = new List<(string Host, string Start)>();
        var asker = source?.Asker ?? Asker.NoSource;
        foreach (var host in hosts)
        {
            if (await applied.AppliedAsync(level, $"https://{host}/", cancellationToken) is not null)
            {
                continue;
            }

            if (crawl.StartUrls.FirstOrDefault(u => SiteProfileHost.Of(u) == host) is not { } start)
            {
                found[host] = PreviewProfile.None(SiteProfileFallback.OtherHost);
            }
            else if (!options.Value.LearnSiteProfiles)
            {
                found[host] = PreviewProfile.None(SiteProfileFallback.Off);
            }
            else
            {
                starts.Add((host, start));
            }
        }

        var learned = await Task.WhenAll(starts.Select(s => LearnHostAsync(jobId, store, asker, level, s.Host, s.Start,
            [.. crawl.Sitemaps.Where(m => SiteProfileHost.Of(m) == s.Host)], limit, cancellationToken)));
        foreach (var (start, profile) in starts.Zip(learned))
        {
            found[start.Host] = profile;
        }

        return found;
    }

    /// <summary>The start URLs and sitemaps of the crawl the preview is of; null when it is of another kind of source.</summary>
    private static (IReadOnlyList<string> StartUrls, IReadOnlyList<string> Sitemaps)? Crawl(SourceContext? source, StagePreviewPayload payload)
    {
        if (source is null)
        {
            return payload is { Urls: { } urls, Sitemaps: { } unsaved } ? (urls, unsaved) : null;
        }

        if (source.Type != SourceTypes.Crawl)
        {
            return null;
        }

        var settings = ContractJson.Deserialize<CrawlSettings>(source.Settings);
        return (settings.StartUrls, payload.Sitemaps ?? settings.Sitemaps);
    }

    private async Task<PreviewProfile> LearnHostAsync(Guid jobId, PreviewStore store, Asker asker, string level, string host, string start, IReadOnlyList<string> sitemaps,
        SamplingLimit limit, CancellationToken cancellationToken)
    {
        try
        {
            var key = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', [CopyStage, level, host, .. sitemaps])));
            if (await store.GetAsync<Copy>(CopyStage, key, cancellationToken) is { Value: var copy })
            {
                using var json = JsonDocument.Parse(copy.Profile);
                return PreviewProfile.Learned(host, ContractJson.Deserialize<SiteProfile>(json.RootElement), copy.Pages);
            }

            // By this preview's id: another one, also on top of this one, samples the host for itself.
            if (await OutcomeAsync(store, jobId, host, cancellationToken) is { } earlier)
            {
                return PreviewProfile.None(earlier);
            }

            if (limit.Reached || await TooSlowAsync(new Uri(start), asker, limit, cancellationToken))
            {
                LogNotLearned(logger, jobId, host, SiteProfileFallback.Time, 0, 0, 0);
                return PreviewProfile.None(SiteProfileFallback.Time);
            }

            await store.PutAsync(CopyStage, OwnKey(jobId, host, Begun), new Kept(SiteProfileFallback.Error), cancellationToken);
            var sampled = await sampling.RunAsync(jobId, asker, level, host, start, sitemaps, limit, cancellationToken);
            if (sampled.Learned is not { } learned)
            {
                var reason = limit.Reached ? SiteProfileFallback.Time : sampled.ListingFailure is not null ? SiteProfileFallback.Listing : SiteProfileFallback.Pages;
                LogNotLearned(logger, jobId, host, reason, sampled.Pages.Count, sampled.Listed, sampled.Fetched);
                await store.PutAsync(CopyStage, OwnKey(jobId, host, Ended), new Kept(reason), cancellationToken);
                return PreviewProfile.None(reason);
            }

            LogLearned(logger, jobId, host, sampled.Pages.Count, sampled.Fetched);
            await store.PutAsync(CopyStage, key, new Copy(ContractJson.Serialize(learned.Profile), sampled.Pages.Count), cancellationToken);
            return PreviewProfile.Learned(host, learned.Profile, sampled.Pages.Count);
        }
#pragma warning disable CA1031 // The learning is beside the preview, which shows the preset without it; the reason reaches the user and the log.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            LogFailed(logger, ex, jobId, host);
            return PreviewProfile.None(SiteProfileFallback.Error);
        }
    }

    /// <summary>What an earlier run of this preview ended the host's sampling with, or <see cref="SiteProfileFallback.Error"/> when it only began it; null when it has not sampled the host.</summary>
    private static async Task<SiteProfileFallback?> OutcomeAsync(PreviewStore store, Guid jobId, string host, CancellationToken cancellationToken) =>
        (await store.GetAsync<Kept>(CopyStage, OwnKey(jobId, host, Ended), cancellationToken)
            ?? await store.GetAsync<Kept>(CopyStage, OwnKey(jobId, host, Begun), cancellationToken))?.Value.Reason;

    // Two keys, since a stored blob is never written over.
    private static byte[] OwnKey(Guid jobId, string host, string step) => SHA256.HashData(Encoding.UTF8.GetBytes($"{CopyStage}\n{jobId:D}\n{host}\n{step}"));

    /// <summary>
    /// Whether the host's pace, its robots.txt <c>Crawl-delay</c> included, leaves no room for the smallest sample, so that none
    /// is begun. The robots.txt facts are recorded first, as a crawl does before a host's fetches, so the sampling keeps them.
    /// </summary>
    private async Task<bool> TooSlowAsync(Uri start, Asker asker, SamplingLimit limit, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, limit.Stop);
        try
        {
            await budget.RecordRobotsAsync(start.Authority, await robots.GetAsync(start, asker, linked.Token), linked.Token);
            return await budget.IntervalAsync(start.Authority, linked.Token) * (SiteProfileLearner.MinPages - 1) > limit.Left;
        }
        catch (OperationCanceledException) when (limit.Reached && !cancellationToken.IsCancellationRequested)
        {
            return true;
        }
    }

    /// <summary>The preview's copy of a learned profile (contract JSON) and the pages it was learned from.</summary>
    private sealed record Copy(string Profile, int Pages);

    /// <summary>Why this preview has no profile of the host.</summary>
    private sealed record Kept(SiteProfileFallback Reason);

    [LoggerMessage(LogLevel.Information, "Preview {JobId}: site profile of {Host} learned from {Pages} pages ({Fetched} fetched), not stored")]
    private static partial void LogLearned(ILogger logger, Guid jobId, string host, int pages, int fetched);

    [LoggerMessage(LogLevel.Information, "Preview {JobId}: no site profile learned for {Host}: {Reason} ({Pages} HTML pages, {Listed} listed, {Fetched} fetched)")]
    private static partial void LogNotLearned(ILogger logger, Guid jobId, string host, SiteProfileFallback reason, int pages, int listed, int fetched);

    [LoggerMessage(LogLevel.Error, "Preview {JobId}: learning the site profile of {Host} failed; the preset is shown")]
    private static partial void LogFailed(ILogger logger, Exception exception, Guid jobId, string host);
}
