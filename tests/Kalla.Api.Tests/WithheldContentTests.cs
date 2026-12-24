extern alias fakegateway;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Kalla.Answering;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Retrieval;
using Kalla.Infrastructure.Access;
using Kalla.TestKit;
using FakeContent = fakegateway::Kalla.FakeGateway.FakeContent;

namespace Kalla.Api.Tests;

/// <summary>
/// The content of a closed source whose approval ended 90 days ago is out of the answers (Decisions "Sources that need a sign-in"): the
/// search in each mode, chat's retrieval, the document, its file and the links given before, for every caller; the other sources of the same
/// knowledge base answer on. Nothing of it is written, so a new approval brings it back at once, without a crawl.
/// </summary>
public sealed class WithheldContentTests(KnowledgeFixture db) : IClassFixture<KnowledgeFixture>
{
    private const string Query = "Behöver jag bygglov för altan? strandskyddsdispens";

    private static readonly Guid OpenSource = Guid.CreateVersion7();

    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The fixture's snapshot with the page's and the file's source closed, its content out of the answers from <paramref name="from"/>, beside an open source.</summary>
    private PolicySnapshot Snapshot(DateTimeOffset? from)
    {
        var snapshot = db.Snapshot();
        return snapshot with
        {
            Collections = snapshot.Collections.ToDictionary(c => c.Key, c => c.Key == db.PublicCollection ? c.Value with { Classification = Classification.Internal, Closed = true, McpAllowed = true } : c.Value),
            Assistants = snapshot.Assistants.ToDictionary(a => a.Key, a => a.Value with { Classification = Classification.Internal }),
            SourcesByCollection = snapshot.SourcesByCollection.ToDictionary(c => c.Key,
                c => c.Key == db.PublicCollection ? [new SourceEntry(db.PublicSource, from), new SourceEntry(OpenSource, null)] : c.Value),
            CollectionAudiences = new Dictionary<Guid, IReadOnlyList<AudienceEntry>> { [db.PublicCollection] = [new(CollectionAudienceKinds.Client, db.IntegrationClient, null)] },
        };
    }

    private WebApplicationFactory<Program> Host(ClosedCollectionApiTests.LiveSnapshot live) => db.ApiHost().WithWebHostBuilder(web =>
    {
        web.UseSetting("Knowledge:OpenToClientKinds:0", "internal");
        web.UseSetting("Knowledge:OpenToClientKinds:1", "integration");
        web.ConfigureTestServices(services =>
        {
            services.AddSingleton<IPolicySnapshotSource>(live);
            services.AddSingleton<TimeProvider>(_clock);
        });
    });

    private static HttpClient Client(WebApplicationFactory<Program> api, string key)
    {
        var client = api.CreateHttpsClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        return client;
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string path)
    {
        using var response = await client.GetAsync(new Uri(path, UriKind.Relative), Ct);
        return response.StatusCode;
    }

    private async Task<Guid> OpenDocumentAsync()
    {
        await using var writer = new ContentFixtureWriter(db.Connection(RagDatabase.Worker), db.Connection(RagDatabase.Admin), (text, dims) => FakeContent.Vector(text, dims));
        return (await writer.AddDocumentAsync(new FixtureDocumentSpec
        {
            CollectionId = db.PublicCollection, EmbeddingProfileId = db.ProfileId, SourceId = OpenSource, Title = "Strandskydd", Url = "https://www.example/strandskydd-" + Guid.NewGuid().ToString("N"),
        }, [new FixtureChunk("Strandskyddsdispens söker du hos kommunen, också för en altan.")])).Id;
    }

    /// <summary>Every row of the content as it is stored, with the transaction that last wrote it.</summary>
    private async Task<string> RowsAsync()
    {
        await using var connection = new NpgsqlConnection(db.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT string_agg(x.id || ' ' || x.xmin, ',' ORDER BY x.id) FROM (
                SELECT "Id"::text AS id, xmin::text FROM content."Documents" UNION ALL SELECT "Id"::text, xmin::text FROM content."ChunkSets"
                UNION ALL SELECT "Id"::text, xmin::text FROM content."Chunks") x
            """, connection);
        return (string)(await command.ExecuteScalarAsync(Ct))!;
    }

    [Fact]
    public async Task On_its_day_the_content_is_out_of_every_search_document_file_and_link_and_a_new_approval_brings_it_back_without_a_write()
    {
        var other = await OpenDocumentAsync();
        var from = _clock.GetUtcNow().AddHours(1);
        var live = new ClosedCollectionApiTests.LiveSnapshot(Snapshot(from));
        await using var api = Host(live);
        using var client = Client(api, db.IntegrationKey);
        using var platform = Client(api, db.InternalKey);
        using var browser = api.CreateHttpsClient();
        var knowledge = api.Services.GetRequiredService<KnowledgeService>();
        var grants = api.Services.GetRequiredService<DownloadGrants>();
        string Link(Guid of, Guid? assistant) => $"/v1/documents/{db.Upload.Id}/content?grant={grants.Issue(db.Upload.Id, db.PublicCollection, assistant, of, null, Classification.Internal)}";
        string[] links = [Link(db.IntegrationClient, null), Link(db.OwuiClient, db.AssistantId), Link(db.InternalClient, null)];
        async Task<Guid[]> SearchAsync(string mode, bool assistant) => assistant
            ? [.. (await knowledge.RetrieveAsync(db.Who(db.OwuiClient, live.Current), new RetrievalRequest(Query, db.AssistantId, null, Mode: Enum.Parse<RetrievalMode>(mode, true),
                Purpose: RetrievalPurpose.Chat, Expand: ExpandMode.Section), Ct)).Results.Select(r => r.DocumentId).Distinct().Order()]
            : [.. (JsonNode.Parse(await (await client.PostAsJsonAsync(new Uri("/v1/retrieve", UriKind.Relative), new { query = Query, mode }, Ct)).Content.ReadAsStringAsync(Ct))!["results"]!.AsArray())
                .Select(r => r!["document"]!["id"]!.GetValue<Guid>()).Distinct().Order()];

        async Task IsAsync(bool answers)
        {
            // The best hit of a question that the closed source answers best: its content takes no place from the rest either.
            using var first = await client.PostAsJsonAsync(new Uri("/v1/retrieve", UriKind.Relative), new { query = "avgiften för bygglov för en altan enligt taxan", mode = "keyword", top_k = 1 }, Ct);
            (JsonNode.Parse(await first.Content.ReadAsStringAsync(Ct))!["results"]!.AsArray().ShouldHaveSingleItem()!["document"]!["id"]!.GetValue<Guid>() == other).ShouldBe(!answers);

            Guid[] expected = [.. (answers ? new[] { db.Altan.Id, db.Upload.Id, other } : [other]).Order()];
            foreach (var mode in new[] { "keyword", "vector", "hybrid" })
            {
                (await SearchAsync(mode, assistant: false)).ShouldBe(expected, mode);
                (await SearchAsync(mode, assistant: true)).ShouldBe(expected, mode);
            }

            var status = answers ? HttpStatusCode.OK : HttpStatusCode.NotFound;
            foreach (var who in new[] { client, platform })
            {
                (await StatusAsync(who, $"/v1/documents/{db.Altan.Id}")).ShouldBe(status);
                (await StatusAsync(who, $"/v1/documents/{db.Upload.Id}")).ShouldBe(status);
                (await StatusAsync(who, $"/v1/documents/{db.Upload.Id}/content")).ShouldBe(status);
                (await StatusAsync(who, $"/v1/documents/{other}")).ShouldBe(HttpStatusCode.OK);
            }

            foreach (var link in links)
            {
                (await StatusAsync(browser, link)).ShouldBe(status);
            }
        }

        var rows = await RowsAsync();
        await IsAsync(answers: true);
        _clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromTicks(1));
        await IsAsync(answers: true);

        // The day comes by itself: no new configuration, no job.
        _clock.Advance(TimeSpan.FromTicks(1));
        await IsAsync(answers: false);

        // Approved again: the snapshot of the next configuration version, and nothing else.
        live.Current = Snapshot(_clock.GetUtcNow().AddMonths(12).AddDays(90)) with { Version = live.Current.Version + 1 };
        await IsAsync(answers: true);
        (await RowsAsync()).ShouldBe(rows);
    }

    [Fact]
    public async Task A_question_that_only_withheld_content_answers_gets_nothing_not_even_a_sign_that_there_is_something()
    {
        var live = new ClosedCollectionApiTests.LiveSnapshot(Snapshot(_clock.GetUtcNow()));
        await using var api = Host(live);
        var knowledge = api.Services.GetRequiredService<KnowledgeService>();

        var found = await knowledge.RetrieveAsync(db.Who(db.OwuiClient, live.Current),
            new RetrievalRequest("avgiften enligt taxan för 2026", db.AssistantId, null, Mode: RetrievalMode.Keyword, Purpose: RetrievalPurpose.Chat), Ct);

        found.Results.ShouldNotContain(r => r.DocumentId == db.Upload.Id);
        found.Sections.ShouldBeEmpty();
        found.Coverage.Status.ShouldNotBe(CoverageStatus.Ok);
    }
}
