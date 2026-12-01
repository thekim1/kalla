using System.Text.Json;
using System.Text.Json.Nodes;

namespace Kalla.Mcp.Hosting;

/// <summary>
/// Tools design §8.1, *Input schemas*: every object schema <c>"additionalProperties": false</c>, array items not
/// nullable, optional parameters omitted rather than <c>null</c>. The SDK derives a schema from the method's parameters,
/// where <c>string? area = null</c> reads as <c>"type": ["string", "null"], "default": null</c> and an object stays
/// open; <see cref="Close"/> turns that into what the row asks, for every tool of the server
/// (<see cref="KallaMcpServer.AddKallaMcpServer"/>), so §5.4's free-text walk sees closed objects. The server's convention
/// test checks the advertised result.
/// </summary>
public static class InputSchemas
{
    /// <summary>The sub-schema keywords whose values are one schema each.</summary>
    private static readonly string[] SchemaMembers = ["items", "additionalProperties", "not", "contains", "if", "then", "else"];

    /// <summary>The keywords whose values are arrays of schemas.</summary>
    private static readonly string[] SchemaArrays = ["items", "prefixItems", "anyOf", "oneOf", "allOf"];

    /// <summary>The keywords whose values map names to schemas.</summary>
    private static readonly string[] SchemaMaps = ["properties", "patternProperties", "$defs", "definitions"];

    /// <summary>
    /// The schema with every object closed, <c>null</c> taken out of each <c>type</c> and <c>enum</c>, a
    /// <c>{"type": "null"}</c> branch out of <c>anyOf</c> and <c>oneOf</c>, and each <c>"default": null</c> removed.
    /// Applying it twice changes nothing.
    /// </summary>
    public static JsonElement Close(JsonElement schema)
    {
        var node = JsonNode.Parse(schema.GetRawText());
        Visit(node);
        return JsonSerializer.SerializeToElement(node);
    }

    private static void Visit(JsonNode? node)
    {
        if (node is not JsonObject schema)
        {
            return;
        }

        if (schema["type"] is JsonArray types)
        {
            RemoveNulls(types, t => t is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() == "null");
            if (types.Count == 1)
            {
                schema["type"] = types[0]!.DeepClone();
            }
        }

        if (schema["enum"] is JsonArray values)
        {
            RemoveNulls(values, v => v is null || v.GetValueKind() == JsonValueKind.Null);
        }

        if (schema.TryGetPropertyValue("default", out var defaultValue) && (defaultValue is null || defaultValue.GetValueKind() == JsonValueKind.Null))
        {
            schema.Remove("default");
        }

        foreach (var keyword in new[] { "anyOf", "oneOf" })
        {
            if (schema[keyword] is JsonArray branches)
            {
                RemoveNulls(branches, b => b is JsonObject o && o.Count == 1 && o["type"] is JsonValue t
                                            && t.GetValueKind() == JsonValueKind.String && t.GetValue<string>() == "null");
            }
        }

        if (IsObject(schema) && schema["additionalProperties"] is not JsonObject)
        {
            schema["additionalProperties"] = false;
        }

        foreach (var keyword in SchemaMembers)
        {
            Visit(schema[keyword] as JsonObject);
        }

        foreach (var keyword in SchemaArrays)
        {
            if (schema[keyword] is JsonArray array)
            {
                foreach (var item in array)
                {
                    Visit(item);
                }
            }
        }

        foreach (var keyword in SchemaMaps)
        {
            if (schema[keyword] is JsonObject map)
            {
                foreach (var (_, value) in map)
                {
                    Visit(value);
                }
            }
        }
    }

    /// <summary>An object schema: <c>"type": "object"</c> (alone or among others), or one with <c>properties</c>.</summary>
    public static bool IsObject(JsonObject schema) =>
        schema["properties"] is JsonObject
        || schema["type"] switch
        {
            JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>() == "object",
            JsonArray a => a.Any(t => t is JsonValue v && v.GetValueKind() == JsonValueKind.String && v.GetValue<string>() == "object"),
            _ => false,
        };

    private static void RemoveNulls(JsonArray array, Func<JsonNode?, bool> isNull)
    {
        for (var i = array.Count - 1; i >= 0; i--)
        {
            if (isNull(array[i]))
            {
                array.RemoveAt(i);
            }
        }
    }
}
