using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// A rendered page is one visit (connectors design §8.3 <i>Politeness</i>, A-54): the main document takes the host's slot,
/// the page's own subrequests take none (only a connection of the host's cap, on the page's own host the page's own one),
/// and when the page is done every host it reached waits its full interval from then, <c>Crawl-delay</c> included, so a
/// <c>Crawl-delay</c> spaces pages and not subrequests. A host in back-off gets no burst (slots one by one), a paused or
/// blocked one is refused; the guard, robots.txt and the blocked-hosts list still refuse a subrequest; cache hits and
/// blocked requests cost nothing; subrequest latencies feed <c>LatencyEwmaMs</c>. The host budget runs on a fake clock, so
/// "no slot taken" is read off <c>NextAllowedAt</c>, not off a stopwatch.
/// </summary>
public sealed class RenderBurstTests : IAsyncLifetime
{
    private static readonly DateTimeOffset Start = new(2026, 12, 6, 23, 0, 0, TimeSpan.Zero);

    /// <summary>How long a request released on the fake clock may take: a regression that waits for a slot fails, not hangs.</summary>
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    private readonly ConcurrentQueue<string> _hits = new();
    private readonly FakeRenderer _renderer = new();
    private readonly FakeTimeProvider _time = new(Start);
    private InMemoryCrawlHostStore _hosts = null!;
    private HostBudget _budget = null!;
    private TestSite _site = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The page's own host (external by default: 1 request a second, one connection).</summary>
    private string Own => $"{TestSite.Host}:{_site.Port}";

    /// <summary>Another external host the page's subrequests reach (a CDN or an API).</summary>
    private string Cdn => $"cdn.test:{_site.Port}";

    public async ValueTask InitializeAsync()
    {
        _site = await TestSite.StartAsync(Map);
        _hosts = new InMemoryCrawlHostStore(_time);
        _budget = new HostBudget(_hosts, new FixedCrawlPolicy(), _time);
    }

    public async ValueTask DisposeAsync() => await _site.DisposeAsync();

    [Fact]
    public async Task A_pages_subrequests_take_no_slot_and_every_host_it_reached_waits_the_interval_from_the_pages_end()
    {
        await using var path = Fetch();
        await HostsAsync(Own, Cdn);
        _renderer.Render = async (_, fetcher) =>
        {
            // Six requests that leave the worker on two hosts paced at 1 request a second: none waits for a slot.
            foreach (var request in new[] { Get(Own, "/app.js", "script"), Get(Own, "/api/a"), Get(Own, "/api/b"), Get(Own, "/api/c"), Get(Cdn, "/lib.js", "script"),
                         Get(Cdn, "/style.css", "stylesheet") })
            {
                (await fetcher.FetchAsync(request, Ct)).Kind.ShouldBe(RenderResponseKind.Fetched, request.Url.ToString());
                (_hosts[Own].NextAllowedAt, _hosts[Cdn].NextAllowedAt).ShouldBe((Start, Start), "no subrequest takes a slot");
            }

            // The page takes three seconds to get ready.
            _time.Advance(TimeSpan.FromSeconds(3));
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        var outcome = await path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct);

        outcome.ShouldBeOfType<FetchOutcome.Content>();
        _hits.Count(h => h.StartsWith(TestSite.Host + " GET /api/", StringComparison.Ordinal)).ShouldBe(3);
        // The next visit to each host waits the full interval (1 s) from the end of this one, not from its start.
        _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(4));
        _hosts[Cdn].NextAllowedAt.ShouldBe(Start.AddSeconds(4));
        _hosts[Cdn].LatencyEwmaMs.ShouldNotBeNull("the subrequests' response times feed the host's latency");
    }

    [Fact]
    public async Task Cache_hits_blocked_and_refused_requests_cost_nothing_and_reach_no_host()
    {
        using var refusals = ConnectorTestKit.Collect<long>("rag.egress.blocked");
        await using var path = Fetch(blockedHosts: ["listed.test"]);
        await HostsAsync(Own, Cdn);
        var context = UrlListContext();
        _renderer.Render = async (request, fetcher) =>
        {
            (await fetcher.FetchAsync(Get(Cdn, "/lib.js", "script"), Ct)).Kind
                .ShouldBe(request.Url.AbsolutePath == "/" ? RenderResponseKind.Fetched : RenderResponseKind.Cached);
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };
        await path.Connector.FetchAsync(context, Item("/"), Ct);
        _hosts[Cdn].NextAllowedAt.ShouldBe(Start.AddSeconds(1), "the first page fetched the script from the CDN");

        _time.Advance(TimeSpan.FromSeconds(10));
        var page = _renderer.Render;
        _renderer.Render = async (request, fetcher) =>
        {
            (await fetcher.FetchAsync(Get(Cdn, "/bild.png", "image"), Ct)).Kind.ShouldBe(RenderResponseKind.Blocked);
            (await fetcher.FetchAsync(new RenderSubrequest("GET", new Uri("https://www.googletagmanager.com/gtm.js"), [], null, "script"), Ct)).Kind
                .ShouldBe(RenderResponseKind.Blocked);
            (await fetcher.FetchAsync(Get(Cdn, "/api/hemligt"), Ct)).Kind.ShouldBe(RenderResponseKind.Refused, "robots.txt disallows it");
            (await fetcher.FetchAsync(Get($"listed.test:{_site.Port}", "/api/a"), Ct)).Kind.ShouldBe(RenderResponseKind.Refused, "the blocked-hosts list");
            return await page!(request, fetcher);
        };

        await path.Connector.FetchAsync(context, Item("/b"), Ct);

        // The second page took the script from the run's cache: the CDN was not visited again.
        _hosts[Cdn].NextAllowedAt.ShouldBe(Start.AddSeconds(1));
        _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(11), "the page's own host was visited");
        _hits.ShouldNotContain(h => h.Contains("hemligt", StringComparison.Ordinal) || h.Contains("bild.png", StringComparison.Ordinal) || h.StartsWith("listed.test", StringComparison.Ordinal));
        _hits.Count(h => h == "cdn.test GET /lib.js").ShouldBe(1);
        ConnectorTestKit.Refusals(refusals).ShouldContain((Worker.Connectors.Egress.EgressGuard.BlockedHost, "render"), "the guard refused the listed host's subrequest");
    }

    [Fact]
    public async Task A_crawl_delay_spaces_the_pages_not_the_subrequests_of_one_page()
    {
        await using var path = Fetch();
        await HostsAsync(Own);
        _hosts[Own] = _hosts[Own] with { CrawlDelaySeconds = 5 };
        _renderer.Render = async (_, fetcher) =>
        {
            foreach (var api in new[] { "/api/a", "/api/b", "/api/c", "/api/d" })
            {
                (await fetcher.FetchAsync(Get(Own, api), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
                _hosts[Own].NextAllowedAt.ShouldBe(Start, "a subrequest waits for no Crawl-delay");
            }

            _time.Advance(TimeSpan.FromSeconds(2));
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        (await path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct)).ShouldBeOfType<FetchOutcome.Content>();

        // The next page waits the Crawl-delay from the end of this one.
        _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(7));
        (await _budget.AcquireAsync(Own, Ct)).ShouldBe(new HostSlot.Later(TimeSpan.FromSeconds(5), HostBudget.Politeness));
        _time.Advance(TimeSpan.FromSeconds(3.9));
        (await _budget.AcquireAsync(Own, Ct)).ShouldBe(new HostSlot.Later(TimeSpan.FromSeconds(1.1), HostBudget.Politeness));
        _time.Advance(TimeSpan.FromSeconds(1.1));
        var next = (await _budget.AcquireAsync(Own, Ct)).ShouldBeOfType<HostSlot.Granted>();
        next.Lease.Dispose();
    }

    [Fact]
    public async Task A_host_in_back_off_gets_no_burst_and_a_paused_or_blocked_host_is_refused()
    {
        var paused = $"paused.test:{_site.Port}";
        var blocked = $"blocked.test:{_site.Port}";
        await using var path = Fetch();
        await HostsAsync(Own, Cdn, paused, blocked);
        _hosts[Own] = _hosts[Own] with { BackoffFactor = 2 };
        _hosts[Cdn] = _hosts[Cdn] with { BackoffFactor = 2 };
        _hosts[paused] = _hosts[paused] with { PausedUntil = Start.AddMinutes(5) };
        _hosts[blocked] = _hosts[blocked] with { BlockedAt = Start };
        _renderer.Render = async (_, fetcher) =>
        {
            // In back-off each subrequest takes a slot (the interval is 2 s at factor 2), as every request did before.
            (await fetcher.FetchAsync(Get(Own, "/api/a"), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(2));
            (await fetcher.FetchAsync(Get(Cdn, "/lib.js", "script"), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            _hosts[Cdn].NextAllowedAt.ShouldBe(Start.AddSeconds(2));

            (await fetcher.FetchAsync(Get(paused, "/api/a"), Ct)).ShouldBe(RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient"));
            (await fetcher.FetchAsync(Get(blocked, "/api/a"), Ct)).ShouldBe(RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient"));
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        (await path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct)).ShouldBeOfType<FetchOutcome.Content>();

        _hits.ShouldNotContain(h => h.StartsWith("paused.test GET /api", StringComparison.Ordinal) || h.StartsWith("blocked.test GET /api", StringComparison.Ordinal));
        _hosts[paused].NextAllowedAt.ShouldBe(Start, "a refused host was not visited");
        _hosts[blocked].NextAllowedAt.ShouldBe(Start);
    }

    [Fact]
    public async Task A_subrequest_holds_a_connection_of_its_hosts_cap_and_on_the_pages_own_host_the_pages_own_connection()
    {
        await HostsAsync("cdn.example");

        // An external host has one connection: a second subrequest waits for it, without taking a slot.
        var first = (await _budget.SubrequestAsync("cdn.example", null, Ct)).ShouldBeOfType<HostSlot.Granted>();
        var second = _budget.SubrequestAsync("cdn.example", null, Ct);
        second.IsCompleted.ShouldBeFalse("the host's one connection is held");
        first.Lease.Dispose();
        (await second.WaitAsync(Bound, Ct)).ShouldBeOfType<HostSlot.Granted>().Lease.Dispose();
        _hosts["cdn.example"].NextAllowedAt.ShouldBe(Start, "no slot was taken");

        // On the page's own host its subrequests go over the connection the page holds, one after another.
        using var own = new SemaphoreSlim(1, 1);
        var a = (await _budget.SubrequestAsync("cdn.example", own, Ct)).ShouldBeOfType<HostSlot.Granted>();
        var b = _budget.SubrequestAsync("cdn.example", own, Ct);
        b.IsCompleted.ShouldBeFalse("the page's own connection is held");
        // The host's own cap is not taken by them.
        (await _budget.SubrequestAsync("cdn.example", null, Ct)).ShouldBeOfType<HostSlot.Granted>().Lease.Dispose();
        a.Lease.Dispose();
        (await b.WaitAsync(Bound, Ct)).ShouldBeOfType<HostSlot.Granted>().Lease.Dispose();
    }

    [Fact]
    public async Task In_a_crawl_the_next_page_on_the_host_starts_no_earlier_than_the_interval_after_the_previous_one_finished()
    {
        // Real time: the crawl rig's budget runs on the system clock; robots.txt gives the host a Crawl-delay of 3 s.
        var hosts = new InMemoryCrawlHostStore(TimeProvider.System);
        await using var rig = CrawlRig.Create(_site, hosts: hosts, renderer: _renderer, render: RenderTestKit.Options());
        // The host's row exists, so the fetch records the robots.txt Crawl-delay on it before it takes the slot.
        await rig.Path.Budget.EnsureHostAsync(Own, Ct);
        var source = Guid.NewGuid();
        var context = await rig.ListAsync(new CrawlRunContext(new CrawlRunKey(source, "public", Guid.NewGuid()), Guid.NewGuid(), SyncKind.Sync, RunTrigger.Manual,
            ContractJson.ToElement(new CrawlSettings { StartUrls = [Url("/")], MaxPages = 100, FetchMode = FetchMode.Browser }), Revalidate: false));
        var ended = DateTimeOffset.MinValue;
        _renderer.Render = async (_, fetcher) =>
        {
            // NextAllowedAt as the main document's slot left it.
            var slot = hosts[Own].NextAllowedAt;
            foreach (var api in new[] { "/api/a", "/api/b", "/api/c" })
            {
                (await fetcher.FetchAsync(Get(Own, api), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
                hosts[Own].NextAllowedAt.ShouldBe(slot, "the subrequests take no slot of the Crawl-delay host");
            }

            ended = DateTimeOffset.UtcNow;
            return FakeRenderer.Page($"<html><body><main><p>Innehåll</p><a href=\"{Url("/c")}\">C</a></main></body></html>");
        };

        var first = (await rig.Traversal.ProcessAsync(context, rig.Store.Row(source, Url("/"))!.UrlHash, Ct)).ShouldBeOfType<CrawlFetchResult.Done>();
        // The engine's commit releases the page's links.
        await rig.CommitAsync(context, first);

        hosts[Own].CrawlDelaySeconds.ShouldBe(3);
        hosts[Own].NextAllowedAt.ShouldBeGreaterThanOrEqualTo(ended.AddSeconds(3), "the next visit waits 3 s from the end of this one");
        var next = await rig.Traversal.ProcessAsync(context, rig.Store.Row(source, Url("/c"))!.UrlHash, Ct);
        var requeue = next.ShouldBeOfType<CrawlFetchResult.Requeue>();
        (requeue.Reason, requeue.CountsAttempt).ShouldBe((HostBudget.Politeness, false));
        requeue.Delay.ShouldNotBeNull().ShouldBeGreaterThan(TimeSpan.FromSeconds(1), "the next page did not start");
    }

    private FetchPath Fetch(IEnumerable<string>? blockedHosts = null) =>
        _site.Fetch(dns: _site.Resolver().Add("cdn.test", "127.0.0.1").Add("paused.test", "127.0.0.1").Add("blocked.test", "127.0.0.1").Add("listed.test", "127.0.0.1"),
            renderer: _renderer, render: RenderTestKit.Options(), budget: _budget, blockedHosts: blockedHosts);

    /// <summary>The hosts' rows, free now.</summary>
    private async Task HostsAsync(params string[] hosts)
    {
        foreach (var host in hosts)
        {
            await _budget.EnsureHostAsync(host, Ct);
            _hosts[host] = _hosts[host] with { NextAllowedAt = Start };
        }
    }

    private static RenderSubrequest Get(string authority, string path, string resourceType = "fetch") =>
        new("GET", new Uri($"http://{authority}{path}"), [], null, resourceType);

    private FetchContext UrlListContext() =>
        new(Guid.NewGuid(), "public", Guid.NewGuid(), ContractJson.ToElement(new UrlListSettings { Urls = [Url("/")], FetchMode = FetchMode.Browser }), Revalidate: false);

    private WorkItem Item(string pathAndQuery) => new(IdentityKind.Url, Url(pathAndQuery), new Uri(Url(pathAndQuery)), 0, WorkHints.None);

    private string Url(string pathAndQuery) => UrlCanonicalizer.Canonicalize(_site.Url(pathAndQuery).AbsoluteUri).Value!;

    private void Map(WebApplication app)
    {
        const string shell = "<html><head><title>App</title></head><body><main><div id=\"app\">Laddar…</div></main><script src=\"/app.js\"></script></body></html>";
        app.Use(async (http, next) =>
        {
            _hits.Enqueue($"{http.Request.Host.Host} {http.Request.Method} {http.Request.Path}");
            await next();
        });
        app.MapGet("/robots.txt", () => Results.Text("User-agent: *\nCrawl-delay: 3\nDisallow: /api/hemligt\n"));
        foreach (var page in new[] { "/", "/b", "/c" })
        {
            app.MapGet(page, () => Results.Content(shell, "text/html; charset=utf-8"));
        }

        app.MapGet("/app.js", () => Results.Text("console.log('app');", "text/javascript"));
        app.MapGet("/lib.js", () => Results.Text("console.log('lib');", "text/javascript"));
        app.MapGet("/style.css", () => Results.Text("main{}", "text/css"));
        app.MapGet("/api/{name}", (string name) => Results.Json(new { name }));
        app.MapFallback(() => Results.NotFound());
    }
}
