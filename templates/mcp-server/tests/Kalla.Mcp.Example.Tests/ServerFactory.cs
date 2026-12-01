using Kalla.Mcp.Testing;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;

namespace Kalla.Mcp.Example.Tests;

/// <summary>
/// The server in process (Kalla.Mcp.Testing's <see cref="McpServerFactory{TEntryPoint}"/>), its JWT bearer pointed at a
/// local signing key instead of the identity provider's metadata. Tokens are shaped as Keycloak's client-credentials
/// tokens for the tool hub's identity <c>kalla-tools</c>, asked for with <c>scope=kalla-mcp-example</c> (tools design
/// §8.1, *Auth*).
/// </summary>
public sealed class ServerFactory() : McpServerFactory<Program>(Name)
{
    public const string Name = "kalla-mcp-example";

    /// <summary>The claims of a good token: kalla-tools' client-credentials token for this server.</summary>
    public static Dictionary<string, object> ToolHubClaims() => McpTestTokens.ToolHubClaims(Name);

    public static string Token(Dictionary<string, object> claims, SecurityKey? key = null, DateTime? expires = null) =>
        McpTestTokens.Token(claims, key, expires);

    /// <summary>The SDK client as the hub connects (Streamable HTTP only, no GET stream), with a good token.</summary>
    public Task<(McpClient Client, RecordingHandler Recorder)> ConnectAsync(string? protocolVersion = null, string? token = null) =>
        ConnectClientAsync(protocolVersion, token, TestContext.Current.CancellationToken);
}
