using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Kalla.AdminApi.Organisation;

namespace Kalla.AdminApi.Tests;

/// <summary>Every service answers the probes (P0 checklist #4); the admin API now needs its database.</summary>
[Collection(AdminDatabaseGroup2.Name)]
public sealed class HealthEndpointTests(AdminDatabaseFixture database)
{
    // /health/live and /version come from the same MapDefaultEndpoints call as /health/ready; Kalla.Mcp.Kommun.Tests probes
    // all three, and the release boot test probes them on the deployed services.
    [Fact]
    public async Task Readiness_answers_ok()
    {
        var logs = new FakeLogCollector();
        // With the organisation sync, whose check is part of readiness. The tool identity has a secret: the database is the
        // collection's, and an active tool server another class left there (client credentials, the default) failed the
        // tool-credentials check without one (#1398).
        await using var factory = database.Factory([typeof(OrganisationSync)]).WithWebHostBuilder(web =>
        {
            web.UseSetting("Tools:ClientSecret", "test-tool-secret");
            web.ConfigureTestServices(services => services.AddLogging(b => b.AddProvider(new FakeLoggerProvider(logs)).SetMinimumLevel(LogLevel.Debug)));
        });
        var started = DateTimeOffset.UtcNow;
        using var client = factory.CreateClient();

        // Asked again for a while, as a probe asks: a check that fails for a moment under load (the database's connection) is
        // not the answer, one that keeps failing is.
        var deadline = Stopwatch.StartNew();
        var status = await ReadyAsync(client);
        while (status != HttpStatusCode.OK && deadline.Elapsed < TimeSpan.FromSeconds(30))
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
            status = await ReadyAsync(client);
        }

        // On failure: each check's results, and what the host warned about.
        status.ShouldBe(HttpStatusCode.OK, string.Join("\n", logs.GetSnapshot()
            .Where(e => e.Level >= LogLevel.Warning || e.Category == "Microsoft.Extensions.Diagnostics.HealthChecks.DefaultHealthCheckService")
            .Select(e => $"+{(e.Timestamp - started).TotalSeconds:F3} {e.Level} {e.Category}: {e.Message}")));
    }

    private static async Task<HttpStatusCode> ReadyAsync(HttpClient client)
    {
        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
