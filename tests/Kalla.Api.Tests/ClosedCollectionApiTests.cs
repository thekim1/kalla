using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Kalla.Answering;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Access;
using Kalla.TestKit;

namespace Kalla.Api.Tests;

/// <summary>
/// A closed collection on the knowledge routes (Decisions "Sources that need a sign-in"): in a deployment that opened them to an
/// integration, whose audience row was saved while the collection was open. The mark takes the text away at the next request, from the
/// links given before it too, and a platform admin's permission gives it back; the platform's own client and an assistant's links work
/// all along. <c>/mcp</c> is <see cref="McpServerTests"/>'.
/// </summary>
public sealed class ClosedCollectionApiTests(KnowledgeFixture db) : IClassFixture<KnowledgeFixture>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A snapshot a test replaces while the host runs, as the config monitor does.</summary>
    public sealed class LiveSnapshot(PolicySnapshot snapshot) : IPolicySnapshotSource
    {
        public PolicySnapshot Current { get; set; } = snapshot;
        public bool IsConfirmed => true;
    }

    /// <summary><paramref name="snapshot"/> with <paramref name="collection"/> marked closed, MCP allowed or not.</summary>
    public static PolicySnapshot Closed(PolicySnapshot snapshot, Guid collection, bool allowed = false) => snapshot with
    {
        Version = snapshot.Version + 1,
        Collections = snapshot.Collections.ToDictionary(c => c.Key, c => c.Key == collection ? c.Value with { Closed = true, McpAllowed = allowed } : c.Value),
    };

    private PolicySnapshot Snapshot()
    {
        var snapshot = db.Snapshot();
        return snapshot with
        {
            Collections = snapshot.Collections.ToDictionary(c => c.Key, c => c.Key == db.PublicCollection ? c.Value with { Classification = Classification.Internal } : c.Value),
            Assistants = snapshot.Assistants.ToDictionary(a => a.Key, a => a.Value with { Classification = Classification.Internal }),
            CollectionAudiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>>
            {
                [db.PublicCollection] = [new(CollectionAudienceKinds.Client, db.IntegrationClient, null)],
                [db.DeptACollection] = [new(CollectionAudienceKinds.Client, db.IntegrationClient, null)],
            },
        };
    }

    private WebApplicationFactory<Program> Host(LiveSnapshot live, FakeLogCollector? logs = null) => db.ApiHost().WithWebHostBuilder(web =>
    {
        web.UseSetting("Knowledge:OpenToClientKinds:0", "internal");
        web.UseSetting("Knowledge:OpenToClientKinds:1", "integration");
        web.ConfigureTestServices(services => services.AddSingleton<IPolicySnapshotSource>(live));
        if (logs is not null)
        {
            web.ConfigureLogging(l => l.AddProvider(new FakeLoggerProvider(logs)));
        }
    });

    private static HttpClient Client(WebApplicationFactory<Program> api, string key)
    {
        var client = api.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static async Task<(HttpStatusCode Status, string[] Collections)> SearchAsync(HttpClient client, params string[] collections)
    {
        using var response = await client.PostAsJsonAsync(new Uri("/v1/retrieve", UriKind.Relative),
            collections.Length == 0 ? (object)new { query = "bygglov altan taxa tomtkarta" } : new { query = "bygglov altan taxa tomtkarta", collections }, Ct);
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Ct))!;
        return (response.StatusCode, [.. (body["results"]?.AsArray() ?? []).Select(r => r!["collection"]!.GetValue<string>()).Distinct()]);
    }

    private static async Task<HttpStatusCode> GetAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_mark_takes_the_knowledge_routes_from_a_client_with_an_audience_at_the_next_request_and_a_platform_admin_gives_them_back()
    {
        var before = Snapshot();
        var live = new LiveSnapshot(before);
        var logs = new FakeLogCollector();
        await using var api = Host(live, logs);
        using var client = Client(api, db.IntegrationKey);
        var slug = before.Collections[db.PublicCollection].Slug;
        var other = before.Collections[db.DeptACollection].Slug;
        async Task<string[]> ListAsync() =>
            [.. (await client.GetFromJsonAsync<JsonNode>(new Uri("/v1/collections", UriKind.Relative), Ct))!["data"]!.AsArray().Select(c => c!["slug"]!.GetValue<string>())];

        async Task ReadableAsync()
        {
            (await SearchAsync(client, slug)).ShouldSatisfyAllConditions(r => r.Status.ShouldBe(HttpStatusCode.OK), r => r.Collections.ShouldBe([slug]));
            (await ListAsync()).ShouldBe([slug, other], ignoreOrder: true);
            (await GetAsync(client, $"/v1/documents/{db.Altan.Id}")).ShouldBe(HttpStatusCode.OK);
            (await GetAsync(client, $"/v1/documents/{db.Upload.Id}/content")).ShouldBe(HttpStatusCode.OK);
        }

        await ReadableAsync();

        live.Current = Closed(before, db.PublicCollection);
        (await SearchAsync(client, slug)).Status.ShouldBe(HttpStatusCode.NotFound); // named: as a collection that does not exist
        (await SearchAsync(client)).ShouldSatisfyAllConditions(r => r.Status.ShouldBe(HttpStatusCode.OK), r => r.Collections.ShouldBe([other])); // not named: never searched
        (await ListAsync()).ShouldBe([other]);
        (await GetAsync(client, $"/v1/documents/{db.Altan.Id}")).ShouldBe(HttpStatusCode.NotFound);
        (await GetAsync(client, $"/v1/documents/{db.Upload.Id}/content")).ShouldBe(HttpStatusCode.NotFound);
        // The reason is the operator's, in event 5002, never the caller's.
        logs.GetSnapshot().ShouldContain(e => e.Id.Id == 5002 && e.Message.Contains(DenyReasons.ClosedCollection, StringComparison.Ordinal));

        live.Current = Closed(before, db.PublicCollection, allowed: true);
        await ReadableAsync();
    }

    [Fact]
    public async Task A_link_given_before_the_mark_stops_with_it_unless_an_assistant_or_the_platform_gave_it()
    {
        var before = Snapshot();
        var mcp = Guid.NewGuid();
        before = before with
        {
            Clients = new Dictionary<Guid, ClientEntry>(before.Clients) { [mcp] = new(mcp, "MCP", ClientKinds.McpClient, Classification.Internal, false, true) },
        };
        var live = new LiveSnapshot(before);
        await using var api = Host(live);
        using var browser = api.CreateHttpsClient(); // a link is opened without a key
        var grants = api.Services.GetRequiredService<DownloadGrants>();
        string Link(Guid client, Guid? assistant) =>
            $"/v1/documents/{db.Upload.Id}/content?grant={grants.Issue(db.Upload.Id, db.PublicCollection, assistant, client, null, Classification.Internal, mcp: client == mcp)}";
        var integration = Link(db.IntegrationClient, null);
        var mcpLink = Link(mcp, null);
        var mcpChat = Link(mcp, db.AssistantId);
        var chat = Link(db.OwuiClient, db.AssistantId);
        var platform = Link(db.InternalClient, null);
        string[] all = [integration, mcpLink, mcpChat, chat, platform];

        foreach (var link in all)
        {
            (await GetAsync(browser, link)).ShouldBe(HttpStatusCode.OK);
        }

        live.Current = Closed(before, db.PublicCollection);
        foreach (var link in new[] { integration, mcpLink, mcpChat })
        {
            (await GetAsync(browser, link)).ShouldBe(HttpStatusCode.NotFound);
            (await GetAsync(browser, link.Replace("/content", "", StringComparison.Ordinal))).ShouldBe(HttpStatusCode.NotFound);
        }

        (await GetAsync(browser, chat)).ShouldBe(HttpStatusCode.OK);
        (await GetAsync(browser, platform)).ShouldBe(HttpStatusCode.OK);

        live.Current = Closed(before, db.PublicCollection, allowed: true);
        foreach (var link in all)
        {
            (await GetAsync(browser, link)).ShouldBe(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task The_platforms_own_client_and_an_assistant_search_a_closed_collection_as_any_other()
    {
        var live = new LiveSnapshot(Closed(Snapshot(), db.PublicCollection));
        await using var api = Host(live);
        using var client = Client(api, db.InternalKey);
        var slug = live.Current.Collections[db.PublicCollection].Slug;

        (await SearchAsync(client, slug)).Collections.ShouldBe([slug]);
        (await GetAsync(client, $"/v1/documents/{db.Altan.Id}")).ShouldBe(HttpStatusCode.OK);

        // As chat asks (in process, with the client's own principal): the assistant's published links.
        var knowledge = api.Services.GetRequiredService<KnowledgeService>();
        var found = await knowledge.RetrieveAsync(db.Who(db.OwuiClient, live.Current),
            new Kalla.Domain.Retrieval.RetrievalRequest("Behöver jag bygglov för altan?", db.AssistantId, null, Purpose: Kalla.Domain.Retrieval.RetrievalPurpose.Chat), Ct);
        found.Results.ShouldNotBeEmpty();
        found.Results.ShouldAllBe(r => r.CollectionId == db.PublicCollection);
    }
}
