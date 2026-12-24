using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Parsing;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Jobs;
using Kalla.Worker.Preview;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Html;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Processing.Persistence;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Engine;
using Kalla.Worker.Tests.Processing;
using SiteProfile = Kalla.Pipelines.SiteProfiles.SiteProfile;

namespace Kalla.Worker.Tests.Preview;

/// <summary>
/// The source preview learns the site profile of a crawl host without one and shows it, storing nothing (connectors design
/// §5.6 <i>Learning</i>; admin design §6.4; to-verify #160 on the fixtures): the <i>After</i> text is the learned profile's, at one
/// request a second the preview ends inside its deadline, and nothing but the preview's own blobs and the host budget is
/// written, also when it fails or is cancelled halfway. Where it learns nothing the preset is shown with the reason: too
/// little time (the deadline, a long <c>Crawl-delay</c>), too few pages, a failed listing, learning switched off, another host.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class PreviewLearnsProfileTests(RagDatabaseFixture database, FakeGatewayFactory gateway, ITestOutputHelper output) : EngineTest(database.ResetAsync)
{
    private const string StartPath = "/byggaboochmiljo.4.1c16b00a1742340e02ea2a.html";
    private const string PagePath = "/byggaboochmiljo/avfallochatervinning/hamtning.4.27a2de8b172da059ace15f4.html";
    private const string OtherHost = "other.test";

    private static readonly HtmlExtractor Extractor = new(new HtmlPresets());

    [Fact]
    public async Task An_unsaved_crawl_of_the_umea_fixture_shows_the_learned_profile_inside_two_minutes_at_one_request_a_second_and_stores_nothing()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await SiteProfileLearningTests.UmeaSiteAsync(requests);
        var seed = await SeedAsync(site.Url(StartPath));
        // No municipal host: the budget of an external one, 1 request a second.
        await using var worker = await StartAsync(site, services => services.AddSingleton<ICrawlPolicySource>(new FixedCrawlPolicy()));
        var before = await StateAsync();

        var took = Stopwatch.StartNew();
        var (jobId, result) = await PreviewAsync(seed, Unsaved(seed, [], site.Url(PagePath)));
        took.Stop();

        var pages = requests.Where(r => r.Path.EndsWith(".html", StringComparison.Ordinal)).ToList();
        output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"preview at 1 request a second: {took.Elapsed.TotalSeconds:F1} s, {pages.Count} pages requested"));
        took.Elapsed.ShouldBeLessThan(StagePreview.Deadline);
        Stopwatch.GetElapsedTime(pages[0].At, pages[^1].At).ShouldBeGreaterThan(TimeSpan.FromSeconds(0.9 * (pages.Count - 1)), "every page waits for its slot of the host budget");
        requests.First(r => r.Path != "/robots.txt").Path.ShouldBe(PagePath, "the preview's own page comes before the learning's listing");

        var document = result.Documents.ShouldHaveSingleItem();
        document.Stages.ShouldAllBe(s => s.State == PreviewStageState.Succeeded);
        Learned(document.SiteProfile, 17);
        await AfterShouldBeAsync(worker, seed, document, Page(PagePath), UmeaCorpusTests.UmeaProfile with { IgnoreQueryParams = [] });
        await NothingStoredAsync(before, jobId);
    }

    [Fact]
    public async Task A_saved_crawls_preview_reads_the_sources_sitemaps_and_shows_a_learned_root_the_preset_lacks_and_a_base_preview_is_not_learned_again()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await SiteProfileLearningTests.UmeaSiteAsync(requests, SiteProfileRelearnCheckTests.DivRedesign);
        var seed = await SeedAsync(site.Url(StartPath), $"http://{OtherHost}:{site.Port}/sitemap.xml", site.Url("/finns-inte.xml").AbsoluteUri);
        await using var worker = await StartAsync(site);
        var before = await StateAsync();

        var (first, result) = await PreviewAsync(seed, Saved(seed, site.Url(PagePath)));

        var document = result.Documents.ShouldHaveSingleItem();
        Learned(document.SiteProfile, 17);
        requests.ShouldContain(r => r.Path == "/finns-inte.xml", "the saved source's own sitemaps are listed");
        requests.ShouldNotContain(r => r.Host == OtherHost, "a sitemap on another host is not read");
        var page = SiteProfileRelearnCheckTests.DivRedesign(Page(PagePath));
        var expected = new SiteProfileLearner(Extractor).Learn("site.test", SiteProfileRelearnCheckTests.RedesignSample(SiteProfileRelearnCheckTests.DivRedesign), 18).Profile;
        await AfterShouldBeAsync(worker, seed, document, page, expected);
        Text(Extractor.Extract(page, null).Document).ShouldNotBe(Text(Extractor.Extract(page, new HtmlProfileVersion("site.test", 0, expected)).Document),
            "the redesign tells the learned profile from the preset");
        await NothingStoredAsync(before, first);

        // On top of the first preview the profile is read from its copy, so the site is not asked again.
        var asked = requests.Count;
        var (second, again) = await PreviewAsync(seed, Saved(seed, site.Url(PagePath)) with { BasePreviewJobId = first });
        Learned(again.Documents.ShouldHaveSingleItem().SiteProfile, 17);
        requests.Count.ShouldBe(asked);
        await NothingStoredAsync(before, first, second);
    }

    [Fact]
    public async Task A_host_with_an_applied_profile_is_not_sampled_and_shows_its_version()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await SiteProfileLearningTests.UmeaSiteAsync(requests);
        var seed = await SeedAsync(site.Url(StartPath));
        var version = await RowAsync(seed, UmeaCorpusTests.UmeaProfile);
        await using var worker = await StartAsync(site);

        var (_, result) = await PreviewAsync(seed, Saved(seed, site.Url(PagePath)));

        var shown = result.Documents.ShouldHaveSingleItem().SiteProfile.ShouldNotBeNull();
        (shown.Origin, shown.SiteProfileVersionId, shown.NotStored, shown.Fallback).ShouldBe((SiteProfileOrigin.Manual, version, false, null));
        requests.ShouldNotContain(r => r.Path == "/sitemap.xml");
    }

    [Theory]
    [InlineData("pages")]
    [InlineData("listing")]
    [InlineData("off")]
    [InlineData("crawl-delay")]
    [InlineData("error")]
    public async Task Without_a_learned_profile_the_preset_is_shown_with_the_reason(string because)
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, count: because == "pages" ? SiteProfileLearner.MinPages - 2 : 12, robots: because == "crawl-delay" ? "Crawl-delay: 30\n" : "",
            sitemap: because == "listing" ? _ => Results.StatusCode(500) : null);
        var seed = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site, services =>
        {
            if (because == "error")
            {
                services.AddSingleton(new SiteProfileLearner(null!));
            }
        }, learn: because != "off");
        var before = await StateAsync();

        var took = Stopwatch.StartNew();
        var (jobId, result) = await PreviewAsync(seed, Unsaved(seed, [], site.Url("/")));

        var document = result.Documents.ShouldHaveSingleItem();
        document.Stages.ShouldAllBe(s => s.State == PreviewStageState.Succeeded, "the preview goes on without a learned profile");
        var expected = because switch
        {
            "pages" => SiteProfileFallback.Pages,
            "listing" => SiteProfileFallback.Listing,
            "off" => SiteProfileFallback.Off,
            "crawl-delay" => SiteProfileFallback.Time,
            _ => SiteProfileFallback.Error,
        };
        Preset(document.SiteProfile, expected);
        await AfterShouldBeAsync(worker, seed, document, Encoding.UTF8.GetBytes(EngineKit.Page("sida 0")), null);
        if (because is "off" or "crawl-delay")
        {
            // Not even the listing is begun when the host's pace cannot give the smallest sample.
            requests.ShouldNotContain(r => r.Path == "/sitemap.xml");
            took.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(60), "shorter than the 75 s the learning may take");
        }

        await NothingStoredAsync(before, jobId);
    }

    [Fact]
    public async Task Own_pages_that_use_up_the_time_leave_the_preset_with_the_reason_and_their_stages_still_run()
    {
        var clock = new ShiftedTime();
        var requests = new ConcurrentQueue<SiteRequest>();
        // Reading the preview's own page takes 80 s on the preview's clock: more than the deadline less the margin and the stages' 30 s.
        await using var site = await PagesSiteAsync(requests, 12, page: _ =>
        {
            clock.Shift = TimeSpan.FromSeconds(80);
            return Task.FromResult<IResult?>(null);
        });
        var seed = await SeedAsync(site.Url("/"));
        // The shifted clock also times the page: the host's pace must not follow that, or it alone would end the learning.
        var policy = new FixedCrawlPolicy("site.test") { Overrides = { ["site.test"] = new() { AdaptToLatency = false } } };
        await using var worker = await StartAsync(site, services => services.AddSingleton<ICrawlPolicySource>(policy));
        var before = await StateAsync();

        var (jobId, result) = await RunAsync(worker, clock, seed, Unsaved(seed, [], site.Url("/")), Ct);

        var document = result.Documents.ShouldHaveSingleItem();
        document.Stages.ShouldAllBe(s => s.State == PreviewStageState.Succeeded);
        Preset(document.SiteProfile, SiteProfileFallback.Time);
        requests.ShouldNotContain(r => r.Path == "/sitemap.xml");
        await NothingStoredAsync(before, jobId);
    }

    [Fact]
    public async Task A_page_that_never_answers_leaves_the_stages_of_the_others_their_time()
    {
        var clock = new ShiftedTime();
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 12, page: async context =>
        {
            if (context.Request.Path == "/vidare")
            {
                clock.EndFetching();
                await Task.Delay(TimeSpan.FromMinutes(2), context.RequestAborted);
            }

            return null;
        });
        var seed = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site);

        // The time for fetching is over once the hanging request has come; the preview's own deadline stays two real minutes away.
        var (_, result) = await RunAsync(worker, clock, seed, Unsaved(seed, [], site.Url("/"), site.Url("/vidare")), Ct);

        result.Documents.Count.ShouldBe(2);
        result.Documents[0].Stages.ShouldAllBe(s => s.State == PreviewStageState.Succeeded);
        Preset(result.Documents[0].SiteProfile, SiteProfileFallback.Time);
        var hung = result.Documents[1].Stages;
        (hung[0].Stage, hung[0].State, hung[0].Error).ShouldBe(("fetch", PreviewStageState.Failed, StagePreview.DeadlineReached));
        hung.Skip(1).ShouldAllBe(s => s.State == PreviewStageState.Skipped);
    }

    /// <summary>The learning's time runs out while pages are read: under ten pages it learns nothing, from ten on it learns from what it has.</summary>
    [Theory]
    [InlineData(4, false)]
    [InlineData(11, true)]
    public async Task Learning_ends_when_its_time_is_up_also_in_the_middle_of_a_request(int answering, bool learns)
    {
        var clock = new FakeTimeProvider();
        var requests = new ConcurrentQueue<SiteRequest>();
        var (answered, timeUp) = (0, 0L);
        await using var site = await PagesSiteAsync(requests, 30, page: async context =>
        {
            if (Interlocked.Increment(ref answered) > answering)
            {
                // The time runs out now, however long the pages before took.
                timeUp = Stopwatch.GetTimestamp();
                clock.Advance(TimeSpan.FromSeconds(76));
                await Task.Delay(TimeSpan.FromMinutes(5), context.RequestAborted);
            }

            return null;
        });
        var seed = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site);
        var before = await StateAsync();
        var jobId = Guid.CreateVersion7();
        var left = TimeSpan.FromSeconds(75);

        var found = await ActivatorUtilities.CreateInstance<PreviewProfileLearning>(worker.Services, clock).LearnAsync(jobId, StoreOf(worker, seed, jobId), null, Unsaved(seed, [], site.Url("/")),
            seed.Classification, [Content(site.Url("/"))], left, Ct);

        Stopwatch.GetElapsedTime(timeUp).ShouldBeLessThan(HttpFetcher.HeaderTimeout, "the request in progress was ended, not left to its own timeout");
        var profile = found["site.test"];
        (profile.Fallback, profile.Pages).ShouldBe(learns ? (null, answering) : (SiteProfileFallback.Time, null));
        await NothingStoredAsync(before, jobId);
    }

    [Fact]
    public async Task Each_host_of_the_crawl_is_learned_and_a_page_that_leads_to_another_host_is_not()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 12, page: context => Task.FromResult(
            context.Request.Path == "/vidare" ? Results.Redirect($"http://third.test:{context.Request.Host.Port}/s1/sida") : null));
        var seed = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site, services => services
            .AddSingleton<IDnsResolver>(site.Resolver().Add(OtherHost, "127.0.0.1").Add("third.test", "127.0.0.1"))
            .AddSingleton<ICrawlPolicySource>(new FixedCrawlPolicy("site.test", OtherHost, "third.test")));
        var before = await StateAsync();

        var (jobId, result) = await PreviewAsync(seed, Unsaved(seed, [], site.Url("/"), new Uri($"http://{OtherHost}:{site.Port}/"), site.Url("/vidare")));

        result.Documents.Select(d => d.SiteProfile!.Host).ShouldBe(["site.test", OtherHost, "third.test"]);
        Learned(result.Documents[0].SiteProfile, 12, "site.test");
        Learned(result.Documents[1].SiteProfile, 12, OtherHost);
        Preset(result.Documents[2].SiteProfile, SiteProfileFallback.OtherHost, "third.test");
        requests.Where(r => r.Path == "/sitemap.xml").Select(r => r.Host).Distinct().Order(StringComparer.Ordinal).ShouldBe([OtherHost, "site.test"]);
        await NothingStoredAsync(before, jobId);
    }

    /// <summary>An unsaved source's sitemaps are fetched as a crawl's are: another port of the host is refused by the egress guard, another host's not requested.</summary>
    [Fact]
    public async Task Unsaved_sitemaps_keep_the_egress_guard_and_the_host()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 12, robots: "Disallow: /sitemap.xml\n");
        var seed = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site, services => services.AddSingleton<IDnsResolver>(site.Resolver().Add(OtherHost, "127.0.0.1")));

        var (_, refused) = await PreviewAsync(seed, Unsaved(seed, ["http://site.test:1/sitemap.xml", $"http://{OtherHost}:{site.Port}/egen.xml"], site.Url("/")));
        Preset(refused.Documents.ShouldHaveSingleItem().SiteProfile, SiteProfileFallback.Listing);
        requests.ShouldNotContain(r => r.Host == OtherHost);

        var (_, allowed) = await PreviewAsync(seed, Unsaved(seed, [site.Url("/egen.xml").AbsoluteUri], site.Url("/")));
        Learned(allowed.Documents.ShouldHaveSingleItem().SiteProfile, 12);
    }

    [Fact]
    public async Task A_preview_cancelled_while_it_samples_leaves_nothing_behind()
    {
        var jobId = Guid.CreateVersion7();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 30, page: async _ =>
        {
            if (requests.Count(r => r.Path.EndsWith("/sida", StringComparison.Ordinal)) == 12)
            {
                await cancel.CancelAsync();
            }

            return null;
        });
        var seed = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site);
        var before = await StateAsync();

        await Should.ThrowAsync<OperationCanceledException>(() => RunAsync(worker, TimeProvider.System, seed, Unsaved(seed, [], site.Url("/")), cancel.Token, jobId));

        var sampled = Sampled(requests);
        sampled.ShouldBeInRange(12, 13, "cancelled halfway");
        await NothingStoredAsync(before, jobId);

        // The same preview runs again (a stopped worker hands its job back): it does not sample the host a second time. A new one does.
        var (_, again) = await RunAsync(worker, TimeProvider.System, seed, Unsaved(seed, [], site.Url("/")), Ct, jobId);
        Preset(again.Documents.ShouldHaveSingleItem().SiteProfile, SiteProfileFallback.Error);
        Sampled(requests).ShouldBe(sampled);
        var (next, fresh) = await RunAsync(worker, TimeProvider.System, seed, Unsaved(seed, [], site.Url("/")) with { BasePreviewJobId = jobId }, Ct);
        Learned(fresh.Documents.ShouldHaveSingleItem().SiteProfile, 30);
        await NothingStoredAsync(before, jobId, next);
    }

    /// <summary>A refusal without an attempt (the parser is busy) runs the preview again: the host is not sampled again, whether it was learned or not.</summary>
    [Theory]
    [InlineData(8, false)]
    [InlineData(12, true)]
    public async Task A_preview_that_the_parser_refuses_twice_samples_the_host_once(int pages, bool learns)
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, pages, page: context => Task.FromResult(
            context.Request.Path == "/vidare" ? Results.Bytes("%PDF-1.7\n% vidare\n%%EOF\n"u8.ToArray(), "application/pdf") : null));
        var seed = await SeedAsync(site.Url("/"));
        var converter = new BusyConverter(2);
        await using var worker = await StartAsync(site, services => services
            .AddSingleton<IParserConverter>(converter)
            .AddSingleton<IParserBuild>(new FixedBuild("sha256:preview-learns"))
            .AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }]))));
        var before = await StateAsync();

        var (jobId, result) = await PreviewAsync(seed, Unsaved(seed, [], site.Url("/"), site.Url("/vidare")));

        converter.Refused.ShouldBe(2);
        result.Documents.ShouldAllBe(d => d.Stages.All(s => s.State == PreviewStageState.Succeeded));
        if (learns)
        {
            Learned(result.Documents[0].SiteProfile, pages);
        }
        else
        {
            Preset(result.Documents[0].SiteProfile, SiteProfileFallback.Pages);
        }

        requests.Count(r => r.Path == "/sitemap.xml").ShouldBe(1);
        requests.Where(r => r.Path.EndsWith("/sida", StringComparison.Ordinal)).GroupBy(r => r.Path).Count().ShouldBe(pages - 1);
        requests.Count(r => r.Path == "/s5/sida").ShouldBe(1);
        await NothingStoredAsync(before, jobId);
    }

    /// <summary>The form lets a source be below its knowledge base: the preview then looks up and learns the profile, and keeps its outputs, at the source's level.</summary>
    [Fact]
    public async Task An_unsaved_source_below_its_knowledge_base_is_previewed_at_its_own_level()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 12);
        var seed = await SeedAsync(site.Url("/"));
        seed.Classification.ShouldBe(Kalla.Domain.Classification.Internal);
        await RowAsync(seed, UmeaCorpusTests.UmeaProfile);
        await using var worker = await StartAsync(site);
        var before = await StateAsync();

        var (jobId, result) = await PreviewAsync(seed, Unsaved(seed, [], site.Url("/")), Kalla.Domain.Classification.Public);

        var document = result.Documents.ShouldHaveSingleItem();
        document.Stages.ShouldAllBe(s => s.State == PreviewStageState.Succeeded);
        Learned(document.SiteProfile, 12);
        var shown = worker.Services.GetRequiredService<IBlobStore>().ForLevel(Kalla.Domain.Classification.Public);
        (await shown.OpenReadAsync(new BlobKey(document.SiteProfile!.After), null, Ct)).ShouldNotBeNull().Dispose();
        await NothingStoredAsync(before, jobId);

        // At the knowledge base's own level the host has its profile.
        var (_, above) = await PreviewAsync(seed, Unsaved(seed, [], site.Url("/")));
        above.Documents.ShouldHaveSingleItem().SiteProfile!.Origin.ShouldBe(SiteProfileOrigin.Manual);
    }

    [Fact]
    public async Task A_preview_beside_a_crawl_of_the_same_host_learns_and_the_crawl_finishes_in_the_hosts_pace()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 60);
        var seed = await SeedAsync(site.Url("/"));
        // A failed first learning holds the sync's own learning off for the week; the preview learns all the same.
        await RowAsync(seed, null);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active' WHERE "Id" = $1""", seed.SourceId);
        await using var worker = await StartAsync(site);
        try
        {
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await UntilAsync(() => requests.Count(r => r.Path.EndsWith("/sida", StringComparison.Ordinal)) >= 5);

            var (_, result) = await PreviewAsync(seed, Saved(seed, site.Url("/")));
            Learned(result.Documents.ShouldHaveSingleItem().SiteProfile, SiteProfileLearner.TargetPages);

            var run = await EngineKit.WaitForRunAsync(database, runId, TimeSpan.FromSeconds(120));
            (run.State, run.Added, run.Failed).ShouldBe((RunStates.Succeeded, 60, 0));
            var sent = requests.Where(r => r.Path == "/" || r.Path.EndsWith("/sida", StringComparison.Ordinal)).Select(r => r.At).Order().ToList();
            Stopwatch.GetElapsedTime(sent[0], sent[^1]).ShouldBeGreaterThan(TimeSpan.FromMilliseconds(80 * (sent.Count - 1)), "one budget of 10 requests a second for both");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await ForgetAsync();
        }
    }

    [Fact]
    public async Task An_address_list_and_the_personal_data_highlights_learn_nothing()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await PagesSiteAsync(requests, 12);
        await ForgetAsync();
        var list = await EngineKit.SeedUrlListAsync(database, [site.Url("/")]);
        await EngineKit.PauseAsync(database, list);
        var crawl = await SeedAsync(site.Url("/"));
        await using var worker = await StartAsync(site);

        var (_, saved) = await PreviewAsync(list, Saved(list, site.Url("/")));
        var (_, unsaved) = await PreviewAsync(list, Unsaved(list, null, site.Url("/")));
        var (_, highlights) = await PreviewAsync(crawl, Saved(crawl, site.Url("/")) with { PiiSpans = true });

        foreach (var result in new[] { saved, unsaved, highlights })
        {
            Preset(result.Documents.ShouldHaveSingleItem().SiteProfile, null);
        }

        requests.ShouldNotContain(r => r.Path == "/sitemap.xml");
    }

    /// <summary>
    /// A site of <paramref name="count"/> HTML pages, the start page among them, each in a section of its own and listed in
    /// <c>/sitemap.xml</c> and <c>/egen.xml</c> under the host the listing was asked on. <paramref name="page"/> runs before a
    /// page is answered, and answers instead of it when it returns a result.
    /// </summary>
    private static Task<TestSite> PagesSiteAsync(ConcurrentQueue<SiteRequest> requests, int count, string robots = "", Func<HttpContext, IResult>? sitemap = null,
        Func<HttpContext, Task<IResult?>>? page = null)
    {
        IResult List(HttpContext context) => sitemap?.Invoke(context) ?? Results.Text(
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n"
            + string.Concat(Enumerable.Range(1, count - 1).Select(i => $"<url><loc>http://{context.Request.Host}/s{i}/sida</loc></url>\n")) + "</urlset>\n", "application/xml");
        async Task<IResult> PageAsync(HttpContext context, int number) =>
            (page is null ? null : await page(context)) ?? EngineKit.Html(EngineKit.Page($"sida {number}"));

        return TestSite.StartAsync(app =>
        {
            app.Use(async (context, next) =>
            {
                requests.Enqueue(new SiteRequest(context.Request.Path.Value ?? "", Stopwatch.GetTimestamp(), context.Connection.Id, context.Request.Host.Host));
                await next(context);
            });
            app.MapGet("/robots.txt", () => Results.Text($"User-agent: *\n{robots}Allow: /\n"));
            app.MapGet("/sitemap.xml", List);
            app.MapGet("/egen.xml", List);
            app.MapGet("/", (Delegate)((HttpContext context) => PageAsync(context, 0)));
            app.MapGet("/vidare", (Delegate)((HttpContext context) => PageAsync(context, 0)));
            app.MapGet("/s{number:int}/sida", (int number, HttpContext context) => PageAsync(context, number));
        });
    }

    /// <summary>A crawl source of <paramref name="start"/>, paused, on a host without a profile.</summary>
    private async Task<SourceSeed> SeedAsync(Uri start, params string[] sitemaps)
    {
        await ForgetAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { start.AbsoluteUri }, sitemaps });
        await EngineKit.PauseAsync(database, seed);
        return seed;
    }

    private Task ForgetAsync() => Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" IN ('site.test', 'other.test', 'third.test')""");

    /// <summary>site.test's row at the seed's level: with <paramref name="profile"/> applied by hand, or without a version and a learning held off for a week.</summary>
    private async Task<Guid> RowAsync(SourceSeed seed, SiteProfile? profile)
    {
        var (row, version) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt", "NextLearnAfter") VALUES ($1, $2, 'site.test', now(), now() + interval '7 days')
            """, row, seed.Classification);
        if (profile is not null)
        {
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
                VALUES ($2, $1, 1, $3::jsonb, 'manual', 'applied', 'test', now(), now(), 'test')
                """, row, version, ContractJson.Serialize(profile));
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "AppliedVersionId" = $2 WHERE "Id" = $1""", row, version);
        }

        return version;
    }

    private Task<WorkerHost> StartAsync(TestSite site, Action<IServiceCollection>? services = null, bool learn = true) =>
        EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: new Dictionary<string, string?> { ["Crawl:LearnSiteProfiles"] = learn ? "true" : "false" },
            services: services);

    private static StagePreviewPayload Unsaved(SourceSeed seed, IReadOnlyList<string>? sitemaps, params Uri[] urls) =>
        new() { PipelineVersionId = seed.VersionId, CollectionId = seed.CollectionId, Urls = [.. urls.Select(u => u.AbsoluteUri)], Sitemaps = sitemaps };

    private static StagePreviewPayload Saved(SourceSeed seed, Uri url) =>
        new() { PipelineVersionId = seed.VersionId, CollectionId = seed.CollectionId, SourceId = seed.SourceId, Urls = [url.AbsoluteUri] };

    /// <summary>The preview as a queued job at <paramref name="level"/> (null: the collection's), as the admin enqueues it.</summary>
    private async Task<(Guid JobId, StagePreviewResult Result)> PreviewAsync(SourceSeed seed, StagePreviewPayload payload, string? level = null)
    {
        var job = new JobRequest(JobClasses.Preview, seed.DepartmentId, level ?? seed.Classification, ContractJson.Serialize(payload));
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        var row = await Sql.JobAsync(database.Connection(null), job.Id);
        await UntilAsync(async () => (row = await Sql.JobAsync(database.Connection(null), job.Id)).State is JobStates.Succeeded or JobStates.Failed or JobStates.Dead);
        // A job that was requeued keeps the refusal as its last error.
        row.State.ShouldBe(JobStates.Succeeded, row.LastError);
        using var json = JsonDocument.Parse(row.Result!);
        return (job.Id, ContractJson.Deserialize<StagePreviewResult>(json.RootElement));
    }

    /// <summary>The preview run directly, without a job row, on <paramref name="clock"/>.</summary>
    private static async Task<(Guid JobId, StagePreviewResult Result)> RunAsync(WorkerHost worker, TimeProvider clock, SourceSeed seed, StagePreviewPayload payload,
        CancellationToken cancellationToken, Guid? jobId = null)
    {
        var job = new LeasedJob(jobId ?? Guid.CreateVersion7(), JobClasses.Preview, 0, seed.DepartmentId, null, seed.Classification, null, ContractJson.Serialize(payload), 1, 1, 0, null, null,
            DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(2), Guid.NewGuid(), 1);
        var preview = ActivatorUtilities.CreateInstance<StagePreview>(worker.Services, clock);
        var result = (await preview.RunAsync(job, payload, new JobUsage(new FixedModelPrices(), clock), cancellationToken)).ShouldBeOfType<JobResult.Success>();
        using var json = JsonDocument.Parse(result.ResultJson!);
        return (job.Id, ContractJson.Deserialize<StagePreviewResult>(json.RootElement));
    }

    private static PreviewStore StoreOf(WorkerHost worker, SourceSeed seed, Guid jobId) =>
        new(new PreviewBlobs(worker.Services.GetRequiredService<IBlobStore>().ForLevel(seed.Classification), jobId), worker.Services.GetRequiredService<INodeOutputStore>(), seed.Classification, null);

    private static PreviewContent Content(Uri url) => new(0, Kalla.Domain.Classification.Internal, new byte[32], new BlobKey("raw/internal/x")) { Url = url.AbsoluteUri, MediaType = "text/html" };

    private static void Learned(PreviewSiteProfile? shown, int pages, string host = "site.test")
    {
        shown.ShouldNotBeNull();
        (shown.Host, shown.Origin, shown.NotStored, shown.SampledPages, shown.SiteProfileVersionId, shown.PresetId, shown.Fallback)
            .ShouldBe((host, SiteProfileOrigin.Learned, true, pages, null, null, null));
    }

    private static void Preset(PreviewSiteProfile? shown, SiteProfileFallback? fallback, string host = "site.test")
    {
        shown.ShouldNotBeNull();
        (shown.Host, shown.Origin, shown.NotStored, shown.SampledPages, shown.SiteProfileVersionId, shown.PresetId, shown.Fallback)
            .ShouldBe((host, SiteProfileOrigin.Preset, false, null, null, "generic", fallback));
    }

    /// <summary>The preview's <i>After</i> output is the extraction of <paramref name="page"/> under <paramref name="profile"/> (null: the preset).</summary>
    private static async Task AfterShouldBeAsync(WorkerHost worker, SourceSeed seed, PreviewDocumentResult document, byte[] page, SiteProfile? profile)
    {
        var blobs = worker.Services.GetRequiredService<IBlobStore>().ForLevel(seed.Classification);
        await using var stream = await blobs.OpenReadAsync(new BlobKey(document.SiteProfile!.After), null, Ct);
        var after = (await JsonSerializer.DeserializeAsync<PreviewOutput<ParsedDocument>>(stream.ShouldNotBeNull(), ProcessingJson.Options, Ct))!.Value;
        Text(after).ShouldBe(Text(Extractor.Extract(page, profile is null ? null : new HtmlProfileVersion("site.test", 0, profile)).Document));
    }

    private static string Text(ParsedDocument document) => document.Title + "\n" + JsonSerializer.Serialize(document.Blocks, ProcessingJson.Options);

    private static byte[] Page(string path) =>
        File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, UmeaCorpusTests.Manifest.Single(p => new Uri(p.Url).AbsolutePath == path).File));

    /// <summary>The sample's page requests; the start page is the preview's own too.</summary>
    private static int Sampled(ConcurrentQueue<SiteRequest> requests) => requests.Count(r => r.Path.EndsWith("/sida", StringComparison.Ordinal));

    private static async Task UntilAsync(Func<Task<bool>> done)
    {
        var waited = Stopwatch.StartNew();
        while (!await done())
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(150));
            await Task.Delay(100, Ct);
        }
    }

    private static Task UntilAsync(Func<bool> done) => UntilAsync(() => Task.FromResult(done()));

    /// <summary>
    /// No row changed since <paramref name="before"/> in any <c>content</c> table but the host budget's and the heartbeat's, no
    /// job was added but <paramref name="previews"/>, and every blob is under a preview's own prefix.
    /// </summary>
    private async Task NothingStoredAsync((string Tables, IReadOnlySet<Guid> Jobs, IReadOnlySet<string> Blobs) before, params Guid[] previews)
    {
        var after = await StateAsync();
        after.Tables.ShouldBe(before.Tables);
        after.Jobs.Except(before.Jobs).ShouldBeSubsetOf(previews);
        var written = after.Blobs.Except(before.Blobs, StringComparer.Ordinal).ToList();
        if (previews.Length > 0)
        {
            written.ShouldAllBe(path => previews.Any(id => path.StartsWith(PreviewBlobs.PrefixOf(id).Value + "/", StringComparison.Ordinal)));
        }
        else
        {
            written.ShouldAllBe(path => path.StartsWith("previews/", StringComparison.Ordinal));
        }
    }

    private async Task<(string Tables, IReadOnlySet<Guid> Jobs, IReadOnlySet<string> Blobs)> StateAsync()
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        var tables = await Sql.ScalarAsync<string[]>(database.Connection(null), """
            SELECT array_agg(c.relname::text ORDER BY c.relname) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = 'content' AND c.relkind = 'r' AND c.relname NOT IN ('Jobs', 'CrawlHosts', 'WorkerInstances')
            """);
        tables.ShouldContain("SiteProfiles");
        tables.ShouldContain("ParseObservations");
        var lines = new List<string>();
        foreach (var table in tables)
        {
            lines.Add(await Sql.ScalarAsync<string>(database.Connection(null),
                $"""SELECT '{table} ' || count(*) || ':' || coalesce(md5(string_agg(t::text, '|' ORDER BY t::text)), '-') FROM content."{table}" t"""));
        }

        var jobs = await Sql.ScalarAsync<Guid[]>(database.Connection(null), """SELECT coalesce(array_agg("Id"), '{}'::uuid[]) FROM content."Jobs" """);
        var blobs = BlobRoot.EnumerateFiles("*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(BlobRoot.FullName, f.FullName).Replace(Path.DirectorySeparatorChar, '/')).Where(p => !p.StartsWith("tmp/", StringComparison.Ordinal));
        return (string.Join('\n', lines), jobs.ToHashSet(), blobs.ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>The system clock, with its elapsed time moved on by <see cref="Shift"/>; <see cref="EndFetching"/> ends the preview's time for fetching at once.</summary>
    private sealed class ShiftedTime : TimeProvider
    {
        private static readonly TimeSpan Fetching = StagePreview.Deadline - StagePreview.StagesReserve;
        private ITimer? _fetching;

        public TimeSpan Shift { get; set; }

        public void EndFetching()
        {
            Shift = Fetching;
            _fetching.ShouldNotBeNull().Change(TimeSpan.Zero, Timeout.InfiniteTimeSpan);
        }

        public override long GetTimestamp() => base.GetTimestamp() + (long)(Shift.TotalSeconds * TimestampFrequency);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime == Fetching)
            {
                _fetching = timer;
            }

            return timer;
        }
    }

    /// <summary>A parser that refuses its first <paramref name="refusals"/> calls as busy, then converts.</summary>
    private sealed class BusyConverter(int refusals) : IParserConverter
    {
        private int _calls;

        public int Refused => Math.Min(_calls, refusals);

        public Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref _calls) <= refusals
                ? throw new StageTransientException("parser.busy", TimeSpan.FromMilliseconds(100), countsAttempt: false)
                : Task.FromResult(FakeConverter.Pages(options.Pages!.From, options.Pages.To));
    }
}
