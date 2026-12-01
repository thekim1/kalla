using System.Text.Json;
using ModelContextProtocol.Protocol;

namespace Kalla.Mcp.Example.Tools;

/// <summary>Tool results as the template's conventions (tools design §8.1, *Output* and *Errors*).</summary>
public static class ToolResults
{
    /// <summary>The most a <c>tools/call</c> result may weigh, serialised (§8.1: ≤ 64 KiB).</summary>
    public const int MaxResultBytes = 64 * 1024;

    /// <summary>A structured result and its text mirror (the same JSON, as the SDK's own mirror).</summary>
    public static CallToolResult Structured<T>(T value)
    {
        var element = JsonSerializer.SerializeToElement(value);
        return new CallToolResult
        {
            StructuredContent = element,
            Content = [new TextContentBlock { Text = element.GetRawText() }],
        };
    }

    /// <summary>A business error: <c>isError</c> with a short Swedish text, never a stack trace.</summary>
    public static CallToolResult Error(string text) => new()
    {
        IsError = true,
        Content = [new TextContentBlock { Text = text }],
    };
}
