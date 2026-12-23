using System.Text.Json;
using System.Text.RegularExpressions;

namespace Kalla.Answering.Agent;

/// <summary>
/// The addresses a tool's result lets the answer show (tools design §6.8, chat design §9.4). An address counts when all of this
/// holds:
/// <list type="bullet">
/// <item>it is the string value of a field named exactly <c>url</c>, at any depth, in the call's <b>structured</b> result; a
/// string that holds JSON is text and is not looked into;</item>
/// <item>it stands whole in the text the model read, so an address past the result's cut, or one the cleaning changed, does not
/// count;</item>
/// <item>it is an absolute <c>https</c> address with a host and without user info, of at most <see cref="MaxLength"/>
/// characters, all of them letters, digits or an address's own punctuation (no white space, control or invisible character).</item>
/// </list>
/// It is kept as written. The output filter compares it character for character and never decodes, folds or normalises either
/// side: whatever differs is another address.
/// </summary>
public static partial class ToolLinks
{
    /// <summary>The longest address kept, in characters.</summary>
    public const int MaxLength = 2048;

    /// <summary>The most addresses a run keeps; the first ones stay.</summary>
    public const int MaxPerRun = 200;

    private const string Scheme = "https://";

    /// <summary>What an address may hold besides letters and digits: RFC 3986's characters, without the square brackets.</summary>
    private const string Punctuation = "-._~:/?#@!$&'()*+,;=%";

    /// <summary>The addresses of one successful call, in the result's order, at most <see cref="MaxPerRun"/>.</summary>
    /// <param name="structured">The call's structured result (null: a text-only result, which gives none).</param>
    /// <param name="modelText">The result as the model reads it.</param>
    public static IReadOnlyList<string> In(JsonElement? structured, string modelText)
    {
        ArgumentNullException.ThrowIfNull(modelText);
        if (structured is not { } root)
        {
            return [];
        }

        var found = new List<string>();
        Collect(root, found, new Seen(modelText));
        return found;
    }

    private static void Collect(JsonElement element, List<string> found, Seen seen)
    {
        if (found.Count >= MaxPerRun)
        {
            return;
        }

        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var member in element.EnumerateObject())
                {
                    if (member.Value.ValueKind != JsonValueKind.String)
                    {
                        Collect(member.Value, found, seen);
                    }
                    else if (member.NameEquals("url") && Text(member.Value) is { } address && found.Count < MaxPerRun && IsLinkable(address) &&
                             !found.Contains(address, StringComparer.Ordinal) && seen.Holds(address))
                    {
                        found.Add(address);
                    }
                }

                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                {
                    Collect(item, found, seen);
                }

                break;
        }
    }

    /// <summary>The string, or null for one that is no valid text (an unpaired surrogate).</summary>
    private static string? Text(JsonElement value)
    {
        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Whether <paramref name="address"/> is of the form that may be shown (the last point of the class's rule).</summary>
    public static bool IsLinkable(string address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.Length > MaxLength || !address.StartsWith(Scheme, StringComparison.Ordinal))
        {
            return false;
        }

        // Unbalanced parentheses would let the text around the address become part of it in Markdown.
        var depth = 0;
        foreach (var c in address)
        {
            if (!char.IsLetterOrDigit(c) && !Punctuation.Contains(c, StringComparison.Ordinal))
            {
                return false;
            }

            depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            if (depth < 0)
            {
                return false;
            }
        }

        var authority = address.AsSpan(Scheme.Length);
        var end = authority.IndexOfAny('/', '?', '#');
        authority = end < 0 ? authority : authority[..end];
        return depth == 0 && !authority.IsEmpty && !authority.Contains('@') &&
               Uri.TryCreate(address, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps && uri.Host.Length > 0;
    }

    /// <summary>The model's text as it stands and, since a server may send its JSON as text, with JSON's escapes read (<c>\u0026</c>, <c>\/</c>).</summary>
    private sealed class Seen(string text)
    {
        private string? _unescaped;

        public bool Holds(string address) => text.Contains(address, StringComparison.Ordinal) ||
            (_unescaped ??= Escape().Replace(text, m => m.Value == "\\/" ? "/" : ((char)Convert.ToUInt16(m.Groups["hex"].Value, 16)).ToString()))
            .Contains(address, StringComparison.Ordinal);
    }

    [GeneratedRegex(@"\\(?:u(?<hex>[0-9A-Fa-f]{4})|/)", RegexOptions.CultureInvariant)]
    private static partial Regex Escape();
}
