using System.Text;
using System.Text.Json;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A source whose website isn't open to everyone, in the engine: what is fetched after the mark is stored at the source's level and
/// encrypted, never at <c>public</c>. A source fetched at <c>public</c> can be marked once its pages have been brought over to a higher level.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class ClosedSourceEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string Mark = """
        UPDATE config."Sources" SET "Closed" = true, "Readers" = 'everyone', "ClosedAt" = now(), "ClosedBy" = 'admin', "OwnerAgreedBy" = 'Site owner',
            "OwnerAgreedOn" = current_date WHERE "Id" = $1
        """;

    [Fact]
    public async Task Nothing_of_a_marked_source_is_stored_as_public_and_one_fetched_as_public_is_marked_when_nothing_is_left_there()
    {
        var text = "före";
        var tag = Guid.NewGuid().ToString("N");
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(EngineKit.Page($"{text}markör{tag} {name}"))));
        // Two sources added as open and public: the first is fetched before its level is raised, the second only after.
        var fetched = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/fetched")], Classification.Public);
        var marked = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/marked")], Classification.Public);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, fetched))).Added.ShouldBe(1);
            await RaiseAsync(fetched);
            await RaiseAsync(marked);
            await EngineKit.PauseOtherSourcesAsync(database, fetched, marked);

            var refused = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), Mark, fetched.SourceId));
            refused.ConstraintName.ShouldBe("closed_fetched_lower");
            await Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), Mark, marked.SourceId);

            // The sync that the raised level starts brings its page over, and the mark is refused no longer.
            await EngineKit.PauseAsync(database, marked);
            (await EngineKit.WaitForRunAsync(database, await LevelChangeKit.LevelRunAsync(database, fetched))).Updated.ShouldBe(1);
            await LevelChangeKit.ClaimsLeftAsync(database, fetched);
            await Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), Mark, fetched.SourceId);
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active' WHERE "Id" = $1""", marked.SourceId);
            await ClosedKit.ApproveAsync(database, marked, [TestSite.Host]);

            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, marked with { Classification = Classification.Internal }))).Added.ShouldBe(1);
            text = "efter"; // the page changes, so it is stored, parsed and embedded again
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, marked with { Classification = Classification.Internal }))).Updated.ShouldBe(1);

            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(DISTINCT level, ',') FROM (
                    SELECT "Classification" AS level FROM content."Documents" WHERE "SourceId" = $1
                    UNION ALL SELECT s."Classification" FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId" WHERE d."SourceId" = $1
                    UNION ALL SELECT c."Classification" FROM content."Chunks" c JOIN content."Documents" d ON d."Id" = c."DocumentId" WHERE d."SourceId" = $1
                    UNION ALL SELECT "Classification" FROM content."Runs" WHERE "SourceId" = $1) x
                """, marked.SourceId)).ShouldBe(Classification.Internal);
            // On disk: neither version of its page is readable anywhere, at any level.
            foreach (var file in BlobRoot.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                var bytes = await File.ReadAllBytesAsync(file.FullName, Ct);
                bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes($"markör{tag} marked")).ShouldBe(-1, file.FullName);
                bytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes($"eftermarkör{tag}")).ShouldBe(-1, file.FullName);
            }
        }
        finally
        {
            await EngineKit.PauseAsync(database, fetched);
            await EngineKit.PauseAsync(database, marked);
        }
    }

    private Task RaiseAsync(SourceSeed seed) => Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), $"""
        UPDATE config."Collections" SET "Classification" = 'internal' WHERE "Id" = '{seed.CollectionId}';
        UPDATE config."Sources" SET "Classification" = 'internal' WHERE "Id" = '{seed.SourceId}';
        """);
}

/// <summary>
/// <see cref="SourceHosts"/> against the crawler's own scope: every host whose pages the crawler takes in is listed, so a change that adds
/// one is always seen.
/// </summary>
public sealed class SourceHostsTests
{
    [Theory]
    [InlineData("""{"startUrls":["https://Staff.example/a","https://staff.example:8443/b"],"extraHosts":["files.example"]}""", "files.example,staff.example")]
    [InlineData("""{"startUrls":["https://staff.example./?x=https://other.example/"]}""", "staff.example")]
    [InlineData("""{"startUrls":["https://staff.example#@other.example/"]}""", "staff.example")]
    [InlineData("""{"startUrls":["https://räksmörgås.example/"]}""", "xn--rksmrgs-5wao1o.example")]
    [InlineData("""{"startUrls":["http://2130706433/","http://[2001:DB8::1]:8080/x"]}""", "127.0.0.1,[2001:db8::1]")]
    [InlineData("""{"startUrls":["https://staff.example/"],"include":["HTTPS://HR.example/x/**","pay.example","docs.example:8443/**","**/y/*","*.any.example/**","re:^z\\.example/"]}""",
        "docs.example,hr.example,pay.example,staff.example")]
    public void The_hosts_are_those_the_crawler_takes_pages_from(string settings, string hosts)
    {
        SourceHosts.Of(settings).ShouldBe(hosts.Split(','));

        var scope = CrawlScope.Create(JsonSerializer.Deserialize<CrawlSettings>(settings, ContractJson.Options)!);
        scope.Hosts.ShouldBeSubsetOf(SourceHosts.Of(settings));
        foreach (var host in new[] { "staff.example", "other.example", "hr.example", "pay.example", "docs.example", "www.any.example", "z.example", "files.example" })
        {
            string[] pages = [$"https://{host}/", $"https://{host}/x/1", $"https://{host}/y/1"];
            if (pages.Any(p => scope.Check(p).ToString() != ScopeDecision.Out(CrawlScope.OffSite).ToString()))
            {
                hosts.Split(',').ShouldContain(host);
            }
        }
    }

    [Theory]
    [InlineData("""{"urls":["https://b.example/x"," https://a.example/y "]}""", "a.example,b.example")]
    [InlineData("""{"startUrls":["https://staff.example\\.other.example/"]}""", "staff.example\\.other.example")]
    [InlineData("""{"startUrls":"not a list"}""", "")]
    [InlineData("{}", "")]
    public void An_address_that_cannot_be_read_counts_as_a_host_of_its_own(string settings, string hosts) => string.Join(',', SourceHosts.Of(settings)).ShouldBe(hosts);
}
