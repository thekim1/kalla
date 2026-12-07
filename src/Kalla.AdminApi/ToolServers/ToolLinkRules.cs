using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Skills;

namespace Kalla.AdminApi.ToolServers;

/// <summary>
/// The tools an assistant version links directly, without a skill (<c>AssistantVersions.Tools</c>; tools design §5.1 layer 2,
/// user 2026-11-30; admin design V12's tool part): at most 20, each active, allowed and granted to the assistant's department
/// (<c>ToolDepartmentGrants</c>, or <c>AllDepartments</c>). The rules a direct tool shares with a skill's tools (V5, V6, V13,
/// V14) are <see cref="SkillRules.AssistantProblemsAsync"/>'s, over both.
/// </summary>
public static class ToolLinkRules
{
    /// <summary>
    /// V12's tool part: <c>too_many_tools</c> above <see cref="AssistantVersion.MaxTools"/> distinct tools; <c>tool_not_granted</c>
    /// listing each tool (as <c>server/name</c>, or its id when it does not exist) that is missing, removed, not active, not
    /// allowed, or granted neither to the assistant's department nor to all departments. None without direct links.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> ProblemsAsync(AdminContext admin, Assistant assistant, AssistantVersion version, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        var ids = ToolLink.Ids(version.Tools).Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var problems = new List<RuleProblem>();
        if (ids.Count > AssistantVersion.MaxTools)
        {
            problems.Add(new(AdminErrorCodes.TooManyTools, null, []));
        }

        var tools = await (from t in admin.Db.Tools.AsNoTracking()
                           join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                           where ids.Contains(t.Id)
                           select new { t.Id, t.Name, t.State, t.IsAllowed, t.AllDepartments, Server = s.Slug }).ToDictionaryAsync(t => t.Id, ct);
        var granted = await GrantedAsync(admin.Db, assistant.DepartmentId, ids, ct);
        var refused = ids.Where(id => !tools.TryGetValue(id, out var tool) || tool.State != ToolStates.Active || !tool.IsAllowed || !granted.Contains(id))
            .Select(id => tools.TryGetValue(id, out var tool) ? $"{tool.Server}/{tool.Name}" : id.ToString()).ToList();
        if (refused.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolNotGranted, null, refused));
        }

        return problems;
    }

    /// <summary>
    /// The tools of <paramref name="toolIds"/> granted to <paramref name="departmentId"/> (tools design §5.1 layer 1): a
    /// <c>ToolDepartmentGrants</c> row for it, or <c>AllDepartments</c>. Their state is not considered.
    /// </summary>
    public static async Task<HashSet<Guid>> GrantedAsync(Kalla.Infrastructure.Persistence.RagDbContext db, Guid departmentId, IReadOnlyList<Guid> toolIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(toolIds);
        if (toolIds.Count == 0)
        {
            return [];
        }

        var grants = db.ToolDepartmentGrants.Where(g => g.DepartmentId == departmentId).Select(g => g.ToolId);
        return (await db.Tools.AsNoTracking().Where(t => toolIds.Contains(t.Id) && (t.AllDepartments || grants.Contains(t.Id)))
            .Select(t => t.Id).ToListAsync(ct)).ToHashSet();
    }
}
