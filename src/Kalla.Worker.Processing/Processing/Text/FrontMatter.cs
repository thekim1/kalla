namespace Kalla.Worker.Processing.Text;

/// <summary>
/// A Markdown file's front matter (admin design §19.2; <c>handbook/README.md</c>): the fields the pipeline maps, <c>kind</c>,
/// <c>policy</c>, <c>route</c> (the admin route a page file describes), <c>topics</c> and <c>also</c>. Never content: the parser drops it
/// from the text.
/// </summary>
public sealed record FrontMatter(string? Kind, string? Policy, string? Route, IReadOnlyList<string> Topics)
{
    /// <summary>
    /// The page's synonyms (admin design §19.2 rule 7), which the chunks' keyword text carries. Not a constructor parameter, so a parse
    /// output cached before it existed still reads (as none) instead of failing on a missing required parameter.
    /// </summary>
    public IReadOnlyList<string> Also { get; init; } = [];

    /// <summary>
    /// The front matter at the start of <paramref name="text"/> (LF line ends) and the text after it; null and the whole text when it has
    /// none. Front matter is a <c>---</c> line first, then <c>key: value</c> lines up to the next <c>---</c> line, in the handbook's one kind
    /// of YAML: a list as <c>[a, b]</c> on one line, a value with <c>: </c> or <c> #</c> in it in double quotes.
    /// </summary>
    public static (FrontMatter? FrontMatter, string Body) Split(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.StartsWith("---\n", StringComparison.Ordinal))
        {
            return (null, text);
        }

        var end = text.IndexOf("\n---\n", 3, StringComparison.Ordinal);
        var close = end < 0 && text.EndsWith("\n---", StringComparison.Ordinal) ? text.Length - 4 : end;
        if (close < 0)
        {
            return (null, text);
        }

        var fields = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in text[4..Math.Max(4, close)].Split('\n'))
        {
            var colon = line.IndexOf(':', StringComparison.Ordinal);
            if (colon <= 0 || char.IsWhiteSpace(line[0]))
            {
                continue;
            }

            fields[line[..colon].Trim()] = Unquote(line[(colon + 1)..].Trim());
        }

        var body = end < 0 ? string.Empty : text[(end + 5)..];
        return (new FrontMatter(Value(fields, "kind"), Value(fields, "policy"), Value(fields, "route"), List(fields.GetValueOrDefault("topics")))
        {
            Also = List(fields.GetValueOrDefault("also")),
        }, body);
    }

    private static string? Value(Dictionary<string, string> fields, string key) => fields.GetValueOrDefault(key) is { Length: > 0 } value ? value : null;

    private static IReadOnlyList<string> List(string? value) =>
        value is { Length: >= 2 } && value[0] == '[' && value[^1] == ']'
            ? [.. value[1..^1].Split(',').Select(v => Unquote(v.Trim())).Where(v => v.Length > 0)]
            : [];

    private static string Unquote(string value) => value.Length >= 2 && value[0] == '"' && value[^1] == '"' ? value[1..^1] : value;
}
