using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// The assistant reads other features share: the caller's assistants (<see cref="Scoped"/>, <see cref="LoadAsync"/>), the
/// list and detail shapes, an assistant's audience, and the platform settings the assistant page shows.
/// </summary>
public static class AssistantQueries
{
    internal static IQueryable<Assistant> Scoped(AdminContext admin)
    {
        var departments = admin.Departments().Select(d => d.Id);
        return admin.Db.Assistants.Where(a => departments.Contains(a.DepartmentId));
    }

    internal static async Task<Assistant> LoadAsync(AdminContext admin, Guid id, CancellationToken ct, bool tracked = true) =>
        await (tracked ? Scoped(admin) : Scoped(admin).AsNoTracking()).SingleOrDefaultAsync(a => a.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);

    internal static async Task CheckTeamAsync(AdminContext admin, Guid departmentId, Guid? teamId, CancellationToken ct)
    {
        if (teamId is { } team && !await admin.Db.Teams.AnyAsync(t => t.Id == team && t.DepartmentId == departmentId, ct))
        {
            throw AdminFaults.Field("ownerTeamId", AdminErrorCodes.InvalidValue);
        }
    }

    internal static Task<List<Client>> AudienceClientsAsync(AdminContext admin, Guid assistantId, CancellationToken ct)
    {
        var ids = admin.Db.AssistantAudiences.Where(a => a.AssistantId == assistantId && a.Kind == AssistantAudienceKinds.Client).Select(a => a.SubjectId);
        return admin.Db.Clients.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct);
    }

    /// <summary>
    /// A page of the assistants in the caller's departments by name, <c>q</c> matching the name or the slug: the query of
    /// <c>GET /api/assistants</c> and of the admin assistant's <c>list_assistants</c> (admin design §18.3).
    /// </summary>
    internal static async Task<PageDto<AssistantSummary>> ListAsync(AdminContext admin, PageQuery page, CancellationToken ct)
    {
        var query = Scoped(admin);
        if (!string.IsNullOrWhiteSpace(page.Q))
        {
            var q = Like.Contains(page.Q.Trim());
            query = query.Where(a => EF.Functions.ILike(a.Name, q, Like.EscapeCharacter) || EF.Functions.ILike(a.Slug, q, Like.EscapeCharacter));
        }

        var total = await query.CountAsync(ct);
        return new PageDto<AssistantSummary>(await SummariesAsync(admin, query.OrderBy(a => a.Name).Skip(page.Skip).Take(page.Take), ct), total);
    }

    /// <summary>
    /// The list rows of <paramref name="query"/> (admin design §5.5.4), in grouped queries for the page: the knowledge bases and
    /// model of the published version, else the draft; the published version's number, date and general knowledge; and the
    /// questions (<c>AssistantDailyTotals.Messages</c>) of the last 7 Europe/Stockholm days, today included.
    /// </summary>
    private static async Task<List<AssistantSummary>> SummariesAsync(AdminContext admin, IQueryable<Assistant> query, CancellationToken ct)
    {
        var rows = await query.Select(a => new { a.Id, a.Slug, a.Name, a.DepartmentId, a.Classification, a.State, a.PublishedVersionId, a.DraftVersionId })
            .ToListAsync(ct);
        var versionIds = rows.Select(r => r.PublishedVersionId ?? r.DraftVersionId).OfType<Guid>().ToList();
        var versions = await admin.Db.AssistantVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id))
            .Select(v => new { v.Id, v.Number, v.GatewayModel, v.QuerySteps, v.CollectionLinks, v.PublishedAt })
            .ToDictionaryAsync(v => v.Id, ct);
        var collections = await CollectionNamesAsync(admin, [.. versions.Values.SelectMany(v => v.CollectionLinks).Select(l => l.CollectionId).Distinct()], ct);
        var closed = await ClosedSources.VisibleAsync(admin, collections.Keys, ct);
        var ids = rows.Select(r => r.Id).ToList();
        var today = StockholmTime.DayOf(admin.Now);
        var firstDay = today.AddDays(-6);
        var questions = await admin.Db.AssistantDailyTotals.AsNoTracking().Where(t => ids.Contains(t.AssistantId) && t.Day >= firstDay && t.Day <= today)
            .GroupBy(t => t.AssistantId).Select(g => new { g.Key, Messages = g.Sum(t => t.Messages) })
            .ToDictionaryAsync(g => g.Key, g => g.Messages, ct);
        return
        [
            .. rows.Select(a =>
            {
                var shown = (a.PublishedVersionId ?? a.DraftVersionId) is { } id ? versions.GetValueOrDefault(id) : null;
                var published = a.PublishedVersionId is { } p ? versions.GetValueOrDefault(p) : null;
                return new AssistantSummary(a.Id, a.Slug, a.Name, a.DepartmentId, a.Classification, a.State, published is not null, a.DraftVersionId is not null,
                    published is null ? null : GeneralKnowledgeOf(published.QuerySteps),
                    [.. (shown?.CollectionLinks ?? []).Where(l => collections.ContainsKey(l.CollectionId)).Select(l => new AssistantCollectionRef(l.CollectionId, collections[l.CollectionId]))],
                    shown?.GatewayModel, published?.Number, published?.PublishedAt, questions.GetValueOrDefault(a.Id))
                {
                    ClosedHosts = ClosedSources.HostsOf(closed, shown?.CollectionLinks ?? []),
                };
            }),
        ];
    }

    /// <summary>
    /// The names of the linked knowledge bases among <paramref name="ids"/> that are not deleted: named only when the caller may
    /// see them (their departments' or shared with them); another department's unshared one shows its id.
    /// </summary>
    internal static async Task<Dictionary<Guid, string>> CollectionNamesAsync(AdminContext admin, List<Guid> ids, CancellationToken ct)
    {
        var departments = admin.Departments().Select(d => d.Id);
        var shared = CollectionSharing.SharedWith(admin.Db, departments).Select(c => c.Id);
        return await admin.Db.Collections.AsNoTracking().Where(c => ids.Contains(c.Id) && c.DeletedAt == null)
            .Select(c => new { c.Id, Name = (c.DepartmentId != null && departments.Contains(c.DepartmentId.Value)) || shared.Contains(c.Id) ? c.Name : null })
            .ToDictionaryAsync(c => c.Id, c => c.Name ?? c.Id.ToString(), ct);
    }

    internal static async Task<AssistantDto> DetailAsync(AdminContext admin, Assistant a, CancellationToken ct)
    {
        var versions = await admin.Db.AssistantVersions.AsNoTracking().Where(v => v.Id == a.PublishedVersionId || v.Id == a.DraftVersionId)
            .Select(v => new { v.Id, v.Number, v.UpdatedAt, v.Version, v.QuerySteps, v.Skills, v.Tools, v.CollectionLinks }).ToListAsync(ct);
        List<CollectionLink> links = [.. versions.SelectMany(v => v.CollectionLinks)];
        var closed = await ClosedSources.VisibleAsync(admin, CollectionLink.Ids(links), ct);
        var published = versions.SingleOrDefault(v => v.Id == a.PublishedVersionId);
        var draft = versions.SingleOrDefault(v => v.Id == a.DraftVersionId);
        var audiences = await admin.Db.AssistantAudiences.AsNoTracking().Where(x => x.AssistantId == a.Id && x.Kind == AssistantAudienceKinds.Client)
            .Select(x => x.SubjectId!.Value).ToListAsync(ct);
        return new AssistantDto(a.Id, a.Slug, a.Name, a.Description, a.ContactName, a.ContactEmail, a.DepartmentId, a.OwnerTeamId, a.Classification, a.HistoryMode,
            a.RetentionDays, a.State, published?.Number,
            draft is null ? null : new DraftInfo(draft.Number, draft.UpdatedAt, published is not null && draft.Number < published.Number, draft.Version.ToString(CultureInfo.InvariantCulture)),
            audiences, a.UpdatedAt, a.UpdatedBy, a.Version.ToString(CultureInfo.InvariantCulture), published is null ? null : GeneralKnowledgeOf(published.QuerySteps),
            await RerankersAsync(admin, ct), await AnswerCeilingAsync(admin, ct), a.GatewayKeyId,
            published is not null && await AssistantLinkRules.UsesToolsAsync(admin, published.Skills, published.Tools, ct)) // derived, never written (admin design §4.5)
        {
            ClosedHosts = ClosedSources.HostsOf(closed, links),
        };
    }

    /// <summary>The platform answer ceiling <c>Settings.Chat.MaxAnswerTokens</c> (chat §6.3), null when unset: the Draft tab shows it when lower.</summary>
    public static async Task<int?> AnswerCeilingAsync(AdminContext admin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        return Kalla.Answering.Chat.PlatformChatSettings.AnswerCeilingOf(await admin.Db.Settings.AsNoTracking().Select(s => s.Chat).SingleOrDefaultAsync(ct));
    }

    /// <summary>
    /// The <c>retrieval.rerank</c> values the platform has a model for (B-16): <c>chat</c> while <c>Settings.Retrieval.rerankModel</c>
    /// is set, <c>gateway</c> while <c>gatewayRerankModel</c> is. Empty on most deployments (rerank is optional): the
    /// assistant page then disables the rerank choice with a hint.
    /// </summary>
    public static async Task<IReadOnlyList<string>> RerankersAsync(AdminContext admin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        var retrieval = await admin.Db.Settings.AsNoTracking().Select(s => s.Retrieval).SingleOrDefaultAsync(ct);
        var json = JsonNode.Parse(string.IsNullOrWhiteSpace(retrieval) ? "{}" : retrieval) as JsonObject;
        static bool Set(JsonNode? node) => node is JsonValue v && v.GetValueKind() == JsonValueKind.String && !string.IsNullOrWhiteSpace(v.GetValue<string>());
        List<string> available = [];
        if (Set(json?["rerankModel"]))
        {
            available.Add(Kalla.Domain.Retrieval.RerankerKinds.ChatModel);
        }

        if (Set(json?["gatewayRerankModel"]))
        {
            available.Add(Kalla.Domain.Retrieval.RerankerKinds.Gateway);
        }

        return available;
    }

    /// <summary>
    /// <c>Settings.Chat.defaultSystemPrompt</c> (P1b item 39): the saved text, also when an admin emptied it; the code default
    /// when the key is missing (a <c>Settings</c> row from before the key existed, or none yet).
    /// </summary>
    public static async Task<string> DefaultSystemPromptAsync(AdminContext admin, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        return ChatDefaults.SystemPromptFrom(await admin.Db.Settings.AsNoTracking().Select(s => s.Chat).SingleOrDefaultAsync(ct));
    }

    /// <summary>A version's <c>answer.generalKnowledge</c> (admin design §5.5.4 badge): the stored value, <c>off</c> when unset or unknown.</summary>
    public static string GeneralKnowledgeOf(string querySteps) =>
        Kalla.Answering.Chat.GeneralKnowledgeLevels.ToValue(Kalla.Answering.Chat.AssistantChatSettings.Parse(querySteps).GeneralKnowledge);
}
