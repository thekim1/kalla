using System.Text.Json;
using System.Text.RegularExpressions;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Definitions;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Malware;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Connectors.UrlList;
using Kalla.Worker.Connectors.Urls;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Persistence;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Preview;

/// <summary>
/// <c>stage-preview</c> (engine design §11; admin design §4.7, §6.4): up to five existing documents (their raw blobs), URLs
/// (fetched live through the URL-list connector, so the egress guard, robots.txt and the malware scan apply, after a slot of
/// the host's politeness budget; rendered when the source's <c>fetchMode</c> is <c>browser</c>, after a render slot) or upload slots (through the upload connector) through the pipeline version, draft or
/// published, up to <c>untilStage</c>, within a 2-minute deadline. The documents are fetched first; then the site profile of
/// each crawl host without one is learned in the time left (<see cref="PreviewProfileLearning"/>), stored nowhere; then the
/// stages run, with <see cref="StagesReserve"/> kept for them. Every write goes to <c>previews/{jobId}/</c>
/// (<see cref="PreviewBlobs"/>); the one <c>content</c> write is the host budget's <c>CrawlHosts</c> row, and the job's
/// <c>Result</c>. With <c>basePreviewJobId</c> the earlier preview's raw content and stage outputs are reused, so only the
/// stages whose key changed run.
/// </summary>
internal sealed partial class StagePreview(
    PreviewConfig config,
    SourceContexts sources,
    DocumentStore documents,
    INodeOutputStore nodeOutputs,
    IBlobStore blobs,
    PreviewSegment segment,
    PreviewProfileLearning profiles,
    PageFetcher pages,
    RobotsCache robots,
    IMalwareScanner scanner,
    IUploadSlotReader slots,
    HostBudget budget,
    RenderSlots renders,
    TimeProvider time,
    ILogger<StagePreview> logger)
{
    public const int MaxDocuments = 5;

    /// <summary>The preview's whole run (engine design §11).</summary>
    public static readonly TimeSpan Deadline = TimeSpan.FromMinutes(2);

    /// <summary>The end of the deadline kept for extracting and running the stages: fetching stops this long before it.</summary>
    public static readonly TimeSpan StagesReserve = TimeSpan.FromSeconds(30);

    /// <summary>How long preview blobs are kept (data-model §9).</summary>
    public static readonly TimeSpan BlobLifetime = TimeSpan.FromHours(24);

    public const string LimitDocuments = "preview.limit_documents";
    public const string CollectionUnknown = "preview.collection_unknown";
    public const string SourceUnknown = "preview.source_unknown";
    /// <summary>The source's content left the answers while the preview waited: its text is made into nothing more.</summary>
    public const string SourceWithheld = "source.withheld";
    public const string DocumentUnknown = "preview.document_unknown";
    public const string UploadUnknown = "preview.upload_unknown";
    public const string DeadlineReached = "preview.deadline";

    /// <summary>The preview; <paramref name="usage"/> takes its embedding calls, which the dispatcher writes with the job's completion.</summary>
    public async Task<JobResult> RunAsync(LeasedJob job, StagePreviewPayload payload, JobUsage usage, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(payload);
        var lists = new[] { payload.DocumentIds?.Count, payload.Urls?.Count, payload.UploadIds?.Count };
        if (lists.Count(c => c is not null) != 1 || lists.Any(c => c == 0) || (payload.UploadIds is not null && payload.SourceId is null))
        {
            return new JobResult.FatalError(PreviewJobHandler.InvalidPayload);
        }

        var count = lists.Sum(c => c ?? 0);
        if (count > MaxDocuments)
        {
            return new JobResult.FatalError(LimitDocuments);
        }

        if (await config.CollectionAsync(payload.CollectionId, cancellationToken) is not { } collection)
        {
            return new JobResult.FatalError(CollectionUnknown);
        }

        SourceContext? source = null;
        if (payload.SourceId is { } sourceId && (source = await sources.GetAsync(sourceId, cancellationToken)) is null)
        {
            return new JobResult.FatalError(SourceUnknown);
        }

        if (source?.Approval?.IsWithheld(time.GetUtcNow()) == true)
        {
            return new JobResult.FatalError(SourceWithheld);
        }

        PipelineRun pipeline;
        try
        {
            pipeline = await config.VersionAsync(payload.PipelineVersionId, source?.Type, cancellationToken);
        }
        catch (PipelineRefusedException refused)
        {
            return new JobResult.FatalError(refused.Reason);
        }

        // An unsaved source's level is the job's: the one chosen in its form, at most the collection's. The admin reads the outputs by it too.
        var level = source?.Classification ?? job.Classification;
        // The preview's own outputs name no level in their keys; they are encrypted by this one (data-model §7, §9).
        var store = new PreviewStore(new PreviewBlobs(blobs.ForLevel(level), job.Id), nodeOutputs, level, payload.BasePreviewJobId);
        var run = new PreviewRun(job.Id, pipeline, collection, Stages(pipeline.Pipeline, payload.UntilStage), store, usage)
        {
            Embed = payload.Embed,
            PiiSpans = payload.PiiSpans,
        };
        var previous = payload.BasePreviewJobId is { } baseId ? await config.BaseAsync(baseId, cancellationToken) : null;

        var started = time.GetTimestamp();
        using var deadline = new CancellationTokenSource(Deadline, time);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        // The pages' own fetches end early enough for the stages of those that were fetched.
        using var fetching = new CancellationTokenSource(Deadline - StagesReserve, time);
        using var fetchLinked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, fetching.Token);
        var logs = new PreviewStageLog[count];
        var contents = new PreviewContent?[count];
        for (var i = 0; i < count; i++)
        {
            var (index, log) = (i, logs[i] = new PreviewStageLog(run.Stages, time));
            await LoggedAsync(log, fetching, async () =>
            {
                log.Begin(StageNames.Fetch);
                contents[index] = await FetchAsync(run, store, source, level, previous, payload, index, log, fetchLinked.Token);
            }, cancellationToken);
        }

        IReadOnlyDictionary<string, PreviewProfile> learned = new Dictionary<string, PreviewProfile>();
        if (run.Stages.Contains(StageNames.Parse, StringComparer.Ordinal))
        {
            var left = Deadline - StagesReserve - SiteProfileLearning.Margin - time.GetElapsedTime(started);
            learned = await profiles.LearnAsync(job.Id, store, source, payload, level, [.. contents.OfType<PreviewContent>()], left, cancellationToken);
        }

        var results = new List<PreviewDocumentResult>();
        for (var i = 0; i < count; i++)
        {
            var log = logs[i];
            PreviewSiteProfile? siteProfile = null;
            if (contents[i] is { } content)
            {
                await LoggedAsync(log, deadline, async () => siteProfile = await segment.RunAsync(run,
                    content with { Learned = SiteProfileHost.Of(content.Url) is { } host ? learned.GetValueOrDefault(host) : null }, log, linked.Token), cancellationToken);
            }

            results.Add(new PreviewDocumentResult
            {
                DocumentId = payload.DocumentIds?[i],
                Url = payload.Urls?[i],
                UploadId = payload.UploadIds?[i],
                Stages = log.Results,
                SiteProfile = siteProfile,
                Tags = log.Tags,
            });
        }

        LogPreviewed(logger, job.Id, results.Count, time.GetElapsedTime(started).TotalMilliseconds);
        var result = new StagePreviewResult { Documents = results, ExpiresAt = time.GetUtcNow() + BlobLifetime };
        return new JobResult.Success(ContractJson.Serialize(result));
    }

    /// <summary>Runs <paramref name="step"/> of one document; its refusal, or the end of <paramref name="limit"/>, fails the document's stage in <paramref name="log"/>.</summary>
    private static async Task LoggedAsync(PreviewStageLog log, CancellationTokenSource limit, Func<Task> step, CancellationToken cancellationToken)
    {
        if (limit.IsCancellationRequested)
        {
            log.Fail(DeadlineReached);
            return;
        }

        try
        {
            await step();
        }
        catch (StageFatalException fatal)
        {
            log.Fail(fatal.Reason);
        }
        catch (StageTransientException transient) when (transient.CountsAttempt)
        {
            log.Fail(transient.Code);
        }
        catch (OperationCanceledException) when (limit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            log.Fail(DeadlineReached);
        }
    }

    /// <summary>The template's stages in order, up to <paramref name="untilStage"/>.</summary>
    internal static IReadOnlyList<string> Stages(ResolvedPipeline pipeline, string untilStage)
    {
        var last = StageNames.Order.ToList().IndexOf(untilStage);
        return [.. StageNames.Order.Where((s, i) => i <= (last < 0 ? StageNames.Order.Count - 1 : last) && pipeline.Template.Template.Stages.ContainsKey(s))];
    }

    /// <summary>The document's raw content, with the <c>fetch</c> (and <c>scan</c>) stage logged; a fetch that ends the document throws.</summary>
    private async Task<PreviewContent> FetchAsync(PreviewRun run, PreviewStore store, SourceContext? source, string level, StagePreviewResult? previous,
        StagePreviewPayload payload, int index, PreviewStageLog log, CancellationToken cancellationToken)
    {
        PreviewContent content;
        bool reused;
        if (payload.DocumentIds?[index] is { } documentId)
        {
            var document = await documents.GetAsync(documentId, cancellationToken);
            if (document is not { DeletedAt: null, ContentHash: { } hash } || (source is not null && document.SourceId != source.SourceId))
            {
                throw new StageFatalException(Outcome.Failed, DocumentUnknown);
            }

            content = new PreviewContent(index, document.Classification, hash, await RawContentKeys.OfAsync(store.Blobs, document, cancellationToken))
            {
                MediaType = document.MediaType,
                FetchMode = document.IdentityKind == Domain.Entities.IdentityKinds.Upload ? null : await documents.FetchModeAsync(document.Id, cancellationToken),
                Url = document.Url,
                DisplayName = document.DisplayName,
                HttpLastModified = document.HttpLastModified,
                SitemapLastMod = document.SitemapLastMod,
                DocumentId = document.Id,
                SourceId = document.SourceId,
            };
            reused = true;
        }
        else if (payload.Urls?[index] is { } url)
        {
            var copied = await ReuseAsync(store, previous, new RawPlace(level, source?.Asker.Partition), url, index, cancellationToken);
            reused = copied is not null;
            content = (copied ?? await FetchUrlAsync(run, store, source, level, url, index, log, cancellationToken)) with { SourceId = source?.SourceId };
        }
        else
        {
            content = await FetchUploadAsync(store, source!, payload.UploadIds![index], index, cancellationToken) with { SourceId = source!.SourceId };
            reused = false;
        }

        // Last-Modified is a chunk date candidate: a preview on top of this one reads it back with the content. The fetch mode
        // (http, or browser for a rendered DOM; none for an upload) is shown with the fetch stage.
        log.Done(reused, new
        {
            contentHash = Convert.ToHexStringLower(content.ContentHash),
            content.MediaType,
            lastModified = content.HttpLastModified,
            fetchMode = content.FetchMode,
        });
        if (log.Wants(StageNames.Scan))
        {
            // The connectors scan files before they are stored; an existing document was scanned when it was fetched.
            log.Begin(StageNames.Scan);
            log.Done(reused);
        }

        // The state shown follows the piiMode of the document's source (a document previewed without the preview's source has its own).
        var owner = source ?? (content.SourceId is { } ownerId ? await sources.GetAsync(ownerId, cancellationToken) : null);
        return owner is null ? content : content with { PiiMode = owner.PiiMode };
    }

    /// <summary>The base preview's raw content of the same URL, copied into this preview; null when there is none.</summary>
    private async Task<PreviewContent?> ReuseAsync(PreviewStore store, StagePreviewResult? previous, RawPlace place, string url, int index,
        CancellationToken cancellationToken)
    {
        if (previous?.Documents.FirstOrDefault(d => string.Equals(d.Url, url, StringComparison.Ordinal)) is not { } earlier ||
            earlier.Stages.FirstOrDefault(s => s.Stage == StageNames.Fetch && s.State == PreviewStageState.Succeeded)?.Facts is not { } facts ||
            !facts.TryGetProperty("contentHash", out var hashText) || hashText.GetString() is not { } hex || !Sha256().IsMatch(hex) ||
            store.BaseJobId is not { } baseId)
        {
            return null;
        }

        var raw = place.Content(hex);
        await using (var stream = await blobs.OpenReadAsync(new BlobKey($"{PreviewBlobs.PrefixOf(baseId).Value}/{raw.Value}"), null, cancellationToken))
        {
            if (stream is null)
            {
                return null;
            }

            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            await store.Blobs.PutAsync(raw, buffer, buffer.Length, cancellationToken);
        }

        return new PreviewContent(index, place.Level, Convert.FromHexString(hex), raw)
        {
            MediaType = facts.TryGetProperty("mediaType", out var media) ? media.GetString() : null,
            Url = earlier.Url,
            HttpLastModified = facts.TryGetProperty("lastModified", out var modified)
                && modified.TryGetDateTimeOffset(out var at) ? at : null,
            FetchMode = facts.TryGetProperty("fetchMode", out var mode) && mode.ValueKind == JsonValueKind.String ? mode.GetString() : null,
        };
    }

    private async Task<PreviewContent> FetchUrlAsync(PreviewRun run, PreviewStore store, SourceContext? source, string level, string url, int index,
        PreviewStageLog log, CancellationToken cancellationToken)
    {
        var settings = source?.Settings ?? EmptySettings;
        var listSettings = UrlListConnector.Settings(settings);
        var canonical = UrlCanonicalizer.Canonicalize(url, listSettings.Canonicalizer());
        if (!canonical.IsValid)
        {
            throw new StageFatalException(Outcome.Failed, canonical.Refusal!);
        }

        var item = new WorkItem(IdentityKind.Url, canonical.Value!, canonical.ToUri(), 0, WorkHints.None);
        var connector = new UrlListConnector(pages, robots, store.Blobs);
        var context = new FetchContext(source?.SourceId ?? Guid.Empty, source?.Asker ?? Asker.NoSource, level, run.JobId, settings, Revalidate: true);
        using var render = listSettings.FetchMode == FetchMode.Browser ? await RenderSlotAsync(item.Url!.Authority, cancellationToken) : null;
        var (lease, refusal) = await PreviewHosts.SlotAsync(budget, item.Url!.Authority, time, cancellationToken);
        if (lease is null)
        {
            throw new StageFatalException(Outcome.Failed, refusal!);
        }

        using (lease)
        {
            var started = time.GetTimestamp();
            var outcome = await connector.FetchAsync(context, item, cancellationToken);
            await lease.CompleteAsync(PreviewHosts.Response(outcome, PageLatency.Of(outcome, time.GetElapsedTime(started))), cancellationToken);
            if (outcome is FetchOutcome.Failed { SignInHost: { } signInHost })
            {
                log.FailsWith(new { signInHost });
            }

            return Content(outcome, level, index, canonical.Value!, null);
        }
    }

    /// <summary>A render slot for a page of <paramref name="host"/>, waited for within the time for fetching (the deadline less <see cref="StagesReserve"/>); no renderer fails the fetch stage.</summary>
    private async Task<RenderLease> RenderSlotAsync(string host, CancellationToken cancellationToken)
    {
        var (lease, refusal) = await PreviewHosts.RenderSlotAsync(renders, host, time, cancellationToken);
        return lease ?? throw new StageFatalException(Outcome.Failed, refusal!);
    }

    private async Task<PreviewContent> FetchUploadAsync(PreviewStore store, SourceContext source, Guid uploadId, int index, CancellationToken cancellationToken)
    {
        var slot = (await slots.ListAsync(source.SourceId, cancellationToken)).FirstOrDefault(s => s.Id == uploadId && s.DeletedAt is null)
            ?? throw new StageFatalException(Outcome.Failed, UploadUnknown);
        var item = new WorkItem(IdentityKind.Upload, slot.Identity, null, 0,
            new WorkHints(Upload: new UploadHint(slot.Id, slot.Sha256, slot.FileName, slot.DeclaredMediaType)));
        var connector = new UploadConnector(store.Blobs, scanner, slots, time);
        var outcome = await connector.FetchAsync(new FetchContext(source.SourceId, source.Asker, source.Classification, Guid.Empty, source.Settings, false), item, cancellationToken);
        return Content(outcome, source.Classification, index, null, slot.FileName);
    }

    /// <summary>The content of a fetch, or the fetch stage's failure for every other outcome.</summary>
    private static PreviewContent Content(FetchOutcome outcome, string level, int index, string? url, string? displayName) => outcome switch
    {
        FetchOutcome.Content content => new PreviewContent(index, level, Convert.FromHexString(content.Raw.ContentHash), content.Raw.Key)
        {
            MediaType = content.Raw.MediaType,
            Url = content.Facts.FinalUrl?.AbsoluteUri ?? url,
            DisplayName = displayName,
            HttpLastModified = content.Validators.LastModifiedDate,
            FetchMode = url is null ? null : content.Facts.FetchMode,
        },
        FetchOutcome.NotModified => throw new StageFatalException(Outcome.Failed, "http.304"),
        FetchOutcome.Gone gone => throw new StageFatalException(Outcome.Failed, gone.Reason),
        FetchOutcome.Skipped skipped => throw new StageFatalException(Outcome.Skipped, skipped.Reason),
        FetchOutcome.Refused refused => throw new StageFatalException(Outcome.Failed, refused.Reason),
        FetchOutcome.Quarantined quarantined => throw new StageFatalException(Outcome.Malware, quarantined.Reason),
        FetchOutcome.Transient transient => throw new StageFatalException(Outcome.Failed, Reason(transient.Reason)),
        FetchOutcome.Failed failed => throw new StageFatalException(Outcome.Failed, failed.Reason),
        _ => throw new InvalidOperationException($"Unexpected fetch outcome {outcome.GetType().Name}."),
    };

    /// <summary>An <c>&lt;area&gt;.&lt;code&gt;</c> reason; a bare code (<c>rate_limited</c>) gets the <c>http</c> area.</summary>
    private static string Reason(string reason) => reason.Contains('.', StringComparison.Ordinal) ? reason : "http." + reason;

    private static readonly JsonElement EmptySettings = JsonDocument.Parse("{}").RootElement.Clone();

    [GeneratedRegex("^[0-9a-f]{64}$")]
    private static partial Regex Sha256();

    [LoggerMessage(LogLevel.Information, "Preview {JobId}: {Documents} documents in {DurationMs} ms")]
    private static partial void LogPreviewed(ILogger logger, Guid jobId, int documents, double durationMs);
}
