using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.TestKit;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Engine;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Preview;

/// <summary>
/// The worker refuses a check, a preview and a learning sample of a reserved host by itself (Decisions "Sources that need a sign-in"),
/// whatever the admin API let through: they ask for the source of their job, and for nobody without one. The server counts what reached it.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class ReservedHostPreviewTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    [Fact]
    public async Task A_check_a_preview_and_a_learning_ask_a_reserved_host_only_for_the_source_that_is_approved_for_it()
    {
        await using var kit = await ClosedKit.StartAsync();
        kit.Pages[ClosedKit.ClosedHost + "/"] = ["/a"];
        kit.Pages[ClosedKit.ClosedHost + "/a"] = [];
        kit.Pages[TestSite.Host + "/"] = [];
        var closed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { kit.Closed("/") } });
        var other = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { kit.Open("/"), kit.Closed("/") } });
        await ClosedKit.MarkAsync(database, closed);
        await ClosedKit.ApproveAsync(database, closed, [ClosedKit.ClosedHost]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        await ClosedKit.HeardAsync(database, worker);
        try
        {
            async Task<PreflightResult> CheckAsync(SourceSeed seed, Guid? source, string type = "crawl") => await ResultAsync<PreflightResult>(seed, new PreflightPayload
            {
                CollectionId = seed.CollectionId, SourceId = source, SourceType = type,
                Settings = type == "crawl" ? JsonSerializer.SerializeToElement(new { startUrls = new[] { kit.Closed("/") } })
                    : JsonSerializer.SerializeToElement(new { urls = new[] { kit.Closed("/"), kit.Closed("/a") } }),
            });
            async Task<PreviewStageResult> PreviewAsync(SourceSeed seed, Guid? source) => (await ResultAsync<StagePreviewResult>(seed, new StagePreviewPayload
            {
                PipelineVersionId = seed.VersionId, CollectionId = seed.CollectionId, SourceId = source, Urls = [kit.Closed("/a")], Sitemaps = [kit.Closed("/hemlig.xml")],
            })).Documents.ShouldHaveSingleItem().Stages.Single(s => s.Stage == "fetch");
            async Task RefusedAsync(SourceSeed seed, Guid? source, string reason)
            {
                foreach (var type in new[] { "crawl", "url-list" })
                {
                    var check = await CheckAsync(seed, source, type);
                    check.State.ShouldBe(PreflightState.Fail, type);
                    check.Checks.ShouldContain(c => c.Check == "egress" && c.Code == reason, type);
                    check.Checks.ShouldNotContain(c => c.State == PreflightState.Pass && (c.Check == "reachability" || c.Check == "robots" || c.Check == "sitemaps"), type);
                }

                var fetch = await PreviewAsync(seed, source);
                (fetch.State, fetch.Error).ShouldBe((PreviewStageState.Failed, reason));
                (await RowAsync(seed, new SiteProfileLearnPayload { Url = kit.Closed("/"), SourceId = source, Sitemaps = [kit.Closed("/hemlig.xml")] }))
                    .ShouldBe((JobStates.Failed, "site_profile.no_sample", null));
                kit.ClosedHits.ShouldBeEmpty();
            }

            // For a form that isn't saved, and for another source, whose settings name the host.
            await RefusedAsync(closed, null, HostRefusals.Reserved);
            await RefusedAsync(other, other.SourceId, HostRefusals.Reserved);

            // For the approved source, as any other website.
            var passed = await CheckAsync(closed, closed.SourceId);
            passed.Checks.ShouldContain(c => c.Check == "reachability" && c.State == PreflightState.Pass && c.Code == "http.200");
            (await PreviewAsync(closed, closed.SourceId)).State.ShouldBe(PreviewStageState.Succeeded);
            kit.ClosedHits.ShouldNotBeEmpty();

            // And no longer when its approval has ended: the host stays reserved, also for the source itself.
            await ClosedKit.EndAsync(database, closed);
            await ClosedKit.HeardAsync(database, worker);
            kit.ClosedHits.Clear();
            await RefusedAsync(closed, closed.SourceId, HostRefusals.NotApproved);
            await RefusedAsync(closed, null, HostRefusals.Reserved);
        }
        finally
        {
            await EngineKit.PauseAsync(database, closed);
            await EngineKit.PauseAsync(database, other);
        }
    }

    [Theory]
    [InlineData("learning")]
    [InlineData("preview")]
    public async Task A_closed_websites_profile_is_learned_from_the_pages_the_source_takes_in_and_no_others(string by)
    {
        const string host = ClosedKit.ClosedHost;
        await using var kit = await ClosedKit.StartAsync();
        string[] pages = [.. Enumerable.Range(1, 12).Select(i => $"/sidor/{i}")];
        // What its admin left out, among it a page that a redirect of a sampled one leads to.
        string[] personal = ["/mina-sidor/1", "/mina-sidor/2", "/mina-sidor/profil"];
        foreach (var page in (string[])["/", .. pages, .. personal])
        {
            kit.Pages[host + page] = [];
        }

        kit.Answers[host + "/sidor/jag"] = _ => Results.Redirect("/mina-sidor/profil");
        kit.Answers[host + "/sitemap.xml"] = _ => Results.Content("<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">"
            + string.Concat(personal[..2].Concat(pages).Append("/sidor/jag").Select(p => $"<url><loc>{kit.Closed(p)}</loc></url>")) + "</urlset>", "application/xml");
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { kit.Closed("/") }, exclude = new[] { "**/mina-sidor/**" } });
        await ClosedKit.MarkAsync(database, seed);
        await ClosedKit.ApproveAsync(database, seed, [host]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot, settings: new Dictionary<string, string?> { ["Crawl:LearnSiteProfiles"] = "true" });
        await ClosedKit.HeardAsync(database, worker);
        try
        {
            if (by == "learning")
            {
                (await RowAsync(seed, new SiteProfileLearnPayload { Url = kit.Closed("/"), SourceId = seed.SourceId, Sitemaps = [] })).State.ShouldBe(JobStates.Succeeded);
                var sample = await Sql.ScalarAsync<string>(database.Connection(null), """
                    SELECT v."Sample"::text FROM content."SiteProfileVersions" v JOIN content."SiteProfiles" p ON p."Id" = v."SiteProfileId" WHERE p."Host" = $1 AND p."Classification" = 'internal'
                    """, host);
                sample.ShouldContain("/sidor/1");
                sample.ShouldNotContain("mina-sidor");
            }
            else
            {
                await ResultAsync<StagePreviewResult>(seed, new StagePreviewPayload
                {
                    PipelineVersionId = seed.VersionId, CollectionId = seed.CollectionId, SourceId = seed.SourceId, Urls = [kit.Closed("/sidor/1")],
                });
            }

            kit.ClosedHits.Count(h => h.StartsWith("/sidor/", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(12);
            kit.ClosedHits.ShouldNotContain(h => h.StartsWith("/mina-sidor", StringComparison.Ordinal));
        }
        finally
        {
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = $1""", host);
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_preview_that_runs_after_the_content_left_the_answers_makes_nothing_of_it()
    {
        await using var kit = await ClosedKit.StartAsync();
        kit.Pages[ClosedKit.ClosedHost + "/a"] = [];
        var seed = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Closed("/a"))]);
        await ClosedKit.MarkAsync(database, seed);
        await ClosedKit.ApproveAsync(database, seed, [ClosedKit.ClosedHost]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(1);
            var document = await Sql.ScalarAsync<Guid>(database.Connection(null), """SELECT "Id" FROM content."Documents" WHERE "SourceId" = $1""", seed.SourceId);
            var payload = new StagePreviewPayload
            {
                PipelineVersionId = seed.VersionId, CollectionId = seed.CollectionId, SourceId = seed.SourceId, DocumentIds = [document], PiiSpans = true,
            };
            await ClosedKit.EndAsync(database, seed);
            (await RowAsync(seed, payload)).State.ShouldBe(JobStates.Succeeded, "it answers still, and is shown to its administrators");

            await ClosedKit.WithholdAsync(database, seed);
            (await RowAsync(seed, payload)).ShouldBe((JobStates.Failed, "source.withheld", null));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private async Task<T> ResultAsync<T>(SourceSeed seed, object payload)
    {
        var (state, error, result) = await RowAsync(seed, payload);
        (state, error).ShouldBe((JobStates.Succeeded, (string?)null));
        using var json = JsonDocument.Parse(result!);
        return ContractJson.Deserialize<T>(json.RootElement);
    }

    private async Task<(string State, string? Error, string? Result)> RowAsync(SourceSeed seed, object payload)
    {
        var job = new JobRequest(JobClasses.Preview, seed.DepartmentId, seed.Classification, JsonSerializer.Serialize(payload, payload.GetType(), ContractJson.Options));
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        await Commands.WaitUntilAsync(async () => (await Sql.JobAsync(database.Connection(null), job.Id)).State is JobStates.Succeeded or JobStates.Failed or JobStates.Dead,
            TimeSpan.FromSeconds(90));
        var row = await Sql.JobAsync(database.Connection(null), job.Id);
        return (row.State, row.LastError, row.Result);
    }
}
