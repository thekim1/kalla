using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Kalla.Mcp.Evenemang.Events;

/// <summary>
/// Organisers' text made plain (tools design §8.6): no markup, no control or invisible characters, contact details masked,
/// web addresses removed, a bounded length. What a text says is left alone, orders to a model included: it is data, and the
/// hub labels it so. Every expression runs without backtracking, so its time grows with the text and not with its shape.
/// </summary>
public static class EventText
{
    public const int MaxTitle = 120;
    public const int MaxBody = 500;

    /// <summary>What stands for contact details; <see cref="WithoutLink"/> makes it <see cref="MaskedWithoutLink"/> where there is no link to see.</summary>
    public const string Masked = "[kontaktuppgift, se länken]";
    public const string MaskedWithoutLink = "[kontaktuppgift borttagen]";

    /// <summary>The digits of a Swedish number with its leading zero, at most; what follows is something else.</summary>
    private const int MaxNationalDigits = 10;

    /// <summary>Rounds of decoding, and of taking out what the last round uncovered; an honest text needs one.</summary>
    private const int MaxDecodings = 3;
    private const int MaxRounds = 5;

    private const string PhoneWords = "tel|tfn|telefon|telefonnummer|mobil|mobilnummer|ring|sms|sms:a|växel|växeln";

    private const int MinLocalDigits = 5;

    private const string Dash = @"[-\u2010-\u2015\u2212]";

    private static readonly Regex Tag = Linear(@"<(?:\s*/?\s*\p{L}|[!?])[^>]*>");

    /// <summary>What is left of a tag that never ends.</summary>
    private static readonly Regex OpenTag = Linear(@"<(\s*/?\s*\p{L}|[!?])");

    private static readonly Regex Email = Linear(
        @"[\p{L}\p{N}._%+'-]+(?:@| @ | ?[\[(] ?(?:at|snabel-a) ?[\])] ?)[\p{L}\p{N}-]+(?:\.[\p{L}\p{N}-]+)+", RegexOptions.IgnoreCase);

    /// <summary>
    /// An address with a scheme or www, a name with a path under any top domain, or a bare name under a common one. The top
    /// domain's case tells it from a sentence without a space.
    /// </summary>
    private static readonly Regex WebAddress = Linear(
        @" ?(?:(?i:[a-z][a-z0-9+.-]*://\S+|\bwww\.\S+)"
        + @"|\b(?<host>[\p{L}\p{N}][\p{L}\p{N}-]*(?:\.[\p{L}\p{N}-]+)*\.(?:[a-z]{2,}|[A-Z]{2,}))/\S*"
        + @"|\b[\p{L}\p{N}][\p{L}\p{N}-]*(?:\.[\p{L}\p{N}-]+)*\.(?:se|nu|com|org|net|eu|info|app|io|SE|NU|COM|ORG|NET|EU)\b(?:/\S*)?)");

    /// <summary>Abbreviations that look like a name under a top domain when a slash follows ("t.ex/bl.a").</summary>
    private static readonly HashSet<string> Abbreviations = new(StringComparer.OrdinalIgnoreCase) { "t.ex", "m.fl", "o.dyl", "e.dyl", "o.likn" };

    /// <summary>A number written onto the word before it: <c>Tel090-12 34 56</c>.</summary>
    private static readonly Regex JoinedPhoneWord = Linear($@"\b({PhoneWords})([0-9]{{2}}|\+|\()", RegexOptions.IgnoreCase);

    /// <summary>
    /// Digits that are contact details, and those that look alike and are not, in one expression: the first alternative
    /// that fits at a place wins, so a date or a time is stepped over whole and never read as the start of a number.
    /// </summary>
    private static readonly Regex Digits = Linear(string.Join('|',
        // kl. 13–16, kl 0830
        $@"\bkl\.? ?\d{{1,2}}(?:[.:]?\d{{2}})?(?: ?{Dash} ?\d{{1,2}}(?:[.:]?\d{{2}})?)?\b",
        // +46 70 123 45 67, +46 (0)90-12 34 56, 0046…, and other countries'
        $@"(?<foreign>(?:\+|\b00)[1-9](?:(?:[ /.()]|{Dash}){{0,3}}\d){{7,14}}\b)",
        // 090.12.34.56, before the times
        @"(?<phone>\b0\d{1,3}(?:\.\d{2,3}){3,4}\b)",
        // 2027-01-10, 10/1/2027, 10.01.2027
        $@"\b(?:19|20)\d{{2}}{Dash}(?:0?[1-9]|1[0-2]){Dash}(?:0?[1-9]|[12]\d|3[01])\b",
        $@"\b\d{{1,2}}(?:[./]|{Dash})\d{{1,2}}(?:[./]|{Dash})(?:19|20)\d{{2}}\b",
        // 13.00, 9:30
        @"\b(?:[01]?\d|2[0-4])[.:][0-5]\d\b",
        // 090-12 34 56, 070-123 45 67, 0920/123 45, (090) 12 34 56, 0701234567
        $@"(?<phone>\(?\b0[1-9]\d{{1,2}}\)?(?: ?(?:[/.]|{Dash}) ?| )?(?:\d{{2,4}}(?:(?:[ .]|{Dash})\d{{2,4}}){{1,5}}|\d{{5,8}})\b)",
        // 08-12 34 56, 08-123 456 78: a first pair needs two more after it, so that opening hours (08-16) are left
        $@"(?<phone>\(?\b08\)?(?: ?(?:/|{Dash}) ?| )?(?:\d{{3,4}}(?:(?:[ .]|{Dash})\d{{2,4}}){{1,4}}|[1-9]\d(?: (?:\d{{2}}|[1-9]\d{{2}})){{2,3}}|\d{{5,8}})\b)",
        // 08.1234567
        @"(?<phone>\b08\.\d{5,8}\b)",
        // tel. 12 34 56, ring Anna på 12 34 56: a number without its area code is known only by the words before it
        $@"\b(?:{PhoneWords})(?:\.|:)? ?(?:(?:\p{{L}}+ ){{0,4}}(?:på|till|nr|nummer):? )?(?<local>\d{{2,3}}(?: \d{{2,3}}){{1,3}}|\d{{5,8}})\b")
            .Replace(@"\d", "[0-9]", StringComparison.Ordinal), // Any other digit is ASCII by then (Visible), and what counts them counts ASCII.
        RegexOptions.IgnoreCase);

    /// <summary>An event's name, at most <see cref="MaxTitle"/> characters.</summary>
    public static string Title(string raw) => Cut(Plain(raw), MaxTitle);

    /// <summary>An event's text, at most <see cref="MaxBody"/> characters.</summary>
    public static string Body(string raw) => Cut(Plain(raw), MaxBody);

    /// <summary>A cleaned text for an event that has no link.</summary>
    public static string WithoutLink(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return text.Replace(Masked, MaskedWithoutLink, StringComparison.Ordinal);
    }

    /// <summary>The words of a text, for searching: runs of letters and digits in lower case, å, ä and ö kept.</summary>
    public static IEnumerable<string> Words(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var lower = text.Normalize(NormalizationForm.FormC).ToLowerInvariant();
        var start = -1;
        for (var i = 0; i <= lower.Length; i++)
        {
            var inWord = i < lower.Length && (char.IsLetterOrDigit(lower[i]) || char.GetUnicodeCategory(lower[i]) == UnicodeCategory.NonSpacingMark);
            if (inWord && start < 0)
            {
                start = i;
            }
            else if (!inWord && start >= 0)
            {
                yield return lower[start..i];
                start = -1;
            }
        }
    }

    /// <summary>Everything but the cut, which comes last: a cut first could leave half a phone number that no longer looks like one.</summary>
    private static string Plain(string raw)
    {
        // Entities first, encoded twice or not, so that what they hide is seen by every later step.
        var text = Visible(raw);
        for (var i = 0; i < MaxDecodings; i++)
        {
            var decoded = Visible(WebUtility.HtmlDecode(text));
            if (decoded == text)
            {
                break;
            }

            text = decoded;
        }

        text = Collapse(text.Normalize(NormalizationForm.FormC));

        // What one removal leaves can be read as a tag or an address again: on until nothing changes.
        var round = 0;
        for (var before = ""; before != text && round < MaxRounds; round++)
        {
            before = text;
            text = Collapse(OpenTag.Replace(Tag.Replace(text, " "), " $1"));
            text = Email.Replace(text, Masked);
            text = Collapse(WebAddress.Replace(text, WithoutAddress));
        }

        if (round == MaxRounds)
        {
            text = text.Replace('<', ' ');
        }

        return Collapse(MaskPhones(JoinedPhoneWord.Replace(text, "$1 $2")));
    }

    /// <summary>What stays of a web address: the punctuation after it, or all of it when it is an abbreviation.</summary>
    private static string WithoutAddress(Match match) =>
        match.Groups["host"] is { Success: true } host && Abbreviations.Contains(host.Value)
            ? match.Value
            : match.Value[match.Value.TrimEnd('.', ',', ';', ':', '!', '?', ')', ']', '"', '\'', '”', '»').Length..];

    /// <summary>Control characters and line breaks as spaces; formatting, private-use and unassigned characters gone; every alphabet's digits as 0–9.</summary>
    private static string Visible(string text)
    {
        var visible = new StringBuilder(text.Length);
        foreach (var rune in text.EnumerateRunes())
        {
            switch (Rune.GetUnicodeCategory(rune))
            {
                case UnicodeCategory.Control or UnicodeCategory.SpaceSeparator or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator:
                    visible.Append(' ');
                    break;
                case UnicodeCategory.Format or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned:
                    break;
                case UnicodeCategory.DecimalDigitNumber:
                    visible.Append((char)('0' + (int)Rune.GetNumericValue(rune)));
                    break;
                default:
                    visible.Append(rune.ToString());
                    break;
            }
        }

        return visible.ToString();
    }

    private static string Collapse(string text) => string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    private static string MaskPhones(string text)
    {
        var masked = new StringBuilder(text.Length);
        var copied = 0;
        for (var match = Digits.Match(text); match.Success;)
        {
            var (start, length) = Phone(match);
            if (length > 0)
            {
                masked.Append(text, copied, start - copied).Append(Masked);
                copied = start + length;
            }

            // On from the end of what was taken, so that digits given back can begin the next number.
            var next = length > 0 ? copied : match.Index + match.Length;
            match = Digits.Match(text, next);
        }

        return masked.Append(text, copied, text.Length - copied).ToString();
    }

    /// <summary>The part of a match that is a phone number; length 0 when none is.</summary>
    private static (int Start, int Length) Phone(Match match)
    {
        if (match.Groups["foreign"] is { Success: true } foreign)
        {
            var digits = string.Concat(foreign.Value.Where(char.IsAsciiDigit));
            var country = digits.StartsWith("0046", StringComparison.Ordinal) ? 4 : digits.StartsWith("46", StringComparison.Ordinal) ? 2 : 0;
            // After Sweden's code at most nine digits, and the zero some write there.
            var most = country == 0 ? int.MaxValue : country + 9 + (digits.Length > country && digits[country] == '0' ? 1 : 0);
            return (foreign.Index, WithoutTail(foreign.Value, most));
        }

        if (match.Groups["phone"] is { Success: true } phone)
        {
            var area = phone.Value.TakeWhile(c => c is '(' || char.IsAsciiDigit(c)).Count(char.IsAsciiDigit);
            var all = phone.Value.Count(char.IsAsciiDigit);
            // Written in one run the area code cannot be told apart, and the run is long enough by itself.
            return area < all && all - area < MinLocalDigits ? default : (phone.Index, WithoutTail(phone.Value, MaxNationalDigits));
        }

        return match.Groups["local"] is { Success: true } local && local.Value.Count(char.IsAsciiDigit) >= MinLocalDigits
            ? (local.Index, local.Length)
            : default;
    }

    /// <summary>The length without the last groups of digits, as long as there are more than <paramref name="most"/>; one run is never split.</summary>
    private static int WithoutTail(string number, int most)
    {
        var length = number.Length;
        while (number.AsSpan(0, length).ToArray().Count(char.IsAsciiDigit) > most)
        {
            var end = length;
            while (end > 0 && char.IsAsciiDigit(number[end - 1]))
            {
                end--;
            }

            while (end > 0 && !char.IsAsciiDigit(number[end - 1]))
            {
                end--;
            }

            if (end == 0)
            {
                break;
            }

            length = end;
        }

        return length;
    }

    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
        {
            return text;
        }

        var end = max - 1;
        // Not through a placeholder either: half of one says nothing.
        if (text.LastIndexOf(Masked, Math.Min(end + Masked.Length, text.Length) - 1, StringComparison.Ordinal) is var mask and >= 0
            && mask < end && mask + Masked.Length > end)
        {
            end = mask;
        }

        if (end > 0 && char.IsLowSurrogate(text[end]))
        {
            end--;
        }

        return text[..end].TrimEnd() + "…";
    }

    private static Regex Linear(string pattern, RegexOptions options = RegexOptions.None) =>
        new(pattern, options | RegexOptions.NonBacktracking | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
}
