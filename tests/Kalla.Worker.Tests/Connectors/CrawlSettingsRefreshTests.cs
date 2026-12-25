using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Jobs;
using Kalla.TestKit;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Egress;
using Kalla.Worker.Connectors.Http;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Connectors.Robots;
using Kalla.Worker.Connectors.Urls;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// A <c>Settings.Crawl</c> change reaches the fetch path of a running worker within one refresh (issue #360): the worker as
/// Program.cs builds it, with only the settings source's clock replaced by a fake one and the test site's name resolved to
/// loopback (admitted by <c>Crawl:AllowedPrivateRanges</c>).
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class CrawlSettingsRefreshTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private const int SentinelPort = 7001;

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly FakeLogCollector _logs = new();
    private TestSite _site = null!;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/robots.txt", () => Results.Text("User-agent: *\nAllow: /\n"));
            app.MapGet("/webbplats/", () => Results.Content("<html><body><p>Testwebbplatsen</p></body></html>", "text/html"));
        });
    }

    public override async ValueTask DisposeAsync()
    {
        await _site.DisposeAsync();
        await base.DisposeAsync();
    }

    [Fact]
    public async Task A_changed_allowed_port_reaches_the_guard_of_a_running_worker_within_one_refresh()
    {
        await using var worker = await StartAsync();
        var guard = worker.Services.GetRequiredService<IEgressGuard>();

        await SetCrawlAsync($$"""{ "allowedPorts": [{{_site.Port}}] }""");
        await RefreshUntilAsync(() => AllowsAsync(guard, _site.Url("/webbplats/")));

        (await AllowsAsync(guard, new Uri($"http://{TestSite.Host}:{SentinelPort}/"))).ShouldBeFalse();
        _logs.Logged(typeof(PlatformCrawlSettingsSource).FullName!, "could not be read").ShouldBeFalse(_logs.Text);
    }

    [Fact]
    public async Task A_robots_txt_the_guard_refused_does_not_outlive_the_settings_change_that_allows_its_port()
    {
        await using var worker = await StartAsync();
        var guard = worker.Services.GetRequiredService<IEgressGuard>();
        var robots = worker.Services.GetRequiredService<RobotsCache>();
        var fetcher = worker.Services.GetRequiredService<HttpFetcher>();
        var page = _site.Url("/webbplats/");

        // A crawl preflight's listing asks for robots.txt of every start host, whether the guard allows the start URL or not.
        var refused = await robots.GetAsync(page, Asker.NoSource, Ct);
        (refused.Status, refused.EgressRefusal).ShouldBe((RobotsStatus.Unreachable, "egress." + EgressGuard.Port));

        await SetCrawlAsync($$"""{ "allowedPorts": [{{_site.Port}}] }""");
        await RefreshUntilAsync(() => AllowsAsync(guard, page));

        // The next preflight's probe of the start URL, as Preflight sends it.
        var result = await fetcher.FetchAsync(
            new HttpFetchRequest(page, Asker.NoSource, EgressPurpose.Preflight, null, null, CanonicalizerOptions.Default, robots.For(Asker.NoSource)), Ct);

        var ok = result.ShouldBeOfType<HttpFetchResult.Ok>(result.ToString());
        await ok.Body.DisposeAsync();
        (await robots.GetAsync(page, Asker.NoSource, Ct)).Status.ShouldBe(RobotsStatus.Ok);
    }

    /// <summary>
    /// The worker with <c>Settings.Crawl</c> allowing only <see cref="SentinelPort"/>, after the settings source's first read
    /// (the guard allows the sentinel port).
    /// </summary>
    private async Task<WorkerHost> StartAsync()
    {
        await SetCrawlAsync($$"""{ "allowedPorts": [{{SentinelPort}}] }""");
        var worker = await WorkerHost.StartAsync(database, services =>
        {
            services.AddSingleton<IDnsResolver>(_site.Resolver());
            services.Replace(ServiceDescriptor.Singleton(sp => new PlatformCrawlSettingsSource(sp.GetRequiredService<JobDatabase>(),
                sp.GetRequiredService<IOptions<CrawlOptions>>(), _clock, sp.GetRequiredService<ILogger<PlatformCrawlSettingsSource>>())));
        }, new Dictionary<string, string?> { ["Crawl:AllowedPrivateRanges"] = "127.0.0.1/32", ["Crawl:LearnSiteProfiles"] = "false" }, _logs, engine: true);
        var guard = worker.Services.GetRequiredService<IEgressGuard>();
        await Commands.WaitUntilAsync(() => AllowsAsync(guard, new Uri($"http://{TestSite.Host}:{SentinelPort}/")), TimeSpan.FromSeconds(60));
        return worker;
    }

    /// <summary>Moves the settings source's clock on by one refresh interval at a time until <paramref name="condition"/> holds.</summary>
    private Task RefreshUntilAsync(Func<Task<bool>> condition) =>
        Commands.WaitUntilAsync(() =>
        {
            _clock.Advance(PlatformCrawlSettingsSource.RefreshInterval);
            return condition();
        }, TimeSpan.FromSeconds(60));

    private static async Task<bool> AllowsAsync(IEgressGuard guard, Uri url) => (await guard.CheckAsync(url, EgressPurpose.Fetch, Asker.NoSource, Ct)).IsAllowed;

    private async Task SetCrawlAsync(string crawl)
    {
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Migrator));
        var row = await db.Settings.FindAsync([PlatformSettings.SingletonId], Ct);
        if (row is null)
        {
            row = new PlatformSettings { UpdatedAt = DateTimeOffset.UtcNow };
            db.Settings.Add(row);
        }

        row.Crawl = crawl;
        await db.SaveChangesAsync(Ct);
    }
}
