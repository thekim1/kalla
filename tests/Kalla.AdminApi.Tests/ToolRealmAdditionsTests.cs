using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// <c>deploy/keycloak/rag-additions.tools.json</c> (identity design §11.2; tools design §4.6, §8.1; to-verify #186) applied
/// by keycloak-config-cli as the gateway's <c>realm-import</c> job does, after the base realm and <c>rag-additions.json</c>:
/// the job stops, applying nothing, while <c>KALLA_TOOLS_CLIENT_SECRET</c> has no value, and with one it applies with
/// <c>no-delete</c>, so <c>kalla-tools</c> gets a token for <c>kalla-mcp-kommun</c> with that client as its only audience
/// and <c>Tools.Invoke</c> in <c>roles</c>.
/// </summary>
public sealed partial class ToolRealmAdditionsTests(AdminKeycloak keycloak) : IAsyncLifetime
{
    private static readonly string[] Additions =
    [
        Path.Combine("deploy", "keycloak", "rag-additions.json"), Path.Combine("deploy", "keycloak", "rag-additions.tools.json"),
    ];

    private readonly string _toolsSecret = TestSecrets.RandomHex();
    private readonly RealmImport _import = new(keycloak, [Path.Combine("tests", "Kalla.AdminApi.Tests", "Keycloak", "10-gateway.json")], Additions,
        new Dictionary<string, string>
        {
            ["GATEWAY_CLIENT_SECRET"] = TestSecrets.RandomHex(),
            ["KALLA_ADMIN_PUBLIC_HOST"] = "rag-admin.example.invalid",
            ["KALLA_OPENWEBUI_HOST"] = "chat.example.invalid",
            ["KALLA_OIDC_CLIENT_SECRET"] = TestSecrets.RandomHex(),
            ["KALLA_OPENWEBUI_OIDC_CLIENT_SECRET"] = TestSecrets.RandomHex(),
        });

    public async ValueTask InitializeAsync() => await _import.StartAsync();

    public async ValueTask DisposeAsync() => await _import.DisposeAsync();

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

        var values = new Dictionary<string, string> { ["KALLA_TOOLS_CLIENT_SECRET"] = _toolsSecret };
        var (exit, output) = await _import.RunAsync(values);
        exit.ShouldBe(0, output);

        using (var claims = await TokenAsync("kalla-mcp-kommun"))
        {
            Strings(claims, "aud").ShouldBe(["kalla-mcp-kommun"]);
            Strings(claims, "roles").ShouldBe(["Tools.Invoke"]);
            claims.RootElement.GetProperty("client_id").GetString().ShouldBe("kalla-tools");
            claims.RootElement.TryGetProperty("sid", out _).ShouldBeFalse();
        }

        using (var claims = await TokenAsync(null))
        {
            Strings(claims, "aud").ShouldNotContain("kalla-mcp-kommun");
            Strings(claims, "roles").ShouldBeEmpty();
            claims.RootElement.GetProperty("client_id").GetString().ShouldBe("kalla-tools");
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
            (await admin.GetStringAsync("client-scopes", TestContext.Current.CancellationToken)).ShouldContain("\"kalla-mcp-kommun\"");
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

    private async Task<JsonDocument> TokenAsync(string? scope)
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
        response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        var payload = body.RootElement.GetProperty("access_token").GetString()!.Split('.')[1].Replace('-', '+').Replace('_', '/');
        return JsonDocument.Parse(Convert.FromBase64String(payload.PadRight(payload.Length + ((4 - (payload.Length % 4)) % 4), '=')));
    }

    private static List<string> Strings(JsonDocument claims, string name) =>
        !claims.RootElement.TryGetProperty(name, out var value) ? []
        : value.ValueKind == JsonValueKind.Array ? [.. value.EnumerateArray().Select(v => v.GetString()!)]
        : [value.GetString()!];

    [GeneratedRegex(@"\$\(env:([A-Z_]+)(?::-[^)]*)?\)")]
    private static partial Regex PlaceholderName();
}

/// <summary>
/// The dev realm (<c>dev/keycloak/fors-realm.json</c>) has the tools file's rows, and beside them those of
/// <c>kalla-mcp-evenemang</c>, which only the development stack runs so far. A comparison of two files, kept apart from
/// the class above so it does not wait for that class's Keycloak container (#1456).
/// </summary>
public sealed class ToolRealmFileTests
{
    private const string DevOnly = "kalla-mcp-evenemang";

    private static JsonNode DevRealm() =>
        JsonNode.Parse(File.ReadAllText(TestPostgres.RepositoryFile(Path.Combine("dev", "keycloak", "fors-realm.json"))))!;

    [Fact]
    public void The_dev_realm_has_the_same_tool_rows()
    {
        var realm = DevRealm();
        realm["roles"]!["client"]!.AsObject().Remove(DevOnly).ShouldBeTrue();
        realm["clientScopeMappings"]!.AsObject().Remove(DevOnly).ShouldBeTrue();
        realm["clients"]!.AsArray().Single(c => (string?)c!["clientId"] == "kalla-tools")!["optionalClientScopes"]!.AsArray()
            .RemoveAll(s => (string?)s == DevOnly).ShouldBe(1);
        using var dev = JsonDocument.Parse(realm.ToJsonString());
        using var tools = JsonDocument.Parse(File.ReadAllText(TestPostgres.RepositoryFile(Path.Combine("deploy", "keycloak", "rag-additions.tools.json"))));

        foreach (var client in tools.RootElement.GetProperty("clients").EnumerateArray())
        {
            var name = client.GetProperty("clientId").GetString();
            var inDev = dev.RootElement.GetProperty("clients").EnumerateArray().Single(c => c.GetProperty("clientId").GetString() == name);
            // Only the secret's placeholder syntax differs (Keycloak's own import in dev).
            Normalised(inDev).ShouldBe(Normalised(client), name);
        }

        foreach (var key in new[] { "clientScopeMappings" })
        {
            Compact(dev.RootElement.GetProperty(key)).ShouldBe(Compact(tools.RootElement.GetProperty(key)));
        }

        Compact(dev.RootElement.GetProperty("roles").GetProperty("client")).ShouldBe(Compact(tools.RootElement.GetProperty("roles").GetProperty("client")));
        var scope = tools.RootElement.GetProperty("clientScopes").EnumerateArray().Single();
        Compact(dev.RootElement.GetProperty("clientScopes").EnumerateArray().Single(s => s.GetProperty("name").GetString() == "kalla-mcp-kommun"))
            .ShouldBe(Compact(scope));
    }

    /// <summary>The events server's rows are the fee server's with its own name, so a token is good for one of them only.</summary>
    [Fact]
    public void The_dev_realms_events_server_has_the_fee_servers_rows()
    {
        var realm = DevRealm();
        static string Renamed(JsonNode? node) => node!.ToJsonString().Replace("kalla-mcp-kommun", DevOnly, StringComparison.Ordinal);
        JsonNode? Named(string list, string key, string name) => realm[list]!.AsArray().Single(n => (string?)n![key] == name);

        foreach (var (list, key) in new[] { ("clients", "clientId"), ("clientScopes", "name") })
        {
            Named(list, key, DevOnly)!.ToJsonString().ShouldBe(Renamed(Named(list, key, "kalla-mcp-kommun")), list);
        }

        foreach (var rows in new[] { realm["roles"]!["client"]!, realm["clientScopeMappings"]!, Named("users", "username", "service-account-kalla-tools")!["clientRoles"]! })
        {
            rows[DevOnly]!.ToJsonString().ShouldBe(Renamed(rows["kalla-mcp-kommun"]));
        }
    }

    private static string Compact(JsonElement element) => JsonSerializer.Serialize(element);

    private static string Normalised(JsonElement client) =>
        Compact(client).Replace("${KALLA_TOOLS_CLIENT_SECRET}", "SECRET", StringComparison.Ordinal)
            .Replace("$(env:KALLA_TOOLS_CLIENT_SECRET)", "SECRET", StringComparison.Ordinal);
}
