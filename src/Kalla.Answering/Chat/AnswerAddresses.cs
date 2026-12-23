using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using Kalla.Answering.Agent;

namespace Kalla.Answering.Chat;

/// <summary>
/// Which addresses an answer may show (chat design §9.4), decided in one place and by default against: a word is a run without
/// white space, and an <b>address candidate</b> in it is anything a client could make a link of: <c>://</c> with any scheme,
/// <c>www.</c>, and <c>@host.tld</c>. A candidate stays only when the word, as far as the client's link would reach, is
/// <list type="bullet">
/// <item>exactly the address of one of the answer's documents, or one a tool of this run returned (<see cref="ToolLinks"/>), or</item>
/// <item>an <c>http</c>, <c>https</c> or <c>www.</c> address whose authority is an allowed host and at most a port, or</item>
/// <item>an e-mail address at an allowed host.</item>
/// </list>
/// Every other one is broken with a backslash before the character that makes it an address (<c>https\://</c>, <c>www\.</c>,
/// <c>a\@b</c>): Markdown shows it as plain text wherever it stands, so nothing here depends on what surrounds it.
/// </summary>
internal sealed partial class AnswerAddresses(IEnumerable<string> allowedHosts, char escape = '\\')
{
    /// <summary>What a client leaves out of a bare link when it ends the word.</summary>
    private const string Trailing = "?!.,:;*_'\"~)";

    /// <summary>What can stand against an address without being meant as a part of it; a space then separates the two.</summary>
    private const string Closing = "|\"“”„’‘»«…;)]}>`[{–—";

    private static readonly SearchValues<char> TrailingValues = SearchValues.Create(Trailing);

    /// <summary>What a link's target never holds: a client could end the target there.</summary>
    private static readonly SearchValues<char> NoTarget = SearchValues.Create("|`[]<>\"'{}◁▷\\");

    private readonly HashSet<string> _hosts = allowedHosts.Select(h => h.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> _exact = new(StringComparer.Ordinal);
    private readonly SortedSet<int> _lengths = [];
    private int _tools;

    /// <summary>White space for every client (a no-break space is not), and the transducer's line break.</summary>
    public static bool IsSpace(char c) => c is ' ' or '\t' or '\r' or '\n' or AnswerTransducer.LineBreak;

    public static bool IsTrailing(char c) => Trailing.Contains(c, StringComparison.Ordinal);

    public void AllowHost(string host) => _hosts.Add(host.ToLowerInvariant());

    /// <summary>Allows exactly the address of a document the answer can cite.</summary>
    public void AllowDocument(string address)
    {
        if (ToolLinks.IsLinkable(address) || (address.StartsWith("http://", StringComparison.Ordinal) && ToolLinks.IsLinkable("https" + address[4..])))
        {
            Allow(address);
        }
    }

    /// <summary>Allows exactly a tool's address, at most <see cref="ToolLinks.MaxPerRun"/> in all: the first ones stay.</summary>
    public void AllowTool(string address)
    {
        if (_tools < ToolLinks.MaxPerRun && ToolLinks.IsLinkable(address) && Allow(address))
        {
            _tools++;
        }
    }

    private bool Allow(string address) => _exact.Add(address) && (_lengths.Add(address.Length) || true);

    /// <summary>
    /// The word <paramref name="word"/> from <paramref name="from"/> on, as it may be shown; the characters before are already shown and
    /// count as its beginning. <paramref name="joined"/>: something other than white space follows directly.
    /// </summary>
    /// <param name="word">The word, without white space.</param>
    /// <param name="from">Where the part to show begins.</param>
    /// <param name="joined">A link or a citation follows the word directly.</param>
    /// <param name="broken">How many candidates were broken.</param>
    public string Show(string word, int from, bool joined, out int broken) => Show(word, from, joined, exact: true, out broken);

    private string Show(string word, int from, bool joined, bool exact, out int broken)
    {
        broken = 0;
        var output = new StringBuilder(word.Length + 8).Append(word, 0, from);
        var start = 0;
        for (var i = from; i < word.Length;)
        {
            if (!IsCandidate(word, i, start))
            {
                output.Append(word[i++]);
                continue;
            }

            // One candidate that may not stay takes the rest of the word with it: they were written as one address.
            if (broken == 0 && Reach(word, i, start, joined, exact, out var separate) is { } end)
            {
                output.Append(word, i, end - i);
                i = end;
                if (separate)
                {
                    output.Append(' ');
                    start = end;
                }

                continue;
            }

            Break(output, escape, c => output.Append(c));
            output.Append(word[i++]);
            broken++;
        }

        return output.ToString(from, output.Length - from);
    }

    /// <summary>
    /// Appends <paramref name="escape"/> to <paramref name="shown"/>: a space, or a backslash unless an odd number of them already
    /// escapes what follows.
    /// </summary>
    public static void Break(StringBuilder shown, char escape, Action<char> append)
    {
        if (escape != '\\')
        {
            append(escape);
            return;
        }

        var slashes = 0;
        while (slashes < shown.Length && shown[^(slashes + 1)] == '\\')
        {
            slashes++;
        }

        if (slashes % 2 == 0)
        {
            append('\\');
        }
    }

    /// <summary>Whether <paramref name="text"/> may be shown as it stands: no candidate in it is broken or set apart.</summary>
    public bool IsClean(string text) => text.Split([' ', '\t', '\r', '\n', AnswerTransducer.LineBreak]).All(w => Show(w, 0, false, out _) == w);

    /// <summary>
    /// The Markdown link <c>[text](target)</c> as it may be shown, or null when only its text may. The text is ordinary letters, digits
    /// and punctuation, so it reads the same for every client, and holds no address that may not be shown itself. The target is an
    /// address of a configured host; or exactly a document's or a tool's, and then the text names no other address than the one the
    /// link leads to: the reader trusts what they see, and such a page is anyone's.
    /// </summary>
    public string? Link(string text, string target, out bool exact)
    {
        exact = false;
        if (HostLink(target) is { } allowed)
        {
            return IsOrdinary(text) && IsClean(text) ? $"[{text}]({allowed})" : null;
        }

        exact = _exact.Contains(target);
        return exact && (text == target || (IsOrdinary(text) && !NamesAnotherAddress(text, target))) && !(IsCuttable(target) && target.Contains('(', StringComparison.Ordinal))
            ? $"[{text}]({target})" : null;
    }

    /// <summary><paramref name="target"/> as a link's target when it is an address of a configured host and nothing else, or null.</summary>
    private string? HostLink(string target)
    {
        if (!Web().IsMatch(target) || target.AsSpan().IndexOfAny(NoTarget) >= 0 || Show(target, 0, joined: false, exact: false, out _) != target)
        {
            return null;
        }

        if (target.IndexOfAny(['/', '?', '#'], target.IndexOf("://", StringComparison.Ordinal) + 3) >= 0)
        {
            return target;
        }

        // A bare host gets its slash, so whatever is written after the link can never become a part of the host.
        return char.IsLetterOrDigit(target[^1]) ? target + "/" : null;
    }

    /// <summary>
    /// Whether a client could end a bare link inside <paramref name="address"/>: emphasis that closes in it, an entity, a nested
    /// parenthesis, or a last character the client leaves out. It is then shown as text, unless it is a link's target.
    /// </summary>
    private static bool IsCuttable(string address) => (address[^1] != ')' && IsTrailing(address[^1])) || Cut().IsMatch(address);

    /// <summary>
    /// Whether a link's text is ordinary: composed letters, digits, spaces and plain punctuation. A combining mark only follows a letter
    /// of a script that writes with them; nothing invisible, no look-alike punctuation, no code, mathematics or markup but emphasis.
    /// </summary>
    private static bool IsOrdinary(string text) => Ordinary().IsMatch(text) && text.IsNormalized(NormalizationForm.FormC) && !Entity().IsMatch(text);

    /// <summary>Whether the character at <paramref name="at"/> is the one that makes an address of what stands around it.</summary>
    private static bool IsCandidate(string word, int at, int start) => word[at] switch
    {
        ':' => string.CompareOrdinal(word, at, "://", 0, 3) == 0,
        '.' => at - 3 >= start && string.Compare(word, at - 3, "www", 0, 3, StringComparison.OrdinalIgnoreCase) == 0,
        '@' => Domain(word, at + 1) is var end && end > at + 1 && word.AsSpan(at + 1, end - at - 1).Contains('.'),
        _ => false,
    };

    /// <summary>Where the characters of a host or a domain that begins at <paramref name="at"/> end.</summary>
    private static int Domain(string word, int at)
    {
        while (at < word.Length && (char.IsLetterOrDigit(word[at]) || word[at] is '.' or '-' or '_'))
        {
            at++;
        }

        return at;
    }

    /// <summary>Where the allowed address with its candidate character at <paramref name="at"/> ends, or null when it may not stay.</summary>
    private int? Reach(string word, int at, int start, bool joined, bool exact, out bool separate)
    {
        separate = false;
        if (word[at] == '@')
        {
            var domain = Domain(word, at + 1);
            var end = domain;
            while (word[end - 1] == '.')
            {
                end--;
            }

            // A client could begin a link of its own at a "www." in the domain, so there is none; and after "<" it could read an
            // address in angle brackets.
            var host = word[(at + 1)..end];
            return IsAllowed(host) && ProperHost().IsMatch(host) && word.LastIndexOf('<', at) < 0 && !host.Contains("www.", StringComparison.OrdinalIgnoreCase) && (domain == word.Length || IsTrailing(word[domain]) || IsClosing(word, domain)) ? end : null;
        }

        if (word[at] == '.')
        {
            // Only "www." in small letters is an address of its own for every client; in capitals some take it for a path.
            return string.CompareOrdinal(word, at - 3, "www", 0, 3) == 0 ? HostEnd(word, at - 3, joined, out separate) : null;
        }

        var scheme = at - 5 >= start && string.Compare(word, at - 5, "https", 0, 5, StringComparison.OrdinalIgnoreCase) == 0 ? 5
            : at - 4 >= start && string.Compare(word, at - 4, "http", 0, 4, StringComparison.OrdinalIgnoreCase) == 0 ? 4 : 0;
        if (scheme == 0)
        {
            return null;
        }

        return HostEnd(word, at + 3, joined, out separate) ?? (exact && Exact(word, at - scheme) is { } whole ? Ends(word, whole, joined, out separate) : null);
    }

    /// <summary>The end of an allowed host's address whose host begins at <paramref name="from"/>, or null when it may not stay.</summary>
    private int? HostEnd(string word, int from, bool joined, out bool separate)
    {
        separate = false;
        var hostEnd = from;
        while (hostEnd < word.Length && (char.IsLetterOrDigit(word[hostEnd]) || word[hostEnd] is '.' or '-'))
        {
            hostEnd++;
        }

        while (hostEnd > from && word[hostEnd - 1] == '.')
        {
            hostEnd--;
        }

        if (!IsAllowed(word[from..hostEnd]))
        {
            return null;
        }

        var port = hostEnd;
        if (port < word.Length && word[port] == ':')
        {
            port++;
            while (port < word.Length && char.IsAsciiDigit(word[port]))
            {
                port++;
            }

            port = port - hostEnd is > 1 and <= 6 ? port : hostEnd;
        }

        return port < word.Length && word[port] is '/' or '?' or '#' ? Path(word, port, joined, out separate) : Ends(word, port, joined, out separate);
    }

    /// <summary>The end of the longest exactly allowed address that begins at <paramref name="from"/> and that the word may end after.</summary>
    private int? Exact(string word, int from)
    {
        foreach (var length in _lengths.Reverse())
        {
            if (from + length <= word.Length && word.Substring(from, length) is var address && _exact.Contains(address) && !IsCuttable(address) &&
                Ends(word, from + length, false, out _) is not null)
            {
                return from + length;
            }
        }

        return null;
    }

    /// <summary>
    /// Whether an address that is whole at <paramref name="end"/> may stay with what follows: nothing, what the client leaves out, or
    /// something that closes the address, from which a space then separates it. Null: what follows would become a part of it.
    /// </summary>
    private static int? Ends(string word, int end, bool joined, out bool separate)
    {
        var after = end;
        while (after < word.Length && IsTrailing(word[after]))
        {
            after++;
        }

        separate = after < word.Length || joined;
        return after == word.Length || (IsClosing(word, after) && !Continues(word, after)) ? after : null;
    }

    /// <summary>The end of an allowed host's address from its path on. Whatever the path holds, the host stands; it ends at what closes it.</summary>
    private static int? Path(string word, int from, bool joined, out bool separate)
    {
        separate = joined;
        var open = 0;
        for (var i = from; i < word.Length; i++)
        {
            var c = word[i];
            if (c == '\\' || char.IsControl(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format || IsCandidate(word, i, from))
            {
                return null;
            }

            open += c == '[' ? 1 : 0;
            if (c is '[' or '`' or ')' or ';' or '{' or '}' or '–' or '—' || !IsClosing(word, i) || (c == ']' && open-- > 0))
            {
                continue;
            }

            if (word.AsSpan(i).IndexOfAnyExcept(TrailingValues) < 0)
            {
                break;
            }

            separate = true;
            return Continues(word, i) ? null : i;
        }

        return word.Length;
    }

    /// <summary>Whether more of an address follows in the same cell: then the word was written as one.</summary>
    private static bool Continues(string word, int from)
    {
        for (var i = from; i < word.Length && word[i] != '|'; i++)
        {
            if (word[i] is '\\' or '@' || IsCandidate(word, i, from))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsClosing(string word, int at) =>
        Closing.Contains(word[at], StringComparison.Ordinal) || (char.IsWhiteSpace(word[at]) && !char.IsControl(word[at])) ||
        word[at] == '<' || string.CompareOrdinal(word, at, "&lt;", 0, 4) == 0;

    /// <summary>
    /// Whether <paramref name="host"/> is a configured one. One that a <c>*.</c> stands for is a proper name in ASCII: some clients end an
    /// address at any other letter, and would then link what stands before it.
    /// </summary>
    private bool IsAllowed(string host)
    {
        var lower = host.ToLowerInvariant();
        return _hosts.Contains(lower) || (ProperHost().IsMatch(lower) &&
            _hosts.Any(a => a.StartsWith("*.", StringComparison.Ordinal) && (lower.EndsWith(a[1..], StringComparison.Ordinal) || lower == a[2..])));
    }

    /// <summary>Whether <paramref name="text"/> names an address or a host that is not <paramref name="url"/>'s.</summary>
    private static bool NamesAnotherAddress(string text, string url)
    {
        // As a reader sees it: compatibility forms folded, emphasis marks gone.
        var shown = Decoration().Replace(text.Normalize(NormalizationForm.FormKC), "");
        if (shown.Contains("://", StringComparison.Ordinal))
        {
            return true;
        }

        var target = Bare(new Uri(url).Host);
        return HostName().Matches(shown).Any(m => Bare(m.Value) != target &&
            (m.Groups["top"].Length == 0 || IsTopDomain(m.Groups["top"].Value) || m.Value.StartsWith("www.", StringComparison.OrdinalIgnoreCase)));

        static string Bare(string host)
        {
            var lower = host.ToLowerInvariant();
            return lower.StartsWith("www.", StringComparison.Ordinal) ? lower[4..] : lower;
        }
    }

    /// <summary>
    /// Whether a name that ends with <paramref name="last"/> reads as a host: the common top domains and every one of two letters, but not
    /// the file endings and Swedish abbreviations of two letters (<c>Node.js</c>, <c>t.ex</c>).
    /// </summary>
    private static bool IsTopDomain(string last) => last.Length == 2 ? !NoTopDomain.Contains(last) : TopDomains.Contains(last) || last.Any(c => c > '\u024F');

    private static readonly HashSet<string> TopDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "com", "org", "net", "info", "gov", "edu", "int", "mil", "biz", "app", "dev", "online", "site", "shop", "store", "xyz", "link", "page", "club", "top", "live", "cloud", "tech",
        "name", "pro", "mobi", "aero", "museum", "support", "email", "help", "login", "website", "web",
    };

    private static readonly HashSet<string> NoTopDomain = new(StringComparer.OrdinalIgnoreCase)
    {
        "js", "ts", "cs", "py", "md", "sh", "rb", "gz", "ps", "rs", "db", "ex", "fl",
    };

    [GeneratedRegex(@"^https?://", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Web();

    [GeneratedRegex(@"^[a-z0-9](?:[a-z0-9-]*[a-z0-9])?(?:\.[a-z0-9](?:[a-z0-9-]*[a-z0-9])?)*\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProperHost();

    [GeneratedRegex(@"[*_~]", RegexOptions.CultureInvariant)]
    private static partial Regex Decoration();

    [GeneratedRegex(@"[*~]|_(?![A-Za-z0-9])|&\w+;|\([^)]*\(", RegexOptions.CultureInvariant)]
    private static partial Regex Cut();

    [GeneratedRegex(@"&#?\w+;", RegexOptions.CultureInvariant)]
    private static partial Regex Entity();

    [GeneratedRegex(@"^(?:[\p{Lu}\p{Ll}\p{Lt}]|(?![\u115F\u1160\u3164\uFFA0\u17B4\u17B5])\p{Lo}|(?<=[\p{Lo}\p{Mn}\p{Mc}])(?![\u034F\uFE00-\uFE0F])[\p{Mn}\p{Mc}]|[0-9 \n\u00A0\u202F.,:;!?'""’‘“”„«»()/&%+=#@§°€£*_–—…-])+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Ordinary();

    /// <summary>A name with a dot in it (<c>umea.se</c>, <c>www.umea.se/x</c>) or an IPv4 address.</summary>
    [GeneratedRegex(@"[\p{L}\p{N}-]+(?:[.\u3002\uFF61][\p{L}\p{N}-]+)*[.\u3002\uFF61](?<top>\p{L}[\p{L}\p{N}]+)(?![\p{L}\p{N}])|\d+(?:\.\d+){3}", RegexOptions.CultureInvariant)]
    private static partial Regex HostName();
}
