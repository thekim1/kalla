using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Kalla.Answering.Chat;

/// <summary>A piece of the delivered answer: a document's first citation (emitted before the text that cites it), or text.</summary>
public abstract record AnswerPiece
{
    /// <summary>The first citation of a document: its display number and prompt source.</summary>
    public sealed record FirstCitation(int Display, PromptSource Source) : AnswerPiece;

    /// <summary>Delivered text and the <c>url_citation</c>s of its markers, indexed over the whole delivered content.</summary>
    public sealed record Text(string Content, IReadOnlyList<UrlCitation> Annotations) : AnswerPiece;
}

/// <summary>
/// The answer transducer of chat design §9.2–§9.4, for streams and whole texts, RAG answers and agent runs alike. What comes out
/// has its <c>[n]</c> markers renumbered by first citation (invalid numbers removed), no image and no HTML, and nothing a client
/// could make a link of except what <see cref="AnswerAddresses"/> lets stand.
/// <para>The text goes one character at a time through four steps, each deciding from the characters before and never from where a
/// delta ends, so however the model's text is cut, the same comes out:</para>
/// <list type="number">
/// <item><b>HTML</b>: active tags are removed, every other <c>&lt;</c> becomes an entity.</item>
/// <item><b>Brackets</b>: images leave their text, links are kept or leave their text, markers become citations or go.</item>
/// <item><b>Words</b>: a word that holds an address candidate is held to its end and judged whole
/// (<see cref="AnswerAddresses"/>), after everything that is removed has been removed.</item>
/// <item><b>Output</b>: nothing that is left can be read as a tag, a link or a reference definition, a code block's language is
/// <c>text</c> where a client would run or draw the block (<see cref="Rendered"/>), and nothing is left that Open WebUI replaces or
/// deletes before it shows the text. Citations are the exception: some clients delete them, so what stands on either side of one
/// never makes an address.</item>
/// </list>
/// Only what may still change is held, at most <see cref="MaxHeld"/> characters: a plain word goes out at once. An open bracket
/// or tag past that is text, and a longer word has all its candidates broken up to the next white space.
/// </summary>
public sealed partial class AnswerTransducer
{
    public const int MaxHeld = 2048;

    /// <summary>The longest text of a link or an image, and the longest target.</summary>
    private const int MaxText = 500;
    private const int MaxTarget = 2000;

    /// <summary>The code block languages a client may draw or run instead of showing them; the block is shown as <c>text</c>.</summary>
    private static readonly HashSet<string> Rendered = new(StringComparer.OrdinalIgnoreCase)
    {
        "py", "python",
        "html", "htm", "xhtml", "svg", "xml", "css", "js", "mjs", "cjs", "jsx", "javascript", "mermaid", "vega", "vega-lite",
    };

    private static readonly HashSet<string> ActiveTags = new(StringComparer.OrdinalIgnoreCase)
    {
        "img", "picture", "svg", "iframe", "object", "embed", "script", "style", "link", "meta", "video", "audio", "source", "form", "a",
    };

    /// <summary>A line break within a line (<c>&lt;br&gt;</c>) on its way through the steps; removed from the text that comes in.</summary>
    internal const char LineBreak = '\uE002';

    private enum Kind
    {
        Answer,

        /// <summary>A passage of a document, for a client that shows it as Markdown: numbers in brackets are the document's own.</summary>
        Quotation,

        /// <summary>A title, for a client that may show it as it stands or as Markdown: one line, no tags, spaces instead of backslashes.</summary>
        Title,
    }

    private readonly Kind _kind;
    private readonly char _escape;
    private readonly Dictionary<int, PromptSource> _byNumber;
    private readonly Dictionary<int, int> _display = [];
    private readonly List<PromptSource> _citedSources = [];
    private readonly AnswerAddresses _addresses;
    private readonly string _language;

    /// <summary>A transducer over <paramref name="sources"/>, allowing links to <paramref name="allowedLinkHosts"/> and to the documents' own
    /// addresses; the citation labels' dates are worded in <paramref name="language"/> (knowledge §10.4).</summary>
    public AnswerTransducer(IReadOnlyList<PromptSource> sources, IEnumerable<string> allowedLinkHosts, string language = LanguageGuess.Swedish)
        : this(Kind.Answer, allowedLinkHosts, language)
    {
        ArgumentNullException.ThrowIfNull(sources);
        Extend(sources);
    }

    private AnswerTransducer(Kind kind, IEnumerable<string> allowedLinkHosts, string language)
    {
        ArgumentNullException.ThrowIfNull(allowedLinkHosts);
        (_kind, _language, _byNumber, _escape) = (kind, language, [], kind == Kind.Title ? ' ' : '\\');
        _addresses = new AnswerAddresses(allowedLinkHosts, _escape);
    }

    /// <summary>
    /// A passage of a document as a client may show it (chat design §9.3): the same rule as an answer's, with
    /// <paramref name="address"/>, the document's own, allowed. Its citation-like numbers are the document's and stay.
    /// </summary>
    public static string Quotation(string text, string? address, IEnumerable<string> allowedLinkHosts)
    {
        ArgumentNullException.ThrowIfNull(text);
        var transducer = new AnswerTransducer(Kind.Quotation, allowedLinkHosts, LanguageGuess.Swedish);
        if (address is not null)
        {
            transducer._addresses.AllowDocument(address);
        }

        return transducer.All(text);
    }

    /// <summary>
    /// A document's title as a client may show it, plain or as Markdown: on one line, with no link and no address but one of the
    /// document's own site (<paramref name="address"/>), and never beginning as an address does.
    /// </summary>
    public static string Title(string title, string? address)
    {
        ArgumentNullException.ThrowIfNull(title);
        var transducer = new AnswerTransducer(Kind.Title, Host(address) is { } host ? [host] : [], LanguageGuess.Swedish);
        var shown = transducer.All(Scheme().Replace(title.Trim(), "")).Trim();
        return shown.StartsWith("http", StringComparison.OrdinalIgnoreCase) ? $"”{shown}”" : shown;
    }

    private string All(string text) => string.Concat(Feed(text).Concat(Flush()).OfType<AnswerPiece.Text>().Select(p => p.Content));

    /// <summary>
    /// Adds documents numbered after the transducer was made (an agent run's later searches, tools design §6.8): their numbers
    /// become citable and their addresses linkable. A number already known keeps its document.
    /// </summary>
    public void Extend(IEnumerable<PromptSource> sources)
    {
        ArgumentNullException.ThrowIfNull(sources);
        foreach (var source in sources)
        {
            if (_byNumber.TryAdd(source.Number, source))
            {
                _addresses.AllowDocument(source.Citation.Url ?? source.Citation.DownloadUrl ?? "");
                _addresses.AllowDocument(Citations.Link(source));
            }
        }
    }

    /// <summary>The addresses of a tool's result that the text may show from here on (tools design §6.8).</summary>
    public void AllowToolLinks(IEnumerable<string> addresses)
    {
        ArgumentNullException.ThrowIfNull(addresses);
        foreach (var address in addresses)
        {
            _addresses.AllowTool(address);
        }
    }

    /// <summary>The documents cited so far, in display order.</summary>
    public IReadOnlyList<PromptSource> Cited => _citedSources;

    /// <summary>The retrieval ranks of the cited documents' chunks (for <c>MarkCited</c>, §9.5).</summary>
    public IReadOnlyList<int> CitedRanks => [.. _citedSources.SelectMany(s => s.Chunks.Select(c => c.Rank)).Order()];

    /// <summary>
    /// Counts of what the filter changed, by kind (<c>image</c>, <c>html</c>, <c>escaped_html</c>, <c>link</c>, <c>url</c>,
    /// <c>broken_link</c>, <c>reference</c>, <c>code_language</c>, <c>invalid_marker</c>).
    /// </summary>
    public Dictionary<string, int> Filtered { get; } = new(StringComparer.Ordinal);

    public IReadOnlyList<AnswerPiece> Feed(string delta)
    {
        ArgumentNullException.ThrowIfNull(delta);
        foreach (var c in delta)
        {
            Html(c);
        }

        return Take();
    }

    public IReadOnlyList<AnswerPiece> Flush()
    {
        EndHtml();
        EndBracket();
        EndWord(joined: false);
        EndLanguage();
        EndAngle(entity: _angle is not [_, ' ', ..]);
        return Take();
    }

    private void Count(string kind) => Filtered[kind] = Filtered.GetValueOrDefault(kind) + 1;

    private static string? Host(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http" ? uri.Host.ToLowerInvariant() : null;

    // 1. HTML

    private readonly StringBuilder _tag = new(); // what stands since a "<" that may be a tag or an address in angle brackets
    private bool _active; // it is an active tag
    private bool _unwrapped; // an address in angle brackets just ended

    private void Html(char c)
    {
        if (c == LineBreak)
        {
            return;
        }

        if (_kind == Kind.Title)
        {
            // One line, and nothing a client could take for a tag.
            Bracket(c switch { '<' => '‹', '\n' or '\r' or '\t' => ' ', _ => c });
            return;
        }

        if (_unwrapped)
        {
            _unwrapped = false;
            if (!AnswerAddresses.IsSpace(c) && !AnswerAddresses.IsTrailing(c))
            {
                Bracket(' ');
            }
        }

        if (_tag.Length == 0)
        {
            if (c == '<')
            {
                _tag.Append(c);
            }
            else
            {
                Bracket(c);
            }

            return;
        }

        if (_tag.Length <= 9 && !char.IsLetterOrDigit(c) && c != '_')
        {
            _active |= ActiveTags.Contains(_tag.ToString().TrimStart('<').TrimStart('/'));
        }

        if (_active)
        {
            _tag.Append(c);
            if (c == '>')
            {
                _tag.Clear();
                _active = false;
                Count("html");
            }
            else if (_tag.Length > MaxHeld)
            {
                EndHtml();
            }

            return;
        }

        if (c == '>' && _tag.ToString(1, _tag.Length - 1) is var address && WholeAddress().IsMatch(address) && _addresses.IsClean(address))
        {
            // An address in angle brackets: without them it is the same link.
            _tag.Clear();
            foreach (var a in address)
            {
                Bracket(a);
            }

            _unwrapped = true;
        }
        else if (c == '>' && Break().IsMatch(_tag.ToString()))
        {
            _tag.Clear();
            Bracket(LineBreak);
        }
        else if (c == ' ' && _tag.Length == 3 && Break().IsMatch(_tag.ToString()))
        {
            _tag.Append(c);
        }
        else if (c is '<' or '>' || AnswerAddresses.IsSpace(c) || _tag.Length > MaxHeld)
        {
            EndHtml();
            Html(c);
        }
        else
        {
            _tag.Append(c);
        }
    }

    /// <summary>What was held is no tag but text (the last step decides how its <c>&lt;</c> is written).</summary>
    private void EndHtml()
    {
        var text = _tag.ToString();
        _tag.Clear();
        _active = false;
        foreach (var c in text)
        {
            Bracket(c);
        }
    }

    // 2. Brackets: images, links and markers

    private enum At
    {
        Text,
        Bang,
        Inside,
        After,
        Target,
        Title,
    }

    private At _at;
    private bool _image;
    private bool _space; // a space not yet passed on: a removed marker takes it along (§9.2)
    private bool _taken; // a removed marker took one just before
    private readonly StringBuilder _inside = new();
    private readonly StringBuilder _target = new();
    private readonly StringBuilder _title = new(); // what stands between a target and its ")": the link's title, which is dropped
    private int _depth;
    private int _ticks; // the backticks just before
    private bool _span; // inside `code`, as far as the line shows
    private bool _block; // inside a code block

    private void Bracket(char c)
    {
        switch (_at)
        {
            case At.Text:
                if (c == '[')
                {
                    (_at, _image) = (At.Inside, false);
                    return;
                }

                if (c == '!')
                {
                    _at = At.Bang;
                    return;
                }

                Text(c);
                return;
            case At.Bang:
                (_at, _image) = c == '[' ? (At.Inside, true) : (At.Text, false);
                if (!_image)
                {
                    Text('!');
                    Bracket(c);
                }

                return;
            case At.Inside when c == '[':
                // The one before is no link: its text would hold a bracket.
                var image = _inside is [.., '!'];
                if (image)
                {
                    _inside.Length--;
                }

                TextOf(Opened());
                (_at, _image) = (At.Inside, image);
                return;
            case At.Inside when c == ']':
                _at = At.After;
                return;
            case At.Inside:
                _inside.Append(c);
                if (_inside.Length > MaxText)
                {
                    _at = At.Text;
                    TextOf(Opened());
                }

                return;
            case At.After when c == '(':
                (_at, _depth) = (At.Target, 1);
                return;
            case At.After:
                Closed();
                Bracket(c);
                return;
            case At.Target:
                _depth += c == '(' ? 1 : c == ')' ? -1 : 0;
                if (_depth == 0)
                {
                    Complete();
                    return;
                }

                if (c is ' ' or '\t' && _depth == 1 && _target.Length > 0)
                {
                    _title.Clear().Append(c);
                    _at = At.Title;
                    return;
                }

                if (AnswerAddresses.IsSpace(c) || _depth > 2 || _target.Length > MaxTarget)
                {
                    NoTarget();
                    Bracket(c);
                    return;
                }

                _target.Append(c);
                return;
            case At.Title:
                _title.Append(c);
                if (WholeTitle().IsMatch(_title.ToString()))
                {
                    Complete();
                }
                else if (_title.Length > MaxText || !AnyTitle().IsMatch(_title.ToString()))
                {
                    _title.Length--;
                    NoTarget();
                    Bracket(c);
                }

                return;
        }
    }

    private void EndBracket()
    {
        while (_at != At.Text)
        {
            switch (_at)
            {
                case At.Bang:
                    _at = At.Text;
                    Text('!');
                    break;
                case At.Inside:
                    _at = At.Text;
                    TextOf(Opened());
                    break;
                case At.After:
                    Closed();
                    break;
                default:
                    NoTarget();
                    break;
            }
        }

        PassSpace();
    }

    /// <summary>The held <c>[…</c> or <c>![…</c>, which is let go.</summary>
    private string Opened()
    {
        var text = (_image ? "![" : "[") + _inside;
        _inside.Clear();
        return text;
    }

    /// <summary>A bracket no target follows: a marker, or text.</summary>
    private void Closed()
    {
        _at = At.Text;
        var bracket = $"[{_inside}]";
        if (_image || _kind != Kind.Answer || !MarkerOnly().IsMatch(bracket))
        {
            TextOf(Opened() + "]");
            return;
        }

        _inside.Clear();
        Mark(bracket);
    }

    private void Mark(string bracket)
    {
        CodeMarks();
        var numbers = Numbers(bracket);
        if (numbers.Count > 0)
        {
            _space |= _taken;
            _taken = false;
            PassSpace();
            Item(null, numbers);
        }
        else if (_span || _block)
        {
            _taken = false;
            PassSpace();
            Item(new Whole(bracket), []); // an index in code
        }
        else
        {
            Count("invalid_marker");
            _taken = _space;
            _space = false;
        }
    }

    /// <summary>The known source numbers of a marker, in ASCII digits only; what follows a <c>#</c> is no number.</summary>
    private List<int> Numbers(string marker) => [.. Number().Matches(marker)
        .Select(n => int.TryParse(n.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : -1).Where(_byNumber.ContainsKey).Distinct()];

    /// <summary>What followed <c>[…](</c> is no target: the bracket stands alone, and the rest is read again as text.</summary>
    private void NoTarget()
    {
        var rest = "(" + _target + _title;
        _target.Clear();
        _title.Clear();
        Closed();
        foreach (var c in rest)
        {
            Bracket(c);
        }
    }

    /// <summary><c>[text](target)</c> or <c>![text](target)</c> is whole.</summary>
    private void Complete()
    {
        var (text, target) = (_inside.ToString(), _target.ToString());
        _inside.Clear();
        _target.Clear();
        _title.Clear();
        _at = At.Text;
        if (_image)
        {
            Count("image");
            foreach (var c in $"[{text}]")
            {
                Bracket(c); // its text, which may itself be a marker or a link's
            }

            return;
        }

        if (_kind == Kind.Answer && MarkerOnly().IsMatch($"[{text}]"))
        {
            // Clients read a number in brackets as a source, never as a link.
            Count("link");
            if (Numbers(text).Count > 0)
            {
                Mark($"[{text}]");
                return;
            }
        }
        else if (_addresses.Link(text, target, out var exact) is { } link)
        {
            _taken = false;
            PassSpace();
            Item(new Whole(link) { Text = text, Exact = exact }, []);
            return;
        }
        else
        {
            Count("link");
        }

        foreach (var c in text)
        {
            Bracket(c);
        }
    }

    private void TextOf(string text)
    {
        foreach (var c in text)
        {
            Text(c);
        }
    }

    private void Text(char c)
    {
        _taken = false;
        PassSpace();
        Code(c);
        if (c == ' ')
        {
            _space = true;
        }
        else
        {
            Word(c);
        }
    }

    private void PassSpace()
    {
        if (_space)
        {
            _space = false;
            Word(' ');
        }
    }

    /// <summary>
    /// Follows code spans and blocks, only so that an index such as <c>list[0]</c> is not taken for a marker and removed; no address is
    /// decided by it.
    /// </summary>
    private void Code(char c)
    {
        if (c == '`')
        {
            _ticks++;
            return;
        }

        CodeMarks();
        _span &= c != '\n';
    }

    private void CodeMarks()
    {
        if (_ticks >= 3)
        {
            (_block, _span) = (!_block, false);
        }
        else if (_ticks > 0 && !_block)
        {
            _span = !_span;
        }

        _ticks = 0;
    }

    // 3. Words

    private readonly StringBuilder _shown = new(); // the end of what is shown of the current word
    private readonly StringBuilder _word = new(); // what is held of it: from its first address candidate on
    private bool _opened; // a "<" stands in it
    private bool _broken; // the word was longer than the hold: every candidate in it is broken
    private bool _apart; // a tool's link just ended: what is written against it is set apart

    private void Word(char c)
    {
        if (AnswerAddresses.IsSpace(c))
        {
            EndWord(joined: false);
            (_broken, _apart) = (false, false);
            Show(c);
            return;
        }

        if (_apart && !AnswerAddresses.IsTrailing(c))
        {
            _apart = false;
            Show(' ');
        }

        if (_word.Length == 0 && !Begins(c))
        {
            Show(c);
            return;
        }

        _word.Append(c);
        if (!Possible())
        {
            // No candidate after all, but what follows its first character may begin one.
            var rest = _word.ToString(1, _word.Length - 1);
            Show(_word[0]);
            _word.Clear();
            Again(rest);
        }
        else if (_broken ? _word.Length == (_word[0] switch { ':' => 3, '@' => 2, _ => 1 }) : _word.Length > MaxHeld)
        {
            var held = _word.ToString();
            _word.Clear();
            if (_broken)
            {
                Count("url");
                AnswerAddresses.Break(_shown, _escape, Show);
                foreach (var h in held)
                {
                    Show(h);
                }
            }
            else
            {
                _broken = true;
                Again(held);
            }
        }
    }

    private void Again(string text)
    {
        foreach (var c in text)
        {
            Word(c);
        }
    }

    /// <summary>Whether an address candidate may begin with <paramref name="c"/> after what is shown.</summary>
    private bool Begins(char c) => c is ':' or '@' ||
        (c == '.' && _shown.Length >= 3 && _shown.ToString(_shown.Length - 3, 3).Equals("www", StringComparison.OrdinalIgnoreCase));

    /// <summary>Whether what is held may still become, or is, an address candidate.</summary>
    private bool Possible() => _word[0] switch
    {
        ':' => (_word.Length < 2 || _word[1] == '/') && (_word.Length < 3 || _word[2] == '/'),
        '@' => _word.Length < 2 || char.IsLetterOrDigit(_word[1]) || _word[1] is '_' or '-',
        _ => true,
    };

    private void EndWord(bool joined)
    {
        if (_word.Length == 0)
        {
            return;
        }

        var before = (_opened ? "<" : "") + _shown;
        var text = _addresses.Show(before + _word, before.Length, joined, out var broken);
        _word.Clear();
        for (; broken > 0; broken--)
        {
            Count("url");
        }

        foreach (var c in text)
        {
            Show(c);
        }
    }

    private void Show(char c)
    {
        if (AnswerAddresses.IsSpace(c))
        {
            _shown.Clear();
            _opened = false;
        }
        else
        {
            _opened |= c == '<';
            _shown.Append(c);
            if (_shown.Length > 16)
            {
                _shown.Remove(0, 2); // two at a time: a run of backslashes stays odd or even
            }
        }

        Output(c);
    }

    /// <summary>A kept link, an index in code, or a citation of <paramref name="numbers"/>: something whole, which no word reads on over.</summary>
    private void Item(Whole? whole, List<int> numbers)
    {
        EndWord(joined: true);
        if (_apart)
        {
            _apart = false;
            Show(' ');
        }

        EndLanguage();
        if (whole is not { Text: { } text })
        {
            EndAngle(entity: true);
            _first |= _fenceEnds;
            _inLanguage = _fenceLine;
            Cite(whole?.Markdown, numbers);
        }
        else
        {
            EndAngle(entity: _angle is not [_, ' ', ..]);
            if (_last is '!' or '\\' || (_cited && _bare is [.., '!' or '\\']))
            {
                // An image, or a link the client would not read as one.
                Count("link");
                Again(text);
                return;
            }

            if (_cited && _address)
            {
                Append(' ');
            }

            _first = false;
            Append(whole.Markdown);
            _apart = whole.Exact;
            _bare.Clear().Append(')');
            (_gap, _address, _cited) = (false, true, false);
        }

        _shown.Clear().Append(_last);
    }

    /// <summary>Text that is delivered as it is: a link with its <see cref="Text"/>, or an index in code (without).</summary>
    private sealed record Whole(string Markdown)
    {
        public string? Text { get; init; }

        public bool Exact { get; init; }
    }

    // 4. Output

    private readonly List<AnswerPiece> _pieces = [];
    private readonly StringBuilder _output = new();
    private readonly List<UrlCitation> _annotations = [];
    private int _delivered;
    private char _last;
    private readonly StringBuilder _angle = new(); // a "<" not yet written, and the white space after it
    private bool _lineStarted; // the line holds more than white space and the marks of a list or a quotation
    private char _fence;
    private int _fenceLength;
    private bool _afterFence; // on the line a code block begins or ends with, before anything else
    private readonly StringBuilder _codeLanguage = new();
    private bool _first; // a number in brackets is all there is on a code block's first line
    private bool _fenceLine; // on that line at all, or after it with only white space since
    private bool _fenceEnds; // the line itself has ended
    private bool _inLanguage; // a citation stands there

    // The word as a client that deletes the citations, with the white space before each, has it.
    private readonly StringBuilder _bare = new();
    private bool _address; // it holds an address, or what could become one
    private bool _gap; // white space followed it
    private bool _cited; // a citation stood in it
    private string? _index; // what follows an open bracket, as long as it may be a number

    private void Output(char c)
    {
        if (_codeLanguage.Length > 0 || _afterFence)
        {
            if ((char.IsAsciiLetter(c) || c is '-' or '\\') && _codeLanguage.Length < 32)
            {
                _codeLanguage.Append(c);
                return;
            }

            _afterFence = _codeLanguage.Length == 0 && (c == _fence || (char.IsWhiteSpace(c) && c != '\n') || c == '\uFEFF');
            EndLanguage();
        }

        if (c == '\n')
        {
            _fenceEnds = _fenceLine;
        }
        else if (_fenceEnds && !IsGap(c))
        {
            (_fenceLine, _fenceEnds) = (false, false);
        }

        if (c is '`' or '~')
        {
            _fenceLength = c == _fence ? _fenceLength + 1 : 1;
            _fence = c;
            _afterFence |= _fenceLength >= 3;
            _fenceLine |= _afterFence;
        }
        else
        {
            _fenceLength = 0;
        }

        Write(c);
    }

    private void Write(char c)
    {
        if (_angle.Length > 0)
        {
            if (IsGap(c) && _angle.Length < 8)
            {
                _angle.Append(c);
                return;
            }

            // Before a digit, "=" or a space it is a comparison: no client reads a tag there.
            EndAngle(entity: IsGap(c) || !(_angle.Length > 1 ? _angle[1] == ' ' : char.IsAsciiDigit(c) || c == '='));
        }

        switch (c)
        {
            case '<':
                _angle.Append(c);
                return;
            case LineBreak:
                // Within a line every client breaks it there; at its beginning it would open a block of HTML.
                Append(_lineStarted ? "<br>" : " ");
                (_gap, _cited) = (true, false);
                return;
            // Open WebUI takes these for the marks of a model's reasoning and deletes them.
            case '◁':
                c = '‹';
                break;
            case '▷':
                c = '›';
                break;
        }

        _first &= c is not ('\n' or '\r');
        if (IsGap(c))
        {
            if (_cited && _address && c == '\uFEFF')
            {
                Append(' '); // not white space for every client
            }

            _gap = true;
            _index = _index is null ? null : _index + c;
            Append(c);
            return;
        }

        if (_gap)
        {
            _bare.Clear();
            (_gap, _address, _cited, _inLanguage) = (false, false, false, false);
        }

        if (_cited && Joins(c))
        {
            Append(' ');
            _bare.Clear();
            (_address, _cited, _inLanguage) = (false, false, false);
        }

        if (_first)
        {
            _first = false;
            if (char.IsLetter(c))
            {
                // Without the number and the line break before it, the word would stand as the block's language.
                Append('\u200b');
            }
        }

        if (_last == ']' && c is '(' or ':')
        {
            // Neither a link nor a reference definition. Between a citation and an address a backslash would join the address.
            Append(_cited && _address ? ' ' : _escape);
            Count(c == '(' ? "broken_link" : "reference");
        }
        else if (_last == '{' && c == '{')
        {
            Append(' '); // Open WebUI replaces {{names}}
        }
        else if (c == ']' && _kind == Kind.Answer && MarkerOnly().IsMatch($"[{_index}]"))
        {
            Append(' '); // a number that is no citation: a client would take it for one
        }

        _index = c == '[' && _index?.Contains('#', StringComparison.Ordinal) != true ? "" : _index is null or { Length: > 200 } || c == ']' || (_index.Length == 0 && !char.IsAsciiDigit(c)) ? null : _index + c;
        Append(c);
        _address |= c == '@' || (c == '/' && _bare is [.., '/']) || (c == '.' && Www());
        _bare.Append(c);
        if (_bare.Length > 8)
        {
            _bare.Remove(0, 1);
        }
    }

    /// <summary>Whether <paramref name="c"/> and what stands before the citation could make an address, a code block or a name if it were deleted.</summary>
    private bool Joins(char c) => _address ? c == '_' || !AnswerAddresses.IsTrailing(c) : c switch
    {
        _ when _inLanguage => true,
        '/' => _bare is [.., ':'] or [.., ':', '/'],
        '`' or '~' or '{' => _bare is [.., var before] && before == c,
        'w' or 'W' => _bare is [.., 'w' or 'W'],
        '.' => Www(),
        _ => false,
    };

    /// <summary>White space for a client that deletes citations: JavaScript's, which knows fewer control characters than .NET.</summary>
    private static bool IsGap(char c) => (char.IsWhiteSpace(c) && (c > ' ' ? c != '\u0085' : c is ' ' or (>= '\t' and <= '\r'))) || c == '\uFEFF';

    private bool Www() => _bare.Length >= 3 && _bare.ToString(_bare.Length - 3, 3).Equals("www", StringComparison.OrdinalIgnoreCase);

    private void EndAngle(bool entity)
    {
        if (_angle.Length == 0)
        {
            return;
        }

        if (entity)
        {
            Count("escaped_html");
        }

        if (_cited && _address && !_gap)
        {
            Append(' ');
        }

        Append((entity ? "&lt;" : "<") + _angle.ToString(1, _angle.Length - 1));
        _gap |= _angle.Length > 1;
        _angle.Clear();
    }

    private void Append(string text)
    {
        foreach (var c in text)
        {
            Append(c);
        }
    }

    private void Append(char c)
    {
        _output.Append(c);
        _last = c;
        _lineStarted = c is not ('\n' or '\r') && (_lineStarted || !(char.IsWhiteSpace(c) || c == '\uFEFF' || char.IsAsciiDigit(c) || c is '>' or '*' or '+' or '-' or '.' or ')' or '[' or ']' or 'x' or 'X'));
    }

    private void EndLanguage()
    {
        if (_codeLanguage.Length == 0)
        {
            return;
        }

        // A backslash at the end escapes what follows: it is no part of the language.
        var token = _codeLanguage.ToString();
        var language = token.TrimEnd('\\');
        var escapes = token[language.Length..];
        _codeLanguage.Clear();
        _afterFence = false;
        if (Rendered.Contains(language.Replace("\\", "", StringComparison.Ordinal).Trim('-')))
        {
            Count("code_language");
            language = "text";
        }

        foreach (var c in language + escapes)
        {
            Write(c);
        }
    }

    private void Cite(string? index, List<int> numbers)
    {
        if (_index?.Contains('#', StringComparison.Ordinal) == true)
        {
            Append(' '); // an open bracket with a number, which a client would read on into the citation
        }

        _index = null;
        if (index is not null)
        {
            Append(index);
        }

        foreach (var n in numbers)
        {
            if (!_display.TryGetValue(n, out var shown))
            {
                shown = _display.Count + 1;
                _display[n] = shown;
                _citedSources.Add(_byNumber[n]);
                // The first citation goes out before the text that holds it (Open WebUI numbers sources in emission order).
                Piece();
                _pieces.Add(new AnswerPiece.FirstCitation(shown, _byNumber[n]));
            }

            var start = _delivered + _output.Length;
            Append($"[{shown}]");
            _annotations.Add(new UrlCitation(Citations.Link(_byNumber[n]), Citations.Label(_byNumber[n], _language), start, _delivered + _output.Length));
        }

        (_gap, _cited) = (false, true);
    }

    private void Piece()
    {
        if (_output.Length == 0)
        {
            return;
        }

        _pieces.Add(new AnswerPiece.Text(_output.ToString(), [.. _annotations]));
        _delivered += _output.Length;
        _output.Clear();
        _annotations.Clear();
    }

    private AnswerPiece[] Take()
    {
        Piece();
        if (_pieces.Count == 0)
        {
            return [];
        }

        AnswerPiece[] pieces = [.. _pieces];
        _pieces.Clear();
        return pieces;
    }

    [GeneratedRegex(@"^(?:https?://|www\.)\S+$|^[^\s@]+@[^\s@]+\.[^\s@]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WholeAddress();

    [GeneratedRegex(@"^\[(?:(?:Källa|Source)\s+)?[0-9]+(?:#[^,\]\t-\r \u00A0\uFEFF]+)?(?:\s*,\s*[0-9]+(?:#[^,\]\t-\r \u00A0\uFEFF]+)?)*\]$", RegexOptions.CultureInvariant)]
    private static partial Regex MarkerOnly();

    [GeneratedRegex(@"(?:^|[\[,\s])([0-9]+)(?=[#,\]\s]|$)", RegexOptions.CultureInvariant)]
    private static partial Regex Number();

    [GeneratedRegex(@"^<br ?/?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Break();

    [GeneratedRegex(@"^[ \t]+(?:""[^""\n]*""|'[^'\n]*')[ \t]*\)$", RegexOptions.CultureInvariant)]
    private static partial Regex WholeTitle();

    [GeneratedRegex(@"^[ \t]+(?:""[^""\n]*|'[^'\n]*|""[^""\n]*""[ \t]*|'[^'\n]*'[ \t]*)?$", RegexOptions.CultureInvariant)]
    private static partial Regex AnyTitle();

    [GeneratedRegex(@"^(?:https?://)+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Scheme();
}
