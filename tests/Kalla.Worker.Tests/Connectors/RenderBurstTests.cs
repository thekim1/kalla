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
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _gateEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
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
        using var refusals = _site.Meters.Collect<long>("rag.egress.blocked");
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

            // One by one: the second request to the host waits for the next slot, 2 s on (the first success decayed the
            // factor to 1.9, so the slot after it is 1.9 s later).
            var second = fetcher.FetchAsync(Get(Own, "/api/b"), Ct).AsTask();
            await AdvanceUntilAsync(second);
            (await second).Kind.ShouldBe(RenderResponseKind.Fetched);
            _time.GetUtcNow().ShouldBeGreaterThanOrEqualTo(Start.AddSeconds(2), "the second request went no earlier than its slot");
            _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(3.9));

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
        // The crawl rig's budget on the fake clock; robots.txt gives the host a Crawl-delay of 3 s.
        await using var rig = CrawlRig.Create(_site, hosts: _hosts, renderer: _renderer, render: RenderTestKit.Options(), clock: _time);
        // The host's row exists, so the fetch records the robots.txt Crawl-delay on it before it takes the slot.
        await HostsAsync(Own);
        var source = Guid.NewGuid();
        var context = await rig.ListAsync(new CrawlRunContext(new CrawlRunKey(source, "public", Guid.NewGuid(), null), Asker.Source(source, false), Guid.NewGuid(), SyncKind.Sync, RunTrigger.Manual,
            ContractJson.ToElement(new CrawlSettings { StartUrls = [Url("/")], MaxPages = 100, FetchMode = FetchMode.Browser }), Revalidate: false));
        _renderer.Render = async (_, fetcher) =>
        {
            // The main document took the slot at the start: the next free time is 3 s on.
            _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(3));
            foreach (var api in new[] { "/api/a", "/api/b", "/api/c" })
            {
                (await fetcher.FetchAsync(Get(Own, api), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
                _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(3), "the subrequests take no slot of the Crawl-delay host");
            }

            _time.Advance(TimeSpan.FromSeconds(2));
            return FakeRenderer.Page($"<html><body><main><p>Innehåll</p><a href=\"{Url("/c")}\">C</a></main></body></html>");
        };

        var first = (await rig.Traversal.ProcessAsync(context, rig.Store.Row(source, Url("/"))!.UrlHash, Ct)).ShouldBeOfType<CrawlFetchResult.Done>();
        await rig.CommitAsync(context, first);

        _hosts[Own].CrawlDelaySeconds.ShouldBe(3);
        _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(5), "the next visit waits 3 s from the end of this one (at 2 s), not from its slot");
        // The releaser holds the page's link back while the host's next slot is more than 2 s away (connectors design §6.3).
        (await rig.Releaser.TickAsync(Ct)).ShouldBe(0);
        // Released all the same (a tick early): the fetch's slot statement still refuses it until the interval is over.
        await rig.Store.ReleaseAsync(context.Run, Own, 1, Ct);
        (await rig.Traversal.ProcessAsync(context, rig.Store.Row(source, Url("/c"))!.UrlHash, Ct))
            .ShouldBe(new CrawlFetchResult.Requeue(TimeSpan.FromSeconds(3), HostBudget.Politeness, CountsAttempt: false));
    }

    [Fact]
    public async Task After_a_navigation_to_another_host_that_hosts_subrequests_take_its_own_connection_cap()
    {
        await using var path = Fetch();
        await HostsAsync(Own, Cdn);
        _renderer.Render = async (request, fetcher) =>
        {
            if (request.Url.AbsolutePath == "/nav")
            {
                return FakeRenderer.Navigated(new Uri($"http://{Cdn}/b"));
            }

            // The page on the CDN: the job holds no connection there, so the page's request holds the CDN's one connection.
            var pending = fetcher.FetchAsync(Get(Cdn, "/gate"), Ct).AsTask();
            await _gateEntered.Task.WaitAsync(Bound, Ct);
            var other = _budget.SubrequestAsync(Cdn, null, Ct);
            other.IsCompleted.ShouldBeFalse("another job's request to the CDN waits for its one connection");
            _gate.SetResult();
            (await pending.WaitAsync(Bound, Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            (await other.WaitAsync(Bound, Ct)).ShouldBeOfType<HostSlot.Granted>().Lease.Dispose();
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        var outcome = await path.Connector.FetchAsync(UrlListContext(), Item("/nav"), Ct);

        outcome.ShouldBeOfType<FetchOutcome.Content>().Facts.CanonicalIdentity.ShouldBe($"http://{Cdn}/b");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_request_the_browser_makes_after_the_page_is_done_is_refused_at_once_and_takes_no_slot(bool backoff)
    {
        await using var path = Fetch();
        await HostsAsync(Own, Cdn);
        HostSlot.Granted? held = null;
        if (backoff)
        {
            // In back-off the CDN's next slot is a minute away: the page's request waits for it.
            _hosts[Cdn] = _hosts[Cdn] with { BackoffFactor = 2, NextAllowedAt = Start.AddMinutes(1) };
        }
        else
        {
            // Another job holds the CDN's one connection: the page's request waits for it.
            held = (await _budget.SubrequestAsync(Cdn, null, Ct)).ShouldBeOfType<HostSlot.Granted>();
        }

        // robots.txt is cached, so the request is waiting (for the connection or the slot) when the render returns.
        (await path.Robots.CheckAsync(new Uri($"http://{Cdn}/api/a"), Asker.NoSource, Ct)).ShouldBeNull();
        var before = _hosts[Cdn].NextAllowedAt;
        IRenderFetcher? page = null;
        Task<RenderResponse>? waiting = null;
        _renderer.Render = (_, fetcher) =>
        {
            page = fetcher;
            waiting = fetcher.FetchAsync(Get(Cdn, "/api/a"), Ct).AsTask();
            waiting.IsCompleted.ShouldBeFalse("the request waits for the CDN");
            return Task.FromResult(FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>"));
        };

        (await path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct)).ShouldBeOfType<FetchOutcome.Content>();

        // The request still waiting when the page ended gives up at once (the fake clock does not move), and one made
        // after the page is refused: neither is sent or takes a slot.
        (await waiting!.WaitAsync(Bound, Ct)).ShouldBe(RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient"));
        (await page!.FetchAsync(Get(Cdn, "/api/late"), Ct).AsTask().WaitAsync(Bound, Ct)).ShouldBe(RenderResponse.Aborted(RenderResponseKind.Refused, "blockedbyclient"));
        held?.Lease.Dispose();
        _hits.ShouldNotContain(h => h.StartsWith("cdn.test GET /api/", StringComparison.Ordinal));
        _hosts[Cdn].NextAllowedAt.ShouldBe(before, "the CDN was not visited and no slot was taken");
    }

    [Fact]
    public async Task A_subrequest_queued_for_a_connection_longer_than_the_connection_wait_is_served_when_it_comes_free()
    {
        await using var path = Fetch();
        await HostsAsync(Own, Cdn);
        // A Crawl-delay host: an interval of 30 s, which a subrequest must not sleep away while it waits for a connection.
        _hosts[Cdn] = _hosts[Cdn] with { CrawlDelaySeconds = 30 };
        var held = (await _budget.SubrequestAsync(Cdn, null, Ct)).ShouldBeOfType<HostSlot.Granted>();
        (await path.Robots.CheckAsync(new Uri($"http://{Cdn}/api/a"), Asker.NoSource, Ct)).ShouldBeNull();
        _renderer.Render = async (_, fetcher) =>
        {
            var queued = fetcher.FetchAsync(Get(Cdn, "/api/a"), Ct).AsTask();
            queued.IsCompleted.ShouldBeFalse("the request waits for the CDN's one connection");
            // Thirty seconds in steps, so the wait has begun before the connection wait would have run out.
            for (var second = 0; second < 30; second++)
            {
                _time.Advance(TimeSpan.FromSeconds(1));
                await Task.Delay(TimeSpan.FromMilliseconds(5), TimeProvider.System, Ct);
            }

            queued.IsCompleted.ShouldBeFalse();

            // The connection comes free at 30 s: the request goes then, in its turn, with the clock standing still.
            held.Lease.Dispose();
            (await queued.WaitAsync(Bound, Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        (await path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct)).ShouldBeOfType<FetchOutcome.Content>();
        _hits.ShouldContain("cdn.test GET /api/a");
    }

    [Fact]
    public async Task The_end_of_a_visit_has_one_deadline_for_all_its_hosts()
    {
        var store = new EndVisitHangingStore(_hosts);
        var budget = new HostBudget(store, new FixedCrawlPolicy(), _time);
        await using var path = Fetch(budget: budget, pageClock: _time);
        await HostsAsync(Own, Cdn);
        _renderer.Render = async (_, fetcher) =>
        {
            (await fetcher.FetchAsync(Get(Cdn, "/lib.js", "script"), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        var fetch = path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct).AsTask();
        await store.Entered.Task.WaitAsync(Bound, Ct);
        // The database hangs on both hosts: one deadline of 5 s ends the update of both, not 5 s each.
        _time.Advance(Worker.Connectors.Http.PageFetcher.EndVisitTimeout);

        (await fetch.WaitAsync(Bound, Ct)).ShouldBeOfType<FetchOutcome.Content>();
        store.Cancelled.ShouldBe(2);
    }

    [Theory]
    [InlineData("unavailable")]
    [InlineData("exception")]
    [InlineData("refused hop")]
    public async Task Every_host_of_the_visit_waits_from_its_end_however_the_page_ended(string ending)
    {
        await using var path = Fetch();
        await HostsAsync(Own, Cdn);
        _renderer.Render = async (_, fetcher) =>
        {
            (await fetcher.FetchAsync(Get(Cdn, "/lib.js", "script"), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            _time.Advance(TimeSpan.FromSeconds(2));
            return ending switch
            {
                "unavailable" => throw new RenderUnavailableException(),
                "exception" => throw new InvalidOperationException("The browser broke."),
                _ => FakeRenderer.Navigated(new Uri(Url("/api/hemligt"))),
            };
        };

        var fetch = path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct).AsTask();

        switch (ending)
        {
            case "unavailable":
                (await fetch).ShouldBe(new FetchOutcome.Transient(RenderReasons.Unavailable, RenderReasons.RetryAfter, CountsAttempt: true));
                break;
            case "exception":
                await Should.ThrowAsync<InvalidOperationException>(fetch);
                break;
            default:
                (await fetch).ShouldNotBeOfType<FetchOutcome.Content>("robots.txt disallows the navigation's target");
                _hits.ShouldNotContain($"{TestSite.Host} GET /api/hemligt");
                break;
        }

        // The CDN only through the end of the visit: the page ended at 2 s, its interval is 1 s.
        _hosts[Cdn].NextAllowedAt.ShouldBe(Start.AddSeconds(3));
        _hosts[Own].NextAllowedAt.ShouldBe(Start.AddSeconds(3));
    }

    [Fact]
    public async Task A_failed_end_of_visit_on_one_host_neither_hides_the_pages_outcome_nor_skips_the_other_hosts()
    {
        var store = new EndVisitFailingStore(_hosts, () => Own);
        var budget = new HostBudget(store, new FixedCrawlPolicy(), _time);
        await using var path = Fetch(budget: budget);
        await HostsAsync(Own, Cdn);
        _renderer.Render = async (_, fetcher) =>
        {
            (await fetcher.FetchAsync(Get(Cdn, "/lib.js", "script"), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            _time.Advance(TimeSpan.FromSeconds(2));
            return FakeRenderer.Page("<html><body><main><p>Innehåll</p></main></body></html>");
        };

        var outcome = await path.Connector.FetchAsync(UrlListContext(), Item("/"), Ct);

        outcome.ShouldBeOfType<FetchOutcome.Content>("the stored page is the outcome, not the database error");
        store.Failures.ShouldBe(1);
        _hosts[Cdn].NextAllowedAt.ShouldBe(Start.AddSeconds(3), "the other host still waits from the end of the visit");
    }

    private FetchPath Fetch(IEnumerable<string>? blockedHosts = null, HostBudget? budget = null, TimeProvider? pageClock = null) =>
        _site.Fetch(dns: _site.Resolver().Add("cdn.test", "127.0.0.1").Add("paused.test", "127.0.0.1").Add("blocked.test", "127.0.0.1").Add("listed.test", "127.0.0.1"),
            renderer: _renderer, render: RenderTestKit.Options(), budget: budget ?? _budget, blockedHosts: blockedHosts, renderClock: _time,
            pageClock: pageClock);

    /// <summary>Moves the fake clock on in small steps until <paramref name="task"/> is done (bounded by <see cref="Bound"/> of real time).</summary>
    private async Task AdvanceUntilAsync(Task task)
    {
        var started = TimeProvider.System.GetTimestamp();
        while (!task.IsCompleted)
        {
            TimeProvider.System.GetElapsedTime(started).ShouldBeLessThan(Bound, "the request never finished");
            _time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(TimeSpan.FromMilliseconds(5), TimeProvider.System, Ct);
        }
    }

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
        new(Guid.NewGuid(), Asker.NoSource, "public", Guid.NewGuid(), ContractJson.ToElement(new UrlListSettings { Urls = [Url("/")], FetchMode = FetchMode.Browser }), Revalidate: false);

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
        foreach (var page in new[] { "/", "/b", "/c", "/nav" })
        {
            app.MapGet(page, () => Results.Content(shell, "text/html; charset=utf-8"));
        }

        app.MapGet("/app.js", () => Results.Text("console.log('app');", "text/javascript"));
        app.MapGet("/lib.js", () => Results.Text("console.log('lib');", "text/javascript"));
        app.MapGet("/style.css", () => Results.Text("main{}", "text/css"));
        app.MapGet("/api/{name}", (string name) => Results.Json(new { name }));
        app.MapGet("/gate", async () =>
        {
            _gateEntered.TrySetResult();
            await _gate.Task;
            return Results.Text("ok");
        });
        app.MapFallback(() => Results.NotFound());
    }
}

/// <summary>The in-memory host store whose end of a visit fails on one host, as a database error would.</summary>
internal sealed class EndVisitFailingStore(InMemoryCrawlHostStore inner, Func<string> failing) : ICrawlHostStore
{
    public int Failures { get; private set; }

    public Task<CrawlHostState> EnsureAsync(CrawlHostState initial, CancellationToken cancellationToken) => inner.EnsureAsync(initial, cancellationToken);

    public Task<SlotTake?> TryTakeSlotAsync(string host, TimeSpan interval, TimeSpan maxWait, CancellationToken cancellationToken) =>
        inner.TryTakeSlotAsync(host, interval, maxWait, cancellationToken);

    public Task<CrawlHostState> RecordResponseAsync(string host, HostResponse response, CancellationToken cancellationToken) =>
        inner.RecordResponseAsync(host, response, cancellationToken);

    public Task EndVisitAsync(string host, TimeSpan interval, CancellationToken cancellationToken)
    {
        if (host == failing())
        {
            Failures++;
            throw new InvalidOperationException("The database is gone.");
        }

        return inner.EndVisitAsync(host, interval, cancellationToken);
    }

    public Task PauseAsync(string host, DateTimeOffset until, CancellationToken cancellationToken) => inner.PauseAsync(host, until, cancellationToken);

    public Task RecordRobotsAsync(string host, Worker.Connectors.Robots.RobotsStatus status, DateTimeOffset fetchedAt, int? crawlDelaySeconds, CancellationToken cancellationToken) =>
        inner.RecordRobotsAsync(host, status, fetchedAt, crawlDelaySeconds, cancellationToken);
}

/// <summary>The in-memory host store whose end of a visit hangs until it is cancelled, as a database that does not answer.</summary>
internal sealed class EndVisitHangingStore(InMemoryCrawlHostStore inner) : ICrawlHostStore
{
    private int _cancelled;

    /// <summary>Set when the first end of a visit starts waiting.</summary>
    public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Cancelled => Volatile.Read(ref _cancelled);

    public Task<CrawlHostState> EnsureAsync(CrawlHostState initial, CancellationToken cancellationToken) => inner.EnsureAsync(initial, cancellationToken);

    public Task<SlotTake?> TryTakeSlotAsync(string host, TimeSpan interval, TimeSpan maxWait, CancellationToken cancellationToken) =>
        inner.TryTakeSlotAsync(host, interval, maxWait, cancellationToken);

    public Task<CrawlHostState> RecordResponseAsync(string host, HostResponse response, CancellationToken cancellationToken) =>
        inner.RecordResponseAsync(host, response, cancellationToken);

    public async Task EndVisitAsync(string host, TimeSpan interval, CancellationToken cancellationToken)
    {
        Entered.TrySetResult();
        try
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            Interlocked.Increment(ref _cancelled);
            throw;
        }
    }

    public Task PauseAsync(string host, DateTimeOffset until, CancellationToken cancellationToken) => inner.PauseAsync(host, until, cancellationToken);

    public Task RecordRobotsAsync(string host, Worker.Connectors.Robots.RobotsStatus status, DateTimeOffset fetchedAt, int? crawlDelaySeconds, CancellationToken cancellationToken) =>
        inner.RecordRobotsAsync(host, status, fetchedAt, crawlDelaySeconds, cancellationToken);
}
