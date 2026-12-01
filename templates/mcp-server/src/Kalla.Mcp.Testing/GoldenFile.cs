using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Kalla.Domain.Tools;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;

namespace Kalla.Mcp.Testing;

/// <summary>
/// The golden file (tools design §8.1, §4.4): <c>{"tools": [...]}</c>, the server's <c>tools/list</c> with each entry cut
/// to the members <see cref="ToolDefinitionHash"/> covers. It is compared as the hub compares definitions: entry by entry,
/// in order, on <see cref="ToolDefinitionHash.Canonical"/> (RFC 8785), so member order and whitespace don't count and
/// every other difference does.
/// </summary>
public static class GoldenFile
{
    private static readonly JsonSerializerOptions PrettyOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The golden form of <paramref name="tools"/> as the server lists them.</summary>
    public static JsonElement From(IEnumerable<Tool> tools) =>
        From(tools.Select(t => JsonSerializer.SerializeToElement(t, McpJsonUtilities.DefaultOptions)));

    /// <summary>The golden form of <c>tools/list</c> entries: each cut to the hashed members, in the entry's own order.</summary>
    public static JsonElement From(IEnumerable<JsonElement> tools)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            writer.WriteStartArray("tools");
            foreach (var tool in tools)
            {
                writer.WriteStartObject();
                foreach (var member in tool.EnumerateObject())
                {
                    if (ToolDefinitionHash.Members.Contains(member.Name, StringComparer.Ordinal) && member.Value.ValueKind != JsonValueKind.Null)
                    {
                        member.WriteTo(writer);
                    }
                }

                writer.WriteEndObject();
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        using var document = JsonDocument.Parse(stream.ToArray());
        return document.RootElement.Clone();
    }

    /// <summary>The differences between the golden file and the server's list, by tool; empty when they agree.</summary>
    public static IReadOnlyList<string> Differences(JsonElement golden, JsonElement actual)
    {
        var expected = golden.GetProperty("tools").EnumerateArray().ToList();
        var listed = actual.GetProperty("tools").EnumerateArray().ToList();
        var differences = new List<string>();
        for (var i = 0; i < Math.Max(expected.Count, listed.Count); i++)
        {
            var name = (i < listed.Count ? listed[i] : expected[i]).TryGetProperty("name", out var n) ? n.GetString() : "#" + i.ToString(CultureInfo.InvariantCulture);
            if (i >= expected.Count)
            {
                differences.Add($"{name}: listed, not in the golden file");
            }
            else if (i >= listed.Count)
            {
                differences.Add($"{name}: in the golden file, not listed");
            }
            else if (!ToolDefinitionHash.Canonical(expected[i]).AsSpan().SequenceEqual(ToolDefinitionHash.Canonical(listed[i])))
            {
                differences.Add($"{name}: the definition differs");
            }
        }

        return differences;
    }

    /// <summary>The golden form as the file is written: indented, non-ASCII letters as they are.</summary>
    public static string Pretty(JsonElement value) => JsonSerializer.Serialize(value, PrettyOptions) + "\n";
}
