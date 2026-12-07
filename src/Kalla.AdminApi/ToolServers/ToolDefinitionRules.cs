using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Access;

namespace Kalla.AdminApi.ToolServers;

/// <summary>
/// A tool definition's pin and approvals as the routes, the drift leader and Home read them: which definitions are superseded,
/// what an approved definition is (tools design §4.5), and the risk level its annotations give.
/// </summary>
public static class ToolDefinitionRules
{
    /// <summary>
    /// Whether <paramref name="definition"/> is superseded: neither the pinned definition nor newer than it. Its approvals no longer
    /// count (they are cleared when the pin moves, <see cref="ClearSupersededAsync"/>) and it cannot be approved again.
    /// </summary>
    internal static bool IsSuperseded(ToolDefinition definition, ToolDefinition? pinned) =>
        pinned is not null && definition.Id != pinned.Id && definition.CapturedAt <= pinned.CapturedAt;

    /// <summary>
    /// When a tool's pin moves to <paramref name="pinned"/>: the approvals of every other definition of the tool that is not newer
    /// than it are removed, so an approval counts only while its definition is the pinned one or newer (four eyes on every move).
    /// </summary>
    internal static async Task ClearSupersededAsync(Kalla.Infrastructure.Persistence.RagDbContext db, ToolDefinition pinned, CancellationToken ct)
    {
        var superseded = db.ToolDefinitions.Where(d => d.ToolId == pinned.ToolId && d.Id != pinned.Id && d.CapturedAt <= pinned.CapturedAt).Select(d => d.Id);
        db.ToolApprovals.RemoveRange(await db.ToolApprovals.Where(a => superseded.Contains(a.ToolDefinitionId)).ToListAsync(ct));
    }

    internal static string RiskOf(string? annotations) =>
        ToolRiskLevels.FromAnnotations(annotations is null ? ToolAnnotationsEntry.None : ToolCatalogReader.Annotations(annotations));

    internal static string RiskOf(ToolDefinition definition) => RiskOf(definition.Annotations);

    /// <summary>The definition with its approvals as the hub reads them, for the approval rule of tools design §4.5.</summary>
    internal static ToolDefinitionEntry Entry(ToolDefinition definition, IEnumerable<ToolApproval> approvals) =>
        new(definition.Id, definition.ToolId, definition.Description ?? "", default, ToolAnnotationsEntry.None, definition.PreRegistered,
            [.. approvals.Select(a => new ToolApprovalEntry(a.ApproverKind, a.Approver))]);
}
