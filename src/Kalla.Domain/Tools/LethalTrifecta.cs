using System.Text.Json;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;

namespace Kalla.Domain.Tools;

/// <summary>
/// A collection of an assistant's composition: its level and whether any of its sources may hold third-party text
/// (<c>Sources.ContainsThirdPartyText</c>, true by default).
/// </summary>
public sealed record TrifectaCollectionEntry(Guid Id, string Name, string Classification, bool ContainsThirdPartyText = true);

/// <summary>
/// A tool of an assistant's composition (every tool linked directly and every tool of the served version of every linked
/// skill, tools design §5.4): its server's result level and <c>ContainsThirdPartyText</c>, its risk level, its
/// <c>OpenWorldHint</c> (null = absent) and its input schema.
/// </summary>
public sealed record TrifectaToolEntry(
    Guid Id, string Name, string ResultClassification, bool ServerContainsThirdPartyText, string RiskLevel, bool? OpenWorldHint, JsonElement InputSchema);

/// <summary>What <see cref="LethalTrifecta.Evaluate"/> considers (tools design §5.4).</summary>
public sealed record TrifectaComposition(string AssistantLevel, IReadOnlyList<TrifectaCollectionEntry> Collections, IReadOnlyList<TrifectaToolEntry> Tools);

/// <summary>
/// The three legs and what made each true; <see cref="Refused"/> when all three are. <see cref="Collections"/> and
/// <see cref="Tools"/> list every collection and tool that contributed to a leg, for the refusal's message.
/// </summary>
public sealed record TrifectaResult(
    bool NonPublicData, bool ThirdPartyText, bool ExfiltrationChannel, IReadOnlyList<Guid> Collections, IReadOnlyList<Guid> Tools)
{
    /// <summary>The refusal's code.</summary>
    public const string Code = "lethal_trifecta";

    public bool Refused => NonPublicData && ThirdPartyText && ExfiltrationChannel;
}

/// <summary>
/// The lethal-trifecta check (tools design §5.4; a hard refusal, no override in P2): non-public data, third-party text and
/// an exfiltration channel together. Pure; the admin runs it on publish, restore, serve and tool approval or grant changes.
/// </summary>
public static class LethalTrifecta
{
    /// <summary>
    /// (a) assistant level ≥ <c>internal</c>, or a collection or tool result level ≥ <c>internal</c>; (b) a collection or a
    /// tool's server with <c>ContainsThirdPartyText</c>, or a tool with <c>OpenWorldHint ≠ false</c>; (c) a <c>write</c>
    /// tool, or a tool with <c>OpenWorldHint ≠ false</c> that takes a free-text or URL string argument. A level that is not
    /// a level counts as non-public (fail closed).
    /// </summary>
    public static TrifectaResult Evaluate(TrifectaComposition composition)
    {
        ArgumentNullException.ThrowIfNull(composition);
        var nonPublicCollections = composition.Collections.Where(c => NonPublic(c.Classification)).ToList();
        var nonPublicTools = composition.Tools.Where(t => NonPublic(t.ResultClassification)).ToList();
        var thirdPartyCollections = composition.Collections.Where(c => c.ContainsThirdPartyText).ToList();
        var thirdPartyTools = composition.Tools.Where(t => t.ServerContainsThirdPartyText || t.OpenWorldHint != false).ToList();
        var exfiltrationTools = composition.Tools
            .Where(t => t.RiskLevel != ToolRiskLevels.Read || (t.OpenWorldHint != false && TakesFreeText(t.InputSchema))).ToList();

        var nonPublic = NonPublic(composition.AssistantLevel) || nonPublicCollections.Count > 0 || nonPublicTools.Count > 0;
        var thirdParty = thirdPartyCollections.Count > 0 || thirdPartyTools.Count > 0;
        var exfiltration = exfiltrationTools.Count > 0;
        var collections = nonPublicCollections.Concat(thirdPartyCollections).Select(c => c.Id).ToHashSet();
        var tools = nonPublicTools.Concat(thirdPartyTools).Concat(exfiltrationTools).Select(t => t.Id).ToHashSet();
        return new TrifectaResult(nonPublic, thirdParty, exfiltration,
            [.. composition.Collections.Select(c => c.Id).Where(collections.Contains).Distinct()],
            [.. composition.Tools.Select(t => t.Id).Where(tools.Contains).Distinct()]);
    }

    /// <summary>
    /// Whether an input schema declares a string argument that is free text or a URL: a property (at any depth, through
    /// <c>properties</c>, <c>items</c>, <c>additionalProperties</c>, <c>anyOf</c>, <c>oneOf</c>, <c>allOf</c>) whose type
    /// allows a string, or that names no type, and has no <c>enum</c> or <c>const</c> and no <c>format</c> of
    /// <c>date</c>, <c>date-time</c>, <c>time</c> or <c>uuid</c>. A schema that is not an object takes free text (fail closed).
    /// </summary>
    public static bool TakesFreeText(JsonElement inputSchema)
    {
        return inputSchema.ValueKind switch
        {
            JsonValueKind.Object => Children(inputSchema).Any(FreeText),
            JsonValueKind.False => false,
            _ => true,
        };
    }

    private static readonly string[] Closed = ["date", "date-time", "time", "uuid"];

    private static bool FreeText(JsonElement schema)
    {
        switch (schema.ValueKind)
        {
            case JsonValueKind.True:
                return true;
            case JsonValueKind.Object:
                break;
            default:
                return false;
        }

        if (Children(schema).Any(FreeText))
        {
            return true;
        }

        if (schema.TryGetProperty("enum", out _) || schema.TryGetProperty("const", out _))
        {
            return false;
        }

        var hasType = schema.TryGetProperty("type", out var type);
        var combined = schema.TryGetProperty("anyOf", out _) || schema.TryGetProperty("oneOf", out _) || schema.TryGetProperty("allOf", out _);
        var allowsString = hasType
            ? type.ValueKind switch
            {
                JsonValueKind.String => type.ValueEquals("string"),
                JsonValueKind.Array => type.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.String && t.ValueEquals("string")),
                _ => true,
            }
            : !combined && !schema.TryGetProperty("properties", out _) && !schema.TryGetProperty("items", out _);
        if (!allowsString)
        {
            return false;
        }

        return !(schema.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String &&
                 Closed.Any(f => format.ValueEquals(f)));
    }

    /// <summary>The sub-schemas of argument values: properties, items, additional properties and the combinators' branches.</summary>
    private static IEnumerable<JsonElement> Children(JsonElement schema)
    {
        if (schema.TryGetProperty("properties", out var properties) && properties.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in properties.EnumerateObject())
            {
                yield return property.Value;
            }
        }

        if (schema.TryGetProperty("items", out var items))
        {
            if (items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    yield return item;
                }
            }
            else
            {
                yield return items;
            }
        }

        if (schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind == JsonValueKind.Object)
        {
            yield return additional;
        }

        foreach (var combinator in new[] { "anyOf", "oneOf", "allOf" })
        {
            if (schema.TryGetProperty(combinator, out var branches) && branches.ValueKind == JsonValueKind.Array)
            {
                foreach (var branch in branches.EnumerateArray())
                {
                    yield return branch;
                }
            }
        }
    }

    private static bool NonPublic(string level) => Levels.Rank(level) is not 0;
}
