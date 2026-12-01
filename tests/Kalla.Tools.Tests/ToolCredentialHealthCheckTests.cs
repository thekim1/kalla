using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Entities;
using Kalla.Tools.Auth;

namespace Kalla.Tools.Tests;

/// <summary>Fail closed on the credential (tools design §4.6): readiness while an active server uses client credentials.</summary>
public sealed class ToolCredentialHealthCheckTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("kalla-tools-health-").FullName;
    private readonly FakeTimeProvider _time = new(DateTimeOffset.UtcNow);

    [Fact]
    public async Task Without_an_active_client_credentials_server_the_hub_is_ready_without_a_credential()
    {
        var entry = Registries.Server(new Uri("https://mcp-kommun/mcp"));

        (await CheckAsync(Registries.For(entry with { State = ToolServerStates.PendingApproval }), secret: null)).Status.ShouldBe(HealthStatus.Healthy);
        (await CheckAsync(ToolRegistrySnapshot.Empty, secret: null)).Status.ShouldBe(HealthStatus.Healthy);
    }

    [Fact]
    public async Task No_credential_keeps_the_process_not_ready()
    {
        var result = await CheckAsync(Registries.For(Registries.Server(new Uri("https://mcp-kommun/mcp"))), secret: null);

        result.Status.ShouldBe(HealthStatus.Unhealthy);
        result.Description.ShouldNotBeNull().ShouldContain("Tools:ClientSecret");
    }

    [Fact]
    public async Task A_client_secret_is_enough()
    {
        (await CheckAsync(Registries.For(Registries.Server(new Uri("https://mcp-kommun/mcp"))), secret: "s")).Status.ShouldBe(HealthStatus.Healthy);
    }

    [Theory]
    [InlineData(3, HealthStatus.Unhealthy)]
    [InlineData(-1, HealthStatus.Unhealthy)]
    [InlineData(20, HealthStatus.Degraded)]
    [InlineData(90, HealthStatus.Healthy)]
    public async Task A_certificate_expiring_within_7_days_keeps_the_process_not_ready(int days, HealthStatus status)
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest("CN=kalla-tools", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(_time.GetUtcNow().AddDays(-30), _time.GetUtcNow().AddDays(days));
        var path = Path.Combine(_directory, "kalla-tools-entra.pfx");
        await File.WriteAllBytesAsync(path, certificate.Export(X509ContentType.Pkcs12), TestContext.Current.CancellationToken);

        // The secret does not rescue an expiring certificate: the certificate is the credential when it is mounted.
        var result = await CheckAsync(Registries.For(Registries.Server(new Uri("https://mcp-kommun/mcp"))), secret: "s", certificatePath: path);

        result.Status.ShouldBe(status);
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private async Task<HealthCheckResult> CheckAsync(ToolRegistrySnapshot registry, string? secret, string? certificatePath = null)
    {
        using var credentials = new ToolCredentials(Options.Create(new ToolsOptions
        {
            ClientSecret = secret,
            CertificatePath = certificatePath ?? Path.Combine(_directory, "absent.pfx"),
        }), NullLogger<ToolCredentials>.Instance);
        var check = new ToolCredentialHealthCheck(new FixedRegistry(registry), credentials, _time);
        return await check.CheckHealthAsync(new HealthCheckContext(), TestContext.Current.CancellationToken);
    }

    private sealed class FixedRegistry(ToolRegistrySnapshot registry) : IToolRegistrySource
    {
        public ValueTask<ToolRegistrySnapshot> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(registry);
    }
}
