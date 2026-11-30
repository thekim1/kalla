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

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// kalla-mcp-kommun in process, its JWT bearer pointed at a local signing key instead of the realm's JWKS (the realm's
/// client, role and client scope are B-89's; identity design §11.1). Tokens are shaped as Keycloak's client-credentials
/// tokens for <c>kalla-tools</c> asked for with <c>scope=kalla-mcp-kommun</c> (to-verify #186).
/// </summary>
public sealed class McpKommunFactory : WebApplicationFactory<Program>
{
    public const string Issuer = "https://keycloak.test/realms/fors";
    public const string Audience = "kalla-mcp-kommun";

    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "test-key" };

    /// <summary>Configuration for the host, set before its first client.</summary>
    public Dictionary<string, string?> Settings { get; } = [];

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Mcp:Authority", Issuer);
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }

        builder.ConfigureLogging(l => l.ClearProviders());
        builder.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme, o =>
        {
            // No discovery: the local key and issuer stand in for the realm's metadata.
            o.Authority = null;
            o.MetadataAddress = null!;
            o.ConfigurationManager = null;
            o.Configuration = null;
            o.TokenValidationParameters.ValidIssuer = Issuer;
            o.TokenValidationParameters.IssuerSigningKey = SigningKey;
        }));
    }

    /// <summary>The claims of a good token: kalla-tools' client-credentials token for this server.</summary>
    public static Dictionary<string, object> ToolHubClaims() => new()
    {
        ["aud"] = Audience,
        ["azp"] = "kalla-tools",
        ["client_id"] = "kalla-tools",
        ["sub"] = "service-account-kalla-tools",
        ["roles"] = new[] { "Tools.Invoke" },
        ["scope"] = "kalla-mcp-kommun profile",
    };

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

    /// <summary>An HTTP client to the server that records every response (status, headers, body size).</summary>
    public (HttpClient Client, RecordingHandler Recorder) HttpClientWithToken(string? token)
    {
        var recorder = new RecordingHandler(token);
        var client = CreateDefaultClient(recorder);
        return (client, recorder);
    }

    /// <summary>The SDK client as the hub connects (Streamable HTTP only, no GET stream), with a good token.</summary>
    public async Task<(McpClient Client, RecordingHandler Recorder)> ConnectAsync(string? protocolVersion = null, string? token = null)
    {
        var (http, recorder) = HttpClientWithToken(token ?? Token(ToolHubClaims()));
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "mcp"),
            TransportMode = HttpTransportMode.StreamableHttp,
            Name = "kalla-mcp-kommun",
            EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, http, LoggerFactory.Create(_ => { }), ownsHttpClient: true);
        var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new() { Name = "kalla-tools", Version = "0.0.0-test" },
            ProtocolVersion = protocolVersion,
        }, LoggerFactory.Create(_ => { }), TestContext.Current.CancellationToken);
        return (client, recorder);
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
