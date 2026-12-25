using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Crawl;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// The host of a website that isn't open to everyone is asked only for a source that is approved for it (connectors design §7): from every
/// path that can fetch, by every form of the host, and never answered from what the approved source fetched. <c>closed.test</c> is the
/// reserved host and <c>site.test</c> an open one, on one server; each test counts what reached the reserved one.
/// </summary>
public sealed class ReservedHostFetchTests : IAsyncLifetime
{
    private const string Host = "closed.test";

    private static readonly Guid Approved = Guid.NewGuid();

    private readonly ConcurrentQueue<string> _hits = new();
    private readonly Dictionary<string, string> _pages = [];
    private TestSite _site = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Asker Owner => Asker.Source(Approved, closed: true);

    public async ValueTask InitializeAsync()
    {
        _site = await TestSite.StartAsync(app => app.MapFallback("{*path}", (HttpContext context) =>
        {
            var (host, path) = (context.Request.Host.Host, context.Request.Path + context.Request.QueryString);
            _hits.Enqueue($"{host} {context.Request.Method} {path}");
            return _pages.TryGetValue(host + path, out var page) || _pages.TryGetValue(path, out page) ? Answer(context, page) : Results.NotFound();
        }));
        _site.Reservations.Current = new HostReservations([FixedReservations.Approved(Approved, [Host])]);
    }

    public async ValueTask DisposeAsync() => await _site.DisposeAsync();

    private static IResult Answer(HttpContext context, string page) =>
        page.StartsWith("-> ", StringComparison.Ordinal) ? Results.Redirect(page[3..])
        : page.StartsWith("=> ", StringComparison.Ordinal) ? Results.Redirect(page[3..], permanent: true)
        : context.Request.Path.Value!.EndsWith(".txt", StringComparison.Ordinal) ? Results.Text(page)
        : page.StartsWith("<?xml", StringComparison.Ordinal) ? Results.Content(page, "application/xml") : Results.Content(page, "text/html; charset=utf-8");

    private FakeDnsResolver Dns() => _site.Resolver().Add(Host, "127.0.0.1").Add("www." + Host, "127.0.0.1").Add("other.test", "127.0.0.1").Add("sub." + Host, "127.0.0.1");

    private Uri Url(string host, string path) => new($"http://{host}:{_site.Port}{path}");

    private string Closed(string path) => Url(Host, path).AbsoluteUri;

    private string Open(string path) => _site.Url(path).AbsoluteUri;

    private string[] Reached() => [.. _hits.Where(h => h.Contains(Host, StringComparison.Ordinal))];

    private static string Html(string text, params string[] links) =>
        $"<html><head><title>{text}</title></head><body><main><p>{text} med text nog för en sida.</p>{string.Concat(links.Select(l => $"<a href=\"{l}\">länk</a>"))}</main></body></html>";

    private static HttpFetchRequest Request(Uri url, Asker asker, FetchPath path, EgressPurpose purpose = EgressPurpose.Fetch) =>
        new(url, asker, purpose, null, null, CanonicalizerOptions.Default, path.Robots.For(asker));

    [Theory]
    [InlineData(EgressPurpose.Fetch)]
    [InlineData(EgressPurpose.Preflight)]
    [InlineData(EgressPurpose.Preview)]
    [InlineData(EgressPurpose.Sitemap)]
    [InlineData(EgressPurpose.Robots)]
    [InlineData(EgressPurpose.Render)]
    public async Task No_request_reaches_the_host_for_anyone_but_the_approved_source(EgressPurpose purpose)
    {
        _pages["/a"] = Html("Sida");
        await using var path = _site.Fetch(dns: Dns());
        foreach (var asker in new[] { Asker.NoSource, Asker.Source(Guid.NewGuid(), false), Asker.Source(Guid.NewGuid(), true) })
        {
            foreach (var head in new[] { false, true })
            {
                var refused = await path.Fetcher.FetchAsync(Request(Url(Host, "/a"), asker, path, purpose) with { Head = head }, Ct);
                refused.ShouldBe(new HttpFetchResult.Skipped(asker.Closed ? HostRefusals.NotApproved : HostRefusals.Reserved));
            }
        }

        Reached().ShouldBeEmpty();
        _hits.ShouldBeEmpty();

        var ok = (await path.Fetcher.FetchAsync(Request(Url(Host, "/a"), Owner, path, purpose), Ct)).ShouldBeOfType<HttpFetchResult.Ok>();
        await ok.Body.DisposeAsync();
        Reached().ShouldContain($"{Host} GET /a");
    }

    [Theory]
    [InlineData("CLOSED.test")]
    [InlineData("closed.test.")]
    [InlineData("www.closed.test")]
    [InlineData("127.0.0.1")]
    [InlineData("2130706433")]
    [InlineData("0x7f.1")]
    [InlineData("[::ffff:127.0.0.1]")]
    public async Task Another_way_to_write_the_host_is_the_host(string host)
    {
        _pages["/a"] = Html("Sida");
        // An address in place of the name, too: the reserved host has it now.
        await using var path = _site.Fetch(dns: Dns(), allowedPrivateRanges: "127.0.0.1/32");

        (await path.Fetcher.FetchAsync(Request(Url(host, "/a"), Asker.NoSource, path), Ct)).ShouldBe(new HttpFetchResult.Skipped(HostRefusals.Reserved));
        _hits.ShouldBeEmpty();
    }

    [Fact]
    public async Task A_sub_domain_that_the_approval_does_not_name_is_a_host_of_its_own()
    {
        _pages["/a"] = Html("Sida");
        await using var path = _site.Fetch(dns: Dns());

        var ok = (await path.Fetcher.FetchAsync(Request(Url("sub." + Host, "/a"), Asker.NoSource, path), Ct)).ShouldBeOfType<HttpFetchResult.Ok>();
        await ok.Body.DisposeAsync();
    }

    [Fact]
    public async Task No_redirect_and_no_refresh_leads_there_through_one_or_several_hosts()
    {
        _pages["/till"] = "-> " + Closed("/a");
        _pages["/flyttad"] = "=> " + Closed("/a");
        _pages["/runt"] = "-> " + Url("other.test", "/till").AbsoluteUri;
        _pages["/strax"] = $"<html><head><meta http-equiv=\"refresh\" content=\"0; url={Closed("/a")}\"></head><body></body></html>";
        _pages["/a"] = Html("Sida");
        await using var path = _site.Fetch(dns: Dns());
        foreach (var from in new[] { "/till", "/flyttad", "/runt", "/strax" })
        {
            (await path.Fetcher.FetchAsync(Request(_site.Url(from), Asker.NoSource, path), Ct)).ShouldBeOfType<HttpFetchResult.Skipped>(from).Reason
                .ShouldBe(HostRefusals.Reserved, from);
        }

        Reached().ShouldBeEmpty();

        // Nor does an approved source take a page of an open host in its own host's name.
        _pages[Host + "/ut"] = "-> " + Open("/a");
        (await path.Fetcher.FetchAsync(Request(Url(Host, "/ut"), Owner, path), Ct)).ShouldBeOfType<HttpFetchResult.Skipped>().Reason.ShouldBe(HostRefusals.NotApproved);
        _hits.ShouldNotContain($"{TestSite.Host} GET /a");
    }

    [Fact]
    public async Task Its_robots_txt_is_neither_asked_nor_told_and_its_addresses_stay_unknown()
    {
        _pages[Host + "/robots.txt"] = $"User-agent: *\nDisallow: /hemlig-sektion/\nSitemap: {Closed("/hemlig-karta.xml")}\n";
        await using var path = _site.Fetch(dns: Dns());

        (await path.Robots.CheckAsync(Url(Host, "/x"), Asker.NoSource, Ct)).ShouldBe(HostRefusals.Reserved);
        (await path.Robots.GetAsync(Url(Host, "/x"), Asker.NoSource, Ct)).EgressRefusal.ShouldBe(HostRefusals.Reserved);
        Reached().ShouldBeEmpty();

        // Also once it is kept for the approved source.
        (await path.Robots.GetAsync(Url(Host, "/x"), Owner, Ct)).Rules.Sitemaps.ShouldBe([Closed("/hemlig-karta.xml")]);
        var told = await path.Robots.GetAsync(Url(Host, "/x"), Asker.Source(Guid.NewGuid(), false), Ct);
        (told.EgressRefusal, told.Rules.Sitemaps.Count, told.Rules.IsAllowed(Url(Host, "/x"))).ShouldBe((HostRefusals.Reserved, 0, false));
        (await path.Robots.CheckAsync(Url(Host, "/x"), Owner, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task A_host_whose_robots_txt_is_ignored_is_reserved_all_the_same()
    {
        var policy = new FixedCrawlPolicy();
        policy.Overrides[Host] = FixedCrawlPolicy.Budget(500) with { Robots = new HostRobots { Mode = "ignore", Reason = "test" } };
        await using var path = _site.Fetch(dns: Dns(), policy: policy);

        (await path.Robots.CheckAsync(Url(Host, "/x"), Asker.NoSource, Ct)).ShouldBe(HostRefusals.Reserved);
    }

    /// <summary>What a rendered page asks for, by the browser's resource types, itself or by a redirect.</summary>
    public static TheoryData<string, string> Embedded() => new()
    {
        { "script", "GET" }, { "stylesheet", "GET" }, { "xhr", "GET" }, { "fetch", "GET" }, { "fetch", "HEAD" }, { "document", "GET" }, { "image", "GET" }, { "media", "GET" },
        { "font", "GET" }, { "eventsource", "GET" }, { "other", "GET" }, { "fetch", "POST" },
    };

    [Theory]
    [MemberData(nameof(Embedded))]
    public async Task Nothing_that_a_rendered_page_embeds_from_the_host_is_fetched(string type, string method)
    {
        _pages["/till"] = "-> " + Closed("/data");
        _pages["/data"] = "{\"hemligt\":true}";
        await using var path = _site.Fetch(dns: Dns());
        RenderFetcher Page(Asker asker, string host) => path.RenderFetchers.For(
            new RenderPage(Url(host, "/"), asker, "internal", Guid.NewGuid(), path.Robots.For(asker), RenderTestKit.Options().Limits()) { LeasedHost = Url(host, "/").Authority });

        var page = Page(Asker.Source(Guid.NewGuid(), false), TestSite.Host);
        foreach (var url in new[] { Url(Host, "/data"), Url("www." + Host, "/data"), Url("127.0.0.1", "/data"), _site.Url("/till") })
        {
            var response = await page.FetchAsync(new RenderSubrequest(method, url, [], null, type), Ct);
            response.Kind.ShouldNotBe(RenderResponseKind.Fetched, url.AbsoluteUri);
            response.Body.Length.ShouldBe(0, url.AbsoluteUri);
        }

        Reached().ShouldBeEmpty();
        _hits.ShouldNotContain(h => h.StartsWith("127.0.0.1", StringComparison.Ordinal));

        // The approved source's own page gets it, and scripts of an open host.
        if (type is "script" or "fetch" && method == "GET")
        {
            (await Page(Owner, Host).FetchAsync(new RenderSubrequest(method, Url(Host, "/data"), [], null, type), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
            (await Page(Owner, Host).FetchAsync(new RenderSubrequest(method, Url("other.test", "/data"), [], null, type), Ct)).Kind.ShouldBe(RenderResponseKind.Fetched);
        }
    }

    [Fact]
    public async Task A_script_kept_for_the_approved_sources_page_is_not_given_to_another_run()
    {
        _pages["/app.js"] = "hemligt()";
        await using var path = _site.Fetch(dns: Dns());
        async Task<RenderResponse> ScriptAsync(Asker asker, string host) => await path.RenderFetchers.For(
                new RenderPage(Url(host, "/"), asker, "internal", Guid.NewGuid(), path.Robots.For(asker), RenderTestKit.Options().Limits()) { LeasedHost = Url(host, "/").Authority })
            .FetchAsync(new RenderSubrequest("GET", Url(Host, "/app.js"), [], null, "script"), Ct);

        (await ScriptAsync(Owner, Host)).Kind.ShouldBe(RenderResponseKind.Fetched);
        (await ScriptAsync(Asker.Source(Guid.NewGuid(), false), TestSite.Host)).Kind.ShouldBe(RenderResponseKind.Refused);
    }

    [Fact]
    public async Task A_rendered_page_that_goes_there_is_skipped()
    {
        _pages["/app"] = Html("Skal");
        _pages["/a"] = Html("Sida");
        var renderer = new FakeRenderer { Render = (_, _) => Task.FromResult(FakeRenderer.Navigated(Url(Host, "/a"))) };
        await using var path = _site.Fetch(dns: Dns(), renderer: renderer, render: RenderTestKit.Options());
        var settings = JsonSerializer.SerializeToElement(new { urls = new[] { Open("/app") }, fetchMode = "browser" });

        var outcome = await path.Connector.FetchAsync(new FetchContext(Guid.NewGuid(), Asker.NoSource, "public", Guid.NewGuid(), settings, false),
            new WorkItem(IdentityKind.Url, Open("/app"), _site.Url("/app"), 0, WorkHints.None), Ct);

        outcome.ShouldBe(new FetchOutcome.Skipped(HostRefusals.Reserved));
        Reached().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_page_that_has_moved_there_is_not_looked_at()
    {
        // A known page's permanent redirect out of the scope is looked at once, to tell a move from a sign-in.
        _pages["/"] = Html("Start", "/gammal");
        _pages["/gammal"] = Html("Gammal");
        await using var rig = CrawlRig.Create(_site, dns: Dns());
        var source = Guid.NewGuid();
        await rig.CrawlAsync(Context(source, new { startUrls = new[] { Open("/") } }));

        _pages["/gammal"] = "=> " + Closed("/a");
        var results = await rig.CrawlAsync(Context(source, new { startUrls = new[] { Open("/") } }));

        // Nothing is known of the target, so the page is kept as behind a wall.
        Outcome(results, Open("/gammal")).ShouldBe(new FetchOutcome.Skipped(SignInWall.OutOfScope));
        Reached().ShouldBeEmpty();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_crawl_skips_its_addresses_as_start_page_as_leaf_and_in_a_sitemap_and_never_asks_for_its_sitemap(bool named)
    {
        _pages[TestSite.Host + "/"] = Html("Start", Closed("/lank"), "/under");
        _pages["/under"] = Html("Under");
        _pages["/lank"] = Html("Länkad");
        _pages["/karta.xml"] = $"<?xml version=\"1.0\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\"><url><loc>{Closed("/i-kartan")}</loc></url></urlset>";
        _pages[TestSite.Host + "/robots.txt"] = $"Sitemap: {Open("/karta.xml")}\nSitemap: {Closed("/karta.xml")}\n";
        _pages[TestSite.Host + "/index.xml"] = $"<?xml version=\"1.0\"?><sitemapindex xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\"><sitemap><loc>{Closed("/karta.xml")}</loc></sitemap></sitemapindex>";
        await using var rig = CrawlRig.Create(_site, dns: Dns());
        var context = Context(Guid.NewGuid(), named
            ? new { startUrls = new[] { Open("/"), Closed("/start") }, sitemaps = new[] { Closed("/karta.xml"), Open("/index.xml") } }
            : new { startUrls = new[] { Open("/") }, include = new[] { "**", $"{Host}/**" } });

        var results = await rig.CrawlAsync(context);

        Reached().ShouldBeEmpty();
        Outcome(results, Open("/under")).ShouldBeOfType<FetchOutcome.Content>();
        Outcome(results, Closed("/lank")).ShouldBe(new FetchOutcome.Skipped(HostRefusals.Reserved));
        Outcome(results, Closed("/i-kartan")).ShouldBe(new FetchOutcome.Skipped(HostRefusals.Reserved));
        if (named)
        {
            Outcome(results, Closed("/start")).ShouldBe(new FetchOutcome.Skipped(HostRefusals.Reserved));
            // What its sitemaps list is not known: the run says why, and takes nothing as removed.
            (await rig.Store.GetAsync(context.Run.RunId, Ct))!.PausedHosts[Url(Host, "/").Authority].Reason.ShouldBe(HostRefusals.Reserved);
            (await rig.Traversal.EvaluateAsync(context, cancelled: false, Ct)).Complete.ShouldBeFalse();
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_the_approved_source_fetched_answers_no_other_source_at_the_same_level(bool approvedFirst)
    {
        // One frontier row and one stored page per address and level: the other source had the page before the host was reserved.
        _pages["/"] = Html("Start", "/a");
        _pages["/a"] = Html("Öppen");
        var policy = new FixedCrawlPolicy { FreshnessHours = 24 };
        policy.Overrides[Host] = FixedCrawlPolicy.Budget(500);
        await using var rig = CrawlRig.Create(_site, policy, dns: Dns());
        rig.Store.AnyResponse = new StoredResponse("text/html", 1, null, "http") { SourceSettings = "{}" };
        var other = Guid.NewGuid();
        _site.Reservations.Current = HostReservations.None;
        await rig.CrawlAsync(Context(other, new { startUrls = new[] { Closed("/") } }, RunTrigger.Schedule));

        _site.Reservations.Current = new HostReservations([FixedReservations.Approved(Approved, [Host])]);
        _pages["/a"] = Html("Hemlig", "/hemlig-adress");
        _pages["/hemlig-adress"] = Html("Hemlig adress");
        var mine = Context(Approved, new { startUrls = new[] { Closed("/") } }, RunTrigger.Manual, Owner);
        var theirs = Context(other, new { startUrls = new[] { Closed("/") } }, RunTrigger.Schedule);
        Dictionary<string, CrawlFetchResult> skipped;
        if (approvedFirst)
        {
            Outcome(await rig.CrawlAsync(mine), Closed("/a")).ShouldBeOfType<FetchOutcome.Content>();
            _hits.Clear();
            skipped = await rig.CrawlAsync(theirs);
            Reached().ShouldBeEmpty();
        }
        else
        {
            // Both wait at once: one job of an address serves every claim of it.
            theirs = await rig.ListAsync(theirs, release: false);
            mine = await rig.ListAsync(mine);
            Outcome(await rig.DrainAsync(mine), Closed("/a")).ShouldBeOfType<FetchOutcome.Content>();
            skipped = await rig.DrainAsync(theirs);
        }

        skipped.Values.OfType<CrawlFetchResult.Done>().ShouldAllBe(d => d.Outcome == new FetchOutcome.Skipped(HostRefusals.Reserved) && d.Frontier.Facts == null);
        // Its own last good links lead on; the page's new ones, which only the approved source has read, are not told to it.
        rig.Store.Rows(other).Select(r => r.Url).ShouldBe([Closed("/"), Closed("/a")], ignoreOrder: true);
    }

    [Fact]
    public async Task A_page_that_left_the_sitemap_is_not_asked_whether_it_is_still_there()
    {
        var map = "<?xml version=\"1.0\"?><urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">{0}</urlset>";
        string Entry(string url) => $"<url><loc>{url}</loc><lastmod>2020-01-01</lastmod></url>";
        _pages["/"] = Html("Start");
        _pages["/a"] = Html("Sida");
        _pages[TestSite.Host + "/karta.xml"] = string.Format(System.Globalization.CultureInfo.InvariantCulture, map, Entry(Open("/")) + Entry(Closed("/a")));
        await using var rig = CrawlRig.Create(_site, dns: Dns());
        _site.Reservations.Current = HostReservations.None;
        var source = Guid.NewGuid();
        var settings = new { startUrls = new[] { Open("/") }, include = new[] { "**", $"{Host}/**" }, sitemaps = new[] { Open("/karta.xml") } };
        await rig.CrawlAsync(Context(source, settings));
        _hits.Clear();

        _site.Reservations.Current = new HostReservations([FixedReservations.Approved(Approved, [Host])]);
        _pages[TestSite.Host + "/karta.xml"] = string.Format(System.Globalization.CultureInfo.InvariantCulture, map, Entry(Open("/")));
        var results = await rig.CrawlAsync(Context(source, settings));

        Outcome(results, Closed("/a")).ShouldBe(new FetchOutcome.Skipped(HostRefusals.Reserved));
        Reached().ShouldBeEmpty();
    }

    [Fact]
    public async Task The_end_of_an_approval_stops_the_next_request_of_a_run_that_is_going()
    {
        _pages["/a"] = Html("Sida");
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var until = clock.GetUtcNow().AddMinutes(5);
        var reservations = new FixedReservations { Current = new HostReservations([FixedReservations.Approved(Approved, [Host], until)]) };
        var guard = ConnectorTestKit.Guard(Dns(), _site.Meters.Connector, new FixedEgressPolicy(_site.Port), "127.0.0.1/32", reservations, clock);

        (await guard.CheckAsync(Url(Host, "/a"), EgressPurpose.Fetch, Owner, Ct)).IsAllowed.ShouldBeTrue();
        clock.Advance(TimeSpan.FromMinutes(5));
        var ended = await guard.CheckAsync(Url(Host, "/a"), EgressPurpose.Fetch, Owner, Ct);
        (ended.IsAllowed, ended.Code).ShouldBe((false, HostRefusals.NotApproved));
        (await guard.CheckAsync(Url(Host, "/a"), EgressPurpose.Fetch, Asker.NoSource, Ct)).Code.ShouldBe(HostRefusals.Reserved);
    }

    [Fact]
    public async Task An_address_is_looked_up_only_while_a_host_is_reserved_and_a_reserved_name_without_one_matches_none()
    {
        var dns = new FakeDnsResolver().Add(Host, "198.51.100.7");
        var reservations = new FixedReservations();
        var guard = ConnectorTestKit.Guard(dns, _site.Meters.Connector, new FixedEgressPolicy(), "198.51.100.0/24", reservations);
        async Task<string?> AskAsync(string url) => (await guard.CheckAsync(new Uri(url), EgressPurpose.Fetch, Asker.NoSource, Ct)) is { IsAllowed: false } refused ? refused.Code : null;

        (await AskAsync("http://198.51.100.7/")).ShouldBeNull();
        dns.Calls(Host).ShouldBe(0);
        reservations.Current = new HostReservations([FixedReservations.Approved(Approved, ["gone.test", Host])]);
        (await AskAsync("http://198.51.100.7/")).ShouldBe(HostRefusals.Reserved);
        (await AskAsync("http://198.51.100.8/")).ShouldBeNull();
        // The same address inside an IPv6 one, as a translator takes it: mapped, NAT64, 6to4 and Teredo (its client, inverted).
        foreach (var address in new[] { "[::ffff:198.51.100.7]", "[64:ff9b::198.51.100.7]", "[64:ff9b::c633:6407]", "[2002:c633:6407::1]", "[2001:0:c633:6408::39cc:9bf8]" })
        {
            (await AskAsync($"http://{address}/")).ShouldBe(HostRefusals.Reserved, address);
        }

        (await AskAsync("http://[64:ff9b::198.51.100.8]/")).ShouldBeNull();
        // A name is not looked up for it: another name of the same server is a host of its own.
        var calls = dns.Calls(Host);
        (await AskAsync("http://alias.test/")).ShouldBeNull();
        dns.Calls(Host).ShouldBe(calls);
    }

    private static CrawlRunContext Context(Guid source, object settings, RunTrigger trigger = RunTrigger.Manual, Asker? asker = null)
    {
        var node = JsonSerializer.SerializeToNode(settings)!.AsObject();
        node["crawlWindow"] = "00:00-00:00";
        var json = JsonSerializer.SerializeToElement(node);
        return new CrawlRunContext(new CrawlRunKey(source, "internal", Guid.NewGuid(), asker?.Partition), asker ?? Asker.Source(source, false), Guid.NewGuid(), SyncKind.Sync, trigger, json, Revalidate: false);
    }

    private static FetchOutcome Outcome(Dictionary<string, CrawlFetchResult> results, string url) => results[url].ShouldBeOfType<CrawlFetchResult.Done>(url).Outcome;
}
