using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.UrlList;
using Kalla.Worker.Jobs;
using Outcome = Kalla.Pipelines.Jobs.RunItemOutcome;

namespace Kalla.Worker.Engine;

/// <summary>
/// The engine's part of a <c>url-list</c> source (connectors design §4, §6.0; engine design §9.2). Listing: the listed URLs
/// are admitted to the source's own frontier at depth 0 (a <c>CrawlRuns</c> row holds the run's admission count, capped at
/// the list's 5,000), committed per checkpoint with the connector checkpoint and the refused URLs' run items; a listing that
/// runs past 2 minutes yields to a continuation. A <c>config-change</c> run (the list changed, connectors design §12.3)
/// claims only the added URLs: a listed URL with a live document is marked listed for the run without a fetch, and the
/// reconcile removes the URLs no longer listed (<c>removed-from-list</c>, exempt); when <c>fetchMode</c>,
/// <c>readySelector</c> or <c>scrollToLoad</c> changed since the settings last applied, the run claims and fetches every
/// URL again without validators (§12.3). A <c>force</c>d run sends no validators either (§4). Release: the frontier releaser (§6.3) releases the claims as
/// <c>fetch</c> jobs (dedup <c>fetch:{sourceId}:{urlHash}</c>); the fetch phase enqueues a released claim whose job is gone again. Fetch: a <c>browser</c> source's render slot first (none free:
/// <c>render.busy</c>, released without an attempt, §8.3), the row's host slot (§6.3), the connector's conditional GET (or
/// render), then <see cref="DocumentIngest"/>, which completes the frontier row in the document's commit.
/// </summary>
internal sealed class UrlListSource(
    UrlListConnector connector,
    ICrawlFrontierStore frontier,
    ICrawlRunStore crawlRuns,
    IConnectorCheckpointStore checkpoints,
    HostBudget budget,
    RenderSlots renders,
    RunStore runs,
    DocumentIngest ingest,
    DocumentStore documents,
    IJobQueue queue,
    JobDatabase database,
    TimeProvider time)
{
    /// <summary>A listing yields after this long (engine design §9.2).</summary>
    public static readonly TimeSpan ListingSlice = TimeSpan.FromMinutes(2);

    /// <summary>The URL list's cap (connectors design §4): the run's admission limit.</summary>
    public const int MaxUrls = 5000;

    private const string LiveUrlsSql = """
        SELECT "CanonicalIdentity" FROM content."Documents" WHERE "SourceId" = $1 AND "IdentityKind" = 'url' AND "DeletedAt" IS NULL
        """;

    // The run's released claims whose URL's fetch did not fail for good (CrawlSql.FetchFailedForGood): such a claim is the
    // releaser's to give up (FetchPayload.GiveUp), not to fetch again.
    private const string ReleasedSql = $"""
        SELECT c."UrlHash" FROM content."CrawlClaims" c
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3 AND c."State" = 'released'
          AND NOT EXISTS (SELECT 1 FROM content."Jobs" j WHERE {CrawlSql.FetchFailedForGood})
        """;

    public async Task<JobResult> ListAsync(SourceContext source, RunRow run, SyncPayload payload, LeasedJob job, CancellationToken cancellationToken)
    {
        var key = new CrawlRunKey(source.SourceId, source.Classification, run.Id, source.Asker.Partition);
        await crawlRuns.StartAsync(new CrawlRunRecord
        {
            RunId = run.Id,
            Classification = source.Classification,
            SourceId = source.SourceId,
            MaxPages = MaxUrls,
            MaxDepth = 0,
        }, cancellationToken);
        if (payload.Force && run.Kind == RunKinds.Sync)
        {
            // Kept on the run, as a crawl's mode is, for the run's fetch jobs.
            await runs.SetCrawlModeAsync(run.Id, new CrawlRunMode(Incremental: false, Revalidate: true), cancellationToken);
        }

        var from = payload.ResumeFromCheckpoint
            ? await checkpoints.GetAsync<UrlListCheckpoint>(source.SourceId, CheckpointKind.Run, run.Id, cancellationToken) ?? new UrlListCheckpoint()
            : new UrlListCheckpoint();
        var refetch = (await SettingsEffects.SinceAppliedAsync(database, source.SourceId, run.Id, cancellationToken)).Fetch;
        var live = run.Trigger == RunTriggers.ConfigChange && !refetch ? await LiveUrlsAsync(source.SourceId, cancellationToken) : null;
        var started = time.GetTimestamp();
        var admissions = new List<FrontierAdmission>();
        var refused = new List<RunItemRow>();
        var context = new ListingContext(source.SourceId, source.Asker, source.Classification, run.Id, source.Settings);
        await foreach (var listed in connector.ListAsync(context, from, cancellationToken))
        {
            switch (listed)
            {
                case ListingEvent<UrlListCheckpoint>.Item { Work: var work }:
                    admissions.Add(new FrontierAdmission(work.CanonicalIdentity, work.Url!.Authority, 0, false));
                    break;
                case ListingEvent<UrlListCheckpoint>.Failure failure:
                    refused.Add(new RunItemRow(run.Id, source.Classification, null, failure.Identity, Outcome.Failed) { Reason = failure.Reason });
                    break;
                case ListingEvent<UrlListCheckpoint>.Checkpoint checkpoint:
                    if (live is not null)
                    {
                        var known = await frontier.MarkListedAsync(key, [.. admissions.Where(a => live.Contains(a.Url))], cancellationToken);
                        admissions.RemoveAll(a => known.Contains(key.KeyOf(a.Url)));
                    }

                    await frontier.AdmitAsync(key, admissions, cancellationToken);
                    await AddItemsAsync(refused, cancellationToken);
                    await checkpoints.SaveAsync(source.SourceId, source.Classification, CheckpointKind.Run, run.Id, checkpoint.State, cancellationToken);
                    admissions.Clear();
                    refused.Clear();
                    if (time.GetElapsedTime(started) > ListingSlice)
                    {
                        // Yield: the continuation resumes from the checkpoint just saved (no attempt, engine design §9.2); completed with
                        // this job, so a continuation that yields again does not lose its successor to its own dedup key.
                        return await runs.ContinueAsync(queue, job, SyncJobs.Continuation(source.SourceId, run.Id, source.DepartmentId,
                            source.Classification, run.Kind, run.Trigger, SyncPhase.List, resumeFromCheckpoint: true), run.Id, null, cancellationToken);
                    }

                    break;
                case ListingEvent<UrlListCheckpoint>.Done:
                    await runs.SetPhaseAsync(run.Id, RunPhases.Fetch, null, cancellationToken);
                    return new JobResult.Success();
            }
        }

        return new JobResult.Success();
    }

    /// <summary>The fetch phase (connectors design §6.3): the run's released claims whose job is gone are enqueued again, but for those whose URL's fetch failed for good, which the releaser gives up; the releaser releases the rest.</summary>
    public async Task RequeueReleasedAsync(SourceContext source, Guid runId, CancellationToken cancellationToken)
    {
        var released = new List<string>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(ReleasedSql, connection) { Parameters = { Db.P(source.Classification), Db.P(source.SourceId), Db.P(runId) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                released.Add(Db.Hex(reader.GetFieldValue<byte[]>(0)));
            }
        }

        if (released.Count > 0)
        {
            await queue.EnqueueAsync([.. released.Select(h => SyncJobs.FetchUrl(source, runId, h))], null, cancellationToken);
        }
    }

    /// <summary>
    /// A <c>fetch</c> job's part for one URL-list claim; with <paramref name="completeJob"/> false the commit holds the job's
    /// lease and leaves the job to the caller (<see cref="FetchCase.CompletesJob"/>).
    /// </summary>
    /// <exception cref="SourceReclassifiedException">The source was marked closed after the run claimed the page (<see cref="CrawlRunKey.Owns"/>): nothing is asked for.</exception>
    public async Task<JobResult> FetchAsync(SourceContext source, RunRow run, PipelineRun pipeline, FetchPayload payload, LeasedJob job, bool completeJob,
        CancellationToken cancellationToken)
    {
        var row = await frontier.GetAsync(source.SourceId, source.Classification, payload.UrlHash!, cancellationToken);
        if (row is null || row.RunId != run.Id || row.State != FrontierState.Released)
        {
            return new JobResult.Success();
        }

        if (!new CrawlRunKey(source.SourceId, source.Classification, run.Id, source.Asker.Partition).Owns(row))
        {
            throw new SourceReclassifiedException();
        }

        var fetch = new FetchCase(source, run, pipeline, job, IdentityKinds.Url, row.Url, Db.Bytes(row.UrlHash)) { CompletesJob = completeJob };
        RenderLease? render = null;
        if (UrlListConnector.Settings(source.Settings).FetchMode == FetchMode.Browser)
        {
            switch (renders.TryAcquire(row.Host))
            {
                case RenderSlot.Granted granted:
                    render = granted.Lease;
                    break;
                case RenderSlot.Refused refused:
                    return new JobResult.TransientError(refused.Reason, refused.Delay, CountsAttempt: false);
            }
        }

        using (render)
        {
            return await FetchInSlotAsync(source, run, fetch, row, cancellationToken);
        }
    }

    /// <summary>
    /// The claim of a URL whose fetch failed for good (<see cref="FetchPayload.GiveUp"/>), ended as the list's own fetch whose
    /// attempts ran out (<see cref="DocumentIngest"/>): a <c>failed</c> item of the reason, of the URL's document when it has one
    /// (its id and canonical identity, and its <c>ConsecutiveFailures</c> one higher in the same commit), committed holding the job's lease with the
    /// claim's end (the shared frontier's facts kept: no request was made), nothing fetched and no pipeline read.
    /// </summary>
    public async Task<JobResult> GiveUpAsync(SourceContext source, RunRow run, FetchPayload payload, LeasedJob job, string reason,
        CancellationToken cancellationToken)
    {
        var row = await frontier.GetAsync(source.SourceId, source.Classification, payload.UrlHash!, cancellationToken);
        if (row is null || row.RunId != run.Id || row.State != FrontierState.Released)
        {
            return new JobResult.Success();
        }

        var completion = new FrontierCompletion(source.SourceId, source.Classification, Db.Bytes(row.UrlHash), run.Id, time.GetUtcNow(), null, null, null, null)
        {
            KeepFacts = true,
        };
        var known = await documents.FindAsync(source.SourceId, IdentityKinds.Url, row.Url, cancellationToken);
        return await ingest.FailedAsync(source, run.Id, job, known, known?.CanonicalIdentity ?? row.Url, reason, run.PipelineVersionId, completion,
            completeJob: false, cancellationToken);
    }

    /// <summary>The row's host slot, the fetch and its commit.</summary>
    private async Task<JobResult> FetchInSlotAsync(SourceContext source, RunRow run, FetchCase fetch, FrontierRow row, CancellationToken cancellationToken)
    {
        JobResult result;
        switch (await budget.AcquireAsync(row.Host, cancellationToken))
        {
            case HostSlot.Later later:
                return new JobResult.TransientError(later.Reason, later.Delay, CountsAttempt: false);
            case HostSlot.Refused { Until: { } until } paused when until > time.GetUtcNow():
                return new JobResult.TransientError(paused.Reason, until - time.GetUtcNow(), CountsAttempt: false);
            case HostSlot.Refused refused:
                result = await ingest.HandleAsync(fetch, new FetchOutcome.Failed(refused.Reason), cancellationToken);
                break;
            case HostSlot.Granted granted:
                using (granted.Lease)
                {
                    var item = new WorkItem(IdentityKind.Url, row.Url, new Uri(row.Url), 0,
                        // Validators only when the shared frontier's last response is what this source's document holds (§6.2).
                        new WorkHints(!row.FactsAreTheSources || (row.ETag is null && row.LastModified is null) ? null : new Validators(row.ETag, row.LastModified),
                            row.SourceContentHash));
                    var started = time.GetTimestamp();
                    // A forced run (a restore's, whose raw blobs are gone: a 304 would point at one, #1610) and a changed fetchMode,
                    // readySelector or scrollToLoad (§12.3) fetch every page again in full.
                    var revalidate = await runs.CrawlModeAsync(run.Id, cancellationToken) is { Revalidate: true }
                        || (await SettingsEffects.SinceAppliedAsync(database, source.SourceId, run.Id, cancellationToken)).Fetch;
                    var outcome = await connector.FetchAsync(new FetchContext(source.SourceId, source.Asker, source.Classification, run.Id, source.Settings, revalidate),
                        item, cancellationToken);
                    await granted.Lease.CompleteAsync(Response(outcome, PageLatency.Of(outcome, time.GetElapsedTime(started))), cancellationToken);
                    result = await ingest.HandleAsync(fetch, outcome, cancellationToken);
                }

                break;
            default:
                throw new InvalidOperationException("Unexpected host slot.");
        }

        return result;
    }

    /// <summary>The addresses of the source's live documents.</summary>
    private async Task<HashSet<string>> LiveUrlsAsync(Guid sourceId, CancellationToken cancellationToken)
    {
        var urls = new HashSet<string>(StringComparer.Ordinal);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(LiveUrlsSql, connection) { Parameters = { Db.P(sourceId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            urls.Add(reader.GetString(0));
        }

        return urls;
    }

    private async Task AddItemsAsync(List<RunItemRow> items, CancellationToken cancellationToken)
    {
        if (items.Count == 0)
        {
            return;
        }

        await using var commit = await EngineCommit.BeginAsync(database, cancellationToken);
        foreach (var item in items)
        {
            await commit.AddRunItemAsync(item, cancellationToken);
        }

        await commit.CommitAsync(cancellationToken);
    }

    private static HostResponse Response(FetchOutcome outcome, TimeSpan? latency) => outcome switch
    {
        FetchOutcome.Content or FetchOutcome.NotModified => new HostResponse(HostResponseKind.Success, latency),
        FetchOutcome.Transient { Reason: "rate_limited" or FetchOutcomes.Challenge, RetryAfter: var retryAfter } => new HostResponse(HostResponseKind.RateLimited, latency, retryAfter),
        FetchOutcome.Transient { Reason: "http.5xx" or "net.timeout" } or FetchOutcome.Gone { Reason: "http.404" } => new HostResponse(HostResponseKind.Failure, latency),
        _ => new HostResponse(HostResponseKind.Neutral, latency),
    };
}
