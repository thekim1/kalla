using System.Diagnostics;
using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Kalla.TestKit;

namespace Kalla.Worker.Tests;

/// <summary>Every service answers the probes (P0 checklist #4); the worker's readiness needs its database.</summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class HealthEndpointTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private WebApplicationFactory<Program> _factory = null!;

    public override async ValueTask InitializeAsync()
    {
        await base.InitializeAsync();
        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:ragdb", database.Connection(RagDatabase.Worker))
            .UseSetting("Worker:Maintenance", "false"));
    }

    public override async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
        await base.DisposeAsync();
    }

    // /health/live and /version come from the same MapDefaultEndpoints call as /health/ready; Kalla.Mcp.Kommun.Tests probes
    // all three, and the release boot test probes them on the deployed services.
    [Fact]
    public async Task Readiness_answers_ok()
    {
        const string path = "/health/ready";
        using var client = _factory.CreateClient();

        // Readiness turns green once the config monitor has confirmed the first version.
        var waited = Stopwatch.StartNew();
        HttpStatusCode status;
        while ((status = await GetAsync(client, path)) != HttpStatusCode.OK && waited.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(100, TestContext.Current.CancellationToken);
        }

        status.ShouldBe(HttpStatusCode.OK);
    }

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(path, TestContext.Current.CancellationToken);
        return response.StatusCode;
    }
}
