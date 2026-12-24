using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Commands;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Html;
using AppliedSiteProfile = Kalla.Worker.Commands.AppliedSiteProfile;

namespace Kalla.Worker.Preview;

/// <summary>
/// <c>preview</c> <c>site-profile</c> (connectors design §5.6 <i>Learning</i>; admin design §4.7): learns the profile of a
/// (level, host) without one and applies it (<see cref="LearnedSiteProfiles"/>). The host is sampled and its
/// profile derived by <see cref="SiteProfileSampling"/>, as in a source preview, which stores nothing
/// (<see cref="PreviewProfileLearning"/>). A host that already has a profile is reported as it is (outcome <c>exists</c>), unless
/// the payload asks for a <b>re-learning</b> (§5.6 <i>Re-learning</i>, set off by a run report's quality drop): then, once the
/// host is due (<c>NextLearnAfter</c>), the host is sampled the same way, the new version is checked against the applied one
/// on the sample (<see cref="SiteProfileLearner.Check"/>) and stored applied or proposed, or not at all when it equals the applied one or one an
/// admin rejected against it (<see cref="LearnedSiteProfiles.RelearnAsync"/>);
/// before then nothing runs (outcome <c>notDue</c>). What the sample cannot tell is kept from the applied version first
/// (<see cref="SiteProfileLearner.KeepFrom"/>). A sample under <see cref="SiteProfileLearner.MinPages"/> HTML pages fails the
/// learning (<see cref="NoSample"/>, <see cref="SmallSample"/>): the host stays on its preset or applied version and waits a week
/// (<see cref="LearnedSiteProfiles.FailedAsync"/>), as after a job whose last attempt threw. Fetching stops <see cref="Margin"/> before the preview deadline.
/// </summary>
internal sealed partial class SiteProfileLearning(
    SiteProfileSampling sampling,
    SiteProfileLearner learner,
    LearnedSiteProfiles store,
    SourceContexts sources,
    TimeProvider time,
    ILogger<SiteProfileLearning> logger)
{
    public const string NoSample = "site_profile.no_sample";
    public const string SmallSample = "site_profile.small_sample";

    /// <summary>Fetching stops this long before the preview deadline, leaving time to derive and apply.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(15);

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
        var limit = new SamplingLimit(time, StagePreview.Deadline - Margin);
        // The host is sampled for the source that set the learning off, as its crawl asks; for nobody's when it is gone.
        var asker = payload.SourceId is { } sourceId && await sources.GetAsync(sourceId, cancellationToken) is { } source ? source.Asker : Asker.NoSource;
        var sampled = await sampling.RunAsync(job.Id, asker, level, host, payload.Url, payload.Sitemaps, limit, cancellationToken);
        var sample = sampled.Pages;
        if (sampled.Learned is not { } learned)
        {
            LogTooSmall(logger, job.Id, host, sample.Count, SiteProfileLearner.MinPages, sampled.Listed, sampled.Fetched);
            // At most weekly per host, also when the host could not be sampled.
            await store.FailedAsync(job, level, host, applied, relearnedForRunId, cancellationToken);
            return new JobResult.FatalError(sample.Count == 0 ? NoSample : SmallSample);
        }

        LogLearned(logger, job.Id, host, sample.Count, sampled.Fetched, learned.PresetId ?? "none", learned.Sample.FellToBody);
        if (applied is not null)
        {
            learned = SiteProfileLearner.KeepFrom(applied.Profile, learned);
            var check = learner.Check(host, sample, applied.Profile, applied.Number, learned.Profile);
            LogChecked(logger, job.Id, host, applied.Number, check.Passed, check.LargestLoss, check.EmptyPages, check.BoilerplateBefore, check.BoilerplateAfter);
            return await store.RelearnAsync(job, level, host, learned with { Sample = learned.Sample with { Check = check } }, relearnedForRunId, cancellationToken);
        }

        return await store.ApplyNewAsync(job, level, host, learned, payload.RunId, cancellationToken);
    }

    [LoggerMessage(LogLevel.Warning, "Site-profile learning {JobId}: {Pages} HTML pages of {Host} answered, {Needed} are needed ({Listed} listed, {Fetched} fetched)")]
    private static partial void LogTooSmall(ILogger logger, Guid jobId, string host, int pages, int needed, int listed, int fetched);

    [LoggerMessage(LogLevel.Error, "Site-profile learning {JobId}: the failure of {Host} could not be recorded; its next learning is not held off")]
    private static partial void LogNotDeferred(ILogger logger, Exception exception, Guid jobId, string host);

    [LoggerMessage(LogLevel.Information, "Site-profile re-learning {JobId}: {Host} is not due yet; nothing learned")]
    private static partial void LogNotDue(ILogger logger, Guid jobId, string host);

    [LoggerMessage(LogLevel.Information, "Site-profile re-learning {JobId}: {Host} checked against version {Applied}: passed {Passed}, largest loss {Loss}, {Empty} empty, boilerplate {Before} -> {After}")]
    private static partial void LogChecked(ILogger logger, Guid jobId, string host, int applied, bool passed, double loss, int empty, double before, double after);

    [LoggerMessage(LogLevel.Information, "Site-profile learning {JobId}: {Host} has a profile; nothing learned")]
    private static partial void LogExists(ILogger logger, Guid jobId, string host);

    [LoggerMessage(LogLevel.Information, "Site-profile learning {JobId}: {Host} learned from {Pages} pages ({Fetched} fetched), preset {Preset}, {FellToBody} fell through to body")]
    private static partial void LogLearned(ILogger logger, Guid jobId, string host, int pages, int fetched, string preset, int fellToBody);
}
