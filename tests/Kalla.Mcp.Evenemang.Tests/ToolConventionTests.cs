using System.Reflection;
using Kalla.Mcp.Evenemang.Tools;
using Kalla.Mcp.Testing;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Evenemang.Tests;

/// <summary>Tools design §8.1 *Tools*: read-only, not destructive, idempotent, closed-world and structured.</summary>
public sealed class ToolConventionTests
{
    [Fact]
    public void The_servers_one_tool_is_read_only_idempotent_closed_world_and_structured()
    {
        var type = typeof(EventTools).Assembly.GetTypes().Where(t => t.GetCustomAttribute<McpServerToolTypeAttribute>() is not null).ShouldHaveSingleItem();

        ToolConventions.Violations(type).ShouldBeEmpty();
        ToolConventions.Tools(type).ShouldHaveSingleItem().Attribute.Name.ShouldBe(EvenemangFactory.Tool);
    }
}
