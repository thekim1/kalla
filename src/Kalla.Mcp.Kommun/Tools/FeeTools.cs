using System.ComponentModel;
using Kalla.Mcp.Hosting;
using Kalla.Mcp.Kommun.Tariffs;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Kommun.Tools;

/// <summary>
/// The mock fee calculator (tools design §8.5): read-only, idempotent, closed-world tools over the tariff files. The
/// descriptions are Swedish, say what and when, and never list fee type ids (ids are data). Each method returns a
/// <see cref="CallToolResult"/>, so a business error is an <c>isError</c> result with a short Swedish text, while
/// <c>OutputSchemaType</c> keeps the advertised output schema.
/// </summary>
[McpServerToolType]
public sealed class FeeTools(TariffCatalog catalog)
{
    [McpServerTool(Name = "list_fee_types", Title = "Avgiftstyper i kommunens taxor", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FeeTypeList))]
    [Description("Listar avgiftstyperna i Umeå kommuns taxor med id, namn, enhet, tillval och från vilket datum taxan gäller. " +
                 "Använd när du behöver veta vilka avgifter som går att räkna ut, eller vilket id och vilka tillval en avgift har.")]
    public CallToolResult ListFeeTypes(
        [Description("Verksamhetsområde att begränsa listan till, till exempel plan-och-bygg. Utelämna för alla områden.")]
        string? area = null)
    {
        var entries = catalog.FeeTypes(string.IsNullOrWhiteSpace(area) ? null : area.Trim())
            .Select(x => new FeeTypeEntry(
                x.FeeType.Id, x.FeeType.Name, x.FeeType.Unit, x.Tariff.ValidFrom,
                [.. (x.FeeType.Options ?? []).Select(o => new FeeOptionEntry(o.Id, o.Name))],
                new SourceRef(x.Tariff.Source.Title, x.Tariff.Source.Url), x.Tariff.SampleData))
            .ToList();
        return ToolResults.Structured(new FeeTypeList(entries));
    }

    [McpServerTool(Name = "calculate_fee", Title = "Räkna ut en avgift enligt kommunens taxa", ReadOnly = true, Destructive = false,
        Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(FeeCalculation))]
    [Description("Räknar ut en avgift enligt Umeå kommuns taxa för en avgiftstyp, en mängd och valda tillval. Svaret har " +
                 "avgiftens delar, summan i hela kronor utan moms, taxans källa och giltighetsdatum. Använd när någon frågar " +
                 "vad en avgift kostar. Mängden anges i avgiftstypens enhet.")]
    public CallToolResult CalculateFee(
        [Description("Avgiftstypens id.")]
        string fee_type,
        [Description("Mängden i avgiftstypens enhet, till exempel antal kvadratmeter.")]
        decimal quantity,
        [Description("Id för de tillval som ska ingå. Utelämna om inga tillval ska ingå.")]
        string[]? options = null) =>
        catalog.Calculate(fee_type, quantity, options) switch
        {
            FeeCalculation calculation => ToolResults.Structured(calculation),
            FeeError error => ToolResults.Error(error.Message),
            _ => ToolResults.Error("Avgiften kunde inte räknas ut."),
        };
}
