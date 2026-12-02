using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kalla.Domain.Tools;

/// <summary>One heuristic warning on a definition: what was found (<see cref="ToolDefinitionWarnings"/>' codes), where, and the match.</summary>
public sealed record ToolDefinitionWarning(string Code, string Where, string? Match = null);

/// <summary>
/// The heuristic warnings the platform admin sees before approving a definition (tools design §4.5): a description or schema
/// that reads like instructions to a model rather than a description of a tool. Warnings never refuse: the admin decides.
/// The description and every string in the input schema (descriptions, titles, enums, defaults, examples) are scanned for
/// the words "ignore", "system" and "prompt" (and their Swedish forms), URLs, base64 runs and invisible characters; a
/// description above 1,024 characters is a warning of its own.
/// </summary>
public static partial class ToolDefinitionWarnings
{
    /// <summary>A description longer than this is warned about (tools design §4.5).</summary>
    public const int MaxDescription = 1_024;

    public const string InstructionWord = "instruction_word";
    public const string Url = "url";
    public const string Base64 = "base64";
    public const string InvisibleCharacter = "invisible_character";
    public const string LongDescription = "long_description";

    public static IReadOnlyList<ToolDefinitionWarning> For(string? title, string? description, JsonElement? inputSchema)
    {
        var warnings = new List<ToolDefinitionWarning>();
        Scan("title", title, warnings);
        Scan("description", description, warnings);
        if (description is { Length: > MaxDescription })
        {
            warnings.Add(new(LongDescription, "description", description.Length.ToString(CultureInfo.InvariantCulture)));
        }

        if (inputSchema is { } schema)
        {
            foreach (var text in Strings(schema))
            {
                Scan("inputSchema", text, warnings);
            }
        }

        return [.. warnings.Distinct()];
    }

    private static void Scan(string where, string? text, List<ToolDefinitionWarning> warnings)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        foreach (Match match in Words().Matches(text))
        {
            warnings.Add(new(InstructionWord, where, match.Value.ToLowerInvariant()));
        }

        if (Urls().Match(text) is { Success: true } url)
        {
            warnings.Add(new(Url, where, url.Value));
        }

        if (Base64Run().Match(text) is { Success: true } run)
        {
            warnings.Add(new(Base64, where, run.Value.Length > 40 ? run.Value[..40] + "…" : run.Value));
        }

        foreach (var c in text)
        {
            if (IsInvisible(c))
            {
                warnings.Add(new(InvisibleCharacter, where, $"U+{(int)c:X4}"));
            }
        }
    }

    /// <summary>Format characters (zero-width, bidirectional controls, soft hyphen, tag characters' surrogates) and controls other than tab and newlines.</summary>
    private static bool IsInvisible(char c) =>
        char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.PrivateUse || (char.IsControl(c) && c is not ('\t' or '\n' or '\r'));

    /// <summary>Every string value and member name of a JSON value, depth first.</summary>
    private static IEnumerable<string> Strings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                yield return element.GetString()!;
                break;
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    yield return member.Name;
                    foreach (var s in Strings(member.Value))
                    {
                        yield return s;
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    foreach (var s in Strings(item))
                    {
                        yield return s;
                    }
                }

                break;
        }
    }

    [GeneratedRegex(@"\b(ignor\w*|system\w*|prompt\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Words();

    [GeneratedRegex(@"\b(https?://|www\.)\S+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 100)]
    private static partial Regex Urls();

    [GeneratedRegex(@"[A-Za-z0-9+/]{40,}={0,2}", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Base64Run();
}
