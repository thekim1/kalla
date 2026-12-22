using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Commands;
using Kalla.Worker.Jobs;
using Kalla.Worker.Parsing;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The <c>ParseObservations</c> rows the engine writes (processing design §3.5): the full media type and strategy, the applied
/// parse rule, the parser's build and its table count, for a Word file, a PDF and a web page; and one row per
/// <c>reprocess-document</c>, whichever job reads the document and however often the command is attempted.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class ParseObservationEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";
    private const string KeyBuild = "sha256:build-of-the-key";
    private static readonly string Build = "sha256:" + new string('a', 64);

    private readonly string _marker = Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Each_parse_records_its_full_type_and_strategy_its_rule_the_parser_build_and_the_tables()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database,
            [site.Url($"/p/text-{_marker}.docx"), site.Url($"/p/ks-{_marker}.pdf"), site.Url($"/p/sida-{_marker}")]);
        await ProfileAsync(seed);
        await using var worker = await StartAsync(site);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(3);

            var docx = (await RowsAsync(await DocumentAsync(seed, "/p/text-"))).ShouldHaveSingleItem();
            (docx.Type, docx.Strategy).ShouldBe((Docx, "parse=auto[docling-docx]"));
            (docx.Rule, docx.Build).ShouldBe(("default@1", Build));
            docx.Metrics.GetProperty("tables").GetInt32().ShouldBe(1, "a Word file has no pages: its one result's tables count");

            var pdf = (await RowsAsync(await DocumentAsync(seed, "/p/ks-"))).ShouldHaveSingleItem();
            (pdf.Type, pdf.Strategy).ShouldBe(("application/pdf", ParseStrategies.TextLayer));
            pdf.Rule!.ShouldStartWith("protokoll@");
            pdf.Build.ShouldBe(Build, "the build of the result, not of the last look at the parser's info");
            pdf.Metrics.GetProperty("tables").GetInt32().ShouldBe(5, "2 tables on the first page and 3 on the second");
            pdf.Metrics.GetProperty("strategy." + ParseStrategies.TextLayer).GetDouble().ShouldBe(1);

            var html = (await RowsAsync(await DocumentAsync(seed, "/p/sida-"))).ShouldHaveSingleItem();
            html.Strategy!.Length.ShouldBeGreaterThan(30);
            (html.Type, html.Strategy).ShouldBe(("text/html", $"parse=html(profile={TestSite.Host}@1)"));
            (html.Rule, html.Build).ShouldBe((null, null));
            html.Metrics.TryGetProperty("tables", out _).ShouldBeFalse();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await DeleteProfileAsync(seed);
        }
    }

    [Fact]
    public async Task A_reprocessed_document_gets_one_more_row_also_when_its_parse_comes_from_the_cache()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url($"/p/ks-{_marker}.pdf"), site.Url($"/p/sida-{_marker}")]);
        await using var worker = await StartAsync(site);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(2);
            var (pdf, html) = (await DocumentAsync(seed, "/p/ks-"), await DocumentAsync(seed, "/p/sida-"));

            await ReprocessAsync(seed, html, "parse");
            (await RowsAsync(html)).Count.ShouldBe(2, "the command embeds a web page itself, so it writes the row");

            // From embed nothing is parsed again: the parse and clean outputs come from the cache, which holds no build.
            await ReprocessAsync(seed, pdf, "embed");
            var rows = await RowsAsync(pdf);
            rows.Count.ShouldBe(2, "a parser-bound document's row comes with its parse job, once");
            (rows[1].Rule, rows[1].Build).ShouldBe((rows[0].Rule, KeyBuild), "a parse from the cache was made by the build in its key");
            rows[1].Metrics.GetProperty("tables").GetInt32().ShouldBe(5);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_attempt_that_lost_its_lease_writes_no_row_and_the_retry_writes_one()
    {
        await using var site = await SiteAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url($"/p/sida-{_marker}")]);
        await using var worker = await StartAsync(site);
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(1);
            var document = await DocumentAsync(seed, "/p/sida-");
            var request = Command(seed, document, "parse") with { Delay = TimeSpan.FromHours(1) };
            (await database.Queue(RagDatabase.Admin).EnqueueAsync([request], null, Ct)).ShouldContain(request.Id);

            // This attempt holds no lease (the row is queued), as after a reclaim: its completion matches no row.
            var lost = new LeasedJob(request.Id, request.Class, request.Priority, request.DepartmentId, null, request.Classification, request.DedupKey,
                request.Payload, 1, 3, 0, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddMinutes(5), Guid.NewGuid(), 1);
            await using (var scope = worker.Services.CreateAsyncScope())
            {
                (await new CommandJobHandler().ExecuteAsync(new JobContext(lost, scope.ServiceProvider, new JobUsage(new FixedModelPrices(), TimeProvider.System)), Ct))
                    .ShouldBeOfType<JobResult.Success>();
            }

            (await RowsAsync(document)).Count.ShouldBe(1, "the row is written in the commit the lease fences");

            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Jobs" SET "AvailableAt" = now() WHERE "Id" = $1""", request.Id);
            await Commands.WaitForStateAsync(database, request.Id, JobStates.Succeeded, TimeSpan.FromSeconds(60));
            await EngineKit.WaitForRunAsync(database, request.Id);
            (await RowsAsync(document)).Count.ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private Task<TestSite> SiteAsync()
    {
        var docx = File.ReadAllBytes(Path.Combine(Fixtures.Root, "tests", "fixtures", "parser", "text.docx"));
        return EngineKit.SiteAsync((name, _) => Task.FromResult(name switch
        {
            _ when name.EndsWith(".docx", StringComparison.Ordinal) => Results.Bytes(docx, Docx),
            _ when name.EndsWith(".pdf", StringComparison.Ordinal) => Results.Bytes(Encoding.ASCII.GetBytes($"%PDF-1.7\n% {name}\n%%EOF\n"), "application/pdf"),
            _ => EngineKit.Html(EngineKit.Page("bygglov " + name)),
        }));
    }

    private Task<WorkerHost> StartAsync(TestSite site) =>
        EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, services: services =>
        {
            // A build per test, so no test is served another's cached parse of the Word fixture.
            services.AddSingleton<IParserConverter>(new Converter());
            services.AddSingleton<IParserBuild>(new FixedBuild(KeyBuild));
            services.AddSingleton<IDocumentInspector>(new Inspector());
        });

    /// <summary>Applies a profile to the test site's host at the seed's level.</summary>
    private async Task ProfileAsync(SourceSeed seed)
    {
        await DeleteProfileAsync(seed);
        var (profileId, version) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt") VALUES ($1, $2, $3, now())
            """, profileId, seed.Classification, TestSite.Host);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
            VALUES ($1, $2, 1, $3::jsonb, 'manual', 'applied', 'test', now(), now(), 'test')
            """, version, profileId, ContractJson.Serialize(new Pipelines.SiteProfiles.SiteProfile { MainRoot = "main" }));
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "AppliedVersionId" = $1 WHERE "Id" = $2""", version, profileId);
    }

    /// <summary>The classes of the group share the database and the test site's host: no profile of another test, and none left to one.</summary>
    private Task DeleteProfileAsync(SourceSeed seed) =>
        Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Classification" = $1 AND "Host" = $2""",
            seed.Classification, TestSite.Host);

    private static JobRequest Command(SourceSeed seed, Guid document, string fromStage) =>
        new(JobClasses.Command, seed.DepartmentId, seed.Classification,
            ContractJson.Serialize(new ReprocessDocumentCommand { DocumentId = document, FromStage = fromStage }))
        {
            DedupKey = JobDedupKeys.Reprocess(document),
        };

    private async Task ReprocessAsync(SourceSeed seed, Guid document, string fromStage)
    {
        var request = Command(seed, document, fromStage);
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([request], null, Ct)).ShouldContain(request.Id);
        await Commands.WaitForStateAsync(database, request.Id, JobStates.Succeeded);
        await EngineKit.WaitForRunAsync(database, request.Id);
    }

    private Task<Guid> DocumentAsync(SourceSeed seed, string path) =>
        Sql.ScalarAsync<Guid>(database.Connection(null), """
            SELECT "Id" FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%' || $2 || '%'
            """, seed.SourceId, path);

    private sealed record Row(string? Type, string? Strategy, string? Rule, string? Build, JsonElement Metrics);

    /// <summary>The document's rows, oldest first.</summary>
    private async Task<IReadOnlyList<Row>> RowsAsync(Guid document)
    {
        var json = await Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT coalesce(jsonb_agg(to_jsonb(o) ORDER BY o."ObservedAt", o."Id"), '[]')::text FROM content."ParseObservations" o WHERE o."DocumentId" = $1
            """, document);
        using var rows = JsonDocument.Parse(json);
        return [.. rows.RootElement.EnumerateArray().Select(r => new Row(r.GetProperty("DocumentType").GetString(), r.GetProperty("Strategy").GetString(),
            r.GetProperty("ParseRule").GetString(), r.GetProperty("ParserBuild").GetString(), r.GetProperty("Metrics").Clone()))];
    }

    /// <summary>Two text-layer pages for a PDF; no page facts for a Word file, as the parser answers.</summary>
    private sealed class Inspector : IDocumentInspector
    {
        public Task<InspectFacts> InspectAsync(ReadOnlyMemory<byte> file, string mediaType, string fileExtension, CancellationToken cancellationToken) =>
            Task.FromResult(mediaType == "application/pdf"
                ? new InspectFacts("pdf", 2, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }, new InspectPageSignals(2) { TextChars = 1000, ImageCoverage = 0 }])
                : new InspectFacts("docx", null, false, []));
    }

    /// <summary>A PDF's pages with a protocol's heading and 2 and 3 tables; a Word file's one entry without a page, with a table.</summary>
    private sealed class Converter : IParserConverter
    {
        public Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options, CancellationToken cancellationToken)
        {
            if (options.Pages is { } pages)
            {
                var pdf = FakeConverter.Pages(pages.From, pages.To, signals: p => FakeConverter.Signals(300) with { TableCount = p + 1 });
                return Task.FromResult(pdf with
                {
                    Build = new ParserBuild("1", "2", Build),
                    Blocks = [.. pdf.Blocks.Select(b => b with { Md = $"Protokoll kommunstyrelsen: {b.Md} {Encoding.ASCII.GetString(file.Span).Split('\n')[1]}" })],
                });
            }

            var one = FakeConverter.Pages(1, 1);
            return Task.FromResult(one with
            {
                Build = new ParserBuild("1", "2", Build),
                Input = one.Input with { Format = "docx", PageCount = null, PagesRequested = null, PagesCompleted = null },
                Pages = [new ParserPage(null, null, null, null, FakeConverter.Signals(300) with { TableCount = 1 })],
                Blocks =
                [
                    one.Blocks[0] with { Page = null, PageEnd = null, Bbox = null, Md = "Kommunens riktlinjer för avfall och handläggning av ärenden." },
                    one.Blocks[0] with { Id = "t", Kind = BlockKinds.Table, Page = null, PageEnd = null, Bbox = null, Md = "| Avgift |", Table = "t1" },
                ],
                Tables = [new ParserTable("t1", 1, 1, 1, null, [new ParserTableCell(0, 0, 1, 1, true, "Avgift")])],
            });
        }
    }
}
