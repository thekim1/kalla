using System.Text;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using Kalla.Domain.Tools;
using Kalla.Tools.Results;

namespace Kalla.Tools.Execution;

/// <summary>What the model sees of an MCP result, and what was left out.</summary>
/// <param name="ModelText">The wrapped <c>&lt;tool_result&gt;</c>.</param>
/// <param name="Structured">The structured content when it fits 32 KB, else null.</param>
/// <param name="Truncated">The text was cut, or structured content dropped for its size.</param>
/// <param name="NeutralisedTags">Reserved tags neutralised in the text (event 5014).</param>
/// <param name="DroppedBlocks">Blocks replaced by a placeholder (images, audio, binary resources, links, unknown kinds).</param>
public sealed record CallResult(string ModelText, JsonElement? Structured, bool Truncated, int NeutralisedTags, int DroppedBlocks);

/// <summary>
/// The hub's content-block mapping of tools design §4.8: text blocks joined by blank lines; structured content as compact
/// JSON only when there is no text block (and kept for the caller up to 32 KB); images, audio and binary resources replaced
/// by a placeholder; text resources labelled with their URI; resource links as text, never fetched. The text then goes
/// through the shared <see cref="ResultNormaliser"/> (NFC, controls, tag neutralisation, the cut to
/// <c>Tools:MaxResultChars</c>, an error's text to 2,000 characters, and the wrapper with its <c>trust</c>:
/// <c>untrusted</c> when the server's <c>ContainsThirdPartyText</c> is true, otherwise <c>municipal</c>).
/// </summary>
public static class CallResultNormaliser
{
    public const int MaxStructuredBytes = 32 * 1024;
    public const int MaxErrorChars = 2_000;
    public const string ImageOmitted = "[bild utelämnad]";
    public const string AudioOmitted = "[ljud utelämnat]";
    public const string BinaryResourceOmitted = "[binär resurs utelämnad]";
    public const string ContentOmitted = "[innehåll utelämnat]";

    public static CallResult Normalise(CallToolResult result, string modelName, ToolServerEntry server, int maxChars)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(server);
        var parts = new List<string>();
        var dropped = 0;
        var hasText = false;
        foreach (var block in result.Content ?? [])
        {
            switch (block)
            {
                case TextContentBlock text:
                    hasText = true;
                    parts.Add(text.Text ?? "");
                    break;
                case ImageContentBlock:
                    dropped++;
                    parts.Add(ImageOmitted);
                    break;
                case AudioContentBlock:
                    dropped++;
                    parts.Add(AudioOmitted);
                    break;
                case EmbeddedResourceBlock { Resource: TextResourceContents resource }:
                    parts.Add($"[resurs {OneLine(resource.Uri)}]\n{resource.Text}");
                    break;
                case EmbeddedResourceBlock:
                    dropped++;
                    parts.Add(BinaryResourceOmitted);
                    break;
                case ResourceLinkBlock link:
                    dropped++;
                    parts.Add($"[länk: {OneLine(link.Name)} {OneLine(link.Uri)}]");
                    break;
                default:
                    dropped++;
                    parts.Add(ContentOmitted);
                    break;
            }
        }

        var truncated = false;
        JsonElement? structured = null;
        if (result.StructuredContent is { ValueKind: not JsonValueKind.Undefined and not JsonValueKind.Null } content)
        {
            var compact = JsonSerializer.Serialize(content);
            if (Encoding.UTF8.GetByteCount(compact) <= MaxStructuredBytes)
            {
                structured = content.Clone();
            }
            else
            {
                truncated = true;
            }

            if (!hasText)
            {
                parts.Add(compact);
            }
        }

        var limit = result.IsError == true ? Math.Min(MaxErrorChars, maxChars) : maxChars;
        var normalised = ResultNormaliser.Normalise(string.Join("\n\n", parts), modelName,
            server.ContainsThirdPartyText ? ToolResultTrust.Untrusted : ToolResultTrust.Municipal, server.Slug, limit);
        return new CallResult(normalised.Text, structured, truncated || normalised.Truncated, normalised.NeutralisedTags, dropped);
    }

    /// <summary>A label value on one line: controls and line breaks become spaces (the shared normaliser cleans the rest).</summary>
    private static string OneLine(string? value)
    {
        var builder = new StringBuilder(value ?? "");
        for (var i = 0; i < builder.Length; i++)
        {
            if (char.IsControl(builder[i]))
            {
                builder[i] = ' ';
            }
        }

        return builder.ToString();
    }
}
