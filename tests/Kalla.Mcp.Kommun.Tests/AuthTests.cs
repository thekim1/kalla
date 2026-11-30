using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.IdentityModel.Tokens;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// Tools design §8.1 *Auth* and its contract tests: 401 without a (valid) token; 403 for a valid token with the wrong
/// audience, without <c>Tools.Invoke</c>, or delegated (identity design §7.1 step 4). Against a local signing key until
/// B-89's realm rows exist.
/// </summary>
public sealed class AuthTests(McpKommunFactory factory) : IClassFixture<McpKommunFactory>
{
    private const string ToolsList = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""";

    [Fact]
    public async Task The_tool_hubs_token_lists_the_tools() =>
        Assert.Equal(HttpStatusCode.OK, await PostAsync(McpKommunFactory.Token(McpKommunFactory.ToolHubClaims())));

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
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(McpKommunFactory.Token(McpKommunFactory.ToolHubClaims(), other)));
    }

    [Fact]
    public async Task An_expired_token_is_401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await PostAsync(McpKommunFactory.Token(McpKommunFactory.ToolHubClaims(), expires: DateTime.UtcNow.AddMinutes(-10))));

    [Fact]
    public async Task A_token_for_another_audience_is_403()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims["aud"] = "kalla-api";
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

    [Fact]
    public async Task A_token_for_another_hosted_server_is_403()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims["aud"] = "kalla-mcp-annat";
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

    [Fact]
    public async Task A_token_without_the_role_is_403()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims["roles"] = new[] { "Knowledge.Read.All" };
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

    [Fact]
    public async Task The_role_in_scope_instead_of_roles_is_403()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims.Remove("roles");
        claims["scope"] = "Tools.Invoke";
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

    [Fact]
    public async Task A_delegated_keycloak_token_with_a_session_is_403()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims["sid"] = "6f0c1f9e-session";
        claims["sub"] = "a-user";
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

    [Fact]
    public async Task A_token_without_client_id_is_403()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims.Remove("client_id");
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

    [Fact]
    public async Task A_delegated_entra_token_is_403_even_with_the_role()
    {
        var claims = McpKommunFactory.ToolHubClaims();
        claims.Remove("client_id");
        claims["scp"] = "Mcp.Use";
        claims["idtyp"] = "user";
        Assert.Equal(HttpStatusCode.Forbidden, await PostAsync(McpKommunFactory.Token(claims)));
    }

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
        var options = new McpAuthOptions { Audience = "api://kalla-mcp-kommun", TenantId = "11111111-2222-3333-4444-555555555555" };
        Claim[] app =
        [
            new("aud", "api://kalla-mcp-kommun"), new("idtyp", "app"), new("roles", "Tools.Invoke"),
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
