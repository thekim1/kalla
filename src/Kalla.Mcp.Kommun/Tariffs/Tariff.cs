using System.Text.Json.Serialization;

namespace Kalla.Mcp.Kommun.Tariffs;

/// <summary>One tariff file (<c>Data/tariffs/*.json</c>, schema <c>Contracts/tariff.schema.json</c>, tools design §8.5).</summary>
public sealed record Tariff(
    [property: JsonPropertyName("schema")] string Schema,
    [property: JsonPropertyName("area")] string Area,
    [property: JsonPropertyName("valid_from")] string ValidFrom,
    [property: JsonPropertyName("sample_data")] bool SampleData,
    [property: JsonPropertyName("source")] TariffSource Source,
    [property: JsonPropertyName("fee_types")] IReadOnlyList<FeeType> FeeTypes);

public sealed record TariffSource(
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("url")] string Url);

public sealed record FeeType(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("unit")] string Unit,
    [property: JsonPropertyName("min_quantity")] decimal MinQuantity,
    [property: JsonPropertyName("max_quantity")] decimal MaxQuantity,
    [property: JsonPropertyName("brackets")] IReadOnlyList<FeeBracket> Brackets,
    [property: JsonPropertyName("options")] IReadOnlyList<FeeOption>? Options);

/// <summary>A half-open bracket <c>[From, To)</c> with its fixed amount in whole kronor.</summary>
public sealed record FeeBracket(
    [property: JsonPropertyName("from")] decimal From,
    [property: JsonPropertyName("to")] decimal To,
    [property: JsonPropertyName("amount")] decimal Amount);

public sealed record FeeOption(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("amount")] decimal Amount);
