using System.Text.RegularExpressions;

namespace Kalla.Domain.Tools;

/// <summary>
/// The tag neutraliser for untrusted text (tools design §3.8 <i>Trust</i>; chat design §7.2): every opening or closing tag
/// of <see cref="SkillPackage.ReservedTags"/> (<c>&lt;source</c>, <c>&lt;sources</c>, <c>&lt;skill_content</c>,
/// <c>&lt;skill_file</c>, <c>&lt;skill_resources</c>, <c>&lt;skill_tools</c>, <c>&lt;available_skills</c>,
/// <c>&lt;tool_result</c>), in any case and with spaces, gets a zero-width space after <c>&lt;</c>, so the text cannot close
/// or open a block the frame trusts. Applied to sources, tool results and tool descriptions, never to skill text, which is
/// reviewed content.
/// </summary>
public static partial class PromptTags
{
    /// <summary>The zero-width space put after <c>&lt;</c>.</summary>
    public const char ZeroWidthSpace = '​';

    /// <summary>The text with every reserved tag neutralised; nothing else is changed.</summary>
    public static string Neutralise(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return ReservedTag().Replace(text, m => "<" + ZeroWidthSpace + m.Value[1..]);
    }

    [GeneratedRegex(@"<\s*/?\s*(?:sources?|skill_content|skill_file|skill_resources|skill_tools|available_skills|tool_result)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedTag();
}
