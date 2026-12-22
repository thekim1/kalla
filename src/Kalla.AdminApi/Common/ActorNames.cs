using Microsoft.EntityFrameworkCore;

namespace Kalla.AdminApi.Common;

/// <summary>
/// People's names for the subject ids a page shows (who published, shared, approved, granted or uploaded; #1317, #1325):
/// each actor's latest name from the audit entries of the objects the caller is already reading (the index on entity type
/// and id), so a name is never shown beyond what the caller may read. An actor with no such entry keeps its id.
/// </summary>
public static class ActorNames
{
    /// <summary>The names of the actors of <paramref name="entities"/>' audit entries, by subject.</summary>
    public static async Task<IReadOnlyDictionary<string, string>> OfAsync(AdminContext admin, IEnumerable<(string EntityType, Guid Id)> entities,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(entities);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var group in entities.GroupBy(e => e.EntityType, StringComparer.Ordinal))
        {
            foreach (var (actor, name) in await OfAsync(admin, group.Key, group.Select(e => e.Id.ToString()), ct))
            {
                names.TryAdd(actor, name);
            }
        }

        return names;
    }

    /// <summary>
    /// The names of the actors of the audit entries of <paramref name="entityType"/> with one of <paramref name="entityIds"/>, by
    /// subject: for an object whose first entry has another id than its own (a site profile's creation, <c>level:host</c>).
    /// </summary>
    public static async Task<IReadOnlyDictionary<string, string>> OfAsync(AdminContext admin, string entityType, IEnumerable<string> entityIds, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(entityIds);
        var ids = entityIds.Distinct(StringComparer.Ordinal).ToList();
        var rows = await admin.Db.AuditLog.AsNoTracking()
            .Where(a => a.EntityType == entityType && ids.Contains(a.EntityId!) && a.ActorName != null)
            .GroupBy(a => new { a.Actor, a.ActorName })
            .Select(g => new { g.Key.Actor, g.Key.ActorName, Last = g.Max(a => a.Id) })
            .ToListAsync(ct);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows.OrderByDescending(r => r.Last))
        {
            names.TryAdd(row.Actor, row.ActorName!);
        }

        return names;
    }

    /// <summary>The name of <paramref name="actor"/> in <paramref name="names"/>, else null.</summary>
    public static string? Name(this IReadOnlyDictionary<string, string> names, string? actor) =>
        actor is not null && names.TryGetValue(actor, out var name) ? name : null;
}
