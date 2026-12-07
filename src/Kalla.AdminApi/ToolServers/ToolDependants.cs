using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.ServiceDefaults;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Skills;

namespace Kalla.AdminApi.ToolServers;

/// <summary>
/// The re-checks of admin design §4.6 when a tool server or a tool changes under assistants that reach it (V5, V6 on a server
/// edit; V12 when a directly linked tool is disabled or its grant revoked; V13 on a tool's approval and a server's
/// <c>ContainsThirdPartyText</c>; V19 when a grant is revoked). The published version of each active assistant that reaches one of
/// the tools (directly, or through a served skill version's links less the link's exclusions) is checked before and after the
/// change, inside the same transaction; only the problems the change adds count, so an assistant that was already broken does
/// not block an unrelated change.
/// </summary>
public static class ToolDependants
{
    /// <summary>An assistant that reaches the tools, with its published version.</summary>
    public sealed record Reaching(Assistant Assistant, AssistantVersion Version);

    /// <summary>The active, published assistants whose published version reaches any of <paramref name="toolIds"/>.</summary>
    public static async Task<IReadOnlyList<Reaching>> ReachingAsync(AdminContext admin, IReadOnlyCollection<Guid> toolIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(toolIds);
        if (toolIds.Count == 0)
        {
            return [];
        }

        var ids = toolIds.ToList();
        var assistants = await admin.Db.Assistants.AsNoTracking()
            .Where(a => a.DeletedAt == null && a.State == AssistantStates.Active && a.PublishedVersionId != null).ToListAsync(ct);
        var versionIds = assistants.Select(a => a.PublishedVersionId!.Value).ToList();
        var versions = await admin.Db.AssistantVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToDictionaryAsync(v => v.Id, ct);
        // Each skill's served version's links to the tools.
        var served = await (from s in admin.Db.Skills.AsNoTracking()
                            join l in admin.Db.SkillVersionLinks.AsNoTracking() on s.ServedVersionId equals (Guid?)l.SkillVersionId
                            where ids.Contains(l.ToolId)
                            select new { SkillId = s.Id, l.ToolId }).ToListAsync(ct);
        var bySkill = served.ToLookup(s => s.SkillId, s => s.ToolId);
        return [.. assistants.Where(a => versions.ContainsKey(a.PublishedVersionId!.Value))
            .Select(a => new Reaching(a, versions[a.PublishedVersionId!.Value]))
            .Where(r => r.Version.Tools.Any(t => ids.Contains(t.ToolId)) ||
                        r.Version.Skills.Any(l => bySkill[l.SkillId].Any(t => !l.ExcludedToolIds.Contains(t))))
            .OrderBy(r => r.Assistant.Name, StringComparer.Ordinal)];
    }

    /// <summary>Each assistant's problems as published (<see cref="AssistantLinkRules.LinkProblemsAsync"/> as on publish).</summary>
    public static async Task<Dictionary<Guid, IReadOnlyList<RuleProblem>>> ProblemsAsync(AdminContext admin, IReadOnlyList<Reaching> reaching, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(reaching);
        var problems = new Dictionary<Guid, IReadOnlyList<RuleProblem>>();
        foreach (var r in reaching)
        {
            problems[r.Assistant.Id] = await AssistantLinkRules.LinkProblemsAsync(admin, r.Assistant, r.Version, publishing: true, ct);
        }

        return problems;
    }

    /// <summary>
    /// The assistants with problems now that they did not have in <paramref name="before"/> (the change is saved in the transaction
    /// already), each with only those new problems.
    /// </summary>
    public static async Task<IReadOnlyList<BrokenAssistant>> NewProblemsAsync(AdminContext admin, IReadOnlyList<Reaching> reaching,
        IReadOnlyDictionary<Guid, IReadOnlyList<RuleProblem>> before, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(before);
        var after = await ProblemsAsync(admin, reaching, ct);
        var broken = new List<BrokenAssistant>();
        foreach (var r in reaching)
        {
            var old = before.TryGetValue(r.Assistant.Id, out var list) ? list.Select(Key).ToHashSet(StringComparer.Ordinal) : [];
            var added = after[r.Assistant.Id].Where(p => !old.Contains(Key(p))).ToList();
            if (added.Count > 0)
            {
                broken.Add(new(r.Assistant.Id, r.Assistant.Name, added));
            }
        }

        return broken;
    }

    /// <summary><c>tool_change_breaks_assistants</c>, naming each assistant in <c>affected</c> and its new problems in <c>assistants</c>.</summary>
    public static ApiFaultException Refusal(IReadOnlyList<BrokenAssistant> broken)
    {
        ArgumentNullException.ThrowIfNull(broken);
        return AdminFaults.Of(AdminErrorCodes.ToolChangeBreaksAssistants, null, new Dictionary<string, object?>
        {
            ["affected"] = broken.Select(b => b.Name).ToList(),
            ["assistants"] = Dto(broken),
        });
    }

    public static IReadOnlyList<BrokenAssistantDto> Dto(IReadOnlyList<BrokenAssistant> broken) =>
        [.. broken.Select(b => new BrokenAssistantDto(b.Id, b.Name, [.. b.Problems.Select(ProblemDto.Of)]))];

    private static string Key(RuleProblem p) => p.Code.Code + "|" + string.Join("\u001f", p.Affected.Order(StringComparer.Ordinal));
}

/// <summary>An assistant a tool change would break (or, for a withdrawal, has broken), with its new problems.</summary>
public sealed record BrokenAssistantDto(Guid Id, string Name, IReadOnlyList<ProblemDto> Problems);
