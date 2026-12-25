using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// The shared crawl frontier (A-50; connectors design §6.1, §6.2): two sources on one fixture host, each with a sitemap of
/// its own, traversed in one window send one request per page and the second is served from that response with
/// <c>fetch.shared</c>, each run's page count exact; the freshness window serves a URL fetched less than 12 hours ago
/// without a request, and a manual run fetches it; a removal check is one source's claim, so a URL that left one source's
/// sitemap but not the other's is fetched once with a <c>GET</c> that answers both, and one that left both is checked with
/// <c>HEAD</c>. Every rule has a negative proof.
/// </summary>
public sealed class SharedFrontierTests : IAsyncLifetime
{
    private static readonly StoredResponse Html = new("text/html", 1, null, Domain.Entities.FetchModes.Http)
    {
        SourceSettings = ContractJson.Serialize(new CrawlSettings { StartUrls = ["http://site.test/"] }),
    };

    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, bool>> _sitemaps = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _status = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _hits = new();
    private readonly ConcurrentQueue<string> _conditional = new();
    private TestSite _site = null!;

    public async ValueTask InitializeAsync() => _site = await TestSite.StartAsync(Map);

    public async ValueTask DisposeAsync() => await _site.DisposeAsync();

    [Fact]
    public async Task Two_sources_on_one_host_in_one_window_send_one_request_per_page_and_the_second_is_served_with_fetch_shared()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html;
        List("s1", "a", "b");
        List("s2", "a", "b");
        var (one, two) = (Context(Guid.NewGuid(), "s1"), Context(Guid.NewGuid(), "s2"));

        // Both runs list before either fetches: one window.
        one = await rig.ListAsync(one);
        two = await rig.ListAsync(two);
        var first = await rig.DrainAsync(one);
        var second = await rig.DrainAsync(two);

        // The start page, two sitemap pages and the page linked from the start page: one GET each.
        string[] pages = ["/", "/p/a", "/p/b", "/p/c"];
        foreach (var page in pages)
        {
            _hits.Count(h => h == $"GET {page}").ShouldBe(1, page);
            Done(first, page).ShouldSatisfyAllConditions(d => d.Facts.ShouldNotContain(CrawlTraversal.Shared), d => d.Frontier.Facts.ShouldNotBeNull());
            Done(second, page).ShouldSatisfyAllConditions(
                d => d.Outcome.ShouldBeOfType<FetchOutcome.Content>(),
                d => d.Facts.ShouldContain(CrawlTraversal.Shared),
                d => d.Frontier.SharedRunId.ShouldBe(one.Run.RunId),
                d => d.Frontier.Facts.ShouldBeNull("no request: the last response's facts stay"));
        }

        rig.Store.Requests.ShouldBe(pages.Length);
        (await rig.Store.GetAsync(one.Run.RunId, Ct))!.ShouldSatisfyAllConditions(r => r.Admitted.ShouldBe(4), r => r.Seeds.ShouldBe(3));
        (await rig.Store.GetAsync(two.Run.RunId, Ct))!.ShouldSatisfyAllConditions(r => r.Admitted.ShouldBe(4), r => r.Seeds.ShouldBe(3));
        (await rig.Traversal.EvaluateAsync(one, false, Ct)).Complete.ShouldBeTrue();
        (await rig.Traversal.EvaluateAsync(two, false, Ct)).Complete.ShouldBeTrue();
    }

    [Fact]
    public async Task A_claim_waits_while_another_source_holds_the_request_and_is_then_answered_by_its_response()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html;
        List("s1", "a");
        List("s2", "a");
        // Both listed before the releaser's tick: one job releases both claims of /p/a.
        var one = await rig.ListAsync(Context(Guid.NewGuid(), "s1", trigger: RunTrigger.Manual), release: false);
        var two = await rig.ListAsync(Context(Guid.NewGuid(), "s2", trigger: RunTrigger.Manual), release: false);
        await rig.Releaser.TickAsync(Ct);
        var hash = Hash("/p/a");
        (await rig.Frontier.GetAsync(two.Run.SourceId, "public", hash, Ct))!.State.ShouldBe(FrontierState.Released);

        // A stale request lease (§6.2): s1's fetch holds /p/a's request; s2's waits without an attempt instead of sending a second request.
        (await rig.Frontier.AcquireRequestAsync(one.Run, hash, CrawlTraversal.RequestLease, false, Ct)).ShouldBe(RequestLeaseResult.Acquired);
        rig.Store.UrlState("public", Url("/p/a")).ShouldBe(FrontierState.Released);
        (await rig.Traversal.ProcessAsync(two, hash, Ct)).ShouldBe(new CrawlFetchResult.Requeue(CrawlTraversal.SharedWaitDelay, CrawlTraversal.SharedWait, false));

        // Only the holder ends a lease: s2's release leaves s1's.
        await rig.Frontier.ReleaseRequestAsync(two.Run, hash, Ct);
        rig.Store.UrlState("public", Url("/p/a")).ShouldBe(FrontierState.Released);
        await rig.Frontier.ReleaseRequestAsync(one.Run, hash, Ct);
        var done = (await rig.Traversal.ProcessAsync(one, hash, Ct)).ShouldBeOfType<CrawlFetchResult.Done>();
        await rig.CommitAsync(one, done);
        var answered = (await rig.Traversal.ProcessAsync(two, hash, Ct)).ShouldBeOfType<CrawlFetchResult.Done>();

        _hits.Count(h => h == "GET /p/a").ShouldBe(1);
        answered.Facts.ShouldContain(CrawlTraversal.Shared);
        answered.Frontier.Facts.ShouldBeNull();
    }

    [Fact]
    public async Task Negative_proof_without_the_freshness_window_a_manual_run_listed_after_the_other_fetched_requests_every_page_again()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html;
        List("s1", "a", "b");
        List("s2", "a", "b");

        // Not one window: s2 claims each page after s1's response, and a manual run has no freshness window.
        await rig.CrawlAsync(Context(Guid.NewGuid(), "s1", trigger: RunTrigger.Manual));
        var second = await rig.CrawlAsync(Context(Guid.NewGuid(), "s2", trigger: RunTrigger.Manual));

        _hits.Count(h => h == "GET /p/a").ShouldBe(2);
        Done(second, "/p/a").ShouldSatisfyAllConditions(d => d.Facts.ShouldNotContain(CrawlTraversal.Shared), d => d.Frontier.Facts.ShouldNotBeNull());
    }

    [Fact]
    public async Task A_url_fetched_within_the_freshness_window_is_served_without_a_request_and_a_manual_run_fetches_it()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html;
        List("s1", "a");
        List("s2", "a");
        await rig.CrawlAsync(Context(Guid.NewGuid(), "s1"));
        _hits.Clear();

        // A scheduled run of another source, after the first one's responses: served from them.
        var scheduled = await rig.CrawlAsync(Context(Guid.NewGuid(), "s2"));
        _hits.Where(h => h.StartsWith("GET /p/", StringComparison.Ordinal) || h == "GET /").ShouldBeEmpty();
        Done(scheduled, "/p/a").ShouldSatisfyAllConditions(d => d.Outcome.ShouldBeOfType<FetchOutcome.Content>(), d => d.Facts.ShouldContain(CrawlTraversal.Shared));

        // A manual run fetches every page.
        var manual = await rig.CrawlAsync(Context(Guid.NewGuid(), "s2", trigger: RunTrigger.Manual));
        _hits.ShouldContain("GET /p/a");
        Done(manual, "/p/a").Frontier.Facts.ShouldNotBeNull();
    }

    [Fact]
    public async Task Negative_proof_a_response_older_than_the_window_is_fetched_again()
    {
        var policy = new FixedCrawlPolicy { FreshnessHours = 0 };
        policy.Overrides[TestSite.Host] = FixedCrawlPolicy.Budget(500);
        await using var rig = CrawlRig.Create(_site, policy);
        rig.Store.AnyResponse = Html;
        List("s1", "a");
        List("s2", "a");
        await rig.CrawlAsync(Context(Guid.NewGuid(), "s1"));
        _hits.Clear();

        await rig.CrawlAsync(Context(Guid.NewGuid(), "s2"));

        _hits.ShouldContain("GET /p/a");
    }

    [Fact]
    public async Task A_url_that_left_one_sources_sitemap_is_fetched_once_with_GET_for_both_and_one_that_left_both_is_checked_with_HEAD()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html;
        var (source1, source2) = (Guid.NewGuid(), Guid.NewGuid());
        List("s1", "gone", "kept", "both");
        List("s2", "gone", "kept", "both");
        var one = await rig.ListAsync(Context(source1, "s1"));
        var two = await rig.ListAsync(Context(source2, "s2"));
        await rig.DrainAsync(one);
        await rig.DrainAsync(two);

        // gone and kept leave s1's sitemap only, both leaves both; gone is removed from the site.
        Unlist("s1", "gone", "kept", "both");
        Unlist("s2", "both");
        _status["/p/gone"] = 404;
        _hits.Clear();
        one = await rig.ListAsync(Context(source1, "s1", trigger: RunTrigger.Manual));
        two = await rig.ListAsync(Context(source2, "s2", trigger: RunTrigger.Manual));
        rig.Store.Row(source1, Url("/p/kept"))!.RemovalCheck.ShouldBeTrue();
        rig.Store.Row(source2, Url("/p/kept"))!.RemovalCheck.ShouldBeFalse("the removal check is the source's claim, not the URL's");
        var first = await rig.DrainAsync(one);
        var second = await rig.DrainAsync(two);

        // Left s1's sitemap, still in s2's: one GET answers s1's removal check and s2's claim.
        _hits.ShouldNotContain("HEAD /p/gone");
        _hits.Count(h => h == "GET /p/gone").ShouldBe(1);
        Done(first, "/p/gone").ShouldSatisfyAllConditions(
            d => d.Outcome.ShouldBe(new FetchOutcome.Gone("http.404")), d => d.Facts.ShouldContain(CrawlTraversal.RemovalCheck));
        Done(second, "/p/gone").ShouldSatisfyAllConditions(
            d => d.Outcome.ShouldBe(new FetchOutcome.Gone("http.404")), d => d.Facts.ShouldContain(CrawlTraversal.Shared));
        _hits.ShouldNotContain("HEAD /p/kept");
        _hits.Count(h => h == "GET /p/kept").ShouldBe(1);
        Done(first, "/p/kept").Outcome.ShouldBeOfType<FetchOutcome.NotModified>("s1's own document: a conditional GET");
        Done(second, "/p/kept").ShouldSatisfyAllConditions(d => d.Outcome.ShouldBeOfType<FetchOutcome.Content>(), d => d.Frontier.Facts.ShouldBeNull());

        // Left both: every open claim is a removal check, so HEAD (a full traversal then fetches the live page once).
        _hits.Count(h => h == "HEAD /p/both").ShouldBe(1);
        _hits.Count(h => h == "GET /p/both").ShouldBe(1);
        Done(second, "/p/both").Facts.ShouldContain(CrawlTraversal.Shared);

        // The seed counts leave out each run's own removal checks: the start page and what is still listed.
        (await rig.Store.GetAsync(one.Run.RunId, Ct))!.Seeds.ShouldBe(1);
        (await rig.Store.GetAsync(two.Run.RunId, Ct))!.Seeds.ShouldBe(3);
    }

    [Fact]
    public async Task A_source_that_joins_later_sends_no_validators_of_another_sources_response_and_gets_the_page()
    {
        await using var rig = CrawlRig.Create(_site);
        List("s1", "a");
        List("s2", "a");
        var (one, two) = (Guid.NewGuid(), Guid.NewGuid());
        await rig.CrawlAsync(Context(one, "s1", trigger: RunTrigger.Manual));

        var joined = await rig.CrawlAsync(Context(two, "s2", trigger: RunTrigger.Manual));
        var again = await rig.CrawlAsync(Context(one, "s1", trigger: RunTrigger.Manual));

        // The site answers a conditional request with 304: s2 would have no document for /p/a.
        _conditional.Order(StringComparer.Ordinal).ToList().ShouldBe(["GET /p/a", "GET /p/c"], customMessage: "only s1's own second run sends s1's validators");
        Done(joined, "/p/a").Outcome.ShouldBeOfType<FetchOutcome.Content>();
        Done(again, "/p/a").Outcome.ShouldBeOfType<FetchOutcome.NotModified>();
    }

    [Fact]
    public async Task A_redirect_out_of_the_second_sources_scope_is_not_served_to_it_and_it_finds_out_with_its_own_request()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html;
        List("s1", "r");
        List("s2", "r");
        var one = await rig.ListAsync(Context(Guid.NewGuid(), "s1"));
        var two = await rig.ListAsync(Context(Guid.NewGuid(), "s2", exclude: ["**/q/**"]));
        await rig.DrainAsync(one);
        var second = await rig.DrainAsync(two);

        _hits.Count(h => h == "GET /p/r").ShouldBe(2);
        Done(second, "/p/r").ShouldSatisfyAllConditions(
            d => d.Outcome.ShouldBe(new FetchOutcome.Gone("http.moved_out_of_scope")), d => d.Facts.ShouldNotContain(CrawlTraversal.Shared));
    }

    [Fact]
    public async Task A_response_fetched_with_other_noise_selectors_is_not_served_and_the_source_fetches_the_page_itself()
    {
        await using var rig = CrawlRig.Create(_site);
        rig.Store.AnyResponse = Html with { SourceSettings = ContractJson.Serialize(new CrawlSettings { StartUrls = ["http://site.test/"], NoiseSelectors = [".nyhet"] }) };
        List("s1", "a");
        List("s2", "a");
        var one = await rig.ListAsync(Context(Guid.NewGuid(), "s1"));
        var two = await rig.ListAsync(Context(Guid.NewGuid(), "s2"));
        await rig.DrainAsync(one);
        var second = await rig.DrainAsync(two);

        _hits.Count(h => h == "GET /p/a").ShouldBe(2);
        Done(second, "/p/a").Facts.ShouldNotContain(CrawlTraversal.Shared);
    }

    [Fact]
    public async Task A_response_a_url_list_fetched_serves_a_crawl_source_that_fetches_the_same_way()
    {
        await using var rig = CrawlRig.Create(_site);
        // A URL list's settings: no startUrls, no crawl members; the fetch is a plain HTTP one without noise selectors.
        rig.Store.AnyResponse = Html with { SourceSettings = """{"urls":["http://site.test/p/a"]}""" };
        List("s1", "a");
        List("s2", "a");
        var one = await rig.ListAsync(Context(Guid.NewGuid(), "s1"));
        var two = await rig.ListAsync(Context(Guid.NewGuid(), "s2"));
        await rig.DrainAsync(one);
        var second = await rig.DrainAsync(two);

        _hits.Count(h => h == "GET /p/a").ShouldBe(1);
        Done(second, "/p/a").Facts.ShouldContain(CrawlTraversal.Shared);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CrawlFetchResult.Done Done(Dictionary<string, CrawlFetchResult> results, string path) =>
        results.Single(r => new Uri(r.Key).AbsolutePath == path).Value.ShouldBeOfType<CrawlFetchResult.Done>();

    private string Hash(string path) => new FrontierAdmission(Url(path), TestSite.Host, 0, false).UrlHash;

    private void List(string sitemap, params string[] names)
    {
        var entries = _sitemaps.GetOrAdd(sitemap, _ => new ConcurrentDictionary<string, bool>(StringComparer.Ordinal));
        foreach (var name in names)
        {
            entries[$"/p/{name}"] = true;
        }
    }

    private void Unlist(string sitemap, params string[] names)
    {
        foreach (var name in names)
        {
            _sitemaps[sitemap].TryRemove($"/p/{name}", out _);
        }
    }

    // A scheduled run by default, with the night window always open: the freshness window applies.
    private CrawlRunContext Context(Guid sourceId, string sitemap, RunTrigger trigger = RunTrigger.Schedule, string[]? exclude = null) =>
        new(new CrawlRunKey(sourceId, "public", Guid.NewGuid(), null), Asker.NoSource, Guid.NewGuid(), SyncKind.Sync, trigger,
            ContractJson.ToElement(new CrawlSettings
            {
                StartUrls = [Url("/")], Sitemaps = [Url($"/{sitemap}.xml")], MaxPages = 1000, CrawlWindow = "00:00-00:00",
                Exclude = [.. CrawlSettings.DefaultExcludes, .. exclude ?? []],
            }),
            Revalidate: false);

    private string Url(string path) => _site.Url(path).AbsoluteUri;

    private void Map(WebApplication app)
    {
        app.Use(async (http, next) =>
        {
            _hits.Enqueue($"{http.Request.Method} {http.Request.Path}");
            await next();
        });
        app.MapGet("/robots.txt", () => Results.Text("User-agent: *\n"));
        app.MapGet("/{sitemap}.xml", (HttpContext http, string sitemap) =>
        {
            var entries = string.Concat((_sitemaps.GetValueOrDefault(sitemap) ?? new()).Keys.Order(StringComparer.Ordinal)
                .Select(path => $"<url><loc>http://{http.Request.Host}{path}</loc><lastmod>2026-01-15</lastmod></url>"));
            return Results.Content($"<?xml version=\"1.0\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">{entries}</urlset>", "application/xml");
        });
        app.MapGet("/", () => Results.Content("""<html><body><main><p>Start</p><a href="/p/c">C</a></main></body></html>""", "text/html"));
        app.MapMethods("/p/{name}", ["GET", "HEAD"], (HttpContext http, string name) =>
        {
            var path = $"/p/{name}";
            if (name == "r")
            {
                return Results.Redirect("/q/r", permanent: true);
            }

            if (_status.TryGetValue(path, out var status))
            {
                return Results.StatusCode(status);
            }

            http.Response.Headers.ETag = "\"v1\"";
            if (http.Request.Headers.IfNoneMatch.Count > 0)
            {
                _conditional.Enqueue($"{http.Request.Method} {path}");
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }

            return Results.Content($"<html><body><main><h1>{name}</h1><p>Sidan {name} om bygglov.</p></main></body></html>", "text/html");
        });
        app.MapGet("/q/{name}", (string name) => Results.Content($"<html><body><main><h1>{name}</h1><p>Flyttad sida {name}.</p></main></body></html>", "text/html"));
    }
}
