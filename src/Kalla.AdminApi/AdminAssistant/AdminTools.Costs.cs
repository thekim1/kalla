using System.Globalization;
using System.Text.Json;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Admin;
using Kalla.Infrastructure.Access;
using Kalla.AdminApi.Organisation;
using Kalla.AdminApi.Reports;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>The cost and access tools (admin design §18.4): <c>get_object_costs</c>, <c>get_cost_report</c> and <c>explain_access</c>.</summary>
public sealed partial class AdminToolRegistry
{
    // Cost figures alone are internal (admin design §8.6); the objects they name raise the level to theirs.
    [AdminTool(AdminPolicies.Read, "GetAssistantCosts", "GetCollectionCosts")]
    private static async Task<AdminToolResult> GetObjectCostsAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var (id, from, to, granularity, limit) = (call.Id("id"), call.Date("from"), call.Date("to"), call.Text("granularity"), call.Limit);
        if (call.Text("kind") == CostEndpoints.CollectionKind)
        {
            // The owning department only: the route answers 404 to a department it is shared with (§3.2, §8.6).
            var (collection, costs) = await CostEndpoints.CollectionCostsAsync(admin, id, from, to, granularity, ct);
            var kb = new AdminToolRef(collection.Id, collection.Name, AdminRoutes.Collection(collection.Id, "overview"));
            return new AdminToolResult(
                call.Content(new ObjectCostContent(CostEndpoints.CollectionKind, kb, costs.From, costs.To, costs.Granularity, costs.Totals, Rows(costs.Rows, limit), null)),
                Highest([Classification.Internal, collection.Classification]), Links([kb]));
        }

        var (assistant, assistantCosts) = await CostEndpoints.AssistantCostsAsync(admin, id, from, to, granularity, ct);
        // A deleted assistant keeps its cost but has no page.
        var self = new AdminToolRef(assistant.Id, assistant.Name, assistant.DeletedAt is null ? AdminRoutes.Assistant(assistant.Id, "usage") : null);
        return new AdminToolResult(
            call.Content(new ObjectCostContent(CostEndpoints.AssistantKind, self, assistantCosts.From, assistantCosts.To, assistantCosts.Granularity, assistantCosts.Totals,
                Rows(assistantCosts.Rows, limit), Rows(assistantCosts.Outcomes, limit))),
            Highest([Classification.Internal, assistant.Classification]), Links([self]));
    }

    [AdminTool(AdminPolicies.Manage, "GetCosts")]
    private static async Task<AdminToolResult> GetCostReportAsync(AdminToolCall call, CancellationToken ct)
    {
        var admin = call.Admin;
        var department = call.Text("departmentId") is { } only ? Guid.Parse(only, CultureInfo.InvariantCulture) : (Guid?)null;
        var report = await CostEndpoints.ReportAsync(admin, call.Date("from"), call.Date("to"), call.Text("granularity"), department, call.Text("kind"), ct);
        var rows = Rows([.. report.Rows.Select(CostReportRow.Of)], call.Limit);
        var content = new CostReportContent(AdminRoutes.Costs, report.From, report.To, report.Granularity, report.Totals, rows);
        List<Guid> Named(string kind) => [.. rows.Items.Where(r => r.Kind == kind && r.ObjectName is not null).Select(r => r.ObjectId).Distinct()];
        var level = await LevelAsync(admin, [Classification.Internal], Named(CostEndpoints.AssistantKind), Named(CostEndpoints.CollectionKind), [], ct);
        return new AdminToolResult(call.Content(content), level,
            Links(rows.Items.Where(r => r.ObjectRoute is not null).Select(r => new AdminToolRef(r.ObjectId, r.ObjectName!, r.ObjectRoute))));
    }

    [AdminTool(AdminPolicies.Manage, "ExplainAccess")]
    private static async Task<AdminToolResult> ExplainAccessAsync(AdminToolCall call, CancellationToken ct)
    {
        var subject = call.Arguments.GetProperty("subject");
        List<T>? Values<T>(string name, Func<JsonElement, T> item) =>
            subject.TryGetProperty(name, out var list) ? [.. list.EnumerateArray().Select(item)] : null;
        var action = call.Text("action") is { } named ? Enum.Parse<RagAction>(named) : RagAction.Chat;
        var request = new ExplainAccessRequest
        {
            ClientId = call.Id("clientId"),
            AssistantId = call.Id("assistantId"),
            Action = action,
            Subject = new ExplainSubject
            {
                Kind = subject.GetProperty("kind").GetString()!,
                Id = subject.GetProperty("id").GetString()!,
                Departments = Values("departments", d => Guid.Parse(d.GetString()!, CultureInfo.InvariantCulture)),
                Groups = Values("groups", g => g.GetString()!),
                Permissions = Values("permissions", p => p.GetString()!),
            },
        };
        var (assistant, client, explanation) = await ExplainAccessEndpoints.ExplainAsync(call.Admin, call.Service<PolicySnapshotStore>(), call.Service<IAccessPolicy>(),
            request, ct);
        // Clients are the platform admin's pages; an assistant's clients are seen on its Access tab, as get_assistant links them.
        var route = AdminRoutes.Assistant(assistant.Id, "access");
        var self = new AdminToolRef(assistant.Id, assistant.Name, route);
        var content = new AccessExplanationContent(self, client is null ? null : new AdminToolRef(client.Id, client.Name, route), action.ToString(), explanation.Allowed,
            explanation.Step, explanation.Reason, explanation.Status, explanation.EffectiveLevel, explanation.MaxResidency, explanation.ConfigVersion);
        return new AdminToolResult(call.Content(content), Highest([assistant.Classification]), Links([self]));
    }
}

/// <summary>
/// <c>get_object_costs</c>'s content: the assistant or knowledge base, the period, the totals, and at most <c>limit</c> cost rows
/// (and, for an assistant, outcome rows) with their totals.
/// </summary>
public sealed record ObjectCostContent(string Kind, AdminToolRef Target, DateOnly From, DateOnly To, string Granularity, CostTotals Totals, AdminToolRows<CostRow> Rows,
    AdminToolRows<OutcomeCostRow>? Outcomes);

/// <summary><c>get_cost_report</c>'s content: the Costs page's route, the period, the totals and at most <c>limit</c> rows with their total.</summary>
public sealed record CostReportContent(string Route, DateOnly From, DateOnly To, string Granularity, CostTotals Totals, AdminToolRows<CostReportRow> Rows);

/// <summary>
/// A row of the department report (<see cref="DepartmentCostRow"/>) with <see cref="ObjectRoute"/>, the page of the assistant or
/// knowledge base where its cost is shown (null when it is deleted or gone).
/// </summary>
public sealed record CostReportRow(
    DateOnly Period, Guid? DepartmentId, string? DepartmentName, string Kind, Guid ObjectId, string? ObjectName, string? ObjectRoute, bool Deleted, string Step, Guid? ClientId,
    string? ClientName, long Calls, long InputTokens, long CachedInputTokens, long OutputTokens, decimal CostUsd, decimal EstimatedCostUsd, long EstimatedCalls)
{
    public static CostReportRow Of(DepartmentCostRow r)
    {
        ArgumentNullException.ThrowIfNull(r);
        var route = r.ObjectName is null ? null
            : r.Kind == CostEndpoints.AssistantKind ? AdminRoutes.Assistant(r.ObjectId, "usage") : AdminRoutes.Collection(r.ObjectId, "overview");
        return new(r.Period, r.DepartmentId, r.DepartmentName, r.Kind, r.ObjectId, r.ObjectName, route, r.Deleted, r.Step, r.ClientId, r.ClientName, r.Calls, r.InputTokens,
            r.CachedInputTokens, r.OutputTokens, r.CostUsd, r.EstimatedCostUsd, r.EstimatedCalls);
    }
}

/// <summary>
/// <c>explain_access</c>'s content: the assistant and the client (null when the configuration does not know it), the action asked
/// about, and the route's <see cref="AccessExplanation"/>. The subject's id is not echoed.
/// </summary>
public sealed record AccessExplanationContent(AdminToolRef Assistant, AdminToolRef? Client, string Action, bool Allowed, string Step, string Reason, int Status,
    string? EffectiveLevel, string? MaxResidency, long ConfigVersion);
