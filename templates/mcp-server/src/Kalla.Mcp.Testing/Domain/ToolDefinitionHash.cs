using System.Security.Cryptography;
using System.Text.Json;
using Kalla.Domain.Json;

namespace Kalla.Domain.Tools;

/// <summary>How an observed definition compares with what is pinned (tools design §4.4).</summary>
public enum DefinitionMatch
{
    /// <summary>The pinned definition: nothing to do.</summary>
    Pinned,

    /// <summary>A definition its owner pre-registered: the leader repins it (<c>tool.repin</c>).</summary>
    PreRegistered,

    /// <summary>Anything else: unexpected drift, the tool is disabled (event 5012).</summary>
    Changed,
}

/// <summary>
/// The definition hash (tools design §4.4): SHA-256 of the canonical JSON (RFC 8785, <see cref="CanonicalJson"/>) of the
/// object <c>{name, title, description, inputSchema, outputSchema, annotations}</c> of a <c>tools/list</c> entry, absent
/// members omitted. <c>icons</c>, <c>_meta</c> and every other member are left out of the hash; any change of the six,
/// formatting included, counts as a change (fail closed).
/// </summary>
public static class ToolDefinitionHash
{
    /// <summary>The members of a definition that the hash covers, in the order the canonical form sorts them.</summary>
    public static IReadOnlyList<string> Members { get; } = ["annotations", "description", "inputSchema", "name", "outputSchema", "title"];

    /// <summary>The canonical text's bytes of <paramref name="tool"/>, a <c>tools/list</c> entry (a JSON object).</summary>
    public static byte[] Canonical(JsonElement tool)
    {
        if (tool.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("A tool definition is a JSON object.");
        }

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream))
        {
            writer.WriteStartObject();
            foreach (var member in tool.EnumerateObject())
            {
                if (Members.Contains(member.Name, StringComparer.Ordinal))
                {
                    member.WriteTo(writer);
                }
            }

            writer.WriteEndObject();
        }

        using var subset = JsonDocument.Parse(stream.ToArray());
        return CanonicalJson.Serialize(subset.RootElement);
    }

    /// <summary><c>DefinitionHash</c>: the SHA-256 (32 bytes) of <see cref="Canonical"/>.</summary>
    public static byte[] Compute(JsonElement tool) => SHA256.HashData(Canonical(tool));

    /// <summary>
    /// The observed hash against the pinned one and the pre-registered ones (tools design §4.4): equal to the pinned →
    /// <see cref="DefinitionMatch.Pinned"/>; to a pre-registered one → <see cref="DefinitionMatch.PreRegistered"/>; else
    /// <see cref="DefinitionMatch.Changed"/>.
    /// </summary>
    public static DefinitionMatch Compare(ReadOnlySpan<byte> observed, ReadOnlySpan<byte> pinned, IEnumerable<byte[]> preRegistered)
    {
        ArgumentNullException.ThrowIfNull(preRegistered);
        if (observed.Length == 0)
        {
            return DefinitionMatch.Changed;
        }

        if (observed.SequenceEqual(pinned))
        {
            return DefinitionMatch.Pinned;
        }

        foreach (var hash in preRegistered)
        {
            if (observed.SequenceEqual(hash))
            {
                return DefinitionMatch.PreRegistered;
            }
        }

        return DefinitionMatch.Changed;
    }
}
