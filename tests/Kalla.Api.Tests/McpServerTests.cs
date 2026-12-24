using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Kalla.Answering;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// The platform MCP server (B-95; tools design §7, §11.4; knowledge design §14; identity design §8) in process on the
/// knowledge fixture: the SDK's client in three protocol versions without a session, the 401 challenge with
/// <c>resource_metadata</c>, 403 <c>insufficient_scope</c> without <c>Mcp.Use</c>, unknown clients (5009), the client's
/// ceiling and <c>CollectionAudiences</c>, the rate limit, the role switch and the metadata document. Tokens are shaped as
/// Keycloak's delegated tokens for the realm's <c>kalla-api</c> audience and signed with a local key;
/// <see cref="McpKeycloakTests"/> repeats the essentials with tokens from a real Keycloak.
/// </summary>
public sealed class McpServerTests(KnowledgeFixture db) : IClassFixture<KnowledgeFixture>
{
    public const string Issuer = "https://keycloak.test/realms/fors";
    private static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "mcp-test" };
    private static readonly Guid PublicClient = new("019a0000-0000-7000-8000-0000000c1001");
    private static readonly Guid InternalClient = new("019a0000-0000-7000-8000-0000000c1002");
    private static readonly Guid DisabledClient = new("019a0000-0000-7000-8000-0000000c1003");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The fixture's snapshot plus three <c>mcp-client</c> rows (VS Code at <c>public</c>, Copilot raised to <c>internal</c>,
    /// a disabled one) and audiences: the public collection for both, and the department A collection, made
    /// <c>internal</c> here, for both too, so only the ceiling keeps it from the public client.
    /// </summary>
    private PolicySnapshot Snapshot()
    {
        var snapshot = db.Snapshot();
        var clients = new Dictionary<Guid, ClientEntry>(snapshot.Clients)
        {
            [PublicClient] = new(PublicClient, "VS Code", ClientKinds.McpClient, Classification.Public, false, true) { OAuthClientId = "vscode" },
            [InternalClient] = new(InternalClient, "Copilot Studio", ClientKinds.McpClient, Classification.Internal, false, true) { OAuthClientId = "copilot" },
            [DisabledClient] = new(DisabledClient, "Old", ClientKinds.McpClient, Classification.Public, false, false) { OAuthClientId = "old" },
        };
        var collections = new Dictionary<Guid, CollectionEntry>(snapshot.Collections)
        {
            [db.DeptACollection] = snapshot.Collections[db.DeptACollection] with { Classification = Classification.Internal, Slug = "internt", Name = "Interna kartor" },
            [db.PublicCollection] = snapshot.Collections[db.PublicCollection] with { Slug = "bygglov", Name = "Bygglov" },
        };
        AudienceEntry Client(Guid id) => new(CollectionAudienceKinds.Client, id, null);
        return snapshot with
        {
            Clients = clients,
            Collections = collections,
            CollectionAudiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>>
            {
                [db.PublicCollection] = [Client(PublicClient), Client(InternalClient)],
                [db.DeptACollection] = [Client(PublicClient), Client(InternalClient)],
            },
        };
    }

    /// <summary>kalla-api with the mcp role, its bearer pointed at the local key instead of the realm's JWKS.</summary>
    private WebApplicationFactory<Program> Host(string roles = "knowledge,mcp", int callsPerMinute = 60, string? authority = Issuer,
        ClosedCollectionApiTests.LiveSnapshot? live = null) =>
        db.ApiHost(Snapshot()).WithWebHostBuilder(web =>
        {
            if (live is not null)
            {
                web.ConfigureTestServices(services => services.AddSingleton<Kalla.Infrastructure.Access.IPolicySnapshotSource>(live));
            }

            web.UseSetting("Rag:Roles", roles);
            web.UseSetting("RagApi:Authority", authority);
            web.UseSetting("Mcp:CallsPerMinutePerUser", callsPerMinute.ToString(System.Globalization.CultureInfo.InvariantCulture));
            web.ConfigureTestServices(services => services.PostConfigure<JwtBearerOptions>(McpAuthentication.TokenScheme, o =>
            {
                o.Authority = null;
                o.MetadataAddress = null!;
                o.ConfigurationManager = null;
                o.Configuration = null;
                o.TokenValidationParameters.ValidIssuer = Issuer;
                o.TokenValidationParameters.IssuerSigningKey = SigningKey;
            }));
        });

    /// <summary>A Keycloak delegated token of <paramref name="azp"/> for <c>kalla-api</c> (identity §8).</summary>
    public static Dictionary<string, object> UserClaims(string azp = "vscode", string scope = "openid profile Mcp.Use", string subject = "user-1") => new()
    {
        ["aud"] = "kalla-api",
        ["azp"] = azp,
        ["sub"] = subject,
        ["sid"] = "session-" + subject,
        ["scope"] = scope,
        ["typ"] = "Bearer",
    };

    public static string Token(Dictionary<string, object> claims, SecurityKey? key = null)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Claims = claims, IssuedAt = now.AddMinutes(-1), NotBefore = now.AddMinutes(-1), Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key ?? SigningKey, SecurityAlgorithms.RsaSha256),
        });
    }

    private static async Task<(McpClient Client, ResponseRecorder Recorder)> ConnectAsync(WebApplicationFactory<Program> host, string token, string? protocolVersion)
    {
        var recorder = new ResponseRecorder(token);
        var http = host.CreateDefaultClient(TestClients.BaseAddress, recorder);
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(TestClients.BaseAddress, "mcp"), TransportMode = HttpTransportMode.StreamableHttp, Name = "kalla", EnableStandaloneGetStream = false,
            OwnsSession = true,
        }, http, LoggerFactory.Create(_ => { }), ownsHttpClient: true);
        var client = await McpClient.CreateAsync(transport, new McpClientOptions
        {
            ClientInfo = new() { Name = "test", Version = "0.0.0" }, ProtocolVersion = protocolVersion,
            // A fresh host on a busy runner can take longer than the SDK's 5 s discover probe (the client then cancels: 499).
            DiscoverProbeTimeout = TimeSpan.FromSeconds(60), InitializationTimeout = TimeSpan.FromSeconds(120),
        }, LoggerFactory.Create(_ => { }), Ct);
        return (client, recorder);
    }

    private static HttpRequestMessage Rpc(string? token, string json = """{"jsonrpc":"2.0","id":1,"method":"tools/list"}""")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/mcp") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Accept.ParseAdd("application/json");
        request.Headers.Accept.ParseAdd("text/event-stream");
        request.Headers.Add("MCP-Protocol-Version", "2025-11-25");
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        return request;
    }

    private static Dictionary<string, object?> Search(string query, params string[] collections) =>
        collections.Length == 0 ? new() { ["query"] = query } : new() { ["query"] = query, ["collections"] = collections };

    [Theory]
    [InlineData("2025-06-18")]
    [InlineData("2025-11-25")]
    [InlineData("2026-07-28")]
    public async Task Each_protocol_version_lists_and_calls_both_tools_without_a_session(string protocolVersion)
    {
        await using var host = Host();
        var (client, recorder) = await ConnectAsync(host, Token(UserClaims()), protocolVersion);
        await using var _ = client;

        var tools = await client.ListToolsAsync(cancellationToken: Ct);
        var collections = await client.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct);
        var search = await client.CallToolAsync("search_knowledge", Search("Behöver jag bygglov för altan?", "bygglov"), cancellationToken: Ct);

        client.NegotiatedProtocolVersion.ShouldBe(protocolVersion);
        tools.Select(t => t.Name).ShouldBe(["list_collections", "search_knowledge"]);
        var definition = tools.Single(t => t.Name == "search_knowledge").ProtocolTool;
        (definition.Annotations!.ReadOnlyHint, definition.Annotations.IdempotentHint, definition.Annotations.OpenWorldHint).ShouldBe((true, true, false));
        definition.InputSchema.GetProperty("properties").GetProperty("top_k").GetProperty("maximum").GetInt32().ShouldBe(20);
        collections.IsError.ShouldNotBe(true);
        search.IsError.ShouldNotBe(true);
        search.StructuredContent.ShouldNotBeNull();
        client.SessionId.ShouldBeNull();
        recorder.Responses.ShouldNotBeEmpty();
        recorder.Responses.ShouldAllBe(r => !r.SessionId);
    }

    [Fact]
    public async Task Search_answers_untrusted_source_blocks_structured_content_with_coverage_and_hour_long_links_bound_to_the_client()
    {
        await using var host = Host();
        var (client, _) = await ConnectAsync(host, Token(UserClaims()), null);
        await using var _c = client;

        var result = await client.CallToolAsync("search_knowledge", Search("Behöver jag bygglov för altan?", "bygglov"), cancellationToken: Ct);

        result.IsError.ShouldNotBe(true);
        var structured = result.StructuredContent!.Value;
        structured.TryGetProperty("config_version", out _).ShouldBeFalse();
        structured.GetProperty("coverage").GetProperty("status").GetString().ShouldBeOneOf("ok", "low", "unknown");
        var results = structured.GetProperty("results").EnumerateArray().ToList();
        results.ShouldNotBeEmpty();
        results.ShouldAllBe(r => r.GetProperty("collection").GetString() == "bygglov");
        results.ShouldNotContain(r => r.EnumerateObject().Any(p => p.Name == "scores"));
        var sources = result.Content.OfType<TextContentBlock>().ToList();
        sources.Count.ShouldBe(results.Count);
        sources.ShouldAllBe(s => s.Text.StartsWith("<source n=", StringComparison.Ordinal) && s.Text.Contains("trust=\"untrusted\"", StringComparison.Ordinal));
        sources.ShouldContain(s => s.Text.Contains("url=\"https://www.umea.se/bygga/altan\"", StringComparison.Ordinal));

        // The upload's download: a resource link with an absolute URL and a grant for this client, an hour long.
        var link = result.Content.OfType<ResourceLinkBlock>().ShouldHaveSingleItem();
        link.Uri.ShouldStartWith($"https://localhost/v1/documents/{db.Upload.Id}/content?grant=g1.");
        (link.Name, link.MimeType).ShouldBe(("Bygglov/Taxor/taxa-bygglov-2026.pdf", "application/pdf"));
        var grants = host.Services.GetRequiredService<DownloadGrants>();
        grants.Read(link.Uri.Split("grant=")[1], out var grant).ShouldBe(GrantStatus.Valid);
        grant!.ClientId.ShouldBe(PublicClient);
        grant.ExpiresAt.ShouldBeInRange(DateTimeOffset.UtcNow.AddMinutes(58), DateTimeOffset.UtcNow.AddMinutes(61));

        // The link works without a token, re-checked on use (knowledge §4.6).
        using var browser = host.CreateHttpsClient();
        using var download = await browser.GetAsync(new Uri(link.Uri), Ct);
        download.StatusCode.ShouldBe(HttpStatusCode.OK);
        (await download.Content.ReadAsByteArrayAsync(Ct)).ShouldBe(KnowledgeFixture.UploadBytes);
    }

    [Fact]
    public async Task A_public_ceiling_client_never_sees_an_internal_collection()
    {
        await using var host = Host();
        var (vscode, _) = await ConnectAsync(host, Token(UserClaims("vscode")), null);
        var (copilot, _) = await ConnectAsync(host, Token(UserClaims("copilot")), null);
        await using var _v = vscode;
        await using var _c = copilot;

        static string[] Slugs(CallToolResult r) => [.. r.StructuredContent!.Value.GetProperty("data").EnumerateArray().Select(c => c.GetProperty("slug").GetString()!)];
        Slugs(await vscode.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct)).ShouldBe(["bygglov"]);
        Slugs(await copilot.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct)).ShouldBe(["bygglov", "internt"], ignoreOrder: true);

        // Named: refused like a collection that does not exist. Not named: never searched.
        var named = await vscode.CallToolAsync("search_knowledge", Search("tomtkarta fastighetsgränser", "internt"), cancellationToken: Ct);
        named.IsError.ShouldBe(true);
        named.Content.OfType<TextContentBlock>().Single().Text.ShouldBe("Kunskapsbanken finns inte eller går inte att söka i.");
        var all = await vscode.CallToolAsync("search_knowledge", Search("tomtkarta fastighetsgränser"), cancellationToken: Ct);
        all.StructuredContent!.Value.GetProperty("results").EnumerateArray().ShouldAllBe(r => r.GetProperty("collection").GetString() == "bygglov");
        var raised = await copilot.CallToolAsync("search_knowledge", Search("tomtkarta fastighetsgränser", "internt"), cancellationToken: Ct);
        raised.StructuredContent!.Value.GetProperty("results").EnumerateArray().ShouldContain(r => r.GetProperty("collection").GetString() == "internt");
    }

    [Fact]
    public async Task A_collection_marked_closed_is_gone_at_the_next_call_although_its_audience_is_still_there_until_a_platform_admin_allows_it()
    {
        var before = Snapshot();
        var live = new ClosedCollectionApiTests.LiveSnapshot(before);
        await using var host = Host(live: live);
        var (copilot, _) = await ConnectAsync(host, Token(UserClaims("copilot")), null);
        await using var _c = copilot;
        async Task<string[]> ListAsync() => [.. (await copilot.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct))
            .StructuredContent!.Value.GetProperty("data").EnumerateArray().Select(c => c.GetProperty("slug").GetString()!)];
        async Task<string[]> FoundAsync(params string[] collections) => [.. (await copilot.CallToolAsync("search_knowledge", Search("tomtkarta fastighetsgränser", collections),
            cancellationToken: Ct)).StructuredContent!.Value.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("collection").GetString()!).Distinct()];

        (await ListAsync()).ShouldBe(["bygglov", "internt"], ignoreOrder: true);
        (await FoundAsync("internt")).ShouldBe(["internt"]);

        // The same session of the same user, on the audience rows saved before the mark.
        live.Current = ClosedCollectionApiTests.Closed(before, db.DeptACollection);
        (await ListAsync()).ShouldBe(["bygglov"]);
        var named = await copilot.CallToolAsync("search_knowledge", Search("tomtkarta fastighetsgränser", "internt"), cancellationToken: Ct);
        named.IsError.ShouldBe(true);
        named.Content.OfType<TextContentBlock>().Single().Text.ShouldBe("Kunskapsbanken finns inte eller går inte att söka i.");
        (await FoundAsync()).ShouldNotContain("internt");

        live.Current = ClosedCollectionApiTests.Closed(before, db.DeptACollection, allowed: true);
        (await ListAsync()).ShouldBe(["bygglov", "internt"], ignoreOrder: true);
        (await FoundAsync("internt")).ShouldBe(["internt"]);
    }

    [Fact]
    public async Task Content_that_is_out_of_the_answers_is_out_of_mcp_too_until_it_is_back()
    {
        var closed = ClosedCollectionApiTests.Closed(Snapshot(), db.DeptACollection, allowed: true);
        PolicySnapshot From(DateTimeOffset from) => closed with
        {
            SourcesByCollection = closed.SourcesByCollection.ToDictionary(c => c.Key, c => c.Key == db.DeptACollection ? [new SourceEntry(db.DeptASource, from)] : c.Value),
        };
        var live = new ClosedCollectionApiTests.LiveSnapshot(From(DateTimeOffset.UtcNow.AddHours(1)));
        await using var host = Host(live: live);
        var (copilot, _) = await ConnectAsync(host, Token(UserClaims("copilot")), null);
        await using var _c = copilot;
        async Task<int> FoundAsync() => (await copilot.CallToolAsync("search_knowledge", Search("tomtkarta fastighetsgränser", "internt"), cancellationToken: Ct))
            .StructuredContent!.Value.GetProperty("results").GetArrayLength();

        (await FoundAsync()).ShouldBeGreaterThan(0);
        live.Current = From(DateTimeOffset.UtcNow.AddSeconds(-1));
        (await FoundAsync()).ShouldBe(0);
        live.Current = From(DateTimeOffset.UtcNow.AddHours(1));
        (await FoundAsync()).ShouldBeGreaterThan(0);
    }

    [Fact]
    public async Task No_token_or_a_bad_one_is_401_with_resource_metadata_and_the_scope()
    {
        await using var host = Host();
        using var http = host.CreateHttpsClient();

        foreach (var token in new[]
        {
            null, Token(UserClaims(), new RsaSecurityKey(RSA.Create(2048)) { KeyId = "mcp-test" }),
            Token(new Dictionary<string, object>(UserClaims()) { ["aud"] = "fors-data-api" }),
        })
        {
            using var response = await http.SendAsync(Rpc(token), Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Unauthorized);
            response.Headers.WwwAuthenticate.ToString()
                .ShouldBe("Bearer resource_metadata=\"https://localhost/.well-known/oauth-protected-resource/mcp\", scope=\"Mcp.Use\"");
        }
    }

    [Fact]
    public async Task A_valid_token_without_mcp_use_or_an_applications_token_is_403_insufficient_scope()
    {
        await using var host = Host();
        using var http = host.CreateHttpsClient();
        var appOnly = UserClaims();
        appOnly.Remove("sid");
        appOnly["client_id"] = "vscode"; // a Keycloak client-credentials token, even with the scope

        foreach (var token in new[] { Token(UserClaims(scope: "openid profile Knowledge.Read")), Token(appOnly) })
        {
            using var response = await http.SendAsync(Rpc(token), Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            response.Headers.WwwAuthenticate.ToString().ShouldBe(
                "Bearer error=\"insufficient_scope\", scope=\"Mcp.Use\", resource_metadata=\"https://localhost/.well-known/oauth-protected-resource/mcp\"");
        }
    }

    [Fact]
    public async Task An_unregistered_or_disabled_client_is_403_client_unknown_with_event_5009()
    {
        var logs = new FakeLogCollector();
        await using var host = Host().WithWebHostBuilder(web => web.ConfigureLogging(l => l.AddProvider(new FakeLoggerProvider(logs))));
        using var http = host.CreateHttpsClient();

        // A client that registered itself with Keycloak (dynamic registration) has an azp but no config."Clients" row.
        using (var unknown = await http.SendAsync(Rpc(Token(UserClaims("self-registered-1234"))), Ct))
        {
            unknown.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await unknown.Content.ReadAsStringAsync(Ct)).ShouldContain("\"code\":\"client_unknown\"");
        }

        using (var disabled = await http.SendAsync(Rpc(Token(UserClaims("old"))), Ct))
        {
            disabled.StatusCode.ShouldBe(HttpStatusCode.Forbidden);
            (await disabled.Content.ReadAsStringAsync(Ct)).ShouldContain("\"code\":\"client_disabled\"");
        }

        var refused = logs.GetSnapshot().Where(r => r.Id.Id == 5009).ToList();
        refused.Select(r => r.StructuredState!.Single(s => s.Key == "ClientId").Value).ShouldBe(["self-registered-1234", "old"], ignoreOrder: true);
        refused.ShouldAllBe(r => r.Category == "Kalla.Security");
    }

    [Fact]
    public async Task Over_the_rate_limit_a_call_is_an_error_result_and_the_next_request_429_with_retry_after()
    {
        await using var host = Host(callsPerMinute: 2);
        var token = Token(UserClaims(subject: "busy-user"));
        var (client, _) = await ConnectAsync(host, token, null);
        await using var _c = client;

        (await client.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct)).IsError.ShouldNotBe(true);
        (await client.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct)).IsError.ShouldNotBe(true);
        var third = await client.CallToolAsync("list_collections", new Dictionary<string, object?>(), cancellationToken: Ct);
        third.IsError.ShouldBe(true);
        third.Content.OfType<TextContentBlock>().Single().Text.ShouldBe("För många anrop, försök igen om en stund.");

        using var http = host.CreateHttpsClient();
        using var refused = await http.SendAsync(Rpc(token), Ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.TooManyRequests);
        refused.Headers.RetryAfter!.Delta!.Value.TotalSeconds.ShouldBeInRange(1, 60);

        // Another user of the same client is not limited.
        using var other = await http.SendAsync(Rpc(Token(UserClaims(subject: "calm-user"))), Ct);
        other.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Fact]
    public async Task Arguments_outside_the_schema_are_an_error_result()
    {
        await using var host = Host();
        var (client, _) = await ConnectAsync(host, Token(UserClaims()), null);
        await using var _c = client;

        foreach (var arguments in new Dictionary<string, object?>[]
        {
            new() { ["query"] = "altan", ["top_k"] = 21 },
            new() { ["query"] = "" },
            new() { ["query"] = "altan", ["expand"] = "section" },
            new() { ["query"] = "altan", ["document_types"] = new[] { "video" } },
            new() { ["collections"] = new[] { "bygglov" } },
        })
        {
            var result = await client.CallToolAsync("search_knowledge", arguments, cancellationToken: Ct);
            result.IsError.ShouldBe(true, JsonSerializer.Serialize(arguments));
            result.Content.OfType<TextContentBlock>().Single().Text.ShouldStartWith("Ogiltiga argument");
        }
    }

    [Fact]
    public async Task The_metadata_names_the_realm_and_the_scope_and_is_anonymous_and_cacheable()
    {
        await using var host = Host();
        using var http = host.CreateHttpsClient();

        using var response = await http.GetAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative), Ct);
        using var other = await http.GetAsync(new Uri("/.well-known/oauth-protected-resource/v1", UriKind.Relative), Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        response.Headers.CacheControl!.MaxAge.ShouldBe(TimeSpan.FromHours(1));
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        json.RootElement.GetProperty("resource").GetString().ShouldBe("https://localhost/mcp");
        json.RootElement.GetProperty("authorization_servers").EnumerateArray().Select(e => e.GetString()).ShouldBe([Issuer]);
        json.RootElement.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()).ShouldBe(["Mcp.Use"]);
        json.RootElement.GetProperty("bearer_methods_supported").EnumerateArray().Select(e => e.GetString()).ShouldBe(["header"]);
        json.RootElement.GetProperty("resource_name").GetString().ShouldBe("Umeå kommun – kunskap");
        other.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task On_entra_the_scope_is_the_settings_value()
    {
        await using var host = Host().WithWebHostBuilder(web => web.UseSetting("RagApi:McpScope", "api://0b6c0d34-kalla-api/Mcp.Use"));
        using var http = host.CreateHttpsClient();

        using var response = await http.SendAsync(Rpc(null), Ct);
        using var json = JsonDocument.Parse(await http.GetStringAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative), Ct));

        response.Headers.WwwAuthenticate.ToString().ShouldEndWith("scope=\"api://0b6c0d34-kalla-api/Mcp.Use\"");
        json.RootElement.GetProperty("scopes_supported")[0].GetString().ShouldBe("api://0b6c0d34-kalla-api/Mcp.Use");
        // The permission in the token is Mcp.Use on both providers, so the same token still lists the tools.
        using var listed = await http.SendAsync(Rpc(Token(UserClaims(scope: "Mcp.Use"))), Ct);
        listed.StatusCode.ShouldBe(HttpStatusCode.OK);
    }

    [Theory]
    [InlineData("knowledge", Issuer)]
    [InlineData("knowledge,mcp", "")]
    public async Task Without_the_role_or_an_authority_no_route_is_mapped(string roles, string authority)
    {
        await using var host = Host(roles, authority: authority);
        using var http = host.CreateHttpsClient();

        using var post = await http.SendAsync(Rpc(Token(UserClaims())), Ct);
        using var metadata = await http.GetAsync(new Uri("/.well-known/oauth-protected-resource/mcp", UriKind.Relative), Ct);

        post.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        metadata.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }

    [Fact]
    public void The_instructions_fit_in_600_characters()
    {
        McpPlatform.Instructions.Length.ShouldBeLessThanOrEqualTo(600);
    }

    /// <summary>Adds the bearer token and records each response's status and whether it set <c>Mcp-Session-Id</c>.</summary>
    private sealed class ResponseRecorder(string token) : DelegatingHandler
    {
        public List<(int Status, bool SessionId)> Responses { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            var response = await base.SendAsync(request, cancellationToken);
            lock (Responses)
            {
                Responses.Add(((int)response.StatusCode, response.Headers.Contains("Mcp-Session-Id")));
            }

            return response;
        }
    }
}
