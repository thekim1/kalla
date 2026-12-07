using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Skills;

/// <summary>
/// The skill rules of the admin API (tools design §3.4–§3.6, §3.10; admin design V4, V18, V19): the draft's cross-rules (tool
/// links visible to the department, the skill's level ≥ each tool's result level, enough test questions to publish), serve's
/// re-check of every assistant whose published version links the skill (with <see cref="AssistantLinkRules"/>), and which
/// skills a department may link. An assistant version's own link rules are <see cref="AssistantLinkRules"/>.
/// </summary>
public static class SkillRules
{
    /// <summary>
    /// The draft's problems: the format rules again (the draft may predate a rule), V19 (each linked tool exists, is not removed,
    /// and is granted to the skill's department, or to all departments; a platform skill only links the latter), V4's
    /// <c>skill_below_link</c>, and when <paramref name="publishing"/> at least 5 test questions with one negative.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> CheckAsync(AdminContext admin, Skill skill, SkillVersion draft, bool publishing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(draft);
        var problems = new List<RuleProblem>();
        var files = await admin.Db.SkillVersionFiles.AsNoTracking().Where(f => f.SkillVersionId == draft.Id)
            .Select(f => new SkillFileInput(f.Path, f.Content)).ToListAsync(ct);
        var toolIds = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == draft.Id).Select(l => l.ToolId).ToListAsync(ct);
        var evals = JsonNode.Parse(string.IsNullOrWhiteSpace(draft.TestQuestions) ? "{}" : draft.TestQuestions);
        problems.AddRange(SkillPackage.Check(new(skill.Slug, draft.Description, draft.Instructions, files, toolIds.Count, evals))
            .Select(p => new RuleProblem(AdminErrorCodes.SkillFormat, new Dictionary<string, string> { ["rule"] = p.Rule, ["field"] = p.Field }, [])));

        var tools = await (from t in admin.Db.Tools.AsNoTracking()
                           join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                           where toolIds.Contains(t.Id)
                           select new { t.Id, t.Name, t.State, t.AllDepartments, Server = s.Slug, s.ResultClassification }).ToListAsync(ct);
        var granted = skill.DepartmentId is { } department
            ? (await admin.Db.ToolDepartmentGrants.AsNoTracking().Where(g => g.DepartmentId == department && toolIds.Contains(g.ToolId)).Select(g => g.ToolId).ToListAsync(ct)).ToHashSet()
            : [];
        var invisible = toolIds.Where(id => tools.SingleOrDefault(t => t.Id == id) is not { } tool || tool.State == ToolStates.Removed ||
            !(tool.AllDepartments || granted.Contains(id))).ToList();
        if (invisible.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolGrantMissing, null,
                [.. invisible.Select(id => tools.SingleOrDefault(t => t.Id == id) is { } t ? $"{t.Server}/{t.Name}" : id.ToString())]));
        }

        // V4 (tools design §3.10): the skill's level is at least what each linked tool's server returns.
        var level = SkillManifest.ClassificationOf(draft.Manifest) ?? skill.Classification;
        var above = tools.Where(t => !Kalla.Domain.Access.Levels.AtMost(t.ResultClassification, level)).ToList();
        if (above.Count > 0)
        {
            var highest = above.Select(t => t.ResultClassification).MaxBy(Levels.Rank)!;
            problems.Add(new(AdminErrorCodes.SkillBelowLink, new Dictionary<string, string> { ["level"] = highest }, [.. above.Select(t => $"{t.Server}/{t.Name}")]));
        }

        if (publishing)
        {
            var (count, _) = SkillPackage.CheckTestQuestions(evals);
            if (count.Total < SkillPackage.MinTestQuestionsToPublish || count.Negative < 1)
            {
                problems.Add(new(AdminErrorCodes.SkillTestsTooFew, new Dictionary<string, string>
                {
                    ["total"] = count.Total.ToString(CultureInfo.InvariantCulture), ["negative"] = count.Negative.ToString(CultureInfo.InvariantCulture),
                }, []));
            }
        }

        return problems;
    }

    /// <summary>The editor's advice (tools design §3.1): a description above 300 characters, a body above 12,000. Never a refusal.</summary>
    public static IEnumerable<RuleProblem> Advice(SkillVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (version.Description.Length > SkillPackage.DescriptionWarning)
        {
            yield return new(AdminErrorCodes.SkillFormat, new Dictionary<string, string>
            {
                ["rule"] = $"a description above {SkillPackage.DescriptionWarning} characters is paid on every progressive agent call", ["field"] = "description",
            }, []);
        }

        if (version.Instructions.Length > SkillPackage.BodyWarning)
        {
            yield return new(AdminErrorCodes.SkillFormat, new Dictionary<string, string>
            {
                ["rule"] = $"a body above {SkillPackage.BodyWarning} characters rarely fits the static budget", ["field"] = "instructions",
            }, []);
        }
    }

    /// <summary>
    /// V18: the assistants (active, not deleted) whose published version links <paramref name="skill"/>, each with the problems
    /// it would have with <paramref name="candidate"/> served (V4, V5, V6, V12, V13, V14); only those with a problem.
    /// </summary>
    public static async Task<IReadOnlyList<BrokenAssistant>> ServeProblemsAsync(AdminContext admin, Skill skill, SkillVersion candidate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(candidate);
        var assistants = await admin.Db.Assistants.AsNoTracking()
            .Where(a => a.DeletedAt == null && a.State == AssistantStates.Active && a.PublishedVersionId != null).ToListAsync(ct);
        var versionIds = assistants.Select(a => a.PublishedVersionId!.Value).ToList();
        var versions = (await admin.Db.AssistantVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToListAsync(ct))
            .Where(v => v.Skills.Any(l => l.SkillId == skill.Id)).ToDictionary(v => v.Id);
        var broken = new List<BrokenAssistant>();
        foreach (var assistant in assistants.Where(a => versions.ContainsKey(a.PublishedVersionId!.Value)).OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            var problems = await AssistantLinkRules.AssistantProblemsAsync(admin, assistant, versions[assistant.PublishedVersionId!.Value],
                new Dictionary<Guid, SkillVersion> { [skill.Id] = candidate }, ct);
            if (problems.Count > 0)
            {
                broken.Add(new(assistant.Id, assistant.Name, problems));
            }
        }

        return broken;
    }

    /// <summary>
    /// The skills of <paramref name="skillIds"/> that an assistant of <paramref name="departmentId"/> may link (V12, tools design
    /// §3.6): its department's own, those shared with it, and platform skills.
    /// </summary>
    public static async Task<HashSet<Guid>> UsableAsync(Kalla.Infrastructure.Persistence.RagDbContext db, Guid departmentId, IReadOnlyList<Guid> skillIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(skillIds);
        if (skillIds.Count == 0)
        {
            return [];
        }

        var shared = db.SkillShares.Where(s => s.DepartmentId == departmentId).Select(s => s.SkillId);
        return (await db.Skills.AsNoTracking()
            .Where(s => skillIds.Contains(s.Id) && (s.DepartmentId == null || s.DepartmentId == departmentId || shared.Contains(s.Id)))
            .Select(s => s.Id).ToListAsync(ct)).ToHashSet();
    }
}
