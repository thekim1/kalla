using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The shared crawl frontier (A-50; connectors design §6.1, §6.2): two crawl sources on one host send one request per page and
/// the source served by the other's request carries <c>fetch.shared</c>, both runs' page counts exact; a URL fetched within the
/// freshness window is served without a request while a manual run fetches it; a removal check rides on another source's
/// <c>GET</c> (its document <c>Gone</c> on a 404, kept on a 200), and a URL that left every source's sitemap gets a <c>HEAD</c>.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class SharedFrontierTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string Always = "00:00-00:00";

    private readonly ConcurrentDictionary<string, int> _gets = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _heads = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _status = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, string[]> _sitemaps = new(StringComparer.Ordinal);
    private volatile TaskCompletionSource? _hold;
    private volatile TaskCompletionSource? _held;

    [Fact]
    public async Task Two_sources_on_one_host_in_one_window_send_one_request_per_page_and_the_served_items_carry_fetch_shared()
    {
        await using var site = await SiteAsync();
        _sitemaps["a"] = ["/p/a", "/p/b"];
        var first = await EngineKit.SeedCrawlAsync(database, Settings(site, "a"));
        var second = await EngineKit.SeedCrawlAsync(database, Settings(site, "a"));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var runs = await Task.WhenAll(
                EngineKit.SyncNowAsync(database, first, trigger: RunTrigger.Schedule), EngineKit.SyncNowAsync(database, second, trigger: RunTrigger.Schedule));
            foreach (var run in runs)
            {
                (await EngineKit.WaitForRunAsync(database, run)).ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
                (await AdmittedAsync(run)).ShouldBe(4, "each run counts its own pages exactly");
            }

            foreach (var page in new[] { "/", "/p/a", "/p/b", "/p/c" })
            {
                _gets.GetValueOrDefault(page).ShouldBe(1, $"one request for {page}, whichever source sent it");
            }

            // Every page was requested by one run and served to the other from that response.
            (await SharedItemsAsync(runs[0]) + await SharedItemsAsync(runs[1])).ShouldBe(4);
            (await EngineKit.DocumentsAsync(database, first)).ShouldBe(4);
            (await EngineKit.DocumentsAsync(database, second)).ShouldBe(4);
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."CrawlFrontier" WHERE "Url" = $1""", site.Url("/p/a").AbsoluteUri)).ShouldBe(1, "one frontier row per URL");
        }
        finally
        {
            await EngineKit.PauseAsync(database, first);
            await EngineKit.PauseAsync(database, second);
        }
    }

    [Fact]
    public async Task A_url_fetched_within_the_freshness_window_is_served_without_a_request_and_a_manual_run_fetches_it()
    {
        await using var site = await SiteAsync();
        _sitemaps["a"] = ["/p/a", "/p/b"];
        var first = await EngineKit.SeedCrawlAsync(database, Settings(site, "a"));
        var second = await EngineKit.SeedCrawlAsync(database, Settings(site, "a"));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, first, trigger: RunTrigger.Schedule))).Added.ShouldBe(4);
            _gets.Values.Sum().ShouldBe(4);

            // A scheduled run of another source within 12 hours: every page from the frontier's last responses, no request.
            var served = await EngineKit.SyncNowAsync(database, second, trigger: RunTrigger.Schedule);
            (await EngineKit.WaitForRunAsync(database, served)).ShouldBe(new RunCounters(RunStates.Succeeded, 4, 0, 0, 0, 0, 0));
            _gets.Values.Sum().ShouldBe(4, "no page was requested again");
            (await SharedItemsAsync(served)).ShouldBe(4);

            // A manual run has no freshness window: it fetches every page.
            var manual = await EngineKit.SyncNowAsync(database, second, trigger: RunTrigger.Manual);
            (await EngineKit.WaitForRunAsync(database, manual)).ShouldBe(new RunCounters(RunStates.Succeeded, 0, 0, 4, 0, 0, 0));
            _gets.Values.Sum().ShouldBe(8);
            (await SharedItemsAsync(manual)).ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, first);
            await EngineKit.PauseAsync(database, second);
        }
    }

    [Theory]
    [InlineData(StatusCodes.Status404NotFound)]
    [InlineData(StatusCodes.Status200OK)]
    public async Task A_url_that_left_one_sources_sitemap_is_answered_by_the_others_get(int status)
    {
        await using var site = await SiteAsync();
        _sitemaps["a"] = ["/p/a", "/p/x"];
        _sitemaps["b"] = ["/p/b", "/p/x"];
        var left = await EngineKit.SeedCrawlAsync(database, Settings(site, "a"));
        var listing = await EngineKit.SeedCrawlAsync(database, Settings(site, "b"));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, left))).Added.ShouldBe(4);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, listing))).Added.ShouldBe(4);
            _sitemaps["a"] = ["/p/a"];
            if (status != StatusCodes.Status200OK)
            {
                _status["/p/x"] = status;
            }

            // The listing source's GET of /p/x is held while the other source's run admits its removal check of the URL.
            _gets.Clear();
            _heads.Clear();
            _held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var listingRun = await EngineKit.SyncNowAsync(database, listing);
            await _held.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            var leftRun = await EngineKit.SyncNowAsync(database, left);
            await WaitForRemovalCheckAsync(leftRun);
            _hold.TrySetResult();

            await EngineKit.WaitForRunAsync(database, listingRun);
            var checkedRun = await EngineKit.WaitForRunAsync(database, leftRun);
            _gets.GetValueOrDefault("/p/x").ShouldBe(1, "one GET answers both sources");
            _heads.GetValueOrDefault("/p/x").ShouldBe(0, "an ordinary claim on the URL needs the GET");
            var live = await LiveAsync(left, "/p/x");
            if (status == StatusCodes.Status404NotFound)
            {
                checkedRun.Deleted.ShouldBe(1);
                live.ShouldBeFalse("a 404 makes the removal check's document Gone");
            }
            else
            {
                checkedRun.Deleted.ShouldBe(0);
                live.ShouldBeTrue("a 200 counts as reached");
                (await SharedItemsAsync(leftRun)).ShouldBeGreaterThanOrEqualTo(1, "the removal check was served by the other source's GET");
            }

            // Now it leaves the other sitemap too: the next check is a HEAD alone.
            _sitemaps["b"] = ["/p/b"];
            _status["/p/x"] = StatusCodes.Status404NotFound;
            _gets.Clear();
            _heads.Clear();
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, listing));
            _heads.GetValueOrDefault("/p/x").ShouldBe(1);
            _gets.GetValueOrDefault("/p/x").ShouldBe(0);
            (await LiveAsync(listing, "/p/x")).ShouldBeFalse();
        }
        finally
        {
            _hold?.TrySetResult();
            await EngineKit.PauseAsync(database, left);
            await EngineKit.PauseAsync(database, listing);
        }
    }

    private static object Settings(TestSite site, string sitemap) => new
    {
        startUrls = new[] { site.Url("/").AbsoluteUri },
        sitemaps = new[] { site.Url($"/sitemap-{sitemap}.xml").AbsoluteUri },
        crawlWindow = Always,
    };

    private async Task<TestSite> SiteAsync() => await TestSite.StartAsync(app =>
    {
        app.MapGet("/robots.txt", () => Results.Text("User-agent: *\nAllow: /\n", "text/plain"));
        app.MapGet("/sitemap-{name}.xml", (string name, HttpContext context) => Results.Content(
            """<?xml version="1.0" encoding="UTF-8"?><urlset xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">""" +
            string.Concat(_sitemaps.GetValueOrDefault(name, []).Select(u => $"<url><loc>http://{TestSite.Host}:{context.Request.Host.Port}{u}</loc><lastmod>2026-01-15</lastmod></url>")) +
            "</urlset>", "application/xml"));
        app.MapMethods("/", ["GET", "HEAD"], (HttpRequest request) => PageAsync(request.HttpContext, "/", """<a href="/p/c">Mer om bygglov</a>"""));
        app.MapMethods("/p/{name}", ["GET", "HEAD"], (string name, HttpContext context) => PageAsync(context, "/p/" + name, string.Empty));
        app.MapFallback(() => Results.Content(EngineKit.Page("Sidan hittades inte"), "text/html; charset=utf-8", statusCode: StatusCodes.Status404NotFound));
    });

    private async Task<IResult> PageAsync(HttpContext context, string path, string links)
    {
        var head = HttpMethods.IsHead(context.Request.Method);
        (head ? _heads : _gets).AddOrUpdate(path, 1, (_, n) => n + 1);
        if (!head && path == "/p/x" && _hold is { } hold)
        {
            _held?.TrySetResult();
            await hold.Task;
        }

        return _status.TryGetValue(path, out var status)
            ? Results.StatusCode(status)
            : EngineKit.Html(EngineKit.Page("bygglov " + path, links));
    }

    private Task<int> AdmittedAsync(Guid runId) =>
        Sql.ScalarAsync<int>(database.Connection(null), """SELECT "Admitted" FROM content."CrawlRuns" WHERE "RunId" = $1""", runId);

    private Task<long> SharedItemsAsync(Guid runId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Reason" = 'fetch.shared'""", runId);

    private Task<bool> LiveAsync(SourceSeed seed, string path) =>
        Sql.ScalarAsync<bool>(database.Connection(null), """
            SELECT EXISTS (SELECT 1 FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%' || $2 AND "DeletedAt" IS NULL)
            """, seed.SourceId, path);

    private async Task WaitForRemovalCheckAsync(Guid runId)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (!await Sql.ScalarAsync<bool>(database.Connection(null),
            """SELECT EXISTS (SELECT 1 FROM content."CrawlClaims" WHERE "RunId" = $1 AND "RemovalCheck")""", runId))
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(60))
            {
                throw new TimeoutException("The removal check was not admitted.");
            }

            await Task.Delay(100, Ct);
        }
    }
}
