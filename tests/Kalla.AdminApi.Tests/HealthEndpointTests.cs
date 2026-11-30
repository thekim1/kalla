using System.Net;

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
        await using var factory = database.Factory();
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/health/ready", TestContext.Current.CancellationToken);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
    }
}
