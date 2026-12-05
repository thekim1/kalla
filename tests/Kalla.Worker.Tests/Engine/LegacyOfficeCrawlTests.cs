using System.Collections.Concurrent;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.TestKit;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Parsing;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A-47 (Decisions "Parser"; parser design §4; connectors design §9.2): a crawl of a fixture host that links one legacy Word,
/// Excel and PowerPoint file and one RTF file (served as <c>text/rtf</c>, as some servers name it) fetches all four, sends each
/// to the parser's route as an upload of its type would go (the LibreOffice conversion is the parser's, tested there; here a
/// converter stands in that answers with the file extension it was given), and indexes them with their converted text and
/// their legacy media type. None ends <c>http.format_deferred</c> any more.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class LegacyOfficeCrawlTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    /// <summary>A compound file's header and a body of its own (the parse cache is keyed by content).</summary>
    private static byte[] Ole(string name) => [0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1, .. System.Text.Encoding.ASCII.GetBytes(name), .. new byte[496]];

    [Fact]
    public async Task A_crawl_indexes_legacy_word_excel_powerpoint_and_rtf_with_their_converted_text()
    {
        var marker = Guid.NewGuid().ToString("N");
        await using var site = await TestSite.StartAsync(app =>
        {
            app.MapGet("/", () => EngineKit.Html($"""
                <html lang="sv"><body><main><h1>Dokument {marker}</h1>
                <ul><li><a href="/filer/protokoll.doc">Protokoll</a></li><li><a href="/filer/budget.xls">Budget</a></li>
                <li><a href="/filer/presentation.ppt">Presentation</a></li><li><a href="/filer/riktlinjer.rtf">Riktlinjer</a></li></ul>
                <p>Kommunens dokument om avfallstaxan och handläggningen av ärenden.</p></main></body></html>
                """));
            app.MapGet("/filer/protokoll.doc", () => Results.Bytes(File.ReadAllBytes(Path.Combine(Fixtures.Root, "tests", "fixtures", "parser", "legacy.doc")), "application/msword"));
            app.MapGet("/filer/budget.xls", () => Results.Bytes(Ole("budget"), "application/vnd.ms-excel"));
            app.MapGet("/filer/presentation.ppt", () => Results.Bytes(Ole("presentation"), "application/vnd.ms-powerpoint"));
            app.MapGet("/filer/riktlinjer.rtf", () => Results.Bytes(File.ReadAllBytes(Path.Combine(Fixtures.Root, "tests", "fixtures", "parser", "legacy.rtf")), "text/rtf"));
        });
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri } });
        var converter = new ExtensionConverter();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, services: services =>
        {
            services.AddSingleton<IParserConverter>(converter);
            services.AddSingleton<IParserBuild>(new FixedBuild("sha256:legacy-office"));
        });
        try
        {
            var run = await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed), TimeSpan.FromSeconds(120));

            run.Added.ShouldBe(5, "the start page and the four files");
            var rows = await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(substring(d."Url" FROM '/filer/(.*)$') || ':' || d."MediaType" || ':' || coalesce(d."ParseOutcome", '-') || ':'
                                  || (SELECT count(*) FROM content."Chunks" c WHERE c."ChunkSetId" = d."LiveChunkSetId" AND c."Text" LIKE '%Konverterad%')::text,
                                  ', ' ORDER BY d."Url")
                FROM content."Documents" d WHERE d."SourceId" = $1 AND d."Url" LIKE '%/filer/%' AND d."DeletedAt" IS NULL
                """, seed.SourceId);
            converter.Extensions.ShouldBe([".doc", ".ppt", ".rtf", ".xls"], ignoreOrder: true, customMessage: rows);
            rows.ShouldBe("budget.xls:application/vnd.ms-excel:success:1, presentation.ppt:application/vnd.ms-powerpoint:success:1, "
                + "protokoll.doc:application/msword:success:1, riktlinjer.rtf:application/rtf:success:1");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."RunItems" WHERE "RunId" IN (SELECT "Id" FROM content."Runs" WHERE "SourceId" = $1) AND "Reason" LIKE '%format_deferred%'
                """, seed.SourceId)).ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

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
                Blocks = [.. page.Blocks.Select(b => b with { Md = $"Konverterad {options.FileExt}: kommunens riktlinjer för avfallstaxan och handläggning." })],
            });
        }
    }
}
