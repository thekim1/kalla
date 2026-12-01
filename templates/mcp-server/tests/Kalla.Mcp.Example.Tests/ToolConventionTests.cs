using System.ComponentModel;
using System.Reflection;
using Kalla.Mcp.Example.Tools;
using Kalla.Mcp.Testing;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Example.Tests;

/// <summary>
/// Tools design §8.1 *Tools*: every tool is <c>ReadOnly = true</c> (P2), not destructive, idempotent, closed-world and
/// structured. The check reads the attributes, so a new tool without them fails here before any hub sees it.
/// </summary>
public sealed class ToolConventionTests
{
    [Fact]
    public void Every_tool_of_the_server_is_read_only_idempotent_closed_world_and_structured()
    {
        var types = typeof(ExampleTools).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null).ToList();

        Assert.NotEmpty(types);
        Assert.All(types, t => Assert.Empty(ToolConventions.Violations(t)));
        Assert.NotEqual(0, types.Sum(t => ToolConventions.Tools(t).Count()));
    }

    [Fact]
    public void A_tool_without_ReadOnly_true_fails_the_check()
    {
        var violations = ToolConventions.Violations(typeof(WritingTools));

        Assert.Contains(violations, v => v.Contains("write_something", StringComparison.Ordinal) && v.Contains("ReadOnly", StringComparison.Ordinal));
        Assert.Contains(violations, v => v.Contains("unmarked", StringComparison.Ordinal) && v.Contains("ReadOnly", StringComparison.Ordinal));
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
