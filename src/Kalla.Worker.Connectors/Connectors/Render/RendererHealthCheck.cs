using System.Net.Sockets;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Kalla.Worker.Connectors.Render;

/// <summary>
/// The renderer as the worker sees it, for its readiness and the health page (K-1; proposal health-page, *The design* 1: only
/// the worker reaches <c>kalla-renderer</c>). A TCP connection to <c>Render:Endpoint</c>'s host and port within 2 s, not a
/// WebSocket handshake: Playwright's driver is started only for a render. Unreachable is degraded, not unhealthy: browser
/// sources wait (<c>render.unavailable</c>) and everything else goes on. Without an endpoint the deployment has no renderer
/// (profile <c>render</c> off), which is healthy and said so. The description never names the endpoint, whose path is a secret.
/// </summary>
internal sealed class RendererHealthCheck(IOptions<RenderOptions> options) : IHealthCheck
{
    /// <summary>Well under the 5 s of the container's <c>--health-check</c> probe, so a hung renderer cannot fail the worker's probe.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(2);

    public const string NotConfigured = "No renderer is configured: pages are indexed as served.";
    public const string Reachable = "The renderer accepts connections.";
    public const string Unreachable = "The renderer is unreachable: browser sources wait.";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        if (!options.Value.Configured || !Uri.TryCreate(options.Value.Endpoint, UriKind.Absolute, out var endpoint))
        {
            return HealthCheckResult.Healthy(NotConfigured);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(ConnectTimeout);
        using var socket = new Socket(SocketType.Stream, ProtocolType.Tcp);
        try
        {
            await socket.ConnectAsync(endpoint.IdnHost, endpoint.Port, timeout.Token);
            return HealthCheckResult.Healthy(Reachable);
        }
        catch (Exception e) when (e is SocketException or IOException || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return HealthCheckResult.Degraded(Unreachable);
        }
    }
}
