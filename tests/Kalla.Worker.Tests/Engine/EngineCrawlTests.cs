using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Options;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Jobs;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The rest of P1a item 9's done-when (P1 README §3; engine design §19): a crawl source syncs the Kestrel test site
/// (robots.txt, a sitemap, linked pages) into live chunks against the FakeGateway and a second run is unchanged; its
/// <c>Runs.Report</c> carries the crawl report's sections and <c>rag.crawl.incomplete_runs</c> is recorded; a worker killed
/// between a crawl fetch and the document's commit loses no document and duplicates none; <c>reprocess</c> after a new
/// published version re-processes every live document without a request (and only re-keys when no stage changed);
/// <c>retry-failed</c> fetches only what failed, for a crawl and a URL list; <c>continue</c> takes over a crawl run's failed
/// rows with link discovery and proposes no <c>not-seen</c> deletion (#804); a fetch-phase continuation reconciles only
/// once the run's fetches are done; a fetch enqueued after its URL's job died gives the claim up without a request (#1584).
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class EngineCrawlTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private static readonly string LongText = string.Concat(Enumerable.Repeat(
        "Bygglov krävs för nya byggnader, tillbyggnader och vissa ändringar av fasaden. Handläggaren granskar ritningar och situationsplan. ", 40));

    private readonly ConcurrentDictionary<string, int> _hits = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _status = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, bool> _softMissing = new(StringComparer.Ordinal);
    private volatile bool _sitemapListsB = true;
    private volatile bool _withText;
    private volatile bool _linksDE;
    private volatile bool _linksE = true;
    private volatile bool _softNotFound;

    [Fact]
    public async Task A_crawl_syncs_the_site_into_live_chunks_with_its_report_and_a_second_run_is_unchanged()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        // The gauge is the maximum over every active crawl source: another test's incomplete run must not count here.
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        using var gauge = IncompleteRuns(worker);
        try
        {
            var firstId = await EngineKit.SyncNowAsync(database, seed);
            var first = await EngineKit.WaitForRunAsync(database, firstId);

            // Seeds: the start page and the sitemap's two pages; /p/c is reached by a link from the start page.
            first.ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4);
            (await EngineKit.LiveChunksAsync(database, seed)).ShouldBeGreaterThanOrEqualTo(4);
            (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);
            (await EngineKit.DuplicateSetsAsync(database, seed)).ShouldBe(0);
            (await OpenRowsAsync(seed)).ShouldBe(0);
            using (var report = await ReportAsync(firstId))
            {
                var completeness = report.RootElement.GetProperty("completeness");
                completeness.GetProperty("complete").GetBoolean().ShouldBeTrue();
                completeness.GetProperty("seeds").GetInt32().ShouldBe(3);
                completeness.GetProperty("seedsResolved").GetInt32().ShouldBe(3);
                completeness.GetProperty("consecutiveIncomplete").GetInt32().ShouldBe(0);
                completeness.GetProperty("alert").GetBoolean().ShouldBeFalse();
                report.RootElement.GetProperty("removalChecks").GetProperty("checked").GetInt32().ShouldBe(0);
                var demote = report.RootElement.GetProperty("demote").EnumerateArray().Single();
                demote.GetProperty("pattern").GetString().ShouldBe("**/p/a");
                demote.GetProperty("documents").GetInt32().ShouldBe(1);
                report.RootElement.GetProperty("mode").GetProperty("incremental").GetBoolean().ShouldBeFalse();
                report.RootElement.GetProperty("verdict").GetProperty("runFailure").ValueKind.ShouldBe(JsonValueKind.Null);
            }

            gauge.GetMeasurementSnapshot().Select(m => m.Value).ShouldContain(0);
            var sets = await SetsAsync(seed);

            var second = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));

            second.ShouldBe(new RunCounters(RunStates.Succeeded, 0, 0, 4, 0, 0, 0));
            (await SetsAsync(seed)).ShouldBe(sets);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Two_sources_on_one_host_in_one_window_send_one_request_per_page_and_the_second_sources_items_carry_fetch_shared()
    {
        await using var site = await SiteAsync();
        // Scheduled runs (the freshness window applies) with the night window open.
        var settings = new { startUrls = new[] { site.Url("/").AbsoluteUri }, crawlWindow = "00:00-00:00" };
        var one = await EngineKit.SeedCrawlAsync(database, settings);
        var two = await EngineKit.SeedCrawlAsync(database, settings);
        await EngineKit.PauseOtherSourcesAsync(database, one, two);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var firstId = await EngineKit.SyncNowAsync(database, one, trigger: RunTrigger.Schedule);
            var secondId = await EngineKit.SyncNowAsync(database, two, trigger: RunTrigger.Schedule);
            var first = await EngineKit.WaitForRunAsync(database, firstId);
            var second = await EngineKit.WaitForRunAsync(database, secondId);

            first.ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            second.ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            foreach (var page in new[] { "/", "/p/a", "/p/b", "/p/c" })
            {
                _hits.GetValueOrDefault(page).ShouldBe(1, page);
            }

            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg("Admitted"::text, ',' ORDER BY "Admitted") FROM content."CrawlRuns" WHERE "RunId" = ANY($1)
                """, (object)new[] { firstId, secondId })).ShouldBe("4,4");
            // Each page's one request served one run; the other run's item says it was served by it.
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(n::text, ',') FROM (
                    SELECT count(*) FILTER (WHERE "Reason" = 'fetch.shared') AS n FROM content."RunItems"
                    WHERE "RunId" = ANY($1) AND "Outcome" = 'added' GROUP BY "Identity") per_page
                """, (object)new[] { firstId, secondId })).ShouldBe("1,1,1,1");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1) AND "SharedRunId" IS NOT NULL
                """, (object)new[] { firstId, secondId })).ShouldBe(4);
            (await OpenRowsAsync(one)).ShouldBe(0);
            (await OpenRowsAsync(two)).ShouldBe(0);
            // This site's rows only: the database is shared with the class's other tests.
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."CrawlFrontier" WHERE "Url" LIKE $1 || '%' AND ("State" <> 'idle' OR "LeaseRunId" IS NOT NULL)
                """, site.Url("/").AbsoluteUri)).ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, one);
            await EngineKit.PauseAsync(database, two);
        }
    }

    [Fact]
    public async Task Two_sources_open_claims_of_one_url_are_served_by_one_fetch_job_and_a_run_outside_its_window_is_served_by_the_other()
    {
        await using var site = await SiteAsync();
        // A scheduled run whose window opens hours from now, and a manual run of another source on the same site (connectors §6.2, §6.5).
        var opens = TimeOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, Domain.StockholmTime.Zone).DateTime).AddHours(6);
        var closed = new { startUrls = new[] { site.Url("/").AbsoluteUri }, crawlWindow = $"{opens:HH:mm}-{opens.AddHours(1):HH:mm}" };
        var one = await EngineKit.SeedCrawlAsync(database, closed);
        var two = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        await EngineKit.PauseOtherSourcesAsync(database, one, two);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var waitingId = await EngineKit.SyncNowAsync(database, one, trigger: RunTrigger.Schedule);
            // Its listing done (the sitemap's pages and the start page, as the site serves them), its claims wait.
            await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<bool>(database.Connection(null), """
                SELECT EXISTS (SELECT 1 FROM content."Runs" WHERE "Id" = $1 AND "Phase" = 'fetch')
                   AND EXISTS (SELECT 1 FROM content."CrawlClaims" WHERE "RunId" = $1 AND "State" = 'pending')
                """, waitingId));
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Jobs" WHERE "Class" = 'fetch' AND "RunId" = $1
                """, waitingId)).ShouldBe(0, "outside its window the run releases nothing");

            var manualId = await EngineKit.SyncNowAsync(database, two, trigger: RunTrigger.Manual);
            (await EngineKit.WaitForRunAsync(database, manualId)).ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            await Commands.WaitUntilAsync(async () => await OpenRowsAsync(one) == 0);

            foreach (var page in new[] { "/", "/p/a", "/p/b", "/p/c" })
            {
                _hits.GetValueOrDefault(page).ShouldBe(1, page);
            }

            // One job per page, each serving both runs' claims: the waiting run's items are its own, served by the manual run's requests.
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT count(*) || ',' || count(DISTINCT "DedupKey") FROM content."Jobs" WHERE "Class" = 'fetch' AND "RunId" = ANY($1)
                """, (object)new[] { waitingId, manualId })).ShouldBe("4,4");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'added' AND "Reason" = 'fetch.shared'
                """, waitingId)).ShouldBe(4);
        }
        finally
        {
            await EngineKit.PauseAsync(database, one);
            await EngineKit.PauseAsync(database, two);
        }
    }

    [Fact]
    public async Task A_linked_page_whose_fetch_job_dies_ends_as_failed_and_keeps_its_document()
    {
        _linksDE = true;
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            // Seeds /, /p/a, /p/b; linked only from the start page (depth 1): /p/c, /p/d, /p/e.
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(6);
            // A 500: when the worker fetches /p/c before its job is killed, the job is retried (no 60-second host back-off as on
            // a 503), so it is queued again to be killed, and the run's fetch phase has time to look at the claim too.
            _status["/p/c"] = StatusCodes.Status500InternalServerError;

            // /p/c's job dies while queued (the reaper's reclaim cap, a worker that crashes on it).
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<long>(database.Connection(null), """
                WITH dead AS (
                    UPDATE content."Jobs" j SET "State" = 'dead', "CompletedAt" = now()
                    FROM content."CrawlFrontier" f
                    WHERE j."Class" = 'fetch' AND j."State" = 'queued' AND f."Url" = $1
                      AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
                    RETURNING 1)
                SELECT count(*) FROM dead
                """, site.Url("/p/c").AbsoluteUri) == 1);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            // The releaser gives its claim up the way a fetch whose attempts ran out ends: a failed item, so the page's document
            // is protected (§13.1), not a not-seen candidate of a traversal that looks complete.
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg("Identity" || ' ' || "Reason", E'\n') FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'
                """, runId)).ShouldBe($"{site.Url("/p/c").AbsoluteUri} fetch.abandoned");
            run.ProposedDeletions.ShouldBe(0);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."DeletionProposals" WHERE "RunId" = $1
                """, runId)).ShouldBe(0);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(6);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_start_page_whose_fetch_job_dies_is_a_failed_seed()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);

            // The start page (depth 0) answers 500 and its job dies: the releaser's give-up counts a failed seed (#1482).
            _status["/"] = StatusCodes.Status500InternalServerError;
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await KillQueuedFetchAsync(site.Url("/"), runId);
            await EngineKit.WaitForRunAsync(database, runId);
            (await FailedItemsAsync(runId)).ShouldBe([$"{site.Url("/").AbsoluteUri} fetch.abandoned"]);
            (await SeedsFailedAsync(runId)).ShouldBe(1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_removal_check_whose_fetch_job_dies_is_a_failed_item_and_no_failed_seed()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);

            // /p/b leaves the sitemap: its removal check (depth 0 too) answers 500 and its job dies. A failed item and no failed
            // seed: a removal check is no seed (#1482).
            _sitemapListsB = false;
            _status["/p/b"] = StatusCodes.Status500InternalServerError;
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await KillQueuedFetchAsync(site.Url("/p/b"), runId);
            await EngineKit.WaitForRunAsync(database, runId);
            (await FailedItemsAsync(runId)).ShouldBe([$"{site.Url("/p/b").AbsoluteUri} fetch.abandoned"]);
            (await SeedsFailedAsync(runId)).ShouldBe(0);
            // Not "failed in the run" either (a removal check never is): the complete traversal's reconcile treats the URL as
            // not seen, as after a removal check whose 5xx used up its attempts.
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "Outcome" || ' ' || "Reason" FROM content."RunItems" WHERE "RunId" = $1 AND "Identity" = $2 AND "Outcome" = 'deleted'
                """, runId, site.Url("/p/b").AbsoluteUri)).ShouldBe("deleted not-seen");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_url_lists_page_whose_fetch_job_dies_is_a_failed_item_of_its_document_or_of_its_url_without_one()
    {
        var failing = new ConcurrentDictionary<string, bool>(StringComparer.Ordinal);
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(failing.ContainsKey(name)
            ? Results.StatusCode(StatusCodes.Status500InternalServerError)
            : EngineKit.Html(EngineKit.Page("skola " + name))));
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            // /p/b has no document yet: its give-up is a failed item of its URL (#1482).
            failing["b"] = true;
            var first = await EngineKit.SyncNowAsync(database, seed);
            await KillQueuedFetchAsync(site.Url("/p/b"));
            (await EngineKit.WaitForRunAsync(database, first)).Added.ShouldBe(1, await ItemsAndJobsAsync(first));
            (await FailedItemAsync(first)).ShouldBe((site.Url("/p/b").AbsoluteUri, (Guid?)null, "fetch.abandoned"));

            // /p/a has one: its give-up is a failed item of that document, by its canonical identity, and its failures count.
            failing.Clear();
            failing["a"] = true;
            var (documentId, identity, failures) = await DocumentOfAsync(seed, site.Url("/p/a"));
            var second = await EngineKit.SyncNowAsync(database, seed);
            await KillQueuedFetchAsync(site.Url("/p/a"));
            await EngineKit.WaitForRunAsync(database, second);
            (await FailedItemAsync(second)).ShouldBe((identity, (Guid?)documentId, "fetch.abandoned"));
            (await DocumentOfAsync(seed, site.Url("/p/a"))).ShouldBe((documentId, identity, (short)(failures + 1)));
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_url_lists_fetch_enqueued_after_its_urls_job_died_fetches_nothing_and_gives_the_claim_up()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await FetchAfterDeathGivesUpAsync(site, seed, added: 1);
    }

    [Fact]
    public async Task A_crawls_fetch_enqueued_after_its_urls_job_died_fetches_nothing_and_gives_the_claim_up()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await FetchAfterDeathGivesUpAsync(site, seed, added: 3);
    }

    [Fact]
    public async Task A_give_up_ends_the_claim_of_a_running_run_without_a_pipeline_version_whose_fetches_are_passed_over()
    {
        var hits = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        await using var site = await EngineKit.SiteAsync((name, _) =>
        {
            hits.AddOrUpdate(name, 1, (_, n) => n + 1);
            return Task.FromResult(EngineKit.Html(EngineKit.Page("skola " + name)));
        });
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        // The run is opened before its sync job runs, without a pipeline version (the sync job finds its run by its id).
        var sync = new Domain.Ports.JobRequest(JobClasses.Sync, seed.DepartmentId, seed.Classification,
            Pipelines.Json.ContractJson.Serialize(new SyncPayload { SourceId = seed.SourceId, Kind = SyncKind.Sync, Trigger = RunTrigger.Manual }))
        {
            DedupKey = JobDedupKeys.Sync(seed.SourceId),
            Priority = 10,
        };
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);

            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "PipelineVersionId", "SettingsHashes", "Phase", "State",
                                            "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd", "StartedAt")
                SELECT $1, $2, $3, 'sync', 'manual', NULL, r."SettingsHashes", 'list', 'running', 0, 0, 0, 0, 0, 0, 0, now()
                FROM content."Runs" r WHERE r."SourceId" = $2 ORDER BY r."StartedAt" DESC LIMIT 1
                """, sync.Id, seed.SourceId, seed.Classification);
            (await database.Queue(RagDatabase.Admin).EnqueueAsync([sync], null, Ct)).ShouldContain(sync.Id);

            // Its fetches are passed over: both URLs' jobs end with nothing fetched and no item.
            try
            {
                await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<long>(database.Connection(null), """
                    SELECT count(DISTINCT "DedupKey") FROM content."Jobs" WHERE "RunId" = $1 AND "Class" = 'fetch' AND "State" = 'succeeded'
                    """, sync.Id) == 2);
            }
            catch (TimeoutException e)
            {
                throw new TimeoutException((await Sql.ScalarAsync<string?>(database.Connection(null), """
                    SELECT string_agg("Class" || ' ' || "State" || ' ' || coalesce("LastError", '-'), E'\n') FROM content."Jobs" WHERE "RunId" = $1 OR "Id" = $1
                    """, sync.Id)) + "\n" + await Sql.ScalarAsync<string?>(database.Connection(null), """
                    SELECT "Phase" || ' ' || "State" FROM content."Runs" WHERE "Id" = $1
                    """, sync.Id) + "\n" + await worker.WorkSinceStartAsync(database), e);
            }

            // /p/b's fetch then fails for good: the give-up reads no pipeline and ends the claim with a failed item of its document.
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."Jobs" ("Id", "Class", "DepartmentId", "Classification", "Payload", "MaxAttempts", "DedupKey", "State", "RunId", "EnqueuedAt", "CompletedAt")
                SELECT gen_random_uuid(), 'fetch', NULL, f."Classification", '{}', 5, 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex'),
                       'dead', $2, now(), now()
                FROM content."CrawlFrontier" f WHERE f."Url" = $1
                """, site.Url("/p/b").AbsoluteUri, sync.Id);
            await Commands.WaitUntilAsync(async () => await FailedItemsTextAsync(sync.Id) is not null);

            var (documentId, identity, _) = await DocumentOfAsync(seed, site.Url("/p/b"));
            (await FailedItemAsync(sync.Id)).ShouldBe((identity, (Guid?)documentId, "fetch.abandoned"));
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1""", sync.Id))
                .ShouldBe(1, "the passed-over fetch of /p/a leaves no item");
            (hits["a"], hits["b"]).ShouldBe((1, 1), "nothing was fetched in the run without a version");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            // The reset keeps runs and claims: a run left running would keep its released claims in every later test's releaser.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Runs" SET "State" = 'cancelled' WHERE "Id" = $1 AND "State" = 'running'
                """, sync.Id);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."CrawlClaims" WHERE "RunId" = $1""", sync.Id);
        }
    }

    [Fact]
    public async Task A_url_that_leaves_the_sitemap_gets_the_removal_check_and_its_404_deletes_the_document()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            _sitemapListsB = false;
            _status["/p/b"] = StatusCodes.Status404NotFound;

            var runId = await EngineKit.SyncNowAsync(database, seed);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.ShouldBe(new RunCounters(RunStates.Succeeded, 0, 0, 3, 1, 0, 0));
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(3);
            using var report = await ReportAsync(runId);
            var removal = report.RootElement.GetProperty("removalChecks");
            removal.GetProperty("checked").GetInt32().ShouldBe(1);
            removal.GetProperty("gone").GetInt32().ShouldBe(1);
            removal.GetProperty("goneByReason").GetProperty("http.404").GetInt32().ShouldBe(1);
            report.RootElement.GetProperty("completeness").GetProperty("seeds").GetInt32().ShouldBe(2, "a removal check is no seed");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."CrawlClaims" WHERE "SourceId" = $1 AND "RunId" = $2 AND "RemovalCheck" AND "Depth" = 0
                """, seed.SourceId, runId)).ShouldBe(1, "the removal check is flagged at depth 0");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_linked_page_that_fails_keeps_its_document_while_one_no_longer_reached_is_not_seen()
    {
        _linksDE = true;
        _softNotFound = true;
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            // Seeds /, /p/a, /p/b; linked only from the start page: /p/c, /p/d, /p/e.
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(6);
            _status["/p/c"] = StatusCodes.Status403Forbidden;
            _softMissing["/p/d"] = true;
            _linksE = false;

            var runId = await EngineKit.SyncNowAsync(database, seed);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.Failed.ShouldBe(2);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg("Identity" || ' ' || "Reason", E'\n' ORDER BY "Identity") FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'
                """, runId)).ShouldBe($"{site.Url("/p/c").AbsoluteUri} http.403\n{site.Url("/p/d").AbsoluteUri} http.soft_404");
            using (var report = await ReportAsync(runId))
            {
                report.RootElement.GetProperty("completeness").GetProperty("complete").GetBoolean().ShouldBeTrue();
                report.RootElement.GetProperty("completeness").GetProperty("failedProtected").GetInt32().ShouldBe(2);
            }

            // The failed pages keep their documents and content; the page no longer linked is the only not-seen candidate.
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(d."CanonicalIdentity" || ' ' || p."Reason", E'\n') FROM content."DeletionProposals" p
                JOIN content."Documents" d ON d."Id" = p."DocumentId" WHERE p."RunId" = $1
                """, runId)).ShouldBe($"{site.Url("/p/e").AbsoluteUri} not-seen");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Documents"
                WHERE "SourceId" = $1 AND "CanonicalIdentity" = ANY($2) AND "DeletedAt" IS NULL AND "LiveChunkSetId" IS NOT NULL
                """, seed.SourceId, new[] { site.Url("/p/c").AbsoluteUri, site.Url("/p/d").AbsoluteUri })).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_incremental_run_is_recorded_on_crawl_runs_and_the_next_runs_history_reads_it_from_there()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        // An incremental run stays incremental only when the host's profile marks lastmod reliable.
        await ApplySiteProfileAsync(seed, TestSite.Host, new Pipelines.SiteProfiles.SiteProfile { MainRoot = "main", LastmodReliable = true });
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var fullId = await EngineKit.SyncNowAsync(database, seed);
            (await EngineKit.WaitForRunAsync(database, fullId)).Added.ShouldBe(4);
            var incrementalId = await EngineKit.SyncNowAsync(database, seed, incremental: true);
            (await EngineKit.WaitForRunAsync(database, incrementalId)).State.ShouldBe(RunStates.Succeeded);
            var nextId = await EngineKit.SyncNowAsync(database, seed);
            await EngineKit.WaitForRunAsync(database, nextId);

            (await CrawlRunIncrementalAsync(fullId)).ShouldBeFalse();
            (await CrawlRunIncrementalAsync(incrementalId)).ShouldBeTrue();
            (await CrawlRunIncrementalAsync(nextId)).ShouldBeFalse();
            // Without the Report's mode the history still knows the incremental run: it reads CrawlRuns.Incremental.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Runs" SET "Report" = "Report" - 'mode' WHERE "Id" = $1""", incrementalId);
            var history = await worker.Services.GetRequiredService<RunStore>().CrawlHistoryAsync(seed.SourceId, nextId, Ct);
            history.Select(h => h.Incremental).ShouldBe([true, false]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Classification" = $1 AND "Host" = $2""",
                seed.Classification, TestSite.Host);
        }
    }

    [Fact]
    public async Task A_worker_killed_between_a_crawl_fetch_and_its_commit_loses_no_document_and_duplicates_none()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        var gate = new StageBlobGate();
        try
        {
            var first = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, services: services =>
                services.AddSingleton<IBlobStore>(sp => new GatedBlobStore(new EnvelopeBlobStore(sp.GetRequiredService<BlobEnvelope>(),
                    new FileSystemBlobStore(sp.GetRequiredService<IOptions<BlobStoreOptions>>(), sp.GetRequiredService<TimeProvider>())), gate)));
            var runId = await EngineKit.SyncNowAsync(database, seed);
            // A fetch job has fetched its page and stands in its segment, before the document's commit.
            await gate.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            var fetched = await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Jobs" WHERE "RunId" = $1 AND "Class" = 'fetch' AND "State" = 'running'
                """, runId);
            fetched.ShouldBeGreaterThan(0);
            await first.KillAsync();

            await using var second = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4, "every page is live");
            (await EngineKit.DocumentsAsync(database, seed, live: false)).ShouldBe(4, "no duplicate documents");
            (await EngineKit.DuplicateSetsAsync(database, seed)).ShouldBe(0);
            (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);
            (await OpenRowsAsync(seed)).ShouldBe(0);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Jobs" WHERE "RunId" = $1 AND "Class" = 'fetch' AND "Reclaims" > 0 AND "State" = 'succeeded' AND "Attempts" = 1
                """, runId)).ShouldBeGreaterThan(0, "a fetch was reclaimed from the killed worker without losing an attempt");
        }
        finally
        {
            gate.Open();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Reprocess_after_a_new_version_reprocesses_every_live_document_without_fetching()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            var requests = _hits.Values.Sum();
            var smaller = await EngineKit.PublishAsync(database, seed, "website", """{"chunkTokens":300}""");

            var runId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.ShouldBe(new RunCounters(RunStates.Succeeded, 0, 4, 0, 0, 0, 0));
            _hits.Values.Sum().ShouldBe(requests, "a reprocess never fetches");
            (await LiveVersionsAsync(seed)).ShouldBe([smaller]);
            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Kind" || '/' || "Trigger" FROM content."Runs" WHERE "Id" = $1""", runId))
                .ShouldBe("reprocess/publish");
            (await EngineKit.DuplicateSetsAsync(database, seed)).ShouldBe(0);
            (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);

            // A version whose change no HTML stage reads (OCR is for the parser route): every set is only re-keyed.
            var sets = await SetsAsync(seed);
            var relabel = await EngineKit.PublishAsync(database, seed, "website", """{"chunkTokens":300,"ocr":"off"}""");
            var rekeyId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.Publish);

            (await EngineKit.WaitForRunAsync(database, rekeyId)).ShouldBe(new RunCounters(RunStates.Succeeded, 0, 0, 4, 0, 0, 0));
            (await SetsAsync(seed)).ShouldBe(sets);
            (await LiveVersionsAsync(seed)).ShouldBe([relabel]);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'unchanged' AND "Reason" = 'version.unaffected'
                """, rekeyId)).ShouldBe(4);
            _hits.Values.Sum().ShouldBe(requests);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_new_site_profile_version_reprocesses_only_the_hosts_html_documents()
    {
        _withText = true;
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(5);
            var before = await LiveSetsAsync(seed);
            var requests = _hits.Values.Sum();
            // What edit-site-profile applies (#115): a manual version of the host's profile that strips the contact line.
            const string host = TestSite.Host;
            var version = await ApplySiteProfileAsync(seed, host,
                new Pipelines.SiteProfiles.SiteProfile { MainRoot = "main", Boilerplate = new() { Selectors = [".kontakt"] } });

            var runId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess, RunTrigger.SiteProfile);
            var run = await EngineKit.WaitForRunAsync(database, runId);

            // Four HTML pages are extracted again with the new version; the text file is only re-keyed to it.
            run.ShouldBe(new RunCounters(RunStates.Succeeded, 0, 4, 1, 0, 0, 0));
            _hits.Values.Sum().ShouldBe(requests, "a reprocess never fetches");
            var after = await LiveSetsAsync(seed);
            foreach (var (url, set) in after)
            {
                if (url.EndsWith(".txt", StringComparison.Ordinal))
                {
                    set.ShouldBe(before[url], "the text file keeps its set");
                }
                else
                {
                    set.ShouldNotBe(before[url], $"{url} gets a new chunk set");
                }
            }

            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId"
                WHERE d."SourceId" = $1 AND c."DeletedAt" IS NULL AND c."Text" LIKE '%Kontakta oss%'
                """, seed.SourceId)).ShouldBe(0, "the new profile's boilerplate is gone from the live chunks");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."ChunkSets" s JOIN content."Documents" d ON d."LiveChunkSetId" = s."Id"
                WHERE d."SourceId" = $1 AND s."SiteProfileVersionId" = $2
                """, seed.SourceId, version)).ShouldBe(5);
            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Kind" || '/' || "Trigger" FROM content."Runs" WHERE "Id" = $1""", runId))
                .ShouldBe("reprocess/site-profile");
            (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);
            (await EngineKit.DuplicateSetsAsync(database, seed)).ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            // The key has no port (SiteProfileHost), so the profile would reach every later test on the test site.
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Classification" = $1 AND "Host" = $2""",
                seed.Classification, TestSite.Host);
        }
    }

    [Fact]
    public async Task A_path_include_on_a_host_with_an_identity_rule_keeps_its_node_id_documents_and_checks_one_that_left_the_sitemap()
    {
        // P1a item 20: include matches the path form, documents keep the node id; a node-id document is neither
        // scope-narrowed by the path include nor spared the removal check when it leaves the sitemap.
        var tag = Guid.NewGuid().ToString("N");
        var listsB = true;
        var bGone = false;
        await using var site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/robots.txt", (HttpContext context) =>
                Results.Text($"User-agent: *\nAllow: /\nSitemap: http://{TestSite.Host}:{context.Request.Host.Port}/sitemap.xml\n", "text/plain"));
            app.MapGet("/sitemap.xml", (HttpContext context) => Results.Content(
                """<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">"""
                + (listsB ? $"<url><loc>http://{TestSite.Host}:{context.Request.Host.Port}/sektion/sida-b.4.20000000000b.html</loc><lastmod>2026-01-15</lastmod></url>" : string.Empty)
                + $"<url><loc>http://{TestSite.Host}:{context.Request.Host.Port}/annan/sida-c.4.30000000000c.html</loc><lastmod>2026-01-15</lastmod></url></urlset>",
                "application/xml"));
            app.MapGet("/sektion", () => EngineKit.Html(EngineKit.Page($"sektion {tag}",
                """<a href="/sektion/sida-a.4.10000000000a.html">A</a> <a href="/sektion/under/sida-a.4.10000000000a.html">A igen</a> <a href="/annan/sida-d.4.40000000000d.html">D</a>""")));
            // Sitevision serves a node under any path that ends in its id (the crawler requests the path as found, #228).
            app.MapGet("/{**path}", (string path) => Sitevision.NodeOf(path) switch
            {
                "4.20000000000b.html" when bGone => Results.NotFound(),
                ("4.10000000000a.html" or "4.20000000000b.html" or "4.30000000000c.html" or "4.40000000000d.html") and var node => EngineKit.Html(EngineKit.Page($"nod {node} {tag}")),
                _ => Results.NotFound(),
            });
        });
        var section = $"{TestSite.Host}:{site.Port}/sektion";
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/sektion").AbsoluteUri }, include = new[] { section, section + "/**" } });
        await ApplySiteProfileAsync(seed, TestSite.Host, new Pipelines.SiteProfiles.SiteProfile
        {
            MainRoot = "main",
            IdentityRule = new() { Pattern = @"^/(?:.*/)?(?:[^/]+\.)?(?<id>[0-9]+\.[0-9a-f]{10,})\.html$", Replacement = "/${id}.html", Verified = true },
        });
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var first = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));

            first.ShouldBe(new RunCounters(RunStates.Succeeded, 3, 0, 0, 0, 0, 0), "the start page, A (two paths, one node) and B from the sitemap");
            (await IdentitiesAsync(seed)).ShouldBe([site.Url("/4.10000000000a.html").AbsoluteUri, site.Url("/4.20000000000b.html").AbsoluteUri, site.Url("/sektion").AbsoluteUri]);

            listsB = false;
            bGone = true;
            var runId = await EngineKit.SyncNowAsync(database, seed);
            var second = await EngineKit.WaitForRunAsync(database, runId);

            second.ShouldBe(new RunCounters(RunStates.Succeeded, 0, 0, 2, 1, 0, 0), "B left the sitemap: its removal check finds the 404");
            using var report = await ReportAsync(runId);
            report.RootElement.GetProperty("removalChecks").GetProperty("gone").GetInt32().ShouldBe(1);
            (await IdentitiesAsync(seed)).ShouldBe([site.Url("/4.10000000000a.html").AbsoluteUri, site.Url("/sektion").AbsoluteUri]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Classification" = $1 AND "Host" = $2""",
                seed.Classification, TestSite.Host);
        }
    }

    [Fact]
    public async Task Retry_failed_on_a_crawl_fetches_only_the_failed_page_and_the_incomplete_traversal_is_reported()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        using var gauge = IncompleteRuns(worker);
        try
        {
            _status["/p/b"] = StatusCodes.Status403Forbidden;
            var firstId = await EngineKit.SyncNowAsync(database, seed);
            var first = await EngineKit.WaitForRunAsync(database, firstId);

            first.ShouldBe(new RunCounters(RunStates.Degraded, 3, 0, 0, 0, 1, 0));
            using (var report = await ReportAsync(firstId))
            {
                var completeness = report.RootElement.GetProperty("completeness");
                completeness.GetProperty("complete").GetBoolean().ShouldBeFalse();
                completeness.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).ShouldContain("crawl.seeds_failed");
                completeness.GetProperty("seedsFailed").GetInt32().ShouldBe(1);
                completeness.GetProperty("consecutiveIncomplete").GetInt32().ShouldBe(1);
            }

            gauge.GetMeasurementSnapshot().Select(m => m.Value).ShouldContain(1);
            _status.Clear();
            var before = new Dictionary<string, int>(_hits, StringComparer.Ordinal);

            var retryId = await EngineKit.SyncNowAsync(database, seed, SyncKind.RetryFailed);
            var retry = await EngineKit.WaitForRunAsync(database, retryId);

            retry.ShouldBe(new RunCounters(RunStates.Succeeded, 1, 0, 0, 0, 0, 0));
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4);
            _hits["/p/b"].ShouldBe(before["/p/b"] + 1);
            foreach (var path in new[] { "/", "/p/a", "/p/c" })
            {
                _hits[path].ShouldBe(before[path], $"{path} did not fail and is not fetched again");
            }

            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Kind" FROM content."Runs" WHERE "Id" = $1""", retryId)).ShouldBe(RunKinds.RetryFailed);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Continue_takes_over_the_failed_start_page_discovers_its_links_and_proposes_no_not_seen_deletion()
    {
        _linksDE = true;
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            // The start page fails, so its links (/p/c, /p/d, /p/e) are never found; the sitemap's /p/a and /p/b are.
            _status["/"] = StatusCodes.Status403Forbidden;
            var firstId = await EngineKit.SyncNowAsync(database, seed);
            (await EngineKit.WaitForRunAsync(database, firstId)).ShouldBe(new RunCounters(RunStates.Degraded, 2, 0, 0, 0, 1, 0));
            _status.Clear();
            _sitemapListsB = false; // a complete traversal now would make /p/b a not-seen candidate; a continue run never does
            var before = new Dictionary<string, int>(_hits, StringComparer.Ordinal);

            var continueId = await EngineKit.SyncNowAsync(database, seed, SyncKind.Continue, continuesRunId: firstId);
            var run = await EngineKit.WaitForRunAsync(database, continueId);

            run.ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            _hits["/"].ShouldBe(before["/"] + 1);
            foreach (var path in new[] { "/p/c", "/p/d", "/p/e" })
            {
                _hits[path].ShouldBe(1, $"{path} is found through the start page's links");
            }

            foreach (var path in new[] { "/p/a", "/p/b" })
            {
                _hits[path].ShouldBe(before[path], $"{path} did not fail and is not fetched again");
            }

            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Kind" || ' ' || "ContinuesRunId" FROM content."Runs" WHERE "Id" = $1""", continueId))
                .ShouldBe($"{RunKinds.Continue} {firstId}");
            using (var report = await ReportAsync(continueId))
            {
                var continued = report.RootElement.GetProperty("continued");
                continued.GetProperty("from").GetGuid().ShouldBe(firstId);
                (continued.GetProperty("open").GetInt32(), continued.GetProperty("failed").GetInt32(), continued.GetProperty("dropped").GetInt32(),
                    continued.GetProperty("admitted").GetInt32()).ShouldBe((0, 1, 0, 1));
                var completeness = report.RootElement.GetProperty("completeness");
                completeness.GetProperty("complete").GetBoolean().ShouldBeFalse();
                completeness.GetProperty("reasons").EnumerateArray().Select(r => r.GetString()).ShouldContain("crawl.continued");
            }

            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."DeletionProposals" WHERE "RunId" = $1""", continueId)).ShouldBe(0);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(6);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Retry_failed_on_a_url_list_fetches_only_the_failed_url()
    {
        var hits = new ConcurrentDictionary<string, int>(StringComparer.Ordinal);
        var failing = true;
        await using var site = await EngineKit.SiteAsync((name, _) =>
        {
            hits.AddOrUpdate(name, 1, (_, n) => n + 1);
            return Task.FromResult(name == "b" && Volatile.Read(ref failing) ? Results.StatusCode(StatusCodes.Status403Forbidden) : EngineKit.Html(EngineKit.Page("skola " + name)));
        });
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/b")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).ShouldBe(new RunCounters(RunStates.Degraded, 1, 0, 0, 0, 1, 0));
            Volatile.Write(ref failing, false);

            var retry = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.RetryFailed));

            retry.ShouldBe(new RunCounters(RunStates.Succeeded, 1, 0, 0, 0, 0, 0));
            hits["a"].ShouldBe(1, "the URL that did not fail is not fetched again");
            hits["b"].ShouldBe(2);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_fetch_phase_continuation_while_the_runs_fetches_are_in_flight_does_not_reconcile_before_them()
    {
        // The finalizer can find the run with no job between a top-up's release and its enqueue; its fetch-phase continuation
        // may then run after the fetches were enqueued, and their dedup keys drop its enqueues. Reconciling then would see
        // the rows still open (an incomplete traversal) and miss the documents the run did not see.
        var tag = Guid.NewGuid().ToString("N");
        var pages = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/robots.txt", (HttpContext context) =>
                Results.Text($"User-agent: *\nAllow: /\nSitemap: http://{TestSite.Host}:{context.Request.Host.Port}/sitemap.xml\n", "text/plain"));
            app.MapGet("/sitemap.xml", () => Results.Content(
                """<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9"></urlset>""", "application/xml"));
            app.MapGet("/", () => EngineKit.Html(EngineKit.Page($"startsida {tag}", """<a href="/p/1">Ett</a> <a href="/p/2">Två</a>""")));
            app.MapGet("/p/{name}", async (string name) =>
            {
                reached.TrySetResult();
                await pages.Task;
                return EngineKit.Html(EngineKit.Page($"bygglov {name} {tag}"));
            });
        });
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            var continuation = SyncJobs.Continuation(seed.SourceId, runId, seed.DepartmentId, seed.Classification, RunKinds.Sync, RunTriggers.Manual,
                SyncPhase.Fetch);
            (await database.Queue(RagDatabase.Worker).EnqueueAsync([continuation], null, Ct)).ShouldContain(continuation.Id);
            await WaitForJobAsync(continuation.Id);

            (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Phase" FROM content."Runs" WHERE "Id" = $1""", runId))
                .ShouldBe(RunPhases.Fetch, "the run's fetches are still running");

            pages.SetResult();
            (await EngineKit.WaitForRunAsync(database, runId)).ShouldBe(new RunCounters(RunStates.Succeeded, 3, 0, 0, 0, 0, 0));
            using var report = await ReportAsync(runId);
            report.RootElement.GetProperty("completeness").GetProperty("complete").GetBoolean().ShouldBeTrue();
        }
        finally
        {
            pages.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private static object Settings(TestSite site) => new
    {
        startUrls = new[] { site.Url("/").AbsoluteUri },
        demote = new[] { new { pattern = "**/p/a", factor = 0.5 } },
    };

    private async Task<TestSite> SiteAsync() => await TestSite.StartAsync(app =>
    {
        app.MapGet("/robots.txt", (HttpContext context) =>
            Results.Text($"User-agent: *\nAllow: /\nSitemap: http://{TestSite.Host}:{context.Request.Host.Port}/sitemap.xml\n", "text/plain"));
        app.MapGet("/sitemap.xml", (HttpContext context) => Results.Content(Sitemap(context.Request.Host.Port), "application/xml"));
        app.MapGet("/", () => Page("/", "startsida", """<a href="/p/c">Mer om bygglov</a>""" + (_withText ? """ <a href="/filer/regler.txt">Regler</a>""" : string.Empty)
            + (_linksDE ? """ <a href="/p/d">Avgifter</a>""" + (_linksE ? """ <a href="/p/e">Blanketter</a>""" : string.Empty) : string.Empty)));
        app.MapGet("/p/{name}", (string name) => Page("/p/" + name, "bygglov " + name, string.Empty));
        app.MapGet("/filer/regler.txt", () =>
        {
            _hits.AddOrUpdate("/filer/regler.txt", 1, (_, n) => n + 1);
            return Results.Text("Regler för bygglov\n\n" + LongText, "text/plain; charset=utf-8");
        });
        // Every other path: the "page not found" page, with a 200 on a soft-404 host (the crawl's probe reads it).
        // A removal check asks with HEAD, which only the fallback answers: a status set for the path holds for it too.
        app.MapFallback((HttpContext context) => _status.TryGetValue(context.Request.Path, out var status)
            ? Results.StatusCode(status)
            : NotFound(_softNotFound ? StatusCodes.Status200OK : StatusCodes.Status404NotFound));
    });

    private static IResult NotFound(int status) =>
        Results.Content(EngineKit.Page("Sidan hittades inte"), "text/html; charset=utf-8", statusCode: status);

    private IResult Page(string path, string title, string links)
    {
        _hits.AddOrUpdate(path, 1, (_, n) => n + 1);
        if (_softMissing.ContainsKey(path))
        {
            return NotFound(StatusCodes.Status200OK);
        }

        return _status.TryGetValue(path, out var status)
            ? Results.StatusCode(status)
            : EngineKit.Html(EngineKit.Page(title, links + """ <span class="kontakt">Kontakta oss på telefon 090-16 10 00.</span> """ + LongText));
    }

    private string Sitemap(int? port)
    {
        var urls = _sitemapListsB ? new[] { "/p/a", "/p/b" } : ["/p/a"];
        return """<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">""" +
            string.Concat(urls.Select(u => $"<url><loc>http://{TestSite.Host}:{port}{u}</loc><lastmod>2026-01-15</lastmod></url>")) + "</urlset>";
    }

    /// <summary>Waits for the URL's queued fetch job and kills it (dead), as the reaper's reclaim cap or a crashing worker would.</summary>
    private async Task KillQueuedFetchAsync(Uri url, Guid runId)
    {
        try
        {
            await KillQueuedFetchAsync(url);
        }
        catch (TimeoutException e)
        {
            throw new TimeoutException($"No queued fetch job of {url}.\n{await ItemsAndJobsAsync(runId)}\n--\n" + await Sql.ScalarAsync<string?>(database.Connection(null), """
                SELECT string_agg(f."Url" || ' ' || c."State" || ' ' || c."Depth", E'\n') FROM content."CrawlClaims" c
                JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash" WHERE c."RunId" = $1
                """, runId), e);
        }
    }

    private Task KillQueuedFetchAsync(Uri url) =>
        Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<long>(database.Connection(null), """
            WITH dead AS (
                UPDATE content."Jobs" j SET "State" = 'dead', "CompletedAt" = now()
                FROM content."CrawlFrontier" f
                WHERE j."Class" = 'fetch' AND j."State" = 'queued' AND f."Url" = $1
                  AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
                RETURNING 1)
            SELECT count(*) FROM dead
            """, url.AbsoluteUri) == 1);

    /// <summary>
    /// The race of #1584 without its timing: a run's fetch phase reads /p/b's claim as not failed, the URL's job dies, and the
    /// phase enqueues a fetch of it, which the dead job's key no longer blocks. That fetch makes no request and gives the
    /// claim up (connectors §6.3).
    /// </summary>
    private async Task FetchAfterDeathGivesUpAsync(TestSite site, SourceSeed seed, int added)
    {
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            // A 500: a job that fetched /p/b before it is caught is retried, so it is queued again to be caught.
            _status["/p/b"] = StatusCodes.Status500InternalServerError;
            var runId = await EngineKit.SyncNowAsync(database, seed);
            var (fetch, requests) = await ReplaceQueuedFetchAsync(site.Url("/p/b"));
            // Its first attempt ended: done, or queued again after a request.
            await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<bool>(database.Connection(null), """
                SELECT "State" NOT IN ('queued', 'running') OR ("State" = 'queued' AND "Attempts" > 0) FROM content."Jobs" WHERE "Id" = $1
                """, fetch), TimeSpan.FromSeconds(60));
            _hits.GetValueOrDefault("/p/b").ShouldBe(requests, "a URL whose fetch failed for good is not fetched again");

            (await EngineKit.WaitForRunAsync(database, runId)).Added.ShouldBe(added, await ItemsAndJobsAsync(runId));
            (await FailedItemsAsync(runId)).ShouldBe([$"{site.Url("/p/b").AbsoluteUri} fetch.abandoned"]);
            // The enqueued fetch gave the claim up itself and kept that in its payload; the releaser enqueued no give-up job.
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "State" || ' ' || coalesce("Payload" ->> 'giveUp', '-') FROM content."Jobs" WHERE "Id" = $1
                """, fetch)).ShouldBe("succeeded fetch.abandoned");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Jobs"
                WHERE "Class" = 'fetch' AND "RunId" = $1 AND "DedupKey" = (SELECT "DedupKey" FROM content."Jobs" WHERE "Id" = $2)
                """, runId, fetch)).ShouldBe(2, "the dead job and the one that gave the claim up");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>
    /// Waits for the URL's queued fetch job, then in one statement kills it (dead) and enqueues a plain fetch of the URL, as a
    /// run's fetch phase does when it read the claim while the job was still queued; the releaser cannot come between. Returns
    /// the new job and the URL's requests so far.
    /// </summary>
    private async Task<(Guid Job, int Requests)> ReplaceQueuedFetchAsync(Uri url)
    {
        var replaced = (Job: Guid.Empty, Requests: 0);
        await Commands.WaitUntilAsync(async () =>
        {
            // Read first: a job caught queued has made its requests (a 5xx is retried no sooner than 16 s later).
            var requests = _hits.GetValueOrDefault(url.AbsolutePath);
            var job = await Sql.ScalarAsync<Guid>(database.Connection(null), """
                WITH dead AS (
                    UPDATE content."Jobs" j SET "State" = 'dead', "CompletedAt" = now()
                    FROM content."CrawlFrontier" f
                    WHERE j."Class" = 'fetch' AND j."State" = 'queued' AND f."Url" = $1
                      AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
                    RETURNING j.*),
                added AS (
                    INSERT INTO content."Jobs" ("Id", "Class", "Priority", "DepartmentId", "TeamId", "Classification", "DedupKey", "Payload",
                                                "MaxAttempts", "RunId")
                    SELECT gen_random_uuid(), "Class", "Priority", "DepartmentId", "TeamId", "Classification", "DedupKey", "Payload",
                           "MaxAttempts", "RunId"
                    FROM dead
                    RETURNING "Id")
                SELECT "Id" FROM added, pg_notify('rag_jobs', 'fetch')
                """, url.AbsoluteUri);
            replaced = (job, requests);
            return job != Guid.Empty;
        }, TimeSpan.FromSeconds(60));
        return replaced;
    }

    private Task<string?> FailedItemsTextAsync(Guid runId) =>
        Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT string_agg("Identity" || ' ' || "Reason", E'\n' ORDER BY "Identity") FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'
            """, runId);

    /// <summary>The run's items and fetch jobs, for an assertion's message.</summary>
    private async Task<string> ItemsAndJobsAsync(Guid runId) =>
        await Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT string_agg("Identity" || ' ' || "Outcome" || ' ' || coalesce("Reason", '-') || ' ' || coalesce("DocumentId"::text, '-'), E'\n')
            FROM content."RunItems" WHERE "RunId" = $1
            """, runId) + "\n--\n" + await Sql.ScalarAsync<string?>(database.Connection(null), """
            SELECT string_agg("DedupKey" || ' ' || "State" || ' ' || "Attempts" || ' ' || coalesce("Payload"->>'giveUp', '-') || ' ' || coalesce("LastError", '-'), E'\n' ORDER BY "EnqueuedAt")
            FROM content."Jobs" WHERE "Class" = 'fetch' AND "RunId" = $1
            """, runId);

    private async Task<string[]> FailedItemsAsync(Guid runId) => (await FailedItemsTextAsync(runId))?.Split('\n') ?? [];

    /// <summary>The run's one failed item: its identity, document and reason.</summary>
    private async Task<(string Identity, Guid? DocumentId, string Reason)> FailedItemAsync(Guid runId)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT "Identity", "DocumentId", "Reason" FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'
            """, connection) { Parameters = { new Npgsql.NpgsqlParameter { Value = runId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue("a failed item");
        var item = (reader.GetString(0), reader.IsDBNull(1) ? (Guid?)null : reader.GetGuid(1), reader.GetString(2));
        (await reader.ReadAsync(Ct)).ShouldBeFalse("one failed item");
        return item;
    }

    /// <summary>The URL's document: its id, canonical identity and <c>ConsecutiveFailures</c>.</summary>
    private async Task<(Guid Id, string Identity, short Failures)> DocumentOfAsync(SourceSeed seed, Uri url)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT "Id", "CanonicalIdentity", "ConsecutiveFailures" FROM content."Documents"
            WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "CanonicalIdentity" = $2
            """, connection) { Parameters = { new Npgsql.NpgsqlParameter { Value = seed.SourceId }, new Npgsql.NpgsqlParameter { Value = url.AbsoluteUri } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue($"a document of {url}");
        return (reader.GetGuid(0), reader.GetString(1), reader.GetInt16(2));
    }

    private Task<int> SeedsFailedAsync(Guid runId) =>
        Sql.ScalarAsync<int>(database.Connection(null), """SELECT "SeedsFailed" FROM content."CrawlRuns" WHERE "RunId" = $1""", runId);

    private async Task<JsonDocument> ReportAsync(Guid runId) =>
        JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "Report"::text FROM content."Runs" WHERE "Id" = $1""", runId));

    /// <summary>Applies a new manual version of the (level, host) profile as <c>edit-site-profile</c> does; returns the version.</summary>
    private async Task<Guid> ApplySiteProfileAsync(SourceSeed seed, string host, Pipelines.SiteProfiles.SiteProfile profile)
    {
        var profileId = Guid.CreateVersion7();
        var version = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "PresetId", "UpdatedAt") VALUES ($1, $2, $3, NULL, now())
            """, profileId, seed.Classification, host);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
            VALUES ($1, $2, 1, $3::jsonb, 'manual', 'applied', 'test', now(), now(), 'test')
            """, version, profileId, Pipelines.Json.ContractJson.Serialize(profile));
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "AppliedVersionId" = $1 WHERE "Id" = $2""", version, profileId);
        return version;
    }

    /// <summary>The source's live documents' identities, in order.</summary>
    private async Task<List<string>> IdentitiesAsync(SourceSeed seed)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT "CanonicalIdentity" FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL ORDER BY "CanonicalIdentity"
            """, connection) { Parameters = { new Npgsql.NpgsqlParameter { Value = seed.SourceId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var identities = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            identities.Add(reader.GetString(0));
        }

        return identities;
    }

    private async Task<Dictionary<string, Guid>> LiveSetsAsync(SourceSeed seed)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT "CanonicalIdentity", "LiveChunkSetId" FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "LiveChunkSetId" IS NOT NULL
            """, connection) { Parameters = { new Npgsql.NpgsqlParameter { Value = seed.SourceId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var sets = new Dictionary<string, Guid>(StringComparer.Ordinal);
        while (await reader.ReadAsync(Ct))
        {
            sets[reader.GetString(0)] = reader.GetGuid(1);
        }

        return sets;
    }

    private async Task WaitForJobAsync(Guid jobId)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "State" FROM content."Jobs" WHERE "Id" = $1""", jobId) is "queued" or "running")
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw new TimeoutException($"Job {jobId} did not finish.");
            }

            await Task.Delay(100, Ct);
        }
    }

    /// <summary>The values <paramref name="worker"/>'s own meter records on <c>rag.crawl.incomplete_runs</c> (other hosts' meters are ignored).</summary>
    private static MetricCollector<int> IncompleteRuns(WorkerHost worker) =>
        new(worker.Services.GetRequiredService<IMeterFactory>(), Microsoft.Extensions.Hosting.Extensions.TelemetryName, "rag.crawl.incomplete_runs");

    private Task<bool> CrawlRunIncrementalAsync(Guid runId) =>
        Sql.ScalarAsync<bool>(database.Connection(null), """SELECT "Incremental" FROM content."CrawlRuns" WHERE "RunId" = $1""", runId);

    private Task<long> OpenRowsAsync(SourceSeed seed) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."CrawlClaims" WHERE "SourceId" = $1 AND "State" <> 'idle'""", seed.SourceId);

    private Task<long> SetsAsync(SourceSeed seed) =>
        Sql.ScalarAsync<long>(database.Connection(null),
            """SELECT count(*) FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId" WHERE d."SourceId" = $1""", seed.SourceId);

    private async Task<IReadOnlyList<Guid>> LiveVersionsAsync(SourceSeed seed)
    {
        await using var connection = new Npgsql.NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new Npgsql.NpgsqlCommand("""
            SELECT DISTINCT s."PipelineVersionId" FROM content."ChunkSets" s JOIN content."Documents" d ON d."LiveChunkSetId" = s."Id"
            WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL
            """, connection) { Parameters = { new Npgsql.NpgsqlParameter { Value = seed.SourceId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var versions = new List<Guid>();
        while (await reader.ReadAsync(Ct))
        {
            versions.Add(reader.GetGuid(0));
        }

        return versions;
    }
}

/// <summary>Holds the first write of a stage output (a fetch job's segment, after its page was fetched) until opened.</summary>
internal sealed class StageBlobGate
{
    private readonly TaskCompletionSource _open = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public TaskCompletionSource Blocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Open() => _open.TrySetResult();

    public async Task WaitAsync(BlobKey key, CancellationToken cancellationToken)
    {
        if (key.Area != "stages" || _open.Task.IsCompleted)
        {
            return;
        }

        Blocked.TrySetResult();
        await _open.Task.WaitAsync(cancellationToken);
    }
}

internal sealed class GatedBlobStore(IBlobStore inner, StageBlobGate gate) : IBlobStore
{
    public async Task<BlobWriteResult> PutAsync(BlobKey key, Stream content, long? length, CancellationToken cancellationToken)
    {
        await gate.WaitAsync(key, cancellationToken);
        return await inner.PutAsync(key, content, length, cancellationToken);
    }

    public Task<Stream?> OpenReadAsync(BlobKey key, BlobRange? range, CancellationToken cancellationToken) => inner.OpenReadAsync(key, range, cancellationToken);

    public Task<bool> ExistsAsync(BlobKey key, CancellationToken cancellationToken) => inner.ExistsAsync(key, cancellationToken);

    public Task<BlobWriteResult> PromoteAsync(BlobKey from, BlobKey to, CancellationToken cancellationToken) => inner.PromoteAsync(from, to, cancellationToken);

    public Task DeleteAsync(BlobKey key, CancellationToken cancellationToken) => inner.DeleteAsync(key, cancellationToken);

    public Task DeletePrefixAsync(BlobKey prefix, CancellationToken cancellationToken) => inner.DeletePrefixAsync(prefix, cancellationToken);

    public IAsyncEnumerable<BlobInfo> ListAsync(BlobKey prefix, CancellationToken cancellationToken) => inner.ListAsync(prefix, cancellationToken);
}
