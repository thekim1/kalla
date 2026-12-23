using System.Text.Encodings.Web;
using System.Text.Json;
using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Hosting;
using ModelContextProtocol.Protocol;

namespace Kalla.Mcp.Evenemang.Tools;

/// <summary>
/// A search result as a tool result: structured, with the same JSON as text. Not <see cref="ToolResults.Structured{T}"/>,
/// which writes å, ä and ö as six characters each; the text is what the model reads and what the hub cuts at 16,000.
/// </summary>
public static class EventResults
{
    /// <summary>The most characters of the text as written; under the hub's cut, so that the JSON arrives whole.</summary>
    public const int MaxTextLength = 12_000;

    private static readonly JsonSerializerOptions TextOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>
    /// The result with as many of its events, from the first, as fit both <see cref="MaxTextLength"/> and the server's limit
    /// for a whole response, where text in other alphabets weighs up to six bytes a character, twice.
    /// </summary>
    public static CallToolResult Fit(EventSearchResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        for (var shown = result.Events.Count; ; shown--)
        {
            var part = shown == result.Events.Count
                ? result
                : result with { Events = [.. result.Events.Take(shown)], Shown = shown, More = true };
            var text = JsonSerializer.Serialize(part, TextOptions);
            var call = new CallToolResult
            {
                StructuredContent = JsonSerializer.SerializeToElement(part),
                Content = [new TextContentBlock { Text = text }],
            };
            if (shown == 0 || (text.Length <= MaxTextLength && JsonSerializer.SerializeToUtf8Bytes(call).Length <= ToolResults.MaxResultBytes))
            {
                return call;
            }
        }
    }
}
