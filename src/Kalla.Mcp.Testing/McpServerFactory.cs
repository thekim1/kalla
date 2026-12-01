using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;

namespace Kalla.Mcp.Testing;

/// <summary>
/// A hosted MCP server in process, its JWT bearer pointed at a local signing key instead of the identity provider's
/// metadata. Tokens are shaped as Keycloak's client-credentials tokens for the tool hub's identity <c>kalla-tools</c>,
/// asked for with <c>scope=&lt;audience&gt;</c> (tools design §8.1, *Auth*; identity design §11).
/// </summary>
public class McpServerFactory<TEntryPoint>(string audience) : WebApplicationFactory<TEntryPoint>
    where TEntryPoint : class
{
    /// <summary>The server's audience, <c>kalla-mcp-&lt;name&gt;</c>.</summary>
    public string Audience { get; } = audience;

    /// <summary>Configuration for the host, set before its first client.</summary>
    public Dictionary<string, string?> Settings { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Mcp:Authority", McpTestTokens.Issuer);
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(l => l.ClearProviders());
        builder.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // No discovery: the local key and issuer stand in for the provider's metadata.
            o.Authority = null;
            o.MetadataAddress = null!;
            o.ConfigurationManager = null;
            o.Configuration = null;
            o.TokenValidationParameters.ValidIssuer = McpTestTokens.Issuer;
            o.TokenValidationParameters.IssuerSigningKey = McpTestTokens.SigningKey;
        }));
    }

    /// <summary>An HTTP client to the server that records every response (status, headers, body size).</summary>
    public (HttpClient Client, RecordingHandler Recorder) HttpClientWithToken(string? token)
    {
        var recorder = new RecordingHandler(token);
        var client = CreateDefaultClient(recorder);
        return (client, recorder);
    }

    /// <summary>The SDK client as the hub connects (Streamable HTTP only, no GET stream), with a good token unless one is given.</summary>
    public async Task<(McpClient Client, RecordingHandler Recorder)> ConnectClientAsync(string? protocolVersion, string? token, CancellationToken cancellationToken)
    {
        var (http, recorder) = HttpClientWithToken(token ?? McpTestTokens.Token(McpTestTokens.ToolHubClaims(Audience)));
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = Audience,
            EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, http, LoggerFactory.Create(_ => { }), ownsHttpClient: true);
        var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new() { Name = "kalla-tools", Version = "0.0.0-test" },
            ProtocolVersion = protocolVersion,
        }, LoggerFactory.Create(_ => { }), cancellationToken);
        return (client, recorder);
    }
}

/// <summary>Tokens from a local signing key, shaped as the deployment's provider issues them to <c>kalla-tools</c>.</summary>
public static class McpTestTokens
{
    public const string Issuer = "https://keycloak.test/realms/kalla";

    internal static RsaSecurityKey SigningKey { get; } = new(RSA.Create(2048)) { KeyId = "test-key" };

    /// <summary>Keycloak's client-credentials token for <c>kalla-tools</c> with this server's client scope.</summary>
    public static Dictionary<string, object> ToolHubClaims(string audience) => new()
    {
        ["aud"] = audience,
        ["azp"] = "kalla-tools",
        ["client_id"] = "kalla-tools",
        ["sub"] = "service-account-kalla-tools",
        ["roles"] = new[] { "Tools.Invoke" },
        ["scope"] = audience + " profile",
    };

    /// <summary>A token with <paramref name="claims"/>, signed by the factory's key unless another is given.</summary>
    public static string Token(Dictionary<string, object> claims, SecurityKey? key = null, DateTime? expires = null)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Claims = claims,
            IssuedAt = now.AddMinutes(-2),
            NotBefore = now.AddMinutes(-2),
            Expires = expires ?? now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }
}

/// <summary>Adds the bearer token and buffers each response so its size and headers can be checked.</summary>
public sealed class RecordingHandler(string? token) : DelegatingHandler
{
    public List<(int Status, bool SessionId, long Bytes)> Responses { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await base.SendAsync(request, cancellationToken);
        // Stateless request/response: the body (JSON or one SSE event) ends with the response, so buffering it is safe.
        await response.Content.LoadIntoBufferAsync(cancellationToken);
        var bytes = (await response.Content.ReadAsByteArrayAsync(cancellationToken)).LongLength;
        lock (Responses)
        {
            Responses.Add(((int)response.StatusCode, response.Headers.Contains("Mcp-Session-Id"), bytes));
        }

        return response;
    }
}
