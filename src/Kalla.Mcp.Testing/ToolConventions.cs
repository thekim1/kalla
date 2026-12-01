using System.ComponentModel;
using System.Reflection;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Testing;

/// <summary>
/// Tools design §8.1 *Tools*: every tool is <c>ReadOnly = true</c> (P2), not destructive, idempotent, closed-world and
/// structured, with a description. The check reads the attributes, so a new tool without them fails before any hub sees it.
/// </summary>
public static class ToolConventions
{
    public static IEnumerable<(MethodInfo Method, McpServerToolAttribute Attribute)> Tools(Type type) =>
        type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static)
            .Select(m => (Method: m, Attribute: m.GetCustomAttribute<McpServerToolAttribute>()))
            .Where(x => x.Attribute is not null)
            .Select(x => (x.Method, x.Attribute!));

    public static IReadOnlyList<string> Violations(Type type)
    {
        var violations = new List<string>();
        foreach (var (method, tool) in Tools(type))
        {
            var name = tool.Name ?? method.Name;
            if (!tool.ReadOnly)
            {
                violations.Add($"{name}: ReadOnly is not true");
            }

            if (tool.Destructive)
            {
                violations.Add($"{name}: Destructive is true");
            }

            if (!tool.Idempotent)
            {
                violations.Add($"{name}: Idempotent is not true");
            }

            if (tool.OpenWorld)
            {
                violations.Add($"{name}: OpenWorld is true");
            }

            if (!tool.UseStructuredContent)
            {
                violations.Add($"{name}: UseStructuredContent is not true");
            }

            if (method.GetCustomAttribute<DescriptionAttribute>() is null)
            {
                violations.Add($"{name}: no description");
            }
        }

        return violations;
    }
}
