using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Collections;

/// <summary>
/// Access over MCP (admin design §3.2, knowledge design §4.2): the <c>CollectionAudiences</c> rows that let token callers
/// search a collection, as <c>mcp-client</c> clients and <c>groups</c> claim values. Department rows are refused until a
/// data-plane token carries departments.
/// </summary>
public static class CollectionAudienceEndpoints
{
    public const int MaxAudiences = 50;
    public const int MaxGroupLength = 256;

    public static RouteGroupBuilder MapCollectionAudiences(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var collections = api.MapGroup("/collections").WithTags("Collections");

        collections.MapPut("/{id:guid}/audiences", async (Guid id, CollectionAudiencesRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var saved = await admin.WriteAsync(async attempt =>
                {
                    var collection = await CollectionEndpoints.LoadAsync(admin, id, attempt);
                    admin.ExpectVersion(collection, request.Version);
                    var (clientIds, groups) = Parse(request.Audiences);
                    var clients = await admin.Db.Clients.AsNoTracking().Where(c => clientIds.Contains(c.Id) && c.Kind == ClientKinds.McpClient).ToListAsync(attempt);
                    if (clients.Count != clientIds.Count)
                    {
                        throw AdminFaults.Field("audiences", AdminErrorCodes.InvalidValue);
                    }

                    var below = clients.Where(c => Levels.Rank(c.ClassificationCeiling) < Levels.Rank(collection.Classification)).OrderBy(c => c.Name).Select(c => c.Name).ToList();
                    if (below.Count > 0)
                    {
                        AssistantEndpoints.Refuse([new RuleProblem(AdminErrorCodes.AudienceAboveCeiling,
                            new Dictionary<string, string> { ["level"] = collection.Classification }, below)]);
                    }

                    var rows = await admin.Db.CollectionAudiences.Where(a => a.CollectionId == id).ToListAsync(attempt);
                    var before = AuditOf(rows);
                    admin.Db.CollectionAudiences.RemoveRange(rows.Where(r => r.Kind == CollectionAudienceKinds.Client
                        ? !clientIds.Contains(r.SubjectId ?? Guid.Empty)
                        : r.Kind != CollectionAudienceKinds.Group || !groups.Contains(r.GroupValue ?? "")));
                    foreach (var client in clientIds.Where(c => !rows.Any(r => r.Kind == CollectionAudienceKinds.Client && r.SubjectId == c)))
                    {
                        admin.Db.CollectionAudiences.Add(new CollectionAudience { CollectionId = id, Kind = CollectionAudienceKinds.Client, SubjectId = client });
                    }

                    foreach (var group in groups.Where(g => !rows.Any(r => r.Kind == CollectionAudienceKinds.Group && r.GroupValue == g)))
                    {
                        admin.Db.CollectionAudiences.Add(new CollectionAudience { CollectionId = id, Kind = CollectionAudienceKinds.Group, GroupValue = group });
                    }

                    collection.UpdatedAt = admin.Now;
                    collection.UpdatedBy = admin.Actor;
                    return new AdminChange<Collection>(collection, "audience", AuditEntityTypes.Collection, collection.Id, before,
                        new CollectionAudienceAudit([.. clientIds.Order()], [.. groups.Order(StringComparer.Ordinal)], []))
                    {
                        DepartmentId = collection.DepartmentId, Classification = collection.Classification,
                    };
                }, ct);
                return await CollectionEndpoints.DetailAsync(admin, saved, ct);
            })
            .RequireAuthorization(AdminPolicies.Manage).WithName("SetCollectionAudiences")
            .WithSummary("The MCP clients and groups that may search a collection over /mcp (replaces the list)");

        return api;
    }

    /// <summary>The collection's audiences for its owning department's detail, clients with their names.</summary>
    public static async Task<IReadOnlyList<CollectionAudienceDto>> ListAsync(AdminContext admin, Guid collectionId, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        var rows = await (from a in admin.Db.CollectionAudiences.AsNoTracking()
                          where a.CollectionId == collectionId
                          join c in admin.Db.Clients.AsNoTracking() on a.SubjectId equals c.Id into named
                          from c in named.DefaultIfEmpty()
                          select new { a.Kind, a.SubjectId, a.GroupValue, ClientName = c == null ? null : c.Name }).ToListAsync(ct);
        return [.. rows
            .OrderBy(r => r.Kind == CollectionAudienceKinds.Client ? 0 : r.Kind == CollectionAudienceKinds.Group ? 1 : 2)
            .ThenBy(r => r.ClientName ?? r.GroupValue ?? r.SubjectId?.ToString(), StringComparer.Ordinal)
            .Select(r => r.Kind == CollectionAudienceKinds.Client
                ? new CollectionAudienceDto(r.Kind) { ClientId = r.SubjectId, ClientName = r.ClientName }
                : r.Kind == CollectionAudienceKinds.Group
                    ? new CollectionAudienceDto(r.Kind) { Group = r.GroupValue }
                    : new CollectionAudienceDto(r.Kind) { DepartmentId = r.SubjectId })];
    }

    private static (List<Guid> ClientIds, List<string> Groups) Parse(IReadOnlyList<CollectionAudienceEntry> audiences)
    {
        var clientIds = new List<Guid>();
        var groups = new List<string>();
        foreach (var entry in audiences)
        {
            switch (entry.Kind)
            {
                case CollectionAudienceKinds.Client when entry.ClientId is { } client && client != Guid.Empty && entry.Group is null:
                    clientIds.Add(client);
                    break;
                case CollectionAudienceKinds.Group when entry.ClientId is null && entry.Group?.Trim() is { Length: > 0 and <= MaxGroupLength } group:
                    groups.Add(group);
                    break;
                default:
                    throw AdminFaults.Field("audiences", AdminErrorCodes.InvalidValue);
            }
        }

        clientIds = [.. clientIds.Distinct()];
        groups = [.. groups.Distinct(StringComparer.Ordinal)];
        return clientIds.Count + groups.Count <= MaxAudiences ? (clientIds, groups) : throw AdminFaults.Field("audiences", AdminErrorCodes.InvalidValue);
    }

    private static CollectionAudienceAudit AuditOf(IEnumerable<CollectionAudience> rows) => new(
        [.. rows.Where(r => r.Kind == CollectionAudienceKinds.Client && r.SubjectId is not null).Select(r => r.SubjectId!.Value).Order()],
        [.. rows.Where(r => r.Kind == CollectionAudienceKinds.Group && r.GroupValue is not null).Select(r => r.GroupValue!).Order(StringComparer.Ordinal)],
        [.. rows.Where(r => r.Kind == CollectionAudienceKinds.Department && r.SubjectId is not null).Select(r => r.SubjectId!.Value).Order()]);
}

/// <summary>One audience of a collection: <c>clientId</c> and <c>clientName</c> for a client, <c>group</c> for a group.</summary>
public sealed record CollectionAudienceDto(string Kind)
{
    public Guid? ClientId { get; init; }
    public string? ClientName { get; init; }
    public string? Group { get; init; }
    public Guid? DepartmentId { get; init; }
}

/// <summary>
/// The audit of a save: clients and groups, and the <c>department</c> rows (written outside the admin API) that a save
/// replaces with the list, so that their removal is on record too.
/// </summary>
public sealed record CollectionAudienceAudit(IReadOnlyList<Guid> Clients, IReadOnlyList<string> Groups, IReadOnlyList<Guid> Departments);

public sealed record CollectionAudienceEntry(string Kind, Guid? ClientId, string? Group);

public sealed record CollectionAudiencesRequest : AdminRequest
{
    [Required, MaxLength(500)]
    public IReadOnlyList<CollectionAudienceEntry> Audiences { get; init; } = [];

    [Required]
    public string? Version { get; init; }
}
