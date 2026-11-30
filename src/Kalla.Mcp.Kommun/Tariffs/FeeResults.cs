using System.ComponentModel;
using System.Text.Json.Serialization;

namespace Kalla.Mcp.Kommun.Tariffs;

/// <summary><c>calculate_fee</c>'s structured result (tools design §8.5).</summary>
public sealed record FeeCalculation(
    [property: JsonPropertyName("fee_type"), Description("Avgiftstypens id.")] string FeeType,
    [property: JsonPropertyName("name"), Description("Avgiftstypens namn.")] string Name,
    [property: JsonPropertyName("valid_from"), Description("Datum då taxan började gälla (ÅÅÅÅ-MM-DD).")] string ValidFrom,
    [property: JsonPropertyName("lines"), Description("Avgiftens delar.")] IReadOnlyList<FeeLine> Lines,
    [property: JsonPropertyName("total"), Description("Summa i hela kronor.")] decimal Total,
    [property: JsonPropertyName("currency"), Description("Valuta, alltid SEK.")] string Currency,
    [property: JsonPropertyName("vat_included"), Description("Om moms ingår i beloppen.")] bool VatIncluded,
    [property: JsonPropertyName("source"), Description("Taxan som beloppen kommer från.")] SourceRef Source,
    [property: JsonPropertyName("sample_data"), Description("Sant när beloppen är exempeldata och inte gäller.")] bool SampleData,
    [property: JsonPropertyName("disclaimer"), Description("Förbehåll som ska följa med svaret.")] string Disclaimer) : FeeOutcome;

public sealed record FeeLine(
    [property: JsonPropertyName("description"), Description("Vad beloppet avser.")] string Description,
    [property: JsonPropertyName("amount"), Description("Belopp i hela kronor.")] decimal Amount);

public sealed record SourceRef(
    [property: JsonPropertyName("title"), Description("Taxans namn.")] string Title,
    [property: JsonPropertyName("url"), Description("Taxans webbadress.")] string Url);

/// <summary><c>list_fee_types</c>'s structured result (tools design §8.5).</summary>
public sealed record FeeTypeList(
    [property: JsonPropertyName("fee_types"), Description("Avgiftstyperna.")] IReadOnlyList<FeeTypeEntry> FeeTypes);

public sealed record FeeTypeEntry(
    [property: JsonPropertyName("id"), Description("Avgiftstypens id.")] string Id,
    [property: JsonPropertyName("name"), Description("Avgiftstypens namn.")] string Name,
    [property: JsonPropertyName("unit"), Description("Enhet för mängden, till exempel m2.")] string Unit,
    [property: JsonPropertyName("valid_from"), Description("Datum då taxan började gälla (ÅÅÅÅ-MM-DD).")] string ValidFrom,
    [property: JsonPropertyName("options"), Description("Tillval som kan läggas till avgiften.")] IReadOnlyList<FeeOptionEntry> Options,
    [property: JsonPropertyName("source"), Description("Taxan som avgiftstypen kommer från.")] SourceRef Source,
    [property: JsonPropertyName("sample_data"), Description("Sant när taxan är exempeldata och inte gäller.")] bool SampleData);

public sealed record FeeOptionEntry(
    [property: JsonPropertyName("id"), Description("Tillvalets id.")] string Id,
    [property: JsonPropertyName("name"), Description("Tillvalets namn.")] string Name);
