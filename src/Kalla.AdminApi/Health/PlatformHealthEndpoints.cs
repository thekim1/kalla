using Kalla.Domain.Admin;

namespace Kalla.AdminApi.Health;

/// <summary><c>GET /api/platform/health</c>: Platform → Health (proposal health-page), platform admins only.</summary>
public static class PlatformHealthEndpoints
{
    public static RouteGroupBuilder MapPlatformHealth(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapGet("/platform/health", (PlatformHealth health, CancellationToken ct) => health.ReadAsync(ct))
            .RequireAuthorization(AdminPolicies.Admin).WithTags("Health").WithName("GetPlatformHealth")
            .WithSummary("Every deployed part with its state (healthy, degraded, unhealthy, silent after 2 minutes), version, instances and last heartbeat");
        return api;
    }
}
