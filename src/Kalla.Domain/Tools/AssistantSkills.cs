using System.Text;
using Kalla.Domain.Access;

namespace Kalla.Domain.Tools;

/// <summary>
/// A linked skill as a turn includes it (tools design §3.9): the skill, its served version (the one at the run's config
/// version, §3.5), the name the model sees (<c>Skills.Slug</c>, the Agent Skills name), the version's label and its body.
/// </summary>
public sealed record IncludedSkill(Guid SkillId, Guid VersionId, string Name, string? Version, string Body)
{
    /// <summary>The version's description, the progressive catalogue's line (tools design §6.2).</summary>
    public string Description { get; init; } = "";

    /// <summary>The version's files (paths and hashes), <c>read_skill_file</c>'s enum (§3.8).</summary>
    public IReadOnlyList<SkillFileEntry> Files { get; init; } = [];

    /// <summary>The body's estimated tokens, ⌈characters ÷ 3⌉ (chat design §6.3), as V12 counts them.</summary>
    public int EstimatedTokens => SkillPackage.EstimateTokens(Body);
}

/// <summary>How an assistant answers (tools design §1 row 21, §11.1): the RAG path or the agent loop.</summary>
public enum AssistantMode
{
    /// <summary>No direct tool and no skill, skills without tools, or every tool excluded: chat §4.1's RAG path, skills included statically.</summary>
    Rag,

    /// <summary>A tool linked directly, or a linked skill's served version links a tool the link does not exclude: the agent loop (tools §6, B-94).</summary>
    Agent,
}

/// <summary>
/// An assistant's linked skills at a config snapshot (tools design §3.5, §3.9, §5.1 layer 3; data-model §2.1
/// <c>AssistantVersions.Skills</c>), pure: each link resolved to the skill's served version in link order, whether the
/// assistant uses tools (the mode, never stored), and the <c>&lt;skill_content&gt;</c> blocks the RAG path appends to the
/// system prompt. Every linking assistant uses the served version, so a serve or rollback reaches the next turn after the
/// config outbox without a republish.
/// </summary>
public static class AssistantSkills
{
    /// <summary>V12 (tools design §3.9): the skill bodies of an assistant on the RAG path, in estimated tokens.</summary>
    public const int MaxRagTokens = 6_000;

    /// <summary><c>Settings.Tools.StaticSkillTokens</c>' code default (tools design §3.4, §3.9): an agent's static budget.</summary>
    public const int StaticSkillTokens = 4_000;

    /// <summary>
    /// How an agent includes its skills (tools design §3.9): every body statically while they total at most
    /// <paramref name="budget"/> estimated tokens, else all of them progressively (catalogue and <c>load_skill</c>; no mixing).
    /// </summary>
    public static SkillInclusion Inclusion(IReadOnlyList<IncludedSkill> skills, int budget = StaticSkillTokens) =>
        EstimatedTokens(skills) <= budget ? SkillInclusion.Static : SkillInclusion.Progressive;

    /// <summary>
    /// The progressive catalogue (tools design §6.2): <c>&lt;available_skills&gt;</c> with each skill's name and description in
    /// link order, the descriptions tag-neutralised (§3.8 <i>Trust</i>); empty without skills.
    /// </summary>
    public static string Catalogue(IReadOnlyList<IncludedSkill> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        if (skills.Count == 0)
        {
            return "";
        }

        var text = new StringBuilder("<available_skills>\n");
        foreach (var skill in skills)
        {
            text.Append("<skill><name>").Append(skill.Name).Append("</name><description>")
                .Append(PromptTags.Neutralise(skill.Description.ReplaceLineEndings(" ").Trim())).Append("</description></skill>\n");
        }

        return text.Append("</available_skills>").ToString();
    }

    /// <summary>
    /// Each link of <paramref name="published"/> with its skill's served version, in link order; a skill missing from the
    /// snapshot or not served yet is left out (nothing to include), and a skill linked twice counts once.
    /// </summary>
    public static IReadOnlyList<IncludedSkill> Served(PublishedVersionEntry? published, ToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return [.. Resolve(published, catalog).Select(l => new IncludedSkill(l.Skill.Id, l.Version.Id, l.Skill.Slug, l.Version.Label, l.Version.Instructions)
        {
            Description = l.Version.Description,
            Files = l.Version.Files,
        })];
    }

    /// <summary>
    /// Whether the assistant uses tools (data-model §2.1 <i>Mode</i>, admin design §4.5 <c>usesTools</c>): its version links a
    /// tool directly (<c>AssistantVersions.Tools</c>), or a linked skill's served version links a tool the link does not
    /// exclude. Decided on the links alone, not on the tools' state, so a tool server going down never switches an assistant
    /// between the RAG path and the agent loop.
    /// </summary>
    public static bool UsesTools(PublishedVersionEntry? published, ToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return published?.ToolIds.Count > 0 || Resolve(published, catalog).Any(l => l.Version.ToolIds.Any(t => !l.Link.ExcludedToolIds.Contains(t)));
    }

    /// <summary>The mode of tools design §11.1: <see cref="AssistantMode.Agent"/> exactly when <see cref="UsesTools"/>.</summary>
    public static AssistantMode Mode(PublishedVersionEntry? published, ToolCatalog catalog) =>
        UsesTools(published, catalog) ? AssistantMode.Agent : AssistantMode.Rag;

    /// <summary>The bodies' estimated tokens together (V12 on the RAG path, the static budget for the agent loop).</summary>
    public static int EstimatedTokens(IEnumerable<IncludedSkill> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        return skills.Sum(s => s.EstimatedTokens);
    }

    /// <summary>
    /// The static blocks (tools design §3.9, chat design §7.3): each body as <c>&lt;skill_content name="…"&gt;…&lt;/skill_content&gt;</c>
    /// in link order, separated by a blank line; empty without skills. Skill text is reviewed municipal content (§3.8
    /// <i>Trust</i>): it is never neutralised, and the format rules keep the reserved tags out of it (§3.1).
    /// </summary>
    public static string Blocks(IReadOnlyList<IncludedSkill> skills)
    {
        ArgumentNullException.ThrowIfNull(skills);
        var text = new StringBuilder();
        foreach (var skill in skills)
        {
            if (text.Length > 0)
            {
                text.Append("\n\n");
            }

            text.Append("<skill_content name=\"").Append(skill.Name).Append("\">\n").Append(skill.Body.Trim()).Append("\n</skill_content>");
        }

        return text.ToString();
    }

    private static IEnumerable<(AssistantSkillLink Link, SkillEntry Skill, SkillVersionEntry Version)> Resolve(PublishedVersionEntry? published, ToolCatalog catalog)
    {
        var seen = new HashSet<Guid>();
        foreach (var link in published?.Skills ?? [])
        {
            if (seen.Add(link.SkillId) && catalog.Skills.TryGetValue(link.SkillId, out var skill) && skill.ServedVersionId is { } served &&
                catalog.SkillVersions.TryGetValue(served, out var version) && version.SkillId == skill.Id)
            {
                yield return (link, skill, version);
            }
        }
    }
}
