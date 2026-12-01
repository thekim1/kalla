using System.ComponentModel;
using System.Text.Json.Serialization;
using Kalla.Mcp.Example.Data;
using Kalla.Mcp.Hosting;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Example.Tools;

/// <summary>
/// The sample tool (tools design §8.1, *Tools*): read-only, idempotent, closed-world and structured. Its description is
/// Swedish and says what and when, every parameter has a description and a closed value set is an enum. Each method
/// returns a <see cref="CallToolResult"/>, so a business error is an <c>isError</c> result with a short Swedish text, while
/// <c>OutputSchemaType</c> keeps the advertised output schema. Replace it with the server's own tools.
/// </summary>
[McpServerToolType]
public sealed class ExampleTools
{
    [McpServerTool(Name = "get_opening_hours", Title = "Öppettider för en kommunal verksamhet", ReadOnly = true,
        Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true, OutputSchemaType = typeof(OpeningHours))]
    [Description("Visar öppettiderna för en kommunal verksamhet, med uppgifternas källa och från vilket datum de gäller. " +
                 "Använd när någon frågar när verksamheten har öppet.")]
    public static CallToolResult GetOpeningHours(
        [Description("Verksamheten vars öppettider ska visas.")]
        Place place) =>
        Enum.IsDefined(place) ? ToolResults.Structured(SampleData.For(place)) : ToolResults.Error("Okänd verksamhet.");
}

/// <summary>A closed value set: an enum, so the input schema lists the values.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Place>))]
public enum Place
{
    [JsonStringEnumMemberName("kontaktcenter")]
    Kontaktcenter,

    [JsonStringEnumMemberName("stadsbiblioteket")]
    Stadsbiblioteket,
}

/// <summary><c>get_opening_hours</c>'s structured result. Each result names its data source and validity date (§8.1, *Output*).</summary>
public sealed record OpeningHours(
    [property: JsonPropertyName("place"), Description("Verksamhetens id.")] Place Place,
    [property: JsonPropertyName("name"), Description("Verksamhetens namn.")] string Name,
    [property: JsonPropertyName("hours"), Description("Öppettiderna, en rad per grupp av dagar.")] IReadOnlyList<OpeningLine> Hours,
    [property: JsonPropertyName("valid_from"), Description("Datum då öppettiderna började gälla (ÅÅÅÅ-MM-DD).")] string ValidFrom,
    [property: JsonPropertyName("source"), Description("Var uppgifterna kommer från.")] SourceRef Source,
    [property: JsonPropertyName("sample_data"), Description("Sant när uppgifterna är exempeldata och inte gäller.")] bool SampleData);

public sealed record OpeningLine(
    [property: JsonPropertyName("days"), Description("Dagarna raden gäller.")] string Days,
    [property: JsonPropertyName("opens"), Description("Öppnar (TT:MM).")] string Opens,
    [property: JsonPropertyName("closes"), Description("Stänger (TT:MM).")] string Closes);

public sealed record SourceRef(
    [property: JsonPropertyName("title"), Description("Källans namn.")] string Title,
    [property: JsonPropertyName("url"), Description("Källans webbadress.")] string Url);
