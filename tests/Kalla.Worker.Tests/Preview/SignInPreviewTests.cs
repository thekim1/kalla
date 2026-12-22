using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Engine;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Preview;

/// <summary>
/// The check and the preview of a source whose pages ask for a sign-in (connectors design §2.2, §8.1): both say so with
/// <c>http.sign_in_page</c> and the host that asks, and neither reports the page as one that can be read. The page a
/// <c>browser</c> form fetches is judged as rendered, never by its shell.
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class SignInPreviewTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string SignIn = "http.sign_in_page";

    /// <summary>The shell of a site built by JavaScript that carries its sign-in form in the raw page.</summary>
    private const string ShellWithForm =
        "<!doctype html><html lang=\"sv\"><head><title>App</title></head><body><div id=\"app\"><form><input name=\"u\"><input type=\"password\"></form></div></body></html>";

    private static readonly Dictionary<string, string?> Renderer = new() { ["Render:Endpoint"] = RenderTestKit.Options().Endpoint };

    private readonly FakeRenderer _renderer = new();

    [Theory]
    [InlineData(WallKind.Form, false)]
    [InlineData(WallKind.OtherHost, true)]
    public async Task A_crawls_check_fails_on_a_start_page_that_is_a_sign_in_page_and_names_its_host(WallKind wall, bool elsewhere)
    {
        await using var site = await SignInSite.StartAsync();
        site.Walls["/"] = wall;
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            string[] startUrls = [site.Url("/").AbsoluteUri, site.Url("/p/z").AbsoluteUri];
            var result = await PreflightAsync(seed, "crawl", new { startUrls });

            result.State.ShouldBe(PreflightState.Fail);
            Reached(result).ShouldBe([(PreflightState.Fail, SignIn, startUrls[0], Host(site, elsewhere)), (PreflightState.Pass, "http.200", startUrls[1], null)]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_lists_check_warns_of_a_sign_in_page_and_fails_when_every_address_is_one()
    {
        await using var site = await SignInSite.StartAsync();
        site.Walls["/p/a"] = WallKind.OtherHost;
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/z")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            var (a, z) = (site.Url("/p/a").AbsoluteUri, site.Url("/p/z").AbsoluteUri);
            var some = await PreflightAsync(seed, "url-list", new { urls = new[] { a, z } });
            some.State.ShouldBe(PreflightState.Warn);
            Reached(some).ShouldBe([(PreflightState.Warn, SignIn, a, Host(site, true)), (PreflightState.Pass, "http.200", null, null)]);
            some.Checks.Single(c => c.Code == "http.200").Facts!.Value.GetProperty("reachable").GetInt32().ShouldBe(1);

            var all = await PreflightAsync(seed, "url-list", new { urls = new[] { a } });
            all.State.ShouldBe(PreflightState.Fail);
            Reached(all).ShouldBe([(PreflightState.Fail, SignIn, a, Host(site, true))]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("crawl")]
    [InlineData("url-list")]
    public async Task A_browser_forms_check_judges_the_rendered_page_and_not_its_shell(string type)
    {
        // /p/app: a form in the shell and content once rendered; /p/wall: an ordinary shell that renders a sign-in page.
        _renderer.Render = (request, _) => Task.FromResult(FakeRenderer.Page(
            request.Url.AbsolutePath == "/p/app" ? EngineKit.Page("appen", string.Join(' ', Enumerable.Repeat("ord", 60))) : SignInSite.SignInPage));
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(name == "app" ? ShellWithForm : "<html><body><div id=\"app\"></div></body></html>")));
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/app")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: Renderer, services: s => s.AddSingleton<IRenderer>(_renderer));
        try
        {
            string[] urls = [site.Url("/p/app").AbsoluteUri, site.Url("/p/wall").AbsoluteUri];
            var result = await PreflightAsync(seed, type, type == "crawl" ? new { startUrls = urls, fetchMode = "browser" } : new { urls, fetchMode = "browser" });

            var host = site.Url("/").Authority;
            (PreflightState, string, string?, string?)[] expected = type == "crawl"
                ? [(PreflightState.Pass, "http.200", urls[0], null), (PreflightState.Fail, SignIn, urls[1], host)]
                : [(PreflightState.Pass, "http.200", null, null), (PreflightState.Warn, SignIn, urls[1], host)];
            Reached(result).ShouldBe(expected);
            if (type == "url-list")
            {
                result.Checks.Single(c => c.Code == "http.200").Facts!.Value.GetProperty("reachable").GetInt32().ShouldBe(1);
            }

            result.Checks.ShouldContain(c => c.Check == "render" && c.Target == urls[0]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_robots_txt_that_is_a_web_page_is_named_as_one()
    {
        await using var site = await SignInSite.StartAsync();
        site.RobotsHtml = SignInSite.SignInPage;
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/z")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            var result = await PreflightAsync(seed, "crawl", new { startUrls = new[] { site.Url("/").AbsoluteUri } });

            result.State.ShouldBe(PreflightState.Fail);
            result.Checks.ShouldContain(c => c.Check == "robots" && c.State == PreflightState.Fail && c.Code == "robots.web_page");
            result.Checks.ShouldNotContain(c => c.Code == "robots.ok" || c.Code == "http.200");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_preview_of_a_sign_in_page_fails_at_the_fetch_names_the_host_and_shows_nothing_of_it()
    {
        await using var site = await SignInSite.StartAsync();
        site.Walls["/p/a"] = WallKind.OtherHost;
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/z")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<StagePreviewResult>(await EnqueueAsync(seed, new StagePreviewPayload
            {
                CollectionId = seed.CollectionId,
                PipelineVersionId = seed.VersionId,
                Urls = [site.Url("/p/a").AbsoluteUri, site.Url("/p/z").AbsoluteUri],
                UntilStage = "chunk",
            }));

            var walled = result.Documents[0];
            var fetch = walled.Stages[0];
            (fetch.Stage, fetch.State, fetch.Error).ShouldBe(("fetch", PreviewStageState.Failed, SignIn));
            fetch.Facts!.Value.GetProperty("signInHost").GetString().ShouldBe(Host(site, true));
            walled.Stages.Skip(1).ShouldAllBe(s => s.State == PreviewStageState.Skipped);
            walled.SiteProfile.ShouldBeNull();
            result.Documents[1].Stages.ShouldAllBe(s => s.State == PreviewStageState.Succeeded);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Sign_in_pages_are_no_sample_of_how_the_site_builds_its_pages()
    {
        // Twelve listed pages, enough to learn a site profile from, each with the sign-in form at its own address.
        await using var site = await SignInSite.StartAsync();
        site.Sections = ["p", .. Enumerable.Range(1, 12).Select(i => $"s{i}")];
        site.Sitemap = [.. site.Sections.Skip(1).Select(s => $"/{s}/z")];
        foreach (var path in site.Sitemap)
        {
            site.Walls[path] = WallKind.Form;
        }

        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/p/z").AbsoluteUri } });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot,
            settings: new Dictionary<string, string?> { ["Crawl:LearnSiteProfiles"] = "true" });
        try
        {
            var result = await ResultAsync<StagePreviewResult>(await EnqueueAsync(seed, new StagePreviewPayload
            {
                CollectionId = seed.CollectionId,
                PipelineVersionId = seed.VersionId,
                Urls = [site.Url("/p/z").AbsoluteUri],
                Sitemaps = [],
                UntilStage = "parse",
            }));

            var profile = result.Documents[0].SiteProfile.ShouldNotBeNull();
            (profile.Fallback, profile.SampledPages).ShouldBe((SiteProfileFallback.Pages, null));
            site.Hits.Count(h => h.Contains("/z", StringComparison.Ordinal) && !h.Contains("/p/", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(12);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private static string Host(SignInSite site, bool elsewhere) => $"{(elsewhere ? TestSite.SecureHost : TestSite.Host)}:{site.Site.Port}";

    private static (PreflightState, string, string?, string?)[] Reached(PreflightResult result) =>
        [.. result.Checks.Where(c => c.Check == "reachability").Select(c => (c.State, c.Code, c.Target,
            c.Facts is { } facts && facts.TryGetProperty("signInHost", out var host) ? host.GetString() : null))];

    private async Task<PreflightResult> PreflightAsync(SourceSeed seed, string type, object settings) =>
        await ResultAsync<PreflightResult>(await EnqueueAsync(seed, new PreflightPayload
        {
            CollectionId = seed.CollectionId,
            SourceType = type,
            Settings = JsonSerializer.SerializeToElement(settings),
        }));

    private async Task<Guid> EnqueueAsync<T>(SourceSeed seed, T payload)
    {
        var job = new JobRequest(JobClasses.Preview, seed.DepartmentId, seed.Classification, ContractJson.Serialize(payload));
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        return job.Id;
    }

    private async Task<T> ResultAsync<T>(Guid jobId)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var row = await Sql.JobAsync(database.Connection(null), jobId);
            if (row.State is JobStates.Succeeded or JobStates.Failed or JobStates.Dead)
            {
                (row.State, row.LastError).ShouldBe((JobStates.Succeeded, (string?)null));
                using var json = JsonDocument.Parse(row.Result!);
                return ContractJson.Deserialize<T>(json.RootElement);
            }

            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(90), $"preview job {jobId} is still {row.State}");
            await Task.Delay(100, Ct);
        }
    }
}
