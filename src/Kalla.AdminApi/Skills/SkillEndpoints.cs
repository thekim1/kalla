using Kalla.Domain.Admin;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Skills;

/// <summary>
/// The skill routes (admin design §4.5 "Skills and tool servers"; tools design §3.1–§3.7, §3.10, §9.2): what each does is
/// <see cref="SkillService"/>'s.
/// </summary>
public static class SkillEndpoints
{
    public static RouteGroupBuilder MapSkills(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var skills = api.MapGroup("/skills").WithTags("Skills");

        skills.MapGet("", async ([AsParameters] PageQuery page, SkillService service, CancellationToken ct) => await service.ListAsync(page, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListSkills").WithSummary("Skills of the caller's departments, shared with them, and platform skills");

        skills.MapGet("/{id:guid}", async (Guid id, SkillService service, CancellationToken ct) => await service.GetAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkill").WithSummary("One skill: its fields, served version, versions and share list");

        skills.MapPost("", async (SkillCreateRequest request, SkillService service, CancellationToken ct) =>
            {
                var created = await service.CreateAsync(request, ct);
                return Results.Created($"/api/skills/{created.Id}", created);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("CreateSkill").WithSummary("Create a skill with an empty draft (no department: a platform skill, platform admins only)");

        skills.MapPut("/{id:guid}", async (Guid id, SkillUpdateRequest request, SkillService service, CancellationToken ct) => await service.UpdateAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("UpdateSkill").WithSummary("A skill's own fields: display name and owner team");

        skills.MapGet("/{id:guid}/draft", async (Guid id, SkillService service, CancellationToken ct) => await service.GetDraftAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillDraft").WithSummary("The draft, or the latest version the next edit starts from");

        skills.MapPut("/{id:guid}/draft", async (Guid id, SkillDraftRequest request, SkillService service, CancellationToken ct) => await service.SaveDraftAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("SaveSkillDraft")
            .WithSummary("Save the draft (created on the first edit); format and limits refuse, the cross-rules come back as warnings");

        skills.MapPost("/{id:guid}/draft/validate", async (Guid id, SkillService service, CancellationToken ct) => await service.ValidateDraftAsync(id, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("ValidateSkillDraft")
            .WithSummary("Check the saved draft as publish would: format, limits, reserved tags, tool links visible to the department, level ≥ links, test questions");

        skills.MapPost("/{id:guid}/draft/publish", async (Guid id, SkillPublishRequest request, SkillService service, CancellationToken ct) => await service.PublishAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("PublishSkill")
            .WithSummary("Publish the draft as an immutable version whose label is greater than every existing one (V18)");

        skills.MapGet("/{id:guid}/versions", async (Guid id, SkillService service, CancellationToken ct) => await service.ListVersionsAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListSkillVersions").WithSummary("The published and retired versions, newest first");

        skills.MapGet("/{id:guid}/versions/{label}", async (Guid id, string label, SkillService service, CancellationToken ct) => await service.GetVersionAsync(id, label, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillVersion").WithSummary("One version: body, files, tool links, manifest and test questions");

        skills.MapPost("/{id:guid}/serve", async (Guid id, SkillServeRequest request, SkillService service, CancellationToken ct) =>
                await service.ServeAsync(id, request, rollback: false, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("ServeSkill")
            .WithSummary("Serve a newer published version to every linking assistant (V18: refused with the assistants it would break)");

        skills.MapPost("/{id:guid}/rollback", async (Guid id, SkillServeRequest request, SkillService service, CancellationToken ct) =>
                await service.ServeAsync(id, request, rollback: true, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("RollBackSkill")
            .WithSummary("Serve an older published version again (V18, same checks as serve)");

        skills.MapGet("/{id:guid}/versions/{label}/gate", async (Guid id, string label, SkillService service, CancellationToken ct) =>
                await service.GetGateAsync(id, label, ct) is { } report ? Results.Ok(report) : Results.NotFound())
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillGate")
            .WithSummary("The version's gate report (tools design §3.7): per model retrieval, tool use and restraint, against the served version's last run");

        skills.MapGet("/{id:guid}/draft/gate-estimate", async (Guid id, SkillService service, CancellationToken ct) => await service.GateEstimateAsync(id, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("EstimateSkillGate")
            .WithSummary("What publishing the draft would cost in gate runs (tools design §3.7): questions × models × steps at the models' prices");

        skills.MapPost("/{id:guid}/versions/{label}/gate", async (Guid id, string label, SkillService service, CancellationToken ct) => await service.RunGateAsync(id, label, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("RunSkillGate")
            .WithSummary("Run again (tools design §3.7): a new gate run of the version, unless one is going");

        skills.MapPost("/{id:guid}/versions/{label}/retire", async (Guid id, string label, SkillVersionRequest request, SkillService service, CancellationToken ct) =>
                await service.RetireAsync(id, label, request, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("RetireSkillVersion").WithSummary("Retire a published version that is not served; it can no longer be served");

        skills.MapGet("/{id:guid}/shares", async (Guid id, SkillService service, CancellationToken ct) => await service.GetSharesAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillShares").WithSummary("The departments the skill is shared with");

        skills.MapPut("/{id:guid}/shares", async (Guid id, SkillSharesRequest request, SkillService service, CancellationToken ct) => await service.SetSharesAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("SetSkillShares")
            .WithSummary("Set the share list (a department's removal is refused while its assistants link the skill)");

        return api;
    }
}
