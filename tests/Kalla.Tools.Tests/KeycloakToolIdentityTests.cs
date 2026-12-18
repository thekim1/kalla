using System.Security.Claims;
using System.Text;
using System.Text.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Kalla.Mcp.Hosting;
using Kalla.TestKit;
using Kalla.Tools.Auth;

namespace Kalla.Tools.Tests;

/// <summary>Keycloak with the dev realm (<c>dev/keycloak/fors-realm.json</c>, identity design §11.1), its secrets as the AppHost sets them.</summary>
public sealed class DevRealmFixture : IAsyncLifetime
{
    /// <summary>The shared Keycloak's 26.8.1, pinned by digest: the AppHost's and <c>Kalla.AdminApi.Tests.KeycloakFixture.Image</c>; update all together.</summary>
    public const string Image = "quay.io/keycloak/keycloak:26.8.1-1@sha256:a78d6b79572168cb25886b80a8b5b8d4ed4390743e3eecb810538683e209dd6b";

    private const int Port = 8080;
    private readonly IContainer _keycloak;

    public DevRealmFixture()
    {
        _keycloak = new ContainerBuilder(Image)
            .WithTestJvm()
            .WithCommand("start-dev", "--import-realm")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_USERNAME", "admin")
            .WithEnvironment("KC_BOOTSTRAP_ADMIN_PASSWORD", TestSecrets.RandomHex(16))
            .WithEnvironment("KALLA_OIDC_CLIENT_SECRET", TestSecrets.RandomHex())
            .WithEnvironment("KALLA_DEV_USER_PASSWORD", TestSecrets.RandomHex(16))
            .WithEnvironment("KALLA_API_CLIENT_SECRET", TestSecrets.RandomHex())
            .WithEnvironment("KALLA_OWUI_CLIENT_SECRET", TestSecrets.RandomHex())
            .WithEnvironment("KALLA_TOOLS_CLIENT_SECRET", ToolsSecret)
            .WithResourceMapping(new FileInfo(TestPostgres.RepositoryFile(Path.Combine("dev", "keycloak", "fors-realm.json"))), "/opt/keycloak/data/import/")
            .WithPortBinding(Port, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(
                request => request.ForPort(Port).ForPath("/realms/fors/.well-known/openid-configuration"),
                wait => wait.WithTimeout(TimeSpan.FromMinutes(5))))
            .Build();
    }

    public string ToolsSecret { get; } = TestSecrets.RandomHex();

    public string Authority => $"http://{_keycloak.Hostname}:{_keycloak.GetMappedPublicPort(Port)}/realms/fors";

    public async ValueTask InitializeAsync() => await ContainerLog.StartAsync(_keycloak, "Keycloak");

    public async ValueTask DisposeAsync() => await _keycloak.DisposeAsync();
}

/// <summary>
/// The tool identity against Keycloak (tools design §4.6, §11.2; identity design §11.1): the hub's own token client gets a
/// client-credentials token of <c>kalla-tools</c> with the client secret, <see cref="FakeMcpServer"/> receives it, and
/// the token is shaped as to-verify #186 and #87's Keycloak part say: with the scope <c>kalla-mcp-kommun</c> that client
/// as its only <c>aud</c>, <c>Tools.Invoke</c> in <c>roles</c>, <c>client_id</c> and no <c>sid</c>; without the scope
/// neither the audience nor the role.
/// </summary>
public sealed class KeycloakToolIdentityTests(DevRealmFixture keycloak) : IClassFixture<DevRealmFixture>
{
    [Fact]
    public async Task The_hub_gets_a_client_credentials_token_with_the_secret_and_the_server_sees_it()
    {
        await using var server = await FakeMcpServer.StartAsync();
        using var tokens = TokenClient(keycloak.ToolsSecret);
        await using var hub = new HubHarness(new ClientCredentialsResolver(tokens));
        var entry = Registries.Server(server.Endpoint, scope: "kalla-mcp-kommun");

        (await hub.ListAsync(entry, Registries.For(entry))).Count.ShouldBe(2);

        var authorization = server.Authorizations.Distinct().ShouldHaveSingleItem().ShouldNotBeNull();
        authorization.ShouldStartWith("Bearer ");
        using var claims = Claims(authorization["Bearer ".Length..]);
        claims.RootElement.GetProperty("azp").GetString().ShouldBe("kalla-tools");
        hub.Events(5013).ShouldBeEmpty();
    }

    [Fact]
    public async Task With_the_scope_the_token_is_for_that_server_only_and_app_only()
    {
        using var tokens = TokenClient(keycloak.ToolsSecret);

        using var claims = Claims(await tokens.GetTokenAsync("kalla-mcp-kommun", TestContext.Current.CancellationToken));

        Strings(claims, "aud").ShouldBe(["kalla-mcp-kommun"]);
        Strings(claims, "roles").ShouldBe(["Tools.Invoke"]);
        claims.RootElement.GetProperty("client_id").GetString().ShouldBe("kalla-tools");
        claims.RootElement.TryGetProperty("sid", out _).ShouldBeFalse();
        claims.RootElement.TryGetProperty("realm_access", out _).ShouldBeFalse();
        Strings(claims, "scope").ShouldContain("kalla-mcp-kommun");

        // kalla-mcp-kommun's own rule (tools design §8.1) accepts it.
        ToolsInvokeHandler.Allows(Principal(claims), new McpAuthOptions { Audience = "kalla-mcp-kommun" }).ShouldBeTrue();
    }

    [Fact]
    public async Task Without_the_scope_the_token_has_neither_the_audience_nor_the_role()
    {
        using var tokens = TokenClient(keycloak.ToolsSecret);

        using var claims = Claims(await tokens.GetTokenAsync(null, TestContext.Current.CancellationToken));

        Strings(claims, "aud").ShouldNotContain("kalla-mcp-kommun");
        Strings(claims, "roles").ShouldBeEmpty();
        claims.RootElement.GetProperty("client_id").GetString().ShouldBe("kalla-tools");
        claims.RootElement.TryGetProperty("sid", out _).ShouldBeFalse();
        ToolsInvokeHandler.Allows(Principal(claims), new McpAuthOptions { Audience = "kalla-mcp-kommun" }).ShouldBeFalse();
    }

    [Fact]
    public async Task A_wrong_secret_is_token_failed_and_5013_with_no_request_to_the_server()
    {
        await using var server = await FakeMcpServer.StartAsync();
        using var tokens = TokenClient("not-the-secret");
        await using var hub = new HubHarness(new ClientCredentialsResolver(tokens));
        var entry = Registries.Server(server.Endpoint, scope: "kalla-mcp-kommun");

        (await Should.ThrowAsync<ToolAuthException>(() => hub.ListAsync(entry, Registries.For(entry)))).Code.ShouldBe(ToolAuthException.TokenFailed);

        server.Authorizations.ShouldBeEmpty();
        hub.Events(5013).ShouldHaveSingleItem().Message.ShouldContain("token_failed");
    }

    private ClientCredentialsTokenClient TokenClient(string secret)
    {
        var options = Options.Create(new ToolsOptions
        {
            Authority = keycloak.Authority, ClientSecret = secret, AllowHttp = true, CertificatePath = "/nonexistent/kalla-tools-entra.pfx",
        });
        return new ClientCredentialsTokenClient(options, new ToolCredentials(options, NullLogger<ToolCredentials>.Instance), TimeProvider.System);
    }

    private static JsonDocument Claims(string jwt)
    {
        var payload = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        return JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '='))));
    }

    /// <summary>A claim as a list: a string, an array of strings, or (scope) a space-separated string.</summary>
    private static List<string> Strings(JsonDocument claims, string name) =>
        !claims.RootElement.TryGetProperty(name, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.GetString()!)]
        : [.. value.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    private static ClaimsPrincipal Principal(JsonDocument claims)
    {
        var list = new List<Claim>();
        foreach (var property in claims.RootElement.EnumerateObject())
        {
            if (property.Name == "scope")
            {
                list.Add(new Claim("scope", property.Value.GetString()!));
                continue;
            }

            list.AddRange(property.Value.ValueKind switch
            {
                JsonValueKind.Array => property.Value.EnumerateArray().Select(v => new Claim(property.Name, v.ToString())),
                JsonValueKind.Object => [],
                _ => [new Claim(property.Name, property.Value.ToString())],
            });
        }

        return new ClaimsPrincipal(new ClaimsIdentity(list, "Bearer"));
    }
}
