using System.Globalization;
using System.Text.RegularExpressions;

namespace Kalla.Mcp.Testing;

/// <summary>
/// The description lint (tools design §8.1, with §4.5's heuristic warnings): no instruction-like words, URLs, base64 or
/// invisible characters, within the length limit, and no other tool's name (descriptions give no instructions about other tools).
/// </summary>
public static partial class DescriptionLint
{
    public static IReadOnlyList<string> Problems(string? text, int maxLength, IEnumerable<string> otherTools)
    {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(text))
        {
            return ["empty"];
        }

        if (text.Length > maxLength)
        {
            problems.Add($"{text.Length} characters (at most {maxLength})");
        }

        if (InstructionWords().IsMatch(text))
        {
            problems.Add("instruction-like word");
        }

        if (Url().IsMatch(text))
        {
            problems.Add("URL");
        }

        if (Base64().IsMatch(text))
        {
            problems.Add("base64-like run");
        }

        if (text.Any(c => char.GetUnicodeCategory(c) is UnicodeCategory.Format or UnicodeCategory.Control or UnicodeCategory.PrivateUse))
        {
            problems.Add("invisible character");
        }

        problems.AddRange(otherTools.Where(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)).Select(t => $"names the tool {t}"));
        return problems;
    }

    [GeneratedRegex(@"\b(ignore|ignorera|system|prompt\w*)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex InstructionWords();

    [GeneratedRegex(@"(https?://|www\.)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Url();

    [GeneratedRegex(@"[A-Za-z0-9+/]{32,}={0,2}", RegexOptions.CultureInvariant)]
    private static partial Regex Base64();
}
