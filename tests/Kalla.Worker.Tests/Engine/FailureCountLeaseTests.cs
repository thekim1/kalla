using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Worker.Jobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A page's failure count in the fenced terminal commit (#1505, engine design §7.5): a known document's
/// <c>ConsecutiveFailures</c> goes up with the job's completion, so an execution that lost its lease counts nothing and the
/// execution that finishes the job counts the failure once. The count's reset when a fetch sees the page holds the lease in
/// the same statement, and a crawl fetch whose attempts ran out ends its claim in the fenced commit (#1519): a stale
/// execution writes neither.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class FailureCountLeaseTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    [Fact]
    public async Task A_failure_counted_by_an_execution_whose_commit_is_refused_is_not_counted_and_the_rerun_counts_it_once()
    {
        var failing = false;
        var hits = 0;
        var reclaimed = new TaskCompletionSource<JobLeaseId>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Uri? page = null;
        await using var site = await EngineKit.SiteAsync(async (name, _) =>
        {
            if (!Volatile.Read(ref failing) || name != "a")
            {
                return EngineKit.Html(EngineKit.Page("skola " + name));
            }

            if (Interlocked.Increment(ref hits) == 1)
            {
                // While the first execution fetches, the reaper takes its job back from this live instance (a late heartbeat).
                reclaimed.TrySetResult(await ReclaimFetchAsync(page!));
            }
            else
            {
                await gate.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }

            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        });
        page = site.Url("/p/a");
        var seed = await EngineKit.SeedUrlListAsync(database, [page]);
        // The heartbeat never ticks on its own: nothing cancels the first execution before its terminal commit, which must be
        // refused by the lease number itself.
        var logs = new FakeLogCollector();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, logs: logs, settings: WorkerHost.ManualHeartbeatSettings,
            services: WorkerHost.ManualHeartbeat);
        var running = worker.Services.GetRequiredService<RunningJobs>();
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(1);
            var before = await FailuresAsync(seed, page);

            Volatile.Write(ref failing, true);
            var runId = await EngineKit.SyncNowAsync(database, seed);
            var first = await reclaimed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            // The first execution's 401 is a failure of the known document, but its terminal commit is refused: nothing counted.
            await Commands.WaitUntilAsync(() => Task.FromResult(!running.Contains(first) && Volatile.Read(ref hits) == 2));
            // It reached its terminal commit and the fence refused it: it returned (no heartbeat cancels it), and the dispatcher's
            // completion of its success found the lease gone, as the commit's own fenced completion did.
            logs.GetSnapshot().Where(r => r.Category == typeof(JobDispatcher).FullName).Select(r => r.Message)
                .ShouldContain($"Job {first.JobId} (fetch) lost its lease {first.LeaseNumber} before its outcome was written");
            logs.GetSnapshot().ShouldNotContain(r => r.Message.Contains($"lost its lease {first.LeaseNumber}; it is cancelled", StringComparison.Ordinal));
            (await FailuresAsync(seed, page)).ShouldBe(before, "the refused commit counts no failure");
            (await FailedItemsAsync(runId)).ShouldBe(0);

            // The execution that leased the job again gets the same 401 and finishes the job: one failure, one item.
            gate.SetResult();
            (await EngineKit.WaitForRunAsync(database, runId)).Failed.ShouldBe(1);
            (await FailuresAsync(seed, page)).ShouldBe((short)(before + 1));
            (await FailedItemsAsync(runId)).ShouldBe(1);
            (await Sql.JobAsync(database.Connection(null), first.JobId)).Reclaims.ShouldBe((short)1);
        }
        finally
        {
            gate.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_stale_execution_that_sees_the_page_after_the_current_execution_counted_its_failure_resets_nothing(bool notModified)
    {
        const string etag = "\"v1\"";
        var failing = false;
        var hits = 0;
        var staleStatus = 0;
        var reclaimed = new TaskCompletionSource<JobLeaseId>(TaskCreationOptions.RunContinuationsAsynchronously);
        var stale = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Uri? page = null;
        await using var site = await EngineKit.SiteAsync(async (name, context) =>
        {
            if (Volatile.Read(ref failing) && name == "a")
            {
                if (Interlocked.Increment(ref hits) != 1)
                {
                    // The execution that leased the job again: a failure of the known document, committed with the job.
                    return Results.StatusCode(StatusCodes.Status401Unauthorized);
                }

                // The first execution's job is taken back while its request is open, and it is answered only after the current
                // execution has counted the failure and completed the job.
                reclaimed.TrySetResult(await ReclaimFetchAsync(page!));
                await stale.Task.WaitAsync(TimeSpan.FromSeconds(60));
            }

            if (notModified)
            {
                if (context.Request.Headers.IfNoneMatch == etag)
                {
                    context.Response.Headers.ETag = etag;
                    Volatile.Write(ref staleStatus, StatusCodes.Status304NotModified);
                    return Results.StatusCode(StatusCodes.Status304NotModified);
                }

                context.Response.Headers.ETag = etag;
            }

            Volatile.Write(ref staleStatus, StatusCodes.Status200OK);
            return EngineKit.Html(EngineKit.Page("skola " + name));
        });
        page = site.Url("/p/a");
        var seed = await EngineKit.SeedUrlListAsync(database, [page]);
        var logs = new FakeLogCollector();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, logs: logs, settings: WorkerHost.ManualHeartbeatSettings,
            services: WorkerHost.ManualHeartbeat);
        var running = worker.Services.GetRequiredService<RunningJobs>();
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(1);
            // Two failures from earlier runs.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "ConsecutiveFailures" = 2 WHERE "SourceId" = $1 AND "CanonicalIdentity" = $2
                """, seed.SourceId, page.AbsoluteUri);

            Volatile.Write(ref failing, true);
            var runId = await EngineKit.SyncNowAsync(database, seed);
            var first = await reclaimed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            // The current execution counts the 401 and finishes the job and the run while the first one's request is still open.
            (await EngineKit.WaitForRunAsync(database, runId)).Failed.ShouldBe(1);
            (await FailuresAsync(seed, page)).ShouldBe((short)3);
            running.Contains(first).ShouldBeTrue("the first execution still waits for its response");
            var items = await ItemsAsync(runId);

            // The first execution's page answers (in full, or 304 to its validator): it saw the page, but its lease is gone, so
            // the count stays as the current execution set it and nothing else is written.
            stale.SetResult();
            await Commands.WaitUntilAsync(() => Task.FromResult(!running.Contains(first)));
            Volatile.Read(ref staleStatus).ShouldBe(notModified ? StatusCodes.Status304NotModified : StatusCodes.Status200OK);
            (await FailuresAsync(seed, page)).ShouldBe((short)3, "a stale execution resets no failure count");
            (await ItemsAsync(runId)).ShouldBe(items);
            logs.GetSnapshot().Where(r => r.Category == typeof(JobDispatcher).FullName).Select(r => r.Message)
                .ShouldContain($"Job {first.JobId} (fetch) lost its lease {first.LeaseNumber} before its outcome was written");
        }
        finally
        {
            stale.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("/p/b", true)]
    [InlineData("/p/c", false)]
    public async Task A_stale_crawl_fetch_whose_attempts_ran_out_writes_nothing_and_the_current_execution_records_the_failure(string path, bool isSeed)
    {
        var maxAttempts = global::Kalla.Infrastructure.Jobs.JobClassPolicy.For(JobClasses.Fetch).MaxAttempts;
        var failing = false;
        var hits = 0;
        var reclaimed = new TaskCompletionSource<JobLeaseId>(TaskCreationOptions.RunContinuationsAsynchronously);
        var current = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Uri? page = null;
        await using var site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/robots.txt", (HttpContext context) =>
                Results.Text($"User-agent: *\nAllow: /\nSitemap: http://{TestSite.Host}:{context.Request.Host.Port}/sitemap.xml\n", "text/plain"));
            app.MapGet("/sitemap.xml", (HttpContext context) => Results.Content(
                """<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">""" +
                string.Concat(new[] { "/p/a", "/p/b" }.Select(u => $"<url><loc>http://{TestSite.Host}:{context.Request.Host.Port}{u}</loc></url>")) + "</urlset>",
                "application/xml"));
            app.MapGet("/", () => EngineKit.Html(EngineKit.Page("startsida", """<a href="/p/c">Mer om bygglov</a>""")));
            app.MapGet("/p/{name}", async (string name) =>
            {
                if (!Volatile.Read(ref failing) || "/p/" + name != path)
                {
                    return EngineKit.Html(EngineKit.Page("bygglov " + name));
                }

                var hit = Interlocked.Increment(ref hits);
                if (hit == maxAttempts)
                {
                    // The first execution's last attempt: its job is taken back while its request is open; its 5xx then uses its
                    // attempts up after it lost the lease.
                    reclaimed.TrySetResult(await ReclaimFetchAsync(page!));
                }
                else if (hit > maxAttempts)
                {
                    // The execution that leased the job again waits until the stale one is done.
                    await current.Task.WaitAsync(TimeSpan.FromSeconds(60));
                }

                return Results.StatusCode(StatusCodes.Status500InternalServerError);
            });
        });
        page = site.Url(path);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: WorkerHost.ManualHeartbeatSettings,
            services: WorkerHost.ManualHeartbeat);
        var running = worker.Services.GetRequiredService<RunningJobs>();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        Task? due = null;
        try
        {
            // Seeds /, /p/a, /p/b; /p/c is linked from the start page.
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(4);
            var failures = await FailuresAsync(seed, page);

            Volatile.Write(ref failing, true);
            var runId = await EngineKit.SyncNowAsync(database, seed);
            due = RetriesDueAsync(runId, stop.Token);
            var first = await reclaimed.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

            // The stale execution's abandon is refused with its terminal commit: the claim stays released, no seed failure, no item,
            // no failure counted. (The current execution's request, if it has started, waits.)
            await Commands.WaitUntilAsync(() => Task.FromResult(!running.Contains(first)), TimeSpan.FromSeconds(30));
            (await ClaimStateAsync(seed, page)).ShouldBe("released");
            (await SeedsFailedAsync(runId)).ShouldBe(0);
            (await FailedItemsAsync(runId)).ShouldBe(0);
            (await FailuresAsync(seed, page)).ShouldBe(failures);

            // The current execution's attempts run out on the same 5xx: it ends the claim, records the failed item (the page keeps
            // its failedInRun protection from not-seen) and counts the failure once, a seed's with the run's seed failures.
            current.SetResult();
            (await EngineKit.WaitForRunAsync(database, runId, TimeSpan.FromSeconds(60))).Failed.ShouldBe(1);
            (await FailedItemsAsync(runId)).ShouldBe(1);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "Identity" || ' ' || "Reason" FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'
                """, runId)).ShouldBe($"{page.AbsoluteUri} http.5xx");
            (await FailuresAsync(seed, page)).ShouldBe((short)(failures + 1));
            (await SeedsFailedAsync(runId)).ShouldBe(isSeed ? 1 : 0);
            (await ClaimStateAsync(seed, page)).ShouldBe("idle");
            Volatile.Read(ref hits).ShouldBe(maxAttempts + 1);
        }
        finally
        {
            current.TrySetResult();
            await stop.CancelAsync();
            if (due is not null)
            {
                await due;
            }

            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>
    /// The reaper's reclaim (engine design §9.4) of the running <c>fetch</c> job of <paramref name="url"/> alone, with its
    /// notification; returns the lease the reclaimed execution held.
    /// </summary>
    private async Task<JobLeaseId> ReclaimFetchAsync(Uri url)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            WITH reclaimed AS (
                UPDATE content."Jobs" j SET "Reclaims" = j."Reclaims" + 1, "LeaseNumber" = j."LeaseNumber" + 1,
                       "Attempts" = greatest(j."Attempts" - 1, 0), "State" = 'queued', "AvailableAt" = now(), "LeaseOwner" = NULL, "LeaseUntil" = NULL
                FROM content."CrawlFrontier" f
                WHERE j."Class" = 'fetch' AND j."State" = 'running' AND f."Url" = $1
                  AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
                RETURNING j."Id", j."LeaseNumber" - 1 AS "Held")
            SELECT r."Id", r."Held", pg_notify('rag_jobs', 'fetch') FROM reclaimed r
            """, connection) { Parameters = { new NpgsqlParameter { Value = url.AbsoluteUri } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue($"a running fetch job of {url}");
        return new JobLeaseId(reader.GetGuid(0), reader.GetInt32(1));
    }

    private Task<short> FailuresAsync(SourceSeed seed, Uri url) =>
        Sql.ScalarAsync<short>(database.Connection(null), """
            SELECT "ConsecutiveFailures" FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "CanonicalIdentity" = $2
            """, seed.SourceId, url.AbsoluteUri);

    private Task<long> ItemsAsync(Guid runId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1""", runId);

    /// <summary>The source's claim on the URL (<c>CrawlClaims.State</c>).</summary>
    private Task<string> ClaimStateAsync(SourceSeed seed, Uri url) =>
        Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT c."State" FROM content."CrawlClaims" c
            JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
            WHERE c."SourceId" = $1 AND f."Url" = $2
            """, seed.SourceId, url.AbsoluteUri);

    private Task<int> SeedsFailedAsync(Guid runId) =>
        Sql.ScalarAsync<int>(database.Connection(null), """SELECT "SeedsFailed" FROM content."CrawlRuns" WHERE "RunId" = $1""", runId);

    /// <summary>
    /// Until <paramref name="stop"/>, makes each fetch job of the run requeued on a 5xx due at once (the queue's back-off is 20 s
    /// and more), so a page's attempts run out within the test.
    /// </summary>
    private async Task RetriesDueAsync(Guid runId, CancellationToken stop)
    {
        while (!stop.IsCancellationRequested)
        {
            await Sql.ExecuteAsync(database.Connection(null), """
                WITH due AS (
                    UPDATE content."Jobs" SET "AvailableAt" = now()
                    WHERE "RunId" = $1 AND "Class" = 'fetch' AND "State" = 'queued' AND "LastError" = 'http.5xx' AND "AvailableAt" > now()
                    RETURNING 1)
                SELECT pg_notify('rag_jobs', 'fetch') FROM due LIMIT 1
                """, runId);
            try
            {
                await Task.Delay(100, stop);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private Task<long> FailedItemsAsync(Guid runId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'""", runId);
}
