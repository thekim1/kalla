using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Kalla.Domain.Entities;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A crawled page that fails for good counts towards <c>persistent-failure</c> as a URL list's does (connectors design §5.4,
/// §13.1; #1505): its attempts used up on a 5xx, or the releaser's give-up, raise its document's <c>ConsecutiveFailures</c>
/// in the job's fenced terminal commit, once per failing job; a page seen again resets the count.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class CrawlFailureCountTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _status = new(StringComparer.Ordinal);
    private readonly TaskCompletionSource _held = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string? _hold;

    [Fact]
    public async Task A_crawled_page_answering_5xx_until_its_attempts_run_out_in_four_runs_over_14_days_gets_a_persistent_failure_proposal()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        var page = site.Url("/p/c");
        try
        {
            // Seeds /, /p/a, /p/b; /p/c is linked from the start page.
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            var documentId = await DocumentIdAsync(seed, page);
            (await FailuresAsync(documentId)).ShouldBe((short)0);

            _status["/p/c"] = StatusCodes.Status500InternalServerError;
            for (var run = 1; run <= DeletionCandidatesRuns; run++)
            {
                // Four runs over 14 days: the document was last seen 3.5 days further back before each run (the reconcile reads
                // LastSeenAt against its own clock), so the fourth run's reconcile finds it 14 days unseen.
                await Sql.ExecuteAsync(database.Connection(null), """
                    UPDATE content."Documents" SET "LastSeenAt" = "LastSeenAt" - interval '84 hours' WHERE "Id" = $1
                    """, documentId);
                var hits = _hits.GetValueOrDefault("/p/c");
                var runId = await EngineKit.SyncNowAsync(database, seed);
                await WaitForRunWithRetriesDueAsync(runId);

                // The page's attempts ran out on the 5xx: a failed item of its document, and one failure more.
                (_hits["/p/c"] - hits).ShouldBe(JobClassPolicyFetchAttempts, "every attempt of the run's fetch job was a request");
                (await FailedItemsAsync(runId)).ShouldBe($"{page.AbsoluteUri} {documentId} http.5xx");
                (await FailuresAsync(documentId)).ShouldBe((short)run, $"after failing run {run}");
                // Under the breaker's pause limit: a paused host would end the page skipped, which counts nothing.
                (await PausedHostsAsync(runId)).ShouldBeNull($"no host paused in run {run}");
                (await SkippedItemsAsync(runId)).ShouldBe(0);

                (await ProposalsAsync(runId)).ShouldBe(run < DeletionCandidatesRuns ? null : $"{documentId} persistent-failure",
                    $"a persistent-failure proposal only after four failing runs (run {run})");
            }
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_page_the_releaser_gives_up_on_counts_once_and_a_second_run_of_the_committed_give_up_adds_nothing()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        var page = site.Url("/p/b");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            var documentId = await DocumentIdAsync(seed, page);
            var failures = await FailuresAsync(documentId);

            // /p/b answers 500 and its job dies while queued, so the releaser gives its claim up. /p/a's request is held, so the run
            // is still running when the give-up's job runs again.
            _status["/p/b"] = StatusCodes.Status500InternalServerError;
            _hold = "/p/a";
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await KillQueuedFetchAsync(page);
            var giveUp = await GiveUpJobAsync(runId);
            await Commands.WaitUntilAsync(async () => (await Sql.JobAsync(database.Connection(null), giveUp)).State == JobStates.Succeeded, TimeSpan.FromSeconds(30));

            // The give-up's commit: a failed item of the document, and one failure more.
            (await FailedItemsAsync(runId)).ShouldBe($"{page.AbsoluteUri} {documentId} fetch.abandoned");
            (await FailuresAsync(documentId)).ShouldBe((short)(failures + 1));
            (await EngineKit.RunAsync(database, runId))!.State.ShouldBe(RunStates.Running);

            // The same job runs again after its commit (as when the reaper takes it back from a worker that died before the
            // dispatcher completed it): the claim is no longer released, so nothing more is counted.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Jobs" SET "State" = 'queued', "CompletedAt" = NULL, "AvailableAt" = now(), "LeaseOwner" = NULL, "LeaseUntil" = NULL,
                       "Reclaims" = "Reclaims" + 1, "LeaseNumber" = "LeaseNumber" + 1
                WHERE "Id" = $1 AND "State" = 'succeeded'
                """, giveUp);
            await Sql.ExecuteAsync(database.Connection(null), "SELECT pg_notify('rag_jobs', 'fetch')");
            await Commands.WaitUntilAsync(async () => (await Sql.JobAsync(database.Connection(null), giveUp)).State == JobStates.Succeeded, TimeSpan.FromSeconds(30));
            (await EngineKit.RunAsync(database, runId))!.State.ShouldBe(RunStates.Running, "the second run of the give-up ran inside the run");

            _held.TrySetResult();
            await EngineKit.WaitForRunAsync(database, runId);
            (await FailedItemsAsync(runId)).ShouldBe($"{page.AbsoluteUri} {documentId} fetch.abandoned");
            (await FailuresAsync(documentId)).ShouldBe((short)(failures + 1), "one give-up counts once");
        }
        finally
        {
            _held.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_crawled_page_seen_again_resets_its_failure_count()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        var page = site.Url("/p/c");
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            var documentId = await DocumentIdAsync(seed, page);

            // Two runs whose 5xx uses the page's attempts up: two failures.
            _status["/p/c"] = StatusCodes.Status500InternalServerError;
            for (var run = 1; run <= 2; run++)
            {
                await WaitForRunWithRetriesDueAsync(await EngineKit.SyncNowAsync(database, seed));
                (await FailuresAsync(documentId)).ShouldBe((short)run);
            }

            // The page answers again (unchanged): seen, and the count starts over.
            _status.Clear();
            var seen = await EngineKit.SyncNowAsync(database, seed);
            (await EngineKit.WaitForRunAsync(database, seen)).Failed.ShouldBe(0);
            (await FailuresAsync(documentId)).ShouldBe((short)0);
            (await DocumentIdAsync(seed, page)).ShouldBe(documentId);
            (await ProposalsAsync(seen)).ShouldBeNull();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private const int DeletionCandidatesRuns = global::Kalla.Worker.Connectors.Deletion.DeletionCandidates.PersistentFailureRuns;

    /// <summary>A fetch job's attempts (<c>JobClassPolicy</c>).</summary>
    private static int JobClassPolicyFetchAttempts => global::Kalla.Infrastructure.Jobs.JobClassPolicy.For(JobClasses.Fetch).MaxAttempts;

    private static object Settings(TestSite site) => new { startUrls = new[] { site.Url("/").AbsoluteUri } };

    private async Task<TestSite> SiteAsync() => await TestSite.StartAsync(app =>
    {
        app.MapGet("/robots.txt", (HttpContext context) =>
            Results.Text($"User-agent: *\nAllow: /\nSitemap: http://{TestSite.Host}:{context.Request.Host.Port}/sitemap.xml\n", "text/plain"));
        app.MapGet("/sitemap.xml", (HttpContext context) => Results.Content(
            """<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">""" +
            string.Concat(new[] { "/p/a", "/p/b" }.Select(u => $"<url><loc>http://{TestSite.Host}:{context.Request.Host.Port}{u}</loc></url>")) + "</urlset>",
            "application/xml"));
        app.MapGet("/", () => PageAsync("/", "startsida", """<a href="/p/c">Mer om bygglov</a>"""));
        app.MapGet("/p/{name}", (string name) => PageAsync("/p/" + name, "bygglov " + name, string.Empty));
    });

    private async Task<IResult> PageAsync(string path, string title, string links)
    {
        _hits.AddOrUpdate(path, 1, (_, n) => n + 1);
        if (_hold == path)
        {
            await _held.Task.WaitAsync(TimeSpan.FromSeconds(60));
        }

        return _status.TryGetValue(path, out var status) ? Results.StatusCode(status) : EngineKit.Html(EngineKit.Page(title, links));
    }

    /// <summary>
    /// Waits for the run to finish, making each fetch job requeued on a 5xx due at once (the queue's back-off is 20 s and
    /// more), so a page's attempts run out within the test.
    /// </summary>
    private async Task WaitForRunWithRetriesDueAsync(Guid runId)
    {
        var waited = Stopwatch.StartNew();
        while (await EngineKit.RunAsync(database, runId) is null or { State: RunStates.Running })
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(90), $"run {runId} finishes");
            await Sql.ExecuteAsync(database.Connection(null), """
                WITH due AS (
                    UPDATE content."Jobs" SET "AvailableAt" = now()
                    WHERE "RunId" = $1 AND "Class" = 'fetch' AND "State" = 'queued' AND "LastError" = 'http.5xx' AND "AvailableAt" > now()
                    RETURNING 1)
                SELECT pg_notify('rag_jobs', 'fetch') FROM due LIMIT 1
                """, runId);
            await Task.Delay(100, Ct);
        }
    }

    /// <summary>Waits for the URL's queued fetch job and kills it (dead), as the reaper's reclaim cap or a crashing worker would.</summary>
    private Task KillQueuedFetchAsync(Uri url) =>
        Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<long>(database.Connection(null), """
            WITH dead AS (
                UPDATE content."Jobs" j SET "State" = 'dead', "CompletedAt" = now()
                FROM content."CrawlFrontier" f
                WHERE j."Class" = 'fetch' AND j."State" = 'queued' AND f."Url" = $1
                  AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
                RETURNING 1)
            SELECT count(*) FROM dead
            """, url.AbsoluteUri) == 1, TimeSpan.FromSeconds(30));

    /// <summary>The run's give-up job (<c>FetchPayload.GiveUp</c>), once the releaser has enqueued it.</summary>
    private async Task<Guid> GiveUpJobAsync(Guid runId)
    {
        Guid? job = null;
        await Commands.WaitUntilAsync(async () => (job = await Sql.ScalarAsync<Guid?>(database.Connection(null), """
            SELECT "Id" FROM content."Jobs" WHERE "RunId" = $1 AND "Class" = 'fetch' AND "Payload"->>'giveUp' IS NOT NULL
            """, runId)) is not null, TimeSpan.FromSeconds(30));
        return job!.Value;
    }

    /// <summary>The URL's live document.</summary>
    private async Task<Guid> DocumentIdAsync(SourceSeed seed, Uri url)
    {
        var id = await Sql.ScalarAsync<Guid?>(database.Connection(null), """
            SELECT "Id" FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "CanonicalIdentity" = $2
            """, seed.SourceId, url.AbsoluteUri);
        id.ShouldNotBeNull($"a live document of {url}");
        return id.Value;
    }

    private Task<short> FailuresAsync(Guid documentId) =>
        Sql.ScalarAsync<short>(database.Connection(null), """SELECT "ConsecutiveFailures" FROM content."Documents" WHERE "Id" = $1""", documentId);

    /// <summary>The run's failed items as <c>identity document reason</c>, one per line; null when there are none.</summary>
    private Task<string?> FailedItemsAsync(Guid runId) =>
        Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT string_agg("Identity" || ' ' || coalesce("DocumentId"::text, '-') || ' ' || "Reason", E'\n' ORDER BY "Identity")
            FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'
            """, runId);

    private Task<long> SkippedItemsAsync(Guid runId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'skipped'""", runId);

    private Task<string?> PausedHostsAsync(Guid runId) =>
        Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT nullif("PausedHosts"::text, '{}') FROM content."CrawlRuns" WHERE "RunId" = $1
            """, runId);

    /// <summary>The run's deletion proposals as <c>document reason</c>, one per line; null when there are none.</summary>
    private Task<string?> ProposalsAsync(Guid runId) =>
        Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT string_agg("DocumentId"::text || ' ' || "Reason", E'\n' ORDER BY "DocumentId") FROM content."DeletionProposals" WHERE "RunId" = $1
            """, runId);
}
