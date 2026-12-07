using System.Net;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;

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
        await using var factory = database.Factory().WithWebHostBuilder(web => web.ConfigureTestServices(services =>
            services.AddLogging(b => b.AddProvider(new FakeLoggerProvider(logs)).SetMinimumLevel(LogLevel.Debug))));
        var started = DateTimeOffset.UtcNow;
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK, string.Join("\n", logs.GetSnapshot()
            .Where(e => e.Level >= LogLevel.Warning || e.Category?.Contains("HealthCheck", StringComparison.Ordinal) == true || e.Category?.StartsWith("Kalla.", StringComparison.Ordinal) == true)
            .Select(e => $"+{(e.Timestamp - started).TotalSeconds:F3} {e.Level} {e.Category}: {e.Message}")));
    }
}
