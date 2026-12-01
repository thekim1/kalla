using Microsoft.Extensions.Diagnostics.HealthChecks;
using Kalla.Tools.Auth;

namespace Kalla.Tools;

/// <summary>
/// Fail closed (tools design §4.6): a process that runs the hub is not ready while an active server uses
/// <c>client-credentials</c> and the tool identity has no credential, or its certificate expires within 7 days; within 30
/// days it is degraded (the health warning). A client secret has no expiry to read, so only its absence counts.
/// </summary>
public sealed class ToolCredentialHealthCheck(IToolRegistrySource registry, ToolCredentials credentials, TimeProvider time) : IHealthCheck
{
    public static readonly TimeSpan RefuseWithin = TimeSpan.FromDays(7);
    public static readonly TimeSpan WarnWithin = TimeSpan.FromDays(30);

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var snapshot = await registry.GetAsync(cancellationToken);
        var servers = snapshot.ActiveClientCredentialServers.Count();
        if (servers == 0)
        {
            return HealthCheckResult.Healthy("No active tool server needs the tool identity's credential.");
        }

        var data = new Dictionary<string, object> { ["servers"] = servers, ["credential"] = credentials.Kind.ToString() };
        switch (credentials.Kind)
        {
            case ToolCredentialKind.None:
                return HealthCheckResult.Unhealthy(
                    $"{servers} active tool server(s) use client credentials, but the tool identity has neither a certificate (Tools:CertificatePath) nor a client secret (Tools:ClientSecret).",
                    data: data);
            case ToolCredentialKind.Certificate when credentials.Certificate is { } certificate:
                var left = new DateTimeOffset(certificate.NotAfter.ToUniversalTime()) - time.GetUtcNow();
                data["expiresAt"] = certificate.NotAfter.ToUniversalTime().ToString("O", System.Globalization.CultureInfo.InvariantCulture);
                if (left < RefuseWithin)
                {
                    return HealthCheckResult.Unhealthy("The tool identity's certificate expires within 7 days (or has expired); renew it.", data: data);
                }

                return left < WarnWithin
                    ? HealthCheckResult.Degraded("The tool identity's certificate expires within 30 days; renew it.", data: data)
                    : HealthCheckResult.Healthy("The tool identity has a valid certificate.", data);
            default:
                return HealthCheckResult.Healthy("The tool identity has a client secret.", data);
        }
    }
}
