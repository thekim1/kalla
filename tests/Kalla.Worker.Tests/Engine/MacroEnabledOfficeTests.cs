using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Parsing;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A-49 (parser design §3.1; connectors design §9.2): the parser fixtures <c>macro.docm</c>, <c>macro.xlsm</c> and
/// <c>macro.pptm</c>, crawled and uploaded, are sniffed as their macro-enabled type, sent to the parser's route with their
/// own extension, and indexed with the text the parser gives and their macro-enabled media type (which the knowledge API
/// never serves, B-103). The macro-free copy is the parser's, tested there and against the image in Kalla.ContractTests;
/// here a converter stands in that answers with the extension it was given. A zip upload still ends <c>upload.archive</c>.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class MacroEnabledOfficeTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private static byte[] Fixture(string name) => File.ReadAllBytes(Path.Combine(Fixtures.Root, "tests", "fixtures", "parser", name));

    [Fact]
    public async Task Crawled_macro_enabled_word_excel_and_powerpoint_are_indexed_with_their_macro_enabled_type()
    {
        var marker = Guid.NewGuid().ToString("N");
        await using var site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/", () => EngineKit.Html($"""
                <html lang="sv"><body><main><h1>Mallar {marker}</h1>
                <ul><li><a href="/filer/blankett.docm">Blankett</a></li><li><a href="/filer/berakning.xlsm">Beräkning</a></li>
                <li><a href="/filer/bildspel.pptm">Bildspel</a></li></ul>
                <p>Kommunens blanketter och beräkningsmallar för bygglov och avgifter.</p></main></body></html>
                """));
            app.MapGet("/filer/blankett.docm", () => Results.Bytes(Fixture("macro.docm"), "application/vnd.ms-word.document.macroEnabled.12"));
            // A server that names no useful type: the bytes decide.
            app.MapGet("/filer/berakning.xlsm", () => Results.Bytes(Fixture("macro.xlsm"), "application/octet-stream"));
            app.MapGet("/filer/bildspel.pptm", () => Results.Bytes(Fixture("macro.pptm"), "application/vnd.ms-powerpoint.presentation.macroEnabled.12"));
        });
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        var converter = new ExtensionConverter();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, services: services =>
        {
            services.AddSingleton<IParserConverter>(converter);
            services.AddSingleton<IParserBuild>(new FixedBuild("sha256:macro-office"));
        });
        try
        {
            var run = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed), TimeSpan.FromSeconds(120));

            run.Added.ShouldBe(4, "the start page and the three files");
            var rows = await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(substring(d."Url" FROM '/filer/(.*)$') || ':' || d."MediaType" || ':' || coalesce(d."ParseOutcome", '-') || ':'
                                  || (SELECT count(*) FROM content."Chunks" c WHERE c."ChunkSetId" = d."LiveChunkSetId" AND c."Text" LIKE '%Konverterad%')::text,
                                  ', ' ORDER BY d."Url")
                FROM content."Documents" d WHERE d."SourceId" = $1 AND d."Url" LIKE '%/filer/%' AND d."DeletedAt" IS NULL
                """, seed.SourceId);
            converter.Extensions.ShouldBe([".docm", ".pptm", ".xlsm"], ignoreOrder: true, customMessage: rows);
            rows.ShouldBe("berakning.xlsm:application/vnd.ms-excel.sheet.macroenabled.12:success:1, "
                + "bildspel.pptm:application/vnd.ms-powerpoint.presentation.macroenabled.12:success:1, "
                + "blankett.docm:application/vnd.ms-word.document.macroenabled.12:success:1");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Uploaded_macro_enabled_word_excel_and_powerpoint_are_indexed_and_a_zip_is_still_refused()
    {
        var seed = await EngineKit.SeedUploadAsync(database, Classification.Internal);
        var converter = new ExtensionConverter();
        await using var site = await EngineKit.SiteAsync((_, _) => Task.FromResult(EngineKit.Html(EngineKit.Page("unused"))));
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, services: services =>
        {
            services.AddSingleton<IParserConverter>(converter);
            services.AddSingleton<IParserBuild>(new FixedBuild("sha256:macro-office"));
        });
        try
        {
            var (docm, xlsm, pptm, zip) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var run = await UploadKit.CommitAsync(database, BlobRoot, seed,
                (UploadOperation.Add, docm, "blankett.docm", Fixture("macro.docm")),
                (UploadOperation.Add, xlsm, "berakning.xlsm", Fixture("macro.xlsm")),
                (UploadOperation.Add, pptm, "bildspel.pptm", Fixture("macro.pptm")),
                (UploadOperation.Add, zip, "arkiv.zip", Fixture("archive.zip")));

            await EngineKit.WaitForRunAsync(database, run);
            converter.Extensions.ShouldBe([".docm", ".pptm", ".xlsm"], ignoreOrder: true);
            (await RowAsync(seed, docm)).ShouldBe("application/vnd.ms-word.document.macroenabled.12:success:1");
            (await RowAsync(seed, xlsm)).ShouldBe("application/vnd.ms-excel.sheet.macroenabled.12:success:1");
            (await RowAsync(seed, pptm)).ShouldBe("application/vnd.ms-powerpoint.presentation.macroenabled.12:success:1");
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "Outcome" || '|' || coalesce("Reason", '') FROM content."RunItems" WHERE "RunId" = $1 AND "Identity" = $2
                """, run, UploadConnector.IdentityOf(zip))).ShouldBe("unsupported|upload.archive");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private async Task<string> RowAsync(SourceSeed seed, Guid slot) => await Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT d."MediaType" || ':' || coalesce(d."ParseOutcome", '-') || ':'
               || (SELECT count(*) FROM content."Chunks" c WHERE c."ChunkSetId" = d."LiveChunkSetId" AND c."Text" LIKE '%Konverterad%')::text
        FROM content."Documents" d WHERE d."SourceId" = $1 AND d."CanonicalIdentity" = $2 AND d."DeletedAt" IS NULL
        """, seed.SourceId, UploadConnector.IdentityOf(slot));

    /// <summary>A converter that answers one page naming the file extension it was sent, and records the extensions.</summary>
    private sealed class ExtensionConverter : IParserConverter
    {
        private readonly ConcurrentQueue<string> _extensions = new();

        public IReadOnlyList<string> Extensions => [.. _extensions];

        public Task<ParserConvertResult> ConvertAsync(ReadOnlyMemory<byte> file, ParserConvertOptions options, CancellationToken cancellationToken)
        {
            _extensions.Enqueue(options.FileExt);
            var page = FakeConverter.Pages(1, 1);
            return Task.FromResult(page with
            {
                Blocks = [.. page.Blocks.Select(b => b with { Md = $"Konverterad {options.FileExt}: kommunens blanketter för bygglov och avgifter." })],
            });
        }
    }
}
