using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>The knowledge base tools (admin design §18.4): <c>list_collections</c>, <c>get_collection</c> and <c>list_sources</c>.</summary>
public sealed partial class AdminToolRegistry
{
    [AdminTool(AdminPolicies.Read, "ListCollections")]
    private static async Task<AdminToolResult> ListCollectionsAsync(AdminToolCall call, CancellationToken ct)
    {
        var limit = call.Limit;
        var page = call.Number("page") ?? 1;
        var view = call.Text("view") ?? "mine";
        var result = await CollectionEndpoints.ListAsync(call.Admin, new PageQuery { Page = page, PageSize = limit, Q = call.Text("q") }, view, ct);
        List<CollectionRow> rows = [.. result.Items.Select(CollectionRow.Of)];
        return new AdminToolResult(call.Content(new CollectionListContent(result.Total, page, view, rows)), Highest(rows.Select(r => r.Classification)),
            Links(rows.Select(r => new AdminToolRef(r.Id, r.Name, r.Route))));
    }

    [AdminTool(AdminPolicies.Read, "GetCollection")]
    private static async Task<AdminToolResult> GetCollectionAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var (detail, shared) = await CollectionEndpoints.ReadAsync(admin, call.Id("id"), ct);
        if (detail is null)
        {
            // A department it is shared with gets the shared summary the route answers, and nothing more (admin design §3.2).
            var row = CollectionRow.Of(shared!);
            return new AdminToolResult(call.Content(row), row.Classification, Links([new AdminToolRef(row.Id, row.Name, row.Route)]));
        }

        // The assistants that link it are of every department; only the caller's own have a page the caller can open.
        var own = (await admin.Departments().Select(d => d.Id).ToListAsync(ct)).ToHashSet();
        var usedBy = Rows([.. detail.UsedBy.Select(u => CollectionUserRow.Of(u, own.Contains(u.DepartmentId)))], call.Limit);
        var route = AdminRoutes.Collection(detail.Id);
        var content = new CollectionContent(detail.Id, detail.Name, route, detail.Slug, detail.Shared, detail.DepartmentId, detail.OwnerTeamId, detail.Classification,
            detail.EmbeddingProfileId, detail.RetrievalSettings, detail.PublishedAt, detail.SharedWith, detail.SharedWithDepartmentIds, detail.ContactName, detail.ContactEmail,
            detail.DocumentCount, usedBy, detail.UpdatedAt, detail.UpdatedBy, detail.GatewayKeyId);
        return new AdminToolResult(call.Content(content), Highest([detail.Classification, .. usedBy.Items.Select(u => u.Classification)]),
            Links([new AdminToolRef(detail.Id, detail.Name, route), .. usedBy.Items.Select(u => new AdminToolRef(u.Id, u.Name, u.Route))]));
    }

    [AdminTool(AdminPolicies.Read, "ListSources")]
    private static async Task<AdminToolResult> ListSourcesAsync(AdminToolCall call, CancellationToken ct)
    {
        var sources = await SourceEndpoints.ListAsync(call.Admin, call.Id("id"), ct);
        var rows = Rows([.. sources.Select(SourceRow.Of)], call.Limit);
        return new AdminToolResult(call.Content(rows), Highest(rows.Items.Select(r => r.Classification)),
            Links(rows.Items.Select(r => new AdminToolRef(r.Id, r.Name, r.Route))));
    }
}

/// <summary><c>list_collections</c>'s content: the page's rows, the total and the view listed.</summary>
public sealed record CollectionListContent(int Total, int Page, string View, IReadOnlyList<CollectionRow> Items);

/// <summary>
/// A knowledge base's list row (admin design §5.5.2) with its route. For one of another department (<see cref="Shared"/>) it is
/// the shared summary of §3.2, so <see cref="LastRun"/> and <see cref="LatestEvaluation"/> are null, as on the route.
/// </summary>
public sealed record CollectionRow(Guid Id, string Name, string Route, string Slug, bool Shared, Guid? DepartmentId, string DepartmentName, string Classification,
    DateTimeOffset? PublishedAt, string SharedWith, string? ContactName, string? ContactEmail, int DocumentCount, IReadOnlyList<string> Topics, CollectionRunRow? LastRun,
    CollectionEvaluation? LatestEvaluation)
{
    public static CollectionRow Of(CollectionSummary c)
    {
        ArgumentNullException.ThrowIfNull(c);
        return new(c.Id, c.Name, AdminRoutes.Collection(c.Id), c.Slug, c.Shared, c.DepartmentId, c.DepartmentName, c.Classification, c.PublishedAt, c.SharedWith,
            c.ContactName, c.ContactEmail, c.DocumentCount, c.Topics,
            c.LastRun is { } r ? new CollectionRunRow(r.Id, AdminRoutes.Run(r.Id), r.SourceId, r.State, r.StartedAt, r.FinishedAt) : null, c.LatestEvaluation);
    }
}

/// <summary>The latest run of any of a knowledge base's sources, with the run's route.</summary>
public sealed record CollectionRunRow(Guid Id, string Route, Guid SourceId, string State, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt);

/// <summary>
/// <c>get_collection</c>'s content for the owning department: <c>GET /api/collections/{id}</c>'s fields without the
/// concurrency token, with the assistants that link it as objects, at most <c>limit</c> of them with their total.
/// </summary>
public sealed record CollectionContent(
    Guid Id, string Name, string Route, string Slug, bool Shared, Guid? DepartmentId, Guid? OwnerTeamId, string Classification, Guid EmbeddingProfileId,
    JsonElement RetrievalSettings, DateTimeOffset? PublishedAt, string SharedWith, IReadOnlyList<Guid> SharedWithDepartmentIds, string? ContactName, string? ContactEmail,
    int DocumentCount, AdminToolRows<CollectionUserRow> UsedBy, DateTimeOffset UpdatedAt, string? UpdatedBy, Guid? GatewayKeyId);

/// <summary>An assistant that links the knowledge base; <see cref="Route"/> is null for another department's, whose page the caller cannot open.</summary>
public sealed record CollectionUserRow(Guid Id, string Name, string? Route, string Classification, string State, bool Published, bool Draft, Guid DepartmentId,
    string DepartmentName, IReadOnlyList<string> Topics)
{
    public static CollectionUserRow Of(CollectionUser u, bool own)
    {
        ArgumentNullException.ThrowIfNull(u);
        return new(u.Id, u.Name, own ? AdminRoutes.Assistant(u.Id) : null, u.Classification, u.State, u.Published, u.Draft, u.DepartmentId, u.DepartmentName, u.Topics);
    }
}

/// <summary>A source of <c>list_sources</c> with its route, live document count and latest run (with the run's route).</summary>
public sealed record SourceRow(Guid Id, string Name, string Route, string Type, string Classification, string State, int Documents, SourceRunRow? LastRun)
{
    public static SourceRow Of(SourceSummary s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Id, s.Name, AdminRoutes.Source(s.Id), s.Type, s.Classification, s.State, s.Documents,
            s.LastRun is { } r ? new SourceRunRow(r.Id, AdminRoutes.Run(r.Id), r.State, r.StartedAt, r.FinishedAt) : null);
    }
}

/// <summary>A source's latest run with its route.</summary>
public sealed record SourceRunRow(Guid Id, string Route, string State, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt);
