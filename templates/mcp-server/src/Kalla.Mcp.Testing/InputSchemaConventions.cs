using System.Globalization;
using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Kalla.Mcp.Testing;

/// <summary>
/// Tools design §8.1, *Input schemas*: every object schema <c>"additionalProperties": false</c> (or a closed sub-schema),
/// array items not nullable, optional parameters omitted rather than <c>null</c>: no <c>null</c> in a <c>type</c> or an
/// <c>enum</c>, no <c>{"type": "null"}</c> branch and no <c>"default": null</c>. §5.4 counts an open object as free text,
/// so a tool that breaks the row would make every assistant linking it a trifecta leg.
/// </summary>
public static class InputSchemaConventions
{
    private static readonly string[] SchemaMembers = ["items", "additionalProperties", "not", "contains", "if", "then", "else"];
    private static readonly string[] SchemaArrays = ["items", "prefixItems", "anyOf", "oneOf", "allOf"];
    private static readonly string[] SchemaMaps = ["properties", "patternProperties", "$defs", "definitions"];

    /// <summary>Each place in <paramref name="tool"/>'s input schema that breaks the row, with its JSON path.</summary>
    public static IReadOnlyList<string> Violations(Tool tool)
    {
        var violations = new List<string>();
        Visit(tool.InputSchema, tool.Name, violations);
        return violations;
    }

    private static void Visit(JsonElement schema, string path, List<string> violations)
    {
        if (schema.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        if (schema.TryGetProperty("type", out var type)
            && (IsNullName(type) || (type.ValueKind == JsonValueKind.Array && type.EnumerateArray().Any(IsNullName))))
        {
            violations.Add($"{path}: null in type");
        }

        if (schema.TryGetProperty("enum", out var values) && values.ValueKind == JsonValueKind.Array
            && values.EnumerateArray().Any(v => v.ValueKind == JsonValueKind.Null))
        {
            violations.Add($"{path}: null in enum");
        }

        if (schema.TryGetProperty("default", out var defaultValue) && defaultValue.ValueKind == JsonValueKind.Null)
        {
            violations.Add($"{path}: default null (omit the parameter instead)");
        }

        if (IsObject(schema)
            && !(schema.TryGetProperty("additionalProperties", out var additional)
                 && (additional.ValueKind == JsonValueKind.False || additional.ValueKind == JsonValueKind.Object)))
        {
            violations.Add($"{path}: an object without \"additionalProperties\": false");
        }

        foreach (var keyword in SchemaMembers)
        {
            if (schema.TryGetProperty(keyword, out var sub) && sub.ValueKind == JsonValueKind.Object)
            {
                Visit(sub, $"{path}.{keyword}", violations);
            }
        }

        foreach (var keyword in SchemaArrays)
        {
            if (schema.TryGetProperty(keyword, out var array) && array.ValueKind == JsonValueKind.Array)
            {
                var i = 0;
                foreach (var item in array.EnumerateArray())
                {
                    Visit(item, $"{path}.{keyword}[{i.ToString(CultureInfo.InvariantCulture)}]", violations);
                    i++;
                }
            }
        }

        foreach (var keyword in SchemaMaps)
        {
            if (schema.TryGetProperty(keyword, out var map) && map.ValueKind == JsonValueKind.Object)
            {
                foreach (var member in map.EnumerateObject())
                {
                    Visit(member.Value, $"{path}.{keyword}.{member.Name}", violations);
                }
            }
        }
    }

    private static bool IsNullName(JsonElement value) => value.ValueKind == JsonValueKind.String && value.ValueEquals("null");

    private static bool IsObject(JsonElement schema) =>
        (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
        || (schema.TryGetProperty("type", out var type)
            && ((type.ValueKind == JsonValueKind.String && type.ValueEquals("object"))
                || (type.ValueKind == JsonValueKind.Array && type.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.String && t.ValueEquals("object")))));
}
