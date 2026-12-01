using System.ComponentModel;
using System.Reflection;
using System.Text.Json;
using Kalla.Mcp.Hosting;
using Kalla.Mcp.Kommun.Tools;
using Kalla.Mcp.Testing;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Kommun.Tests;

/// <summary>
/// Tools design §8.1 *Tools*: every tool is <c>ReadOnly = true</c> (P2), not destructive, idempotent, closed-world and
/// structured. The check reads the attributes, so a new tool without them fails here before any hub sees it.
/// </summary>
public sealed class ToolConventionTests
{
    [Fact]
    public void Every_tool_of_the_server_is_read_only_idempotent_closed_world_and_structured()
    {
        var types = typeof(FeeTools).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null).ToList();

        Assert.NotEmpty(types);
        Assert.All(types, t => Assert.Empty(ToolConventions.Violations(t)));
        Assert.Equal(2, types.Sum(t => ToolConventions.Tools(t).Count()));
    }

    [Fact]
    public void A_tool_without_ReadOnly_true_fails_the_check()
    {
        var violations = ToolConventions.Violations(typeof(WritingTools));

        Assert.Contains(violations, v => v.Contains("write_something", StringComparison.Ordinal) && v.Contains("ReadOnly", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("unmarked", StringComparison.Ordinal) && v.Contains("ReadOnly", StringComparison.Ordinal));
    }

    /// <summary>What the SDK derives from <c>(string fee_type, string? area = null, string[]? options = null)</c> and a nested object.</summary>
    private const string OpenSchema = """
        {"type":"object","properties":{
          "fee_type":{"type":"string"},
          "area":{"type":["string","null"],"default":null},
          "options":{"type":["array","null"],"items":{"type":["string","null"]},"default":null},
          "place":{"type":["string","null"],"enum":["a","b",null]},
          "filter":{"anyOf":[{"type":"object","properties":{"from":{"type":"string"}}},{"type":"null"}]}},
         "required":["fee_type"]}
        """;

    [Fact]
    public void The_input_schema_check_catches_open_objects_nullable_items_and_null_defaults()
    {
        using var schema = JsonDocument.Parse(OpenSchema);
        var violations = InputSchemaConventions.Violations(new() { Name = "open", InputSchema = schema.RootElement.Clone() });

        Assert.Contains("open: an object without \"additionalProperties\": false", violations);
        Assert.Contains("open.properties.area: null in type", violations);
        Assert.Contains("open.properties.area: default null (omit the parameter instead)", violations);
        Assert.Contains("open.properties.options.items: null in type", violations);
        Assert.Contains("open.properties.place: null in enum", violations);
        Assert.Contains("open.properties.filter.anyOf[0]: an object without \"additionalProperties\": false", violations);
        Assert.Contains("open.properties.filter.anyOf[1]: null in type", violations);
    }

    [Fact]
    public void Hosting_closes_what_the_sdk_derives_and_closing_twice_changes_nothing()
    {
        using var schema = JsonDocument.Parse(OpenSchema);

        var closed = InputSchemas.Close(schema.RootElement);

        Assert.Empty(InputSchemaConventions.Violations(new() { Name = "closed", InputSchema = closed }));
        Assert.Equal(["fee_type"], closed.GetProperty("required").EnumerateArray().Select(r => r.GetString()));
        Assert.Equal("array", closed.GetProperty("properties").GetProperty("options").GetProperty("type").GetString());
        Assert.Equal("string", closed.GetProperty("properties").GetProperty("options").GetProperty("items").GetProperty("type").GetString());
        Assert.Single(closed.GetProperty("properties").GetProperty("filter").GetProperty("anyOf").EnumerateArray());
        Assert.True(JsonElement.DeepEquals(closed, InputSchemas.Close(closed)));
    }

    [McpServerToolType]
    private sealed class WritingTools
    {
        [McpServerTool(Name = "write_something", ReadOnly = false, Destructive = false, Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
        [Description("Skriver något.")]
        public static string Write() => "";

        [McpServerTool(Name = "unmarked", Idempotent = true, OpenWorld = false, UseStructuredContent = true)]
        [Description("Saknar ReadOnly.")]
        public static string Unmarked() => "";
    }
}
