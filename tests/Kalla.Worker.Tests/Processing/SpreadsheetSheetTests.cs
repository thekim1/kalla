using Microsoft.Extensions.Options;
using Kalla.Worker.Parsing;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Parse;

namespace Kalla.Worker.Tests.Processing;

/// <summary>
/// A spreadsheet's sheet name (processing design §6.3): the parser labels each page of a workbook with its sheet, and the
/// parser route puts that label on the page's tables, from where it joins the heading path. A legacy <c>.xls</c> comes back
/// with format <c>xls</c> (LibreOffice converts it to XLSX first), and its sheets are named like an XLSX's (#1407).
/// </summary>
public sealed class SpreadsheetSheetTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("xlsx", ProcessingMediaTypes.Xlsx)]
    [InlineData("xlsm", ProcessingMediaTypes.Xlsm)]
    [InlineData("ods", ProcessingMediaTypes.Ods)]
    [InlineData("xls", ProcessingMediaTypes.Xls)]
    public async Task A_workbooks_sheet_label_names_its_tables(string format, string mediaType)
    {
        var parsed = await ParseAsync(format, mediaType);

        parsed.Tables.Select(t => t.Sheet).ShouldBe(["Avgifter", "Taxor"]);
    }

    [Fact]
    public async Task A_page_label_of_a_non_spreadsheet_names_no_table()
    {
        var parsed = await ParseAsync("docx", ProcessingMediaTypes.Docx);

        parsed.Tables.Count.ShouldBe(2);
        parsed.Tables.ShouldAllBe(t => t.Sheet == null);
    }

    private static Task<ParsedDocument> ParseAsync(string format, string mediaType)
    {
        var converter = new FakeConverter(_ => Workbook(format, mediaType));
        var route = new ParserRoute(converter, new ParsePlanner(), Options.Create(new ParseOptions()));
        var detect = new DetectResult(mediaType, ParseRoute.Parser) { FileExtension = ProcessingMediaTypes.FileExtension(mediaType) };
        return route.ParseAsync(new byte[1], detect, new ParseParams(), "doc", Ct);
    }

    /// <summary>Two labelled pages (sheets), each with one table block.</summary>
    private static ParserConvertResult Workbook(string format, string mediaType)
    {
        string[] sheets = ["Avgifter", "Taxor"];
        var pages = sheets.Select((name, i) => new ParserPage(i + 1, name, null, null, FakeConverter.Signals(100))).ToList();
        var blocks = pages.Select(p => new ParserBlock($"b{p.Page}", BlockKinds.Table, null, null, p.Page, p.Page, null, "body",
            "| Tjänst | Avgift |", null, $"t{p.Page}")).ToList();
        var tables = pages.Select(p => new ParserTable($"t{p.Page}", 1, 2, 0, null,
            [new ParserTableCell(0, 0, 1, 1, false, "Tjänst"), new ParserTableCell(0, 1, 1, 1, false, "Avgift")])).ToList();
        return new ParserConvertResult("parser/v1", "r", "success",
            new ParserInput(format, mediaType, "x", 1, pages.Count, null, null, "declarative"),
            pages, blocks, tables, [], [], new ParserTimings(1, 0, 1, 0, 0), new ParserBuild("1", "2", "h"), null);
    }
}
