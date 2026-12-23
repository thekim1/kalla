using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Kalla.Mcp.Hosting;
using Kalla.Mcp.Testing;
using Microsoft.IdentityModel.Tokens;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>
/// Tools design §8.1 *Auth* and its contract tests: 401 without a (valid) token; 403 for a valid token with the wrong
/// audience, without <c>Tools.Invoke</c>, or delegated (identity design §7.1 step 4). Against a local signing key; a
/// token for kalla-mcp-kommun is another server's.
/// </summary>
public sealed class AuthTests(EvenemangFactory factory) : IClassFixture<EvenemangFactory>
{
    private const string ToolsList = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    public static TheoryData<string, Action<Dictionary<string, object>>, HttpStatusCode> Claims => new()
    {
        { "the tool hub's token lists the tools", _ => { }, HttpStatusCode.OK },
        { "another audience", c => c["aud"] = "kalla-api", HttpStatusCode.Forbidden },
        { "another hosted server", c => c["aud"] = "kalla-mcp-kommun", HttpStatusCode.Forbidden },
        { "without the role", c => c["roles"] = new[] { "Knowledge.Read.All" }, HttpStatusCode.Forbidden },
        {
            "the role in scope instead of roles", c =>
            {
                c.Remove("roles");
                c["scope"] = "Tools.Invoke";
            },
            HttpStatusCode.Forbidden
        },
        {
            "a delegated Keycloak token with a session", c =>
            {
                c["sid"] = "6f0c1f9e-session";
                c["sub"] = "a-user";
            },
            HttpStatusCode.Forbidden
        },
        { "without client_id", c => c.Remove("client_id"), HttpStatusCode.Forbidden },
        {
            "a delegated Entra token, even with the role", c =>
            {
                c.Remove("client_id");
                c["scp"] = "Mcp.Use";
                c["idtyp"] = "user";
            },
            HttpStatusCode.Forbidden
        },
    };

    [Theory]
    [MemberData(nameof(Claims))]
    public async Task A_validly_signed_token_answers_by_its_claims(string token, Action<Dictionary<string, object>> change, HttpStatusCode expected)
    {
        var claims = McpTestTokens.ToolHubClaims(EvenemangFactory.Name);
        change(claims);
        (await PostAsync(McpTestTokens.Token(claims))).ShouldBe(expected, token);
    }

    [Fact]
    public async Task No_token_is_401_with_a_bearer_challenge()
    {
        var (http, _) = factory.HttpClientWithToken(null);
        using var _h = http;
        using var response = await http.SendAsync(Rpc(), TestContext.Current.CancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_token_signed_by_another_key_is_401()
    {
        var other = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "test-key" };
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(McpTestTokens.Token(McpTestTokens.ToolHubClaims(EvenemangFactory.Name), other)));
    }

    [Fact]
    public async Task An_expired_token_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(McpTestTokens.Token(McpTestTokens.ToolHubClaims(EvenemangFactory.Name), expires: DateTime.UtcNow.AddMinutes(-10))));

    [Fact]
    public async Task Health_and_version_need_no_token()
    {
        var (http, _) = factory.HttpClientWithToken(null);
        using var _h = http;
        foreach (var path in new[] { "/health/live", "/health/ready", "/version" })
        {
            using var response = await http.GetAsync(new Uri(path, UriKind.Relative), TestContext.Current.CancellationToken);
            Assert.True(response.StatusCode == HttpStatusCode.OK, $"{path}: {response.StatusCode}");
        }
    }

    [Fact]
    public void Entra_app_tokens_pass_and_the_tenant_is_checked_when_configured()
    {
        var options = new McpAuthOptions { Audience = "api://kalla-mcp-evenemang", TenantId = "11111111-2222-3333-4444-555555555555" };
        Claim[] app =
        [
            new("aud", "api://kalla-mcp-evenemang"), new("idtyp", "app"), new("roles", "Tools.Invoke"),
            new("azp", "kalla-tools-app-id"), new("tid", "11111111-2222-3333-4444-555555555555"),
        ];

        Assert.True(ToolsInvokeHandler.Allows(Principal(app), options));
        Assert.False(ToolsInvokeHandler.Allows(Principal([.. app.Where(c => c.Type != "tid"), new Claim("tid", "99999999-2222-3333-4444-555555555555")]), options));
        Assert.False(ToolsInvokeHandler.Allows(Principal([.. app.Where(c => c.Type != "tid")]), options));
        Assert.False(ToolsInvokeHandler.Allows(Principal([.. app.Where(c => c.Type != "idtyp")]), options));
        Assert.False(ToolsInvokeHandler.Allows(new ClaimsPrincipal(new ClaimsIdentity(app)), options)); // not authenticated
    }

    private static ClaimsPrincipal Principal(IEnumerable<Claim> claims) => new(new ClaimsIdentity(claims, "Bearer"));

    private async Task<HttpStatusCode> PostAsync(string token)
    {
        var (http, _) = factory.HttpClientWithToken(token);
        using var _h = http;
        using var response = await http.SendAsync(Rpc(), TestContext.Current.CancellationToken);
        return response.StatusCode;
    }

    private static HttpRequestMessage Rpc()
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(ToolsList, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        return request;
    }
}
