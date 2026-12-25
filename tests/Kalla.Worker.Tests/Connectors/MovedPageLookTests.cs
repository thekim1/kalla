using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// The look at where a known page's permanent redirect leads (connectors design §3.2, §6.3): one request in the target host's
/// own slot, recorded on that host and not on the first, and none while the target host is paused.
/// </summary>
public sealed class MovedPageLookTests : IAsyncLifetime
{
    private const string Text = "<html><body><main><p>En sida med text.</p></main></body></html>";

    private readonly ConcurrentQueue<string> _hits = new();
    private readonly InMemoryCrawlHostStore _hosts = new(TimeProvider.System);
    private volatile bool _moved;
    private volatile int _status = StatusCodes.Status200OK;
    private TimeSpan _delay;
    private TestSite _site = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string First => $"{TestSite.Host}:{_site.Port}";

    private string Target => $"{TestSite.SecureHost}:{_site.Port}";

    public async ValueTask InitializeAsync() => _site = await TestSite.StartAsync(app =>
    {
        app.MapGet("/", () => Results.Content("<html><body><main><p>Start</p><a href=\"/p\">P</a></main></body></html>", "text/html"));
        app.MapGet("/p", () => _moved ? Results.Redirect($"http://{Target}/ny", permanent: true) : Results.Content(Text, "text/html"));
        app.MapGet("/ny", async (HttpContext context) =>
        {
            _hits.Enqueue(context.Request.Host.Host);
            await Task.Delay(_delay, context.RequestAborted);
            context.Response.Headers.RetryAfter = "120";
            return _status == StatusCodes.Status200OK ? Results.Content(Text, "text/html") : Results.StatusCode(_status);
        });
    });

    public ValueTask DisposeAsync() => _site.DisposeAsync();

    [Fact]
    public async Task The_look_takes_the_target_hosts_slot_and_its_time_is_not_the_first_hosts()
    {
        await using var rig = CrawlRig.Create(_site, hosts: _hosts);
        var source = Guid.NewGuid();
        await rig.CrawlAsync(Context(source));
        _moved = true;
        _delay = TimeSpan.FromSeconds(2);

        var results = await rig.CrawlAsync(Context(source));

        Outcome(results).ShouldBe(new FetchOutcome.Gone("http.moved_out_of_scope"));
        _hits.ShouldBe([TestSite.SecureHost]);
        _hosts[Target].LatencyEwmaMs!.Value.ShouldBeGreaterThan(1000);
        (_hosts[First].LatencyEwmaMs ?? 0).ShouldBeLessThan(300, "a fifth of the two seconds would be 400");
    }

    [Fact]
    public async Task A_429_from_the_target_backs_that_host_off_and_the_page_is_kept()
    {
        await using var rig = CrawlRig.Create(_site, hosts: _hosts);
        var source = Guid.NewGuid();
        await rig.CrawlAsync(Context(source));
        (_moved, _status) = (true, StatusCodes.Status429TooManyRequests);

        var results = await rig.CrawlAsync(Context(source));

        Outcome(results).ShouldBe(new FetchOutcome.Skipped("redirect.out_of_scope"));
        _hosts[Target].BackoffFactor.ShouldBeGreaterThan(1);
        _hosts[First].BackoffFactor.ShouldBe(1);
    }

    [Fact]
    public async Task While_the_target_host_is_paused_it_is_not_asked_and_the_page_is_tried_again_later()
    {
        await using var rig = CrawlRig.Create(_site, hosts: _hosts);
        var source = Guid.NewGuid();
        await rig.CrawlAsync(Context(source));
        await _hosts.EnsureAsync(new CrawlHostState { Host = Target, Kind = HostKind.External, RequestsPerSecond = 500, MaxConnections = 4 }, Ct);
        await _hosts.PauseAsync(Target, DateTimeOffset.UtcNow.AddHours(1), Ct);
        _moved = true;

        var context = Context(source);
        var page = await rig.Connector.FetchPageAsync(context.FetchContext,
            new WorkItem(IdentityKind.Url, _site.Url("/p").AbsoluteUri, _site.Url("/p"), 1, new WorkHints(ContentHash: "ab")), null, Ct);

        page.Outcome.ShouldBeOfType<FetchOutcome.Transient>().Reason.ShouldBe(HostBudget.Paused);
        _hits.ShouldBeEmpty();
    }

    private FetchOutcome Outcome(Dictionary<string, CrawlFetchResult> results) =>
        results[_site.Url("/p").AbsoluteUri].ShouldBeOfType<CrawlFetchResult.Done>().Outcome;

    private CrawlRunContext Context(Guid source) =>
        new(new CrawlRunKey(source, "public", Guid.NewGuid(), null), Asker.NoSource, Guid.NewGuid(), SyncKind.Sync, RunTrigger.Manual,
            ContractJson.ToElement(new CrawlSettings { StartUrls = [_site.Url("/").AbsoluteUri] }), Revalidate: false, Incremental: false);
}
