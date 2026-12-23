using System.Net;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kalla.Mcp.Hosting;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// <c>deploy/keycloak/rag-additions.tools.json</c> (identity design §11.2; tools design §4.6, §8.1; to-verify #186) applied
/// by keycloak-config-cli as the gateway's <c>realm-import</c> job does, after the base realm and <c>rag-additions.json</c>:
/// the job stops, applying nothing, while <c>KALLA_TOOLS_CLIENT_SECRET</c> has no value, and with one it applies with
/// <c>no-delete</c>, so <c>kalla-tools</c> gets a token for one hosted MCP server at a time, with that server's client as its
/// only audience and <c>Tools.Invoke</c> in <c>roles</c>, which the other server refuses. A realm with an earlier release's
/// file gets the servers added since when the job runs again with the new one.
/// </summary>
public sealed partial class ToolRealmAdditionsTests : IAsyncLifetime
{
    private static readonly string ToolsFile = Path.Combine("deploy", "keycloak", "rag-additions.tools.json");

    /// <summary>The hosted MCP servers with rows in the tools file: the client, its role's client and the scope share the name.</summary>
    private static readonly string[] Servers = ["kalla-mcp-kommun", "kalla-mcp-evenemang"];

    private readonly string _toolsSecret = TestSecrets.RandomHex();
    private readonly DirectoryInfo _earlier = Directory.CreateTempSubdirectory("kalla-realm-");

    /// <summary>What the next run of the job imports after the base realm.</summary>
    private readonly string[] _additions = [Path.Combine("deploy", "keycloak", "rag-additions.json"), ToolsFile];
    private readonly RealmImport _import;

    public ToolRealmAdditionsTests(AdminKeycloak keycloak) =>
        _import = new(keycloak, [Path.Combine("tests", "Kalla.AdminApi.Tests", "Keycloak", "10-gateway.json")], _additions,
            new Dictionary<string, string>
            {
                ["GATEWAY_CLIENT_SECRET"] = TestSecrets.RandomHex(),
                ["KALLA_ADMIN_PUBLIC_HOST"] = "rag-admin.example.invalid",
                ["KALLA_OPENWEBUI_HOST"] = "chat.example.invalid",
                ["KALLA_OIDC_CLIENT_SECRET"] = TestSecrets.RandomHex(),
                ["KALLA_OPENWEBUI_OIDC_CLIENT_SECRET"] = TestSecrets.RandomHex(),
            });

    public async ValueTask InitializeAsync() => await _import.StartAsync();

    public async ValueTask DisposeAsync()
    {
        _earlier.Delete(recursive: true);
        await _import.DisposeAsync();
    }

    [Fact]
    public async Task The_tools_file_stops_without_its_secret_and_applies_with_it()
    {
        // A deployment without tools has no KALLA_TOOLS_CLIENT_SECRET: keycloak-config-cli (6.5.1) reads and substitutes every
        // file before it imports any, so the whole job stops and nothing of this run is applied, not even the base realm.
        var (failedExit, failedOutput) = await _import.RunAsync();
        failedExit.ShouldNotBe(0, failedOutput);
        failedOutput.ShouldContain("Cannot resolve variable 'env:KALLA_TOOLS_CLIENT_SECRET'");
        using (var admin = await _import.AdminAsync())
        {
            using var realm = await admin.GetAsync("clients?clientId=kalla-tools", TestContext.Current.CancellationToken);
            realm.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        // A realm from before kalla-mcp-evenemang: its scope is unknown there.
        var values = new Dictionary<string, string> { ["KALLA_TOOLS_CLIENT_SECRET"] = _toolsSecret };
        _additions[1] = EarlierToolsFile();
        var (earlierExit, earlierOutput) = await _import.RunAsync(values);
        earlierExit.ShouldBe(0, earlierOutput);
        (await RequestTokenAsync("kalla-mcp-kommun")).Status.ShouldBe(HttpStatusCode.OK);
        (await RequestTokenAsync("kalla-mcp-evenemang")).Status.ShouldBe(HttpStatusCode.BadRequest);

        _additions[1] = ToolsFile;
        var (exit, output) = await _import.RunAsync(values);
        exit.ShouldBe(0, output);

        foreach (var server in Servers)
        {
            using var claims = await TokenAsync(server);
            Strings(claims, "aud").ShouldBe([server]);
            Strings(claims, "roles").ShouldBe(["Tools.Invoke"]);
            claims.RootElement.GetProperty("client_id").GetString().ShouldBe("kalla-tools");
            claims.RootElement.TryGetProperty("sid", out _).ShouldBeFalse();
            // The servers' own rule (Kalla.Mcp.Hosting): the token opens the server it was asked for and no other.
            Servers.Where(s => ToolsInvokeHandler.Allows(Principal(claims), new McpAuthOptions { Audience = s })).ShouldBe([server]);
        }

        using (var claims = await TokenAsync(null))
        {
            Strings(claims, "aud").Intersect(Servers).ShouldBeEmpty();
            Strings(claims, "roles").ShouldBeEmpty();
            claims.RootElement.GetProperty("client_id").GetString().ShouldBe("kalla-tools");
            Servers.ShouldNotContain(s => ToolsInvokeHandler.Allows(Principal(claims), new McpAuthOptions { Audience = s }));
        }

        // A second run (every docker compose up) deletes nothing: a role the operator gave by hand stays.
        using (var admin = await _import.AdminAsync())
        {
            using var created = await admin.PostAsync("clients/" + await RealmImport.IdOfAsync(admin, "clients?clientId=kalla-mcp-kommun") + "/roles",
                new StringContent("""{"name":"Hand.Made"}""", Encoding.UTF8, "application/json"), TestContext.Current.CancellationToken);
            created.StatusCode.ShouldBe(HttpStatusCode.Created);
        }

        (await _import.RunAsync(values)).ExitCode.ShouldBe(0);
        using (var admin = await _import.AdminAsync())
        {
            var client = await RealmImport.IdOfAsync(admin, "clients?clientId=kalla-mcp-kommun");
            (await admin.GetStringAsync($"clients/{client}/roles", TestContext.Current.CancellationToken)).ShouldContain("Hand.Made");
            var scopes = await admin.GetStringAsync("client-scopes", TestContext.Current.CancellationToken);
            Servers.ShouldAllBe(s => scopes.Contains($"\"{s}\"", StringComparison.Ordinal));
        }
    }

    [Fact]
    public void The_tools_file_holds_only_the_tool_rows_and_its_own_placeholders()
    {
        var text = File.ReadAllText(TestPostgres.RepositoryFile(Path.Combine("deploy", "keycloak", "rag-additions.tools.json")));
        using var json = JsonDocument.Parse(text);

        json.RootElement.GetProperty("realm").GetString().ShouldBe("$(env:FORS_KEYCLOAK_REALM:-fors)");
        json.RootElement.EnumerateObject().Select(p => p.Name).ShouldBeSubsetOf(["realm", "roles", "clientScopes", "clients", "users", "clientScopeMappings"]);
        json.RootElement.GetProperty("roles").EnumerateObject().Select(p => p.Name).ShouldBe(["client"]);
        text.ShouldNotContain("${", Case.Sensitive);
        text.ShouldNotContain("localhost", Case.Insensitive);
        PlaceholderName().Matches(text).Select(m => m.Groups[1].Value).Distinct().Order().ShouldBe(["FORS_KEYCLOAK_REALM", "KALLA_TOOLS_CLIENT_SECRET"]);
        var tools = json.RootElement.GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == "kalla-tools");
        tools.GetProperty("fullScopeAllowed").GetBoolean().ShouldBeFalse();
        tools.GetProperty("standardFlowEnabled").GetBoolean().ShouldBeFalse();
        tools.GetProperty("serviceAccountsEnabled").GetBoolean().ShouldBeTrue();
        tools.GetProperty("defaultClientScopes").EnumerateArray().Select(s => s.GetString()).ShouldContain("service_account");
    }

    /// <summary>The tools file with the rows of <c>kalla-mcp-kommun</c> alone, as the releases to 0.15.1 have it.</summary>
    private string EarlierToolsFile()
    {
        const string since = "kalla-mcp-evenemang";
        var file = JsonNode.Parse(File.ReadAllText(TestPostgres.RepositoryFile(ToolsFile)))!;
        file["roles"]!["client"]!.AsObject().Remove(since).ShouldBeTrue();
        file["clientScopeMappings"]!.AsObject().Remove(since).ShouldBeTrue();
        file["users"]![0]!["clientRoles"]!.AsObject().Remove(since).ShouldBeTrue();
        file["clientScopes"]!.AsArray().RemoveAll(s => (string?)s!["name"] == since).ShouldBe(1);
        file["clients"]!.AsArray().RemoveAll(c => (string?)c!["clientId"] == since).ShouldBe(1);
        file["clients"]!.AsArray().Single(c => (string?)c!["clientId"] == "kalla-tools")!["optionalClientScopes"]!.AsArray().RemoveAll(s => (string?)s == since).ShouldBe(1);
        var path = Path.Combine(_earlier.FullName, Path.GetFileName(ToolsFile));
        File.WriteAllText(path, file.ToJsonString());
        return path;
    }

    private async Task<(HttpStatusCode Status, string Body)> RequestTokenAsync(string? scope)
    {
        using var http = new HttpClient();
        var form = new Dictionary<string, string>
        {
            ["grant_type"] = "client_credentials", ["client_id"] = "kalla-tools", ["client_secret"] = _toolsSecret,
        };
        if (scope is not null)
        {
            form["scope"] = scope;
        }

        using var response = await http.PostAsync($"{_import.Authority}/protocol/openid-connect/token", new FormUrlEncodedContent(form), TestContext.Current.CancellationToken);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    private async Task<JsonDocument> TokenAsync(string? scope)
    {
        var (status, answer) = await RequestTokenAsync(scope);
        status.ShouldBe(HttpStatusCode.OK, answer);
        using var body = JsonDocument.Parse(answer);
        var payload = body.RootElement.GetProperty("access_token").GetString()!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        return JsonDocument.Parse(Convert.FromBase64String(payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=')));
    }

    private static List<string> Strings(JsonDocument claims, string name) =>
        !claims.RootElement.TryGetProperty(name, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.GetString()!)]
        : [value.GetString()!];

    /// <summary>The token as a server sees it, one claim per value.</summary>
    private static ClaimsPrincipal Principal(JsonDocument claims) => new(new ClaimsIdentity(claims.RootElement.EnumerateObject()
        .Where(p => p.Value.ValueKind != JsonValueKind.Object)
        .SelectMany(p => p.Value.ValueKind == JsonValueKind.Array
            ? p.Value.EnumerateArray().Select(v => new Claim(p.Name, v.ToString()))
            : [new Claim(p.Name, p.Value.ToString())]), "Bearer"));

    [GeneratedRegex(@"\$\(env:([A-Z_]+)(?::-[^)]*)?\)")]
    private static partial Regex PlaceholderName();
}

/// <summary>
/// The dev realm (<c>dev/keycloak/fors-realm.json</c>) has the tools file's rows. A comparison of two files, kept apart from
/// the class above so it does not wait for that class's Keycloak container (#1456).
/// </summary>
public sealed class ToolRealmFileTests
{
    private static JsonNode Read(params string[] path) => JsonNode.Parse(File.ReadAllText(TestPostgres.RepositoryFile(Path.Combine(path))))!;

    [Fact]
    public void The_dev_realm_has_the_same_tool_rows()
    {
        using var dev = JsonDocument.Parse(Read("dev", "keycloak", "fors-realm.json").ToJsonString());
        using var tools = JsonDocument.Parse(Read("deploy", "keycloak", "rag-additions.tools.json").ToJsonString());

        foreach (var client in tools.RootElement.GetProperty("clients").EnumerateArray())
        {
            var name = client.GetProperty("clientId").GetString();
            var inDev = dev.RootElement.GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == name);
            // Only the secret's placeholder syntax differs (Keycloak's own import in dev).
            Normalised(inDev).ShouldBe(Normalised(client), name);
        }

        Compact(dev.RootElement.GetProperty("clientScopeMappings")).ShouldBe(Compact(tools.RootElement.GetProperty("clientScopeMappings")));
        Compact(dev.RootElement.GetProperty("roles").GetProperty("client")).ShouldBe(Compact(tools.RootElement.GetProperty("roles").GetProperty("client")));
        foreach (var scope in tools.RootElement.GetProperty("clientScopes").EnumerateArray())
        {
            var name = scope.GetProperty("name").GetString();
            Compact(dev.RootElement.GetProperty("clientScopes").EnumerateArray().Single(s => s.GetProperty("name").GetString() == name)).ShouldBe(Compact(scope), name);
        }
    }

    /// <summary>The events server's rows are the fee server's with its own name, so a token is good for one of them only.</summary>
    [Fact]
    public void The_events_server_has_the_fee_servers_rows()
    {
        var realm = Read("deploy", "keycloak", "rag-additions.tools.json");
        static string Renamed(JsonNode? node) => node!.ToJsonString().Replace("kalla-mcp-kommun", "kalla-mcp-evenemang", StringComparison.Ordinal);
        JsonNode? Named(string list, string key, string name) => realm[list]!.AsArray().Single(n => (string?)n![key] == name);

        foreach (var (list, key) in new[] { ("clients", "clientId"), ("clientScopes", "name") })
        {
            Named(list, key, "kalla-mcp-evenemang")!.ToJsonString().ShouldBe(Renamed(Named(list, key, "kalla-mcp-kommun")), list);
        }

        foreach (var rows in new[] { realm["roles"]!["client"]!, realm["clientScopeMappings"]!, Named("users", "username", "service-account-kalla-tools")!["clientRoles"]! })
        {
            rows["kalla-mcp-evenemang"]!.ToJsonString().ShouldBe(Renamed(rows["kalla-mcp-kommun"]));
        }
    }

    private static string Compact(JsonElement element) => JsonSerializer.Serialize(element);

    private static string Normalised(JsonElement client) =>
        Compact(client).Replace("${KALLA_TOOLS_CLIENT_SECRET}", "SECRET", StringComparison.Ordinal)
            .Replace("$(env:KALLA_TOOLS_CLIENT_SECRET)", "SECRET", StringComparison.Ordinal);
}
