using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Reports;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>The run and content-gap tools (admin design §18.4): <c>list_runs</c>, <c>get_run</c> and <c>get_content_gaps</c>.</summary>
public sealed partial class AdminToolRegistry
{
    // The source and knowledge base by name are the reads of the source and knowledge base routes.
    [AdminTool(AdminPolicies.Read, "ListRuns", "GetSource", "GetCollection")]
    private static async Task<AdminToolResult> ListRunsAsync(AdminToolCall call, CancellationToken ct)
    {
        var id = call.Id("id");
        var after = call.Text("after") is { } cursor ? Guid.Parse(cursor, CultureInfo.InvariantCulture) : (Guid?)null;
        var page = await RunEndpoints.ListAsync(call.Admin, id, after, call.Limit, ct);
        var (source, collection) = await RunOwnerAsync(call.Admin, id, ct);
        var content = new RunListContent(source, collection, [.. page.Items.Select(RunRow.Of)], page.Next);
        var level = await LevelAsync(call.Admin, [], [], [collection.Id!.Value], [source.Id!.Value], ct);
        return new AdminToolResult(call.Content(content), level, Links([source, collection]));
    }

    [AdminTool(AdminPolicies.Read, "GetRun", "GetSource", "GetCollection")]
    private static async Task<AdminToolResult> GetRunAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var run = await RunEndpoints.ReadAsync(admin, call.Id("id"), ct);
        var (source, collection) = await RunOwnerAsync(admin, run.SourceId, ct);
        var row = RunRow.Of(run.Run);
        var content = new RunContent(row, source, collection, run.PipelineVersionId, run.ScheduledFor,
            run.ContinuesRunId is { } from ? new RunRef(from, AdminRoutes.Run(from)) : null, run.CanContinue,
            run.Report is { } report ? Cut(WithoutFailureExamples(report)) : null);
        var level = await LevelAsync(admin, [], [], [collection.Id!.Value], [source.Id!.Value], ct);
        // A run has no name of its own: its link carries its source's, as Home's run items do.
        return new AdminToolResult(call.Content(content), level, Links([new AdminToolRef(row.Id, source.Name, row.Route), source, collection]));
    }

    [AdminTool(AdminPolicies.Read, "GetAssistantGaps")]
    private static async Task<AdminToolResult> GetContentGapsAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var (assistant, report) = await GapEndpoints.ReportAsync(admin, call.Id("id"), call.Date("from"), call.Date("to"), ct);
        var rows = Rows([.. report.Documents.Select(ContentGapToolRow.Of)], call.Limit);
        var self = new AdminToolRef(assistant.Id, assistant.Name, AdminRoutes.Assistant(assistant.Id, "quality"));
        var content = new ContentGapContent(self, report.From, report.To, report.Turns, report.NotFound, report.AnsweredGeneral, rows);
        // The knowledge bases the shown rows name; one no longer shared or deleted is not named.
        List<Guid> named = [.. rows.Items.Where(r => r.CollectionName is not null).Select(r => r.CollectionId).Distinct()];
        var level = await LevelAsync(admin, [assistant.Classification], [], named, [], ct);
        return new AdminToolResult(call.Content(content), level,
            Links([self, .. rows.Items.Where(r => r.CollectionRoute is not null).Select(r => new AdminToolRef(r.CollectionId, r.CollectionName!, r.CollectionRoute))]));
    }

    /// <summary>
    /// The report's JSON text for <c>get_run</c>: the <c>failures</c> section's example URLs left out and its counts kept, which
    /// keeps the report short (it is still cut at <see cref="MaxText"/>). A report without failures is the stored text.
    /// </summary>
    internal static string WithoutFailureExamples(JsonElement report)
    {
        if (report.ValueKind != JsonValueKind.Object || !report.TryGetProperty("failures", out var failures) || failures.ValueKind != JsonValueKind.Object)
        {
            return report.GetRawText();
        }

        var root = JsonNode.Parse(report.GetRawText())!.AsObject();
        var section = root["failures"]!.AsObject();
        if (section["byReason"] is JsonArray reasons)
        {
            foreach (var entry in reasons.OfType<JsonObject>())
            {
                entry.Remove("examples");
            }
        }

        if (section["brokenLinks"] is JsonObject broken)
        {
            broken.Remove("examples");
        }

        return root.ToJsonString();
    }

    /// <summary>A source of the caller's (the run route has checked the scope) and its knowledge base, as objects.</summary>
    private static async Task<(AdminToolRef Source, AdminToolRef Collection)> RunOwnerAsync(AdminContext admin, Guid sourceId, CancellationToken ct)
    {
        var owner = await (from s in SourceEndpoints.Scoped(admin).AsNoTracking()
                           join c in admin.Db.Collections.AsNoTracking() on s.CollectionId equals c.Id
                           where s.Id == sourceId
                           select new { s.Name, c.Id, CollectionName = c.Name }).SingleAsync(ct);
        return (new AdminToolRef(sourceId, owner.Name, AdminRoutes.Source(sourceId)), new AdminToolRef(owner.Id, owner.CollectionName, AdminRoutes.Collection(owner.Id)));
    }
}

/// <summary>A run's state and counters (the route's <see cref="RunSummary"/>) with its route.</summary>
public sealed record RunRow(Guid Id, string Route, string Kind, string Trigger, string State, string? Phase, int Added, int Updated, int Unchanged, int Deleted, int Failed,
    int ProposedDeletions, decimal CostUsd, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, RunProgress? Progress)
{
    public static RunRow Of(RunSummary r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.Id, AdminRoutes.Run(r.Id), r.Kind, r.Trigger, r.State, r.Phase, r.Added, r.Updated, r.Unchanged, r.Deleted, r.Failed, r.ProposedDeletions, r.CostUsd,
            r.StartedAt, r.FinishedAt, r.Progress);
    }
}

/// <summary>A run named by id only, with its route.</summary>
public sealed record RunRef(Guid Id, string Route);

/// <summary>
/// <c>list_runs</c>'s content: the source and its knowledge base, at most <c>limit</c> runs newest first, and <see cref="Next"/>,
/// the <c>after</c> value of the next page (null at the end). The route pages by keyset and counts nothing, so there is no total.
/// </summary>
public sealed record RunListContent(AdminToolRef Source, AdminToolRef Collection, IReadOnlyList<RunRow> Items, Guid? Next);

/// <summary>
/// <c>get_run</c>'s content: <c>GET /api/runs/{id}</c> with the source and knowledge base as objects, the run it continues with
/// its route, and the run's report as its JSON text without the failures' example URLs (<see cref="AdminToolRegistry.WithoutFailureExamples"/>),
/// cut at 8,000 characters.
/// </summary>
public sealed record RunContent(RunRow Run, AdminToolRef Source, AdminToolRef Collection, Guid? PipelineVersionId, DateTimeOffset? ScheduledFor, RunRef? ContinuesRun,
    bool CanContinue, string? Report);

/// <summary><c>get_content_gaps</c>'s content: the report of the period with at most <c>limit</c> of its nearest documents and their total.</summary>
public sealed record ContentGapContent(AdminToolRef Assistant, DateOnly From, DateOnly To, long Turns, long NotFound, long AnsweredGeneral,
    AdminToolRows<ContentGapToolRow> Documents);

/// <summary>
/// A nearest document of the report (the route's <see cref="ContentGapRow"/>) with <see cref="CollectionRoute"/>, its knowledge
/// base's page, where the caller can open the document (<see cref="CanOpen"/>).
/// </summary>
public sealed record ContentGapToolRow(Guid CollectionId, string? CollectionName, string? CollectionRoute, Guid DocumentId, string? DocumentTitle, bool NoHit, bool Deleted,
    bool NotShared, bool CanOpen, long NotFound, long AnsweredGeneral)
{
    public static ContentGapToolRow Of(ContentGapRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        return new(r.CollectionId, r.CollectionName, r.CanOpen ? AdminRoutes.Collection(r.CollectionId) : null, r.DocumentId, r.DocumentTitle, r.NoHit, r.Deleted,
            r.NotShared, r.CanOpen, r.NotFound, r.AnsweredGeneral);
    }
}
