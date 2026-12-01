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
    /// Whether an input schema takes free text (tools design §5.4, *Free text, fail closed*): whether any argument value it
    /// admits may be a string that is not closed (no <c>enum</c> or <c>const</c>, no <c>format</c> of <c>date</c>,
    /// <c>date-time</c>, <c>time</c> or <c>uuid</c>). The walk covers <c>properties</c>, <c>patternProperties</c>,
    /// <c>items</c>, <c>prefixItems</c>, <c>additionalProperties</c>, <c>anyOf</c>, <c>oneOf</c>, <c>allOf</c> and local
    /// <c>$ref</c>s (<c>#/$defs/…</c>, <c>#/definitions/…</c>). A schema that names no type, an object schema whose
    /// <c>additionalProperties</c> is absent or <c>true</c>, an array schema without <c>items</c>, any other <c>$ref</c>, a
    /// <c>$ref</c> cycle and a schema that is not an object or boolean take free text (fail closed).
    /// </summary>
    public static bool TakesFreeText(JsonElement inputSchema)
    {
        return inputSchema.ValueKind switch
        {
            JsonValueKind.Object => new FreeTextWalk(inputSchema).FreeText(inputSchema),
            JsonValueKind.False => false,
            _ => true,
        };
    }

    /// <summary>One walk of <see cref="TakesFreeText"/> over a root schema, which its local <c>$ref</c>s point into.</summary>
    private sealed class FreeTextWalk(JsonElement root)
    {
        /// <summary>The sub-schemas one walk visits at most; a schema beyond it is not resolved and takes free text.</summary>
        private const int MaxVisits = 10_000;

        private static readonly string[] Closed = ["date", "date-time", "time", "uuid"];
        private static readonly string[] LocalRefs = ["#/$defs/", "#/definitions/"];

        /// <summary>The <c>$ref</c>s being resolved on the current path; meeting one again is a cycle.</summary>
        private readonly HashSet<string> _resolving = new(StringComparer.Ordinal);
        private int _visits;

        public bool FreeText(JsonElement schema)
        {
            if (++_visits > MaxVisits)
            {
                return true;
            }

            switch (schema.ValueKind)
            {
                case JsonValueKind.False:
                    return false;
                case JsonValueKind.Object:
                    break;
                default:
                    return true;
            }

            var hasRef = schema.TryGetProperty("$ref", out var reference);
            if (hasRef && RefFreeText(reference))
            {
                return true;
            }

            if (Children(schema).Any(FreeText))
            {
                return true;
            }

            if (schema.TryGetProperty("enum", out _) || schema.TryGetProperty("const", out _))
            {
                return false;
            }

            if (!schema.TryGetProperty("type", out var type))
            {
                var combined = schema.TryGetProperty("anyOf", out _) || schema.TryGetProperty("oneOf", out _) || schema.TryGetProperty("allOf", out _);
                return !combined && !hasRef;
            }

            if (Allows(type, "object") && (!schema.TryGetProperty("additionalProperties", out var additional) || additional.ValueKind == JsonValueKind.True))
            {
                return true;
            }

            if (Allows(type, "array") && !schema.TryGetProperty("items", out _))
            {
                return true;
            }

            if (!Allows(type, "string"))
            {
                return false;
            }

            return !(schema.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.String &&
                     Closed.Any(f => format.ValueEquals(f)));
        }

        /// <summary>A <c>$ref</c>: a local one takes free text when its target does; any other, or a cycle, does.</summary>
        private bool RefFreeText(JsonElement reference)
        {
            if (reference.ValueKind != JsonValueKind.String || reference.GetString() is not { } pointer ||
                !LocalRefs.Any(p => pointer.StartsWith(p, StringComparison.Ordinal)) || !Resolve(pointer, out var target) ||
                !_resolving.Add(pointer))
            {
                return true;
            }

            try
            {
                return FreeText(target);
            }
            finally
            {
                _resolving.Remove(pointer);
            }
        }

        /// <summary>The element a <c>#/…</c> JSON pointer names in the root schema.</summary>
        private bool Resolve(string pointer, out JsonElement target)
        {
            target = root;
            foreach (var token in pointer[2..].Split('/'))
            {
                var name = token.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal);
                if (target.ValueKind == JsonValueKind.Object && target.TryGetProperty(name, out var member))
                {
                    target = member;
                }
                else if (target.ValueKind == JsonValueKind.Array && int.TryParse(name, System.Globalization.NumberStyles.None,
                             System.Globalization.CultureInfo.InvariantCulture, out var index) && index < target.GetArrayLength())
                {
                    target = target[index];
                }
                else
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Whether a <c>type</c> value allows the given type; one that is neither a string nor an array allows any.</summary>
        private static bool Allows(JsonElement type, string name) => type.ValueKind switch
        {
            JsonValueKind.String => type.ValueEquals(name),
            JsonValueKind.Array => type.EnumerateArray().Any(t => t.ValueKind == JsonValueKind.String && t.ValueEquals(name)),
            _ => true,
        };

        /// <summary>
        /// The sub-schemas of argument values: properties, pattern properties, items, prefix items, additional properties
        /// and the combinators' branches.
        /// </summary>
        private static IEnumerable<JsonElement> Children(JsonElement schema)
        {
            foreach (var map in new[] { "properties", "patternProperties" })
            {
                if (schema.TryGetProperty(map, out var members) && members.ValueKind == JsonValueKind.Object)
                {
                    foreach (var member in members.EnumerateObject())
                    {
                        yield return member.Value;
                    }
                }
            }

            foreach (var keyword in new[] { "items", "prefixItems", "anyOf", "oneOf", "allOf" })
            {
                if (!schema.TryGetProperty(keyword, out var value))
                {
                    continue;
                }

                if (value.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in value.EnumerateArray())
                    {
                        yield return item;
                    }
                }
                else if (keyword == "items")
                {
                    yield return value;
                }
            }

            if (schema.TryGetProperty("additionalProperties", out var additional) && additional.ValueKind == JsonValueKind.Object)
            {
                yield return additional;
            }
        }
    }

    private static bool NonPublic(string level) => Levels.Rank(level) is not 0;
}
