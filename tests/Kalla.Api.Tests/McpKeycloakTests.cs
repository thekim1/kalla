using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// The dev realm (<c>dev/keycloak/fors-realm.json</c>, identity design §11.1) in the shared Keycloak's version, for
/// <c>/mcp</c> against real tokens: the realm's public client <c>kalla-chat-dev</c> with its optional client scope
/// <c>Mcp.Use</c> (audience <c>kalla-api</c>), and the user <c>rag-chat-user</c>.
/// </summary>
public sealed class McpKeycloakFixture : IAsyncLifetime
{
    /// <summary>The shared Keycloak's pin, as <c>Kalla.AdminApi.Tests</c>' <c>KeycloakFixture.Image</c> and the AppHost.</summary>
    public const string Image = "quay.io/keycloak/keycloak:26.8.1-1@sha256:a78d6b79572168cb25886b80a8b5b8d4ed4390743e3eecb810538683e209dd6b";

    private const int Port = 8080;
    private readonly IContainer _keycloak;

    public McpKeycloakFixture()
    {
        _keycloak = new ContainerBuilder(Image)
            .WithTestJvm()
            .WithCommand("start-dev", "--import-realm")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", TestSecrets.RandomHex(16))
            .WithEnvironment("KALLA_OIDC_CLIENT_SECRET", TestSecrets.RandomHex())
            .WithEnvironment("KALLA_DEV_USER_PASSWORD", UserPassword)
            .WithEnvironment("KALLA_API_CLIENT_SECRET", TestSecrets.RandomHex())
            .WithEnvironment("KALLA_OWUI_CLIENT_SECRET", TestSecrets.RandomHex())
            .WithResourceMapping(new FileInfo(TestPostgres.RepositoryFile(Path.Combine("dev", "keycloak", "fors-realm.json"))), "/opt/keycloak/data/import/")
            .WithPortBinding(Port, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                request => request.ForPort(Port).ForPath("/realms/fors/.well-known/openid-configuration"),
                wait => wait.WithTimeout(TimeSpan.FromMinutes(5))))
            .Build();
    }

    public string UserPassword { get; } = TestSecrets.RandomHex(16);

    /// <summary>The realm's issuer as the test process reaches it (the tokens' <c>iss</c>).</summary>
    public string Authority => $"http://{_keycloak.Hostname}:{_keycloak.GetMappedPublicPort(Port)}/realms/fors";

    public ValueTask InitializeAsync() => new(ContainerLog.StartAsync(_keycloak, "Keycloak"));

    public ValueTask DisposeAsync() => _keycloak.DisposeAsync();
}

/// <summary>
/// B-95's done-when against Keycloak (identity design §8, provider-neutral): the metadata names the realm and
/// <c>Mcp.Use</c>; a user's token for <c>kalla-chat-dev</c> asked for with <c>scope=openid Mcp.Use</c> (code + PKCE, as an
/// MCP client signs in) lists and calls the tools; the same user's token without the scope is 403. Also records what
/// Keycloak does with RFC 8707's <c>resource</c> parameter, which MCP clients send (to-verify #187, Keycloak side).
/// </summary>
public sealed partial class McpKeycloakTests(McpKeycloakFixture keycloak, KnowledgeFixture db) : IClassFixture<McpKeycloakFixture>, IClassFixture<KnowledgeFixture>
{
    private const string ClientId = "kalla-chat-dev";
    private const string RedirectUri = "http://127.0.0.1/callback";
    private static readonly Guid McpClientRow = new("019a0000-0000-7000-8000-0000000c2001");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>kalla-api with the mcp role on the realm; <c>kalla-chat-dev</c> registered as a <c>public</c> mcp-client.</summary>
    private WebApplicationFactory<Program> Host()
    {
        var snapshot = db.Snapshot();
        snapshot = snapshot with
        {
            Clients = new Dictionary<Guid, ClientEntry>(snapshot.Clients)
            {
                [McpClientRow] = new(McpClientRow, "MCP test client", ClientKinds.McpClient, Classification.Public, false, true) { OAuthClientId = ClientId },
            },
            CollectionAudiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>>
            {
                [db.PublicCollection] = [new(CollectionAudienceKinds.Client, McpClientRow, null)],
            },
        };
        return db.ApiHost(snapshot).WithWebHostBuilder(web =>
        {
            web.UseSetting("Rag:Roles", "knowledge,mcp");
            web.UseSetting("RagApi:Authority", keycloak.Authority);
        });
    }

    [Fact]
    public async Task The_metadata_names_the_keycloak_realm_and_mcp_use()
    {
        await using var host = Host();
        using var http = host.CreateHttpsClient();

        using var json = JsonDocument.Parse(await http.GetStringAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative), Ct));

        json.RootElement.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString()).ShouldBe([keycloak.Authority]);
        json.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()).ShouldBe(["Mcp.Use"]);
        // The realm serves the discovery documents an MCP client looks for (RFC 8414 and OIDC) under the issuer.
        using var discovery = new HttpClient();
        using var oauth = JsonDocument.Parse(await discovery.GetStringAsync(new Uri($"{keycloak.Authority}/.well-known/openid-configuration"), Ct));
        oauth.RootElement.GetProperty("issuer").GetString().ShouldBe(keycloak.Authority);
        oauth.RootElement.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()).ShouldContain("S256");
    }

    [Fact]
    public async Task A_users_keycloak_token_with_mcp_use_lists_and_calls_the_tools()
    {
        var token = await SignInAsync("openid Mcp.Use", resource: "https://localhost/mcp");
        using (var claims = Claims(token))
        {
            Strings(claims.RootElement.GetProperty("aud")).ShouldContain("kalla-api");
            claims.RootElement.GetProperty("azp").GetString().ShouldBe(ClientId);
            claims.RootElement.GetProperty("scope").GetString()!.Split(' ').ShouldContain("Mcp.Use");
        }

        await using var host = Host();
        var http = host.CreateDefaultClient(TestClients.BaseAddress, new Bearer(token));
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(TestClients.BaseAddress, "mcp"), TransportMode = HttpTransportMode.StreamableHttp, Name = "kalla", EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, http, LoggerFactory.Create(_ => { }), ownsHttpClient: true);
        await using var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new() { Name = "test", Version = "0" },
            DiscoverProbeTimeout = TimeSpan.FromSeconds(60), InitializationTimeout = TimeSpan.FromSeconds(120), // a cold host on a busy runner
        },
            LoggerFactory.Create(_ => { }), Ct);

        (await client.ListToolsAsync(cancellationToken: Ct)).Select(t => t.Name).ShouldBe(["list_collections", "search_knowledge"]);
        var search = await client.CallToolAsync("search_knowledge", new Dictionary<string, object?> { ["query"] = "Behöver jag bygglov för altan?" }, cancellationToken: Ct);
        search.IsError.ShouldNotBe(true);
        search.Content.OfType<TextContentBlock>().ShouldContain(b => b.Text.Contains("altan", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task The_same_users_token_without_mcp_use_is_403_insufficient_scope()
    {
        var token = await SignInAsync("openid");
        using (var claims = Claims(token))
        {
            claims.RootElement.GetProperty("scope").GetString()!.Split(' ').ShouldNotContain("Mcp.Use");
        }

        await using var host = Host();
        using var http = host.CreateHttpsClient();
        using var request = new HttpRequestMessage(HttpMethod.Post, "/mcp")
        {
            Content = new StringContent("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""", Encoding.UTF8, "application/json"),
        };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);

        using var response = await http.SendAsync(request, Ct);

        // Chat.Use is kalla-chat-dev's default scope and brings the kalla-api audience, so the token is valid: 403, not 401.
        response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        response.Headers.WwwAuthenticate.ToString().ShouldStartWith("Bearer error=\"insufficient_scope\", scope=\"Mcp.Use\"");
    }

    /// <summary>
    /// The authorization code flow with PKCE as an MCP client runs it, through Keycloak's login form: the code comes back on
    /// the loopback redirect URI (never followed) and is exchanged at the token endpoint. <paramref name="resource"/>, when
    /// given, is sent on both requests as RFC 8707 says.
    /// </summary>
    private async Task<string> SignInAsync(string scope, string? resource = null)
    {
        var verifier = Base64Url(RandomNumberGenerator.GetBytes(32));
        var challenge = Base64Url(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var query = $"client_id={ClientId}&response_type=code&redirect_uri={Uri.EscapeDataString(RedirectUri)}&scope={Uri.EscapeDataString(scope)}" +
                    $"&state=s1&code_challenge={challenge}&code_challenge_method=S256" + (resource is null ? "" : $"&resource={Uri.EscapeDataString(resource)}");
        var cookies = new Dictionary<string, string>();
        using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });

        using var form = await SendAsync(http, cookies, new HttpRequestMessage(HttpMethod.Get, $"{keycloak.Authority}/protocol/openid-connect/auth?{query}"));
        var body = await form.Content.ReadAsStringAsync(Ct);
        form.StatusCode.ShouldBe(HttpStatusCode.OK, body);
        var action = WebUtility.HtmlDecode(FormAction().Match(body).Groups["action"].Value);
        action.ShouldNotBeNullOrEmpty(body);

        using var login = await SendAsync(http, cookies, new HttpRequestMessage(HttpMethod.Post, action)
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["username"] = "rag-chat-user", ["password"] = keycloak.UserPassword, ["credentialId"] = "" }),
        });
        login.StatusCode.ShouldBe(HttpStatusCode.Found, await login.Content.ReadAsStringAsync(Ct));
        var back = login.Headers.Location!;
        back.GetLeftPart(UriPartial.Path).ShouldBe(RedirectUri);
        var code = System.Web.HttpUtility.ParseQueryString(back.Query)["code"].ShouldNotBeNull(back.ToString());

        var exchange = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = RedirectUri, ["client_id"] = ClientId, ["code_verifier"] = verifier,
        };
        if (resource is not null)
        {
            exchange["resource"] = resource;
        }

        using var token = await http.PostAsync(new Uri($"{keycloak.Authority}/protocol/openid-connect/token"), new FormUrlEncodedContent(exchange), Ct);
        var json = await token.Content.ReadAsStringAsync(Ct);
        token.StatusCode.ShouldBe(HttpStatusCode.OK, json);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("access_token").GetString()!;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient http, Dictionary<string, string> cookies, HttpRequestMessage request)
    {
        // Keycloak's cookies are Secure; a browser keeps them on http://localhost, so this keeps them by hand.
        using var _ = request;
        if (cookies.Count > 0)
        {
            request.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => $"{c.Key}={c.Value}")));
        }

        var response = await http.SendAsync(request, Ct);
        foreach (var header in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        {
            var pair = header.Split(';', 2)[0].Split('=', 2);
            if (pair.Length == 2 && pair[1].Length > 0)
            {
                cookies[pair[0]] = pair[1];
            }
        }

        return response;
    }

    private static JsonDocument Claims(string jwt) => JsonDocument.Parse(Convert.FromBase64String(Pad(jwt.Split('.')[1].Replace('-', '+').Replace('_', '/'))));

    private static string Pad(string base64) => base64.PadRight(base64.Length + ((4 - (base64.Length % 4)) % 4), '=');

    private static string Base64Url(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static string[] Strings(JsonElement value) =>
        value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(e => e.GetString()!)] : [value.GetString()!];

    [GeneratedRegex("""<form[^>]*\saction="(?<action>[^"]*)""", RegexOptions.IgnoreCase)]
    private static partial Regex FormAction();

    private sealed class Bearer(string token) : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return base.SendAsync(request, cancellationToken);
        }
    }
}
