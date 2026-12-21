using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// An assistant's audience of clients, shared by the assistant's own audience save and a client's assistants: the rules it
/// must meet and the write, and the gateway lists they check against, fetched before the write.
/// </summary>
public static class AssistantAudiences
{
    /// <summary>
    /// An app an assistant can be offered to: every client but the deployment's <c>admin-console</c>, the test panel's own (admin
    /// design §4.9), which the Access tab does not list (<c>GET /api/clients?apps=true</c>), so an audience must not hold it.
    /// </summary>
    internal static readonly Expression<Func<Client, bool>> IsApp =
        c => !(c.Kind == ClientKinds.Internal && c.Name == Client.AdminConsoleName && c.IsManagedByDeployment);

    private static readonly Func<Client, bool> IsAppRow = IsApp.Compile();

    /// <summary><see cref="IsApp"/> of a loaded or new client.</summary>
    internal static bool CanBeOffered(Client client) => IsAppRow(client);

    /// <summary>
    /// Makes <paramref name="clients"/> the assistant's audience within the caller's write: <see cref="CheckAudienceAsync"/>, then
    /// the rows and the assistant's stamp. Shared by the assistant's own audience save and a client's assistants
    /// (<c>POST /api/clients</c>, <c>PUT /api/clients/{id}/assistants</c>, admin design §5.9.1), where a client may be new in this
    /// write. Returns the audience before, for the audit entry.
    /// </summary>
    internal static async Task<List<Guid?>> ApplyAudienceAsync(AdminContext admin, GatewayModelCheck models, Assistant assistant, IReadOnlyList<Client> clients,
        CancellationToken ct)
    {
        await CheckAudienceAsync(admin, models, assistant, clients, ct);
        var ids = clients.Select(c => c.Id).ToList();
        var id = assistant.Id;
        var current = await admin.Db.AssistantAudiences.Where(a => a.AssistantId == id).ToListAsync(ct);
        var before = current.Select(a => a.SubjectId).ToList();
        admin.Db.AssistantAudiences.RemoveRange(current.Where(a => a.Kind != AssistantAudienceKinds.Client || !ids.Contains(a.SubjectId ?? Guid.Empty)));
        foreach (var client in ids.Where(c => !current.Any(a => a.Kind == AssistantAudienceKinds.Client && a.SubjectId == c)))
        {
            admin.Db.AssistantAudiences.Add(new AssistantAudience { AssistantId = id, Kind = AssistantAudienceKinds.Client, SubjectId = client });
        }

        // The aggregate root's stamp moves its xmin, so a concurrent audience save conflicts (admin design §4.3).
        assistant.UpdatedAt = admin.Now;
        assistant.UpdatedBy = admin.Actor;
        return before;
    }

    /// <summary>
    /// The rules of <paramref name="clients"/> as the assistant's audience: V7 and V9, for a published assistant its whole rule set
    /// and V8 at the gateway. Also run for the assistants a client offers when the client's ceiling or history changes (admin
    /// design §4.5, #700).
    /// </summary>
    internal static async Task CheckAudienceAsync(AdminContext admin, GatewayModelCheck models, Assistant assistant, IReadOnlyList<Client> clients, CancellationToken ct)
    {
        if (assistant.PublishedVersionId is { } published)
        {
            var version = await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == published, ct);
            // V36 is not re-checked on an audience or client change (admin §4.6: draft save, publish, restore, level change); the
            // published level was confirmed at publish, so it does not block this save.
            RuleProblems.Refuse(await AssistantRules.CheckAsync(admin, assistant, version, clients, ct, confirmGeneralKnowledge: true, asKey: models));
            await models.EnsureServableAsync(version.GatewayModel!, AssistantRules.Ceiling(assistant, clients), ct, assistant.GatewayKeyId);
        }
        else
        {
            RuleProblems.Refuse(await AssistantRules.AudienceRulesAsync(admin, assistant, clients, ct));
        }
    }

    /// <summary>
    /// Fetches, before the write and outside the config version lock (admin design §4.4, #696), the gateway list V8 and V39 will
    /// check <paramref name="assistant"/> (as read now) against with <paramref name="audience"/> (null: its audience now). The write
    /// reads the assistant again under the lock; a list it needs that differs is asked for there.
    /// </summary>
    internal static async Task WarmAsync(AdminContext admin, GatewayModelCheck models, Assistant assistant, IReadOnlyList<Client>? audience, CancellationToken ct)
    {
        var ceiling = AssistantRules.Ceiling(assistant, audience ?? await AssistantQueries.AudienceClientsAsync(admin, assistant.Id, ct));
        await models.WarmAsync([(ceiling, assistant.GatewayKeyId, assistant.DepartmentId)], ct);
    }
}
