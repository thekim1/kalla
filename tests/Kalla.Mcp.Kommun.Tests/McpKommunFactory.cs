using Kalla.Mcp.Testing;
using Kalla.TestKit;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// kalla-mcp-kommun in process (Kalla.Mcp.Testing's <see cref="McpServerFactory{TEntryPoint}"/>), its JWT bearer pointed
/// at a local signing key instead of the realm's JWKS (the realm's client, role and client scope are B-89's; identity
/// design §11.1). Tokens are shaped as Keycloak's client-credentials tokens for <c>kalla-tools</c> asked for with
/// <c>scope=kalla-mcp-kommun</c> (to-verify #186).
/// </summary>
public sealed class McpKommunFactory() : McpServerFactory<Program>(Name)
{
    public const string Name = "kalla-mcp-kommun";

    /// <summary>The claims of a good token: kalla-tools' client-credentials token for this server.</summary>
    public static Dictionary<string, object> ToolHubClaims() => McpTestTokens.ToolHubClaims(Name);

    public static string Token(Dictionary<string, object> claims, SecurityKey? key = null, DateTime? expires = null) =>
        McpTestTokens.Token(claims, key, expires);

    /// <summary>A start that fails reports its own exception, not a disposed provider (K-22, <see cref="HostStarts"/>).</summary>
    protected override IHost CreateHost(IHostBuilder builder) => HostStarts.Create(builder, base.CreateHost);

    /// <summary>The SDK client as the hub connects (Streamable HTTP only, no GET stream), with a good token.</summary>
    public Task<(McpClient Client, RecordingHandler Recorder)> ConnectAsync(string? protocolVersion = null, string? token = null) =>
        ConnectClientAsync(protocolVersion, token, TestContext.Current.CancellationToken);
}
