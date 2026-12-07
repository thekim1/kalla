using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// The assistant routes (admin design §4.5 "Assistants", §4.6; simplification pass §15): what each does is
/// <see cref="AssistantService"/>'s. Department-scoped.
/// </summary>
public static class AssistantEndpoints
{
    public static RouteGroupBuilder MapAssistants(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var assistants = api.MapGroup("/assistants").WithTags("Assistants");

        assistants.MapGet("", ([AsParameters] PageQuery page, AssistantService service, CancellationToken ct) => service.ListAsync(page, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListAssistants").WithSummary("Assistants of the caller's departments");

        assistants.MapGet("/{id:guid}", async (Guid id, AssistantService service, CancellationToken ct) => await service.GetAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetAssistant").WithSummary("One assistant: own fields, versions, audiences");

        assistants.MapPost("", async (AssistantCreateRequest request, AssistantService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(request, ct);
                return Results.Created($"/api/assistants/{created.Id}", created);
            })
            .RequireAuthorization(AdminPolicies.Edit).WithName("CreateAssistant").WithSummary("Create an assistant with a draft that starts from the default instructions");

        assistants.MapPost("/{id:guid}/copy", async (Guid id, AssistantCopyRequest request, AssistantService service, CancellationToken ct) =>
            {
                var copy = await service.CopyAsync(id, request, ct);
                return Results.Created($"/api/assistants/{copy.Assistant.Id}", copy);
            })
            .RequireAuthorization(AdminPolicies.Edit).WithName("CopyAssistant").WithSummary("Copy an assistant into a draft of a new one; V11/V12 for the target department as warnings");

        assistants.MapPut("/{id:guid}", async (Guid id, AssistantUpdateRequest request, AssistantService service, CancellationToken ct) => await service.UpdateAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("UpdateAssistant").WithSummary("Change the assistant's own fields (a level change re-checks V3, V7, V8, V9, V36, V39; a key change V39)");

        assistants.MapGet("/{id:guid}/draft", async (Guid id, AssistantService service, CancellationToken ct) => await service.GetDraftAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetAssistantDraft").WithSummary("The draft with the V-rules as warnings");

        assistants.MapPut("/{id:guid}/draft", async (Guid id, DraftRequest request, AssistantService service, CancellationToken ct) => await service.SaveDraftAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("SaveAssistantDraft").WithSummary("Save the draft (created on the first edit); V-rules come back as warnings");

        assistants.MapDelete("/{id:guid}/draft", async (Guid id, [Microsoft.AspNetCore.Mvc.FromQuery] string? version, AssistantService service, CancellationToken ct) =>
            {
                await service.DiscardDraftAsync(id, version, ct);
                return Results.NoContent();
            })
            .RequireAuthorization(AdminPolicies.Edit).WithName("DiscardAssistantDraft").WithSummary("Drop the draft (not when it is the only version)");

        assistants.MapPost("/{id:guid}/publish", async (Guid id, PublishRequest request, AssistantService service, CancellationToken ct) => await service.PublishAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("PublishAssistant").WithSummary("Publish the draft (V34, assistant rules, V8 at the gateway)");

        assistants.MapPut("/{id:guid}/audiences", async (Guid id, AudiencesRequest request, AssistantService service, CancellationToken ct) =>
                await service.SetAudiencesAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("SetAssistantAudiences").WithSummary("The clients that offer the assistant (V7, V8, V9)");

        assistants.MapGet("/{id:guid}/versions", async (Guid id, AssistantService service, CancellationToken ct) => await service.ListVersionsAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListAssistantVersions").WithSummary("Every version, newest first: state, who and when, restored-from");

        assistants.MapGet("/{id:guid}/versions/{number}", async (Guid id, string number, AssistantService service, CancellationToken ct) =>
                await service.GetVersionAsync(id, number, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetAssistantVersion").WithSummary("One version's settings");

        assistants.MapGet("/{id:guid}/versions/{number}/diff", async (Guid id, string number, [Microsoft.AspNetCore.Mvc.FromQuery] string? against, AssistantService service,
                CancellationToken ct) => await service.GetDiffAsync(id, number, against, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("DiffAssistantVersions").WithSummary("What changed between two versions, or a version and the draft");

        assistants.MapPost("/{id:guid}/versions/{number}/restore", async (Guid id, string number, RestoreRequest request, AssistantService service, CancellationToken ct) =>
                await service.RestoreAsync(id, number, request, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("RestoreAssistantVersion").WithSummary("Publish a new version with an earlier version's settings (as publish)");

        assistants.MapPost("/{id:guid}/archive", (Guid id, VersionRequest request, AssistantService service, CancellationToken ct) =>
                service.SetStateAsync(id, request, AssistantStates.Archived, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("ArchiveAssistant").WithSummary("Hide the assistant from every client; versions, audiences and statistics are kept");

        assistants.MapPost("/{id:guid}/keep", async (Guid id, VersionRequest request, AssistantService service, CancellationToken ct) => await service.KeepAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("KeepAssistant").WithSummary("Keep an unused assistant: Home does not raise it as unused for 90 days");

        assistants.MapPost("/{id:guid}/unarchive", (Guid id, VersionRequest request, AssistantService service, CancellationToken ct) =>
                service.SetStateAsync(id, request, AssistantStates.Active, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("UnarchiveAssistant").WithSummary("Offer the assistant again with the same published version");

        assistants.MapDelete("/{id:guid}", async (Guid id, [Microsoft.AspNetCore.Mvc.FromQuery] string? version, AssistantService service, CancellationToken ct) =>
            {
                await service.DeleteAsync(id, version, ct);
                return Results.NoContent();
            })
            .RequireAuthorization(AdminPolicies.Manage).WithName("DeleteAssistant").WithSummary("Delete an assistant from any state; its name is free at once");

        assistants.MapPut("/{id:guid}/limits", async (Guid id, AgentLimitsRequest request, AssistantService service, CancellationToken ct) => await service.SetLimitsAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("SetAssistantLimits")
            .WithSummary("The draft's agent limits (QuerySteps.agent): up to the defaults, above them a platform admin up to the hard caps (V14)");

        assistants.MapPut("/{id:guid}/retention", async (Guid id, RetentionRequest request, AssistantService service, CancellationToken ct) =>
                await service.SetRetentionAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Manage).WithName("SetAssistantRetention").WithSummary("History mode and retention days within the level's policy (V10)");

        return api;
    }
}
