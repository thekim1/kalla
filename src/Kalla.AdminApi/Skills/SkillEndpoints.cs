using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Pipelines.Json;
using Kalla.ServiceDefaults;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi.Skills;

/// <summary>
/// Skills in the admin API (admin design §4.5 "Skills and tool servers"; tools design §3.1–§3.6, §3.10, §9.2; V4, V12, V18,
/// V19): create, the one draft (name as the slug, description, body, files, tool links, classification, test questions as
/// <c>evals/evals.json</c>, the <c>kalla.json</c> manifest checked against <c>contracts/skill/v1/manifest.schema.json</c>),
/// validate, publish (an immutable version with a label greater than every existing one), serve and roll back (V18: every
/// assistant whose published version links the skill checked again, refused with the list), retire, and the share list
/// (a removal refused while an assistant of that department links the skill).
/// <para>
/// Scope (admin design §3.2): a skill is readable by its department, by the departments on its share list and, for a
/// platform skill (<c>DepartmentId</c> null), by everyone; only its own department's <c>EditSkills</c> writes it, and only a
/// platform admin writes a platform skill. The draft is the owner's: other departments see the published versions.
/// </para>
/// <para>
/// The skill gate (tools design §3.7) starts with B-96; until then serve needs no finished run.
/// </para>
/// </summary>
public static class SkillEndpoints
{
    /// <summary>The <c>kalla.json</c> <c>schema</c> value (tools design §3.2).</summary>
    public const string ManifestSchema = "kalla-skill/1";

    private static readonly Lazy<SchemaValidator> Manifests = new(() =>
    {
        using var stream = typeof(SkillEndpoints).Assembly.GetManifestResourceStream("Kalla.AdminApi.Contracts.skill.v1.manifest.schema.json")
            ?? throw new InvalidOperationException("The skill manifest schema is not embedded.");
        using var schema = JsonDocument.Parse(stream);
        return SchemaValidator.Compile(schema.RootElement.Clone());
    });

    public static RouteGroupBuilder MapSkills(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var skills = api.MapGroup("/skills").WithTags("Skills");

        skills.MapGet("", async ([AsParameters] PageQuery page, AdminContext admin, CancellationToken ct) =>
            {
                var query = Visible(admin);
                if (!string.IsNullOrWhiteSpace(page.Q))
                {
                    var q = Like.Contains(page.Q.Trim());
                    query = query.Where(s => EF.Functions.ILike(s.Name, q, Like.EscapeCharacter) || EF.Functions.ILike(s.Slug, q, Like.EscapeCharacter));
                }

                var total = await query.CountAsync(ct);
                var rows = await query.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).Skip(page.Skip).Take(page.Take).ToListAsync(ct);
                var own = await OwnDepartmentsAsync(admin, ct);
                var ids = rows.Select(s => s.Id).ToList();
                var versions = await admin.Db.SkillVersions.AsNoTracking().Where(v => ids.Contains(v.SkillId))
                    .Select(v => new { v.Id, v.SkillId, v.VersionLabel, v.State }).ToListAsync(ct);
                return new PageDto<SkillSummary>([.. rows.Select(s => new SkillSummary(s.Id, s.Slug, s.Name, s.DepartmentId, s.Classification,
                    versions.SingleOrDefault(v => v.Id == s.ServedVersionId)?.VersionLabel,
                    versions.Any(v => v.SkillId == s.Id && v.State == SkillVersionStates.Draft), s.DepartmentId is not null && !IsOwner(admin, own, s), s.UpdatedAt))], total);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListSkills").WithSummary("Skills of the caller's departments, shared with them, and platform skills");

        skills.MapGet("/{id:guid}", async (Guid id, AdminContext admin, CancellationToken ct) =>
                await DetailAsync(admin, await LoadVisibleAsync(admin, id, ct), ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkill").WithSummary("One skill: its fields, served version, versions and share list");

        skills.MapPost("", async (SkillCreateRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var created = await admin.WriteAsync(async attempt =>
                {
                    Department? department = null;
                    if (request.DepartmentId is { } departmentId)
                    {
                        department = await admin.Departments().AsNoTracking().SingleOrDefaultAsync(d => d.Id == departmentId, attempt)
                            ?? throw AdminFaults.Field("departmentId", AdminErrorCodes.NotInScope);
                        await AssistantEndpoints.CheckTeamAsync(admin, departmentId, request.OwnerTeamId, attempt);
                    }
                    else if (!admin.IsPlatformAdmin)
                    {
                        // A platform skill (no department) is the platform team's (tools design §3.6).
                        throw AdminFaults.Of(AdminErrorCodes.AdminOnly);
                    }
                    else if (request.OwnerTeamId is not null)
                    {
                        throw AdminFaults.Field("ownerTeamId", AdminErrorCodes.InvalidValue);
                    }

                    var slug = string.IsNullOrWhiteSpace(request.Slug) ? Slugs.From(request.Name) : request.Slug.Trim();
                    if (!SkillPackage.IsValidName(slug))
                    {
                        throw FormatFault([new SkillFormatProblem("slug", SkillPackage.NameRule)]);
                    }

                    if (await admin.Db.Skills.AsNoTracking().AnyAsync(s => s.Slug == slug, attempt))
                    {
                        throw AdminFaults.Field("slug", AdminErrorCodes.AlreadyExists);
                    }

                    var skill = new Skill
                    {
                        Slug = slug, Name = request.Name.Trim(), DepartmentId = request.DepartmentId,
                        OwnerTeamId = request.DepartmentId is { } d ? request.OwnerTeamId ?? await admin.DefaultOwnerTeamAsync(d, attempt) : null,
                        Classification = request.Classification, CreatedBy = admin.Actor, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
                    };
                    admin.Db.Skills.Add(skill);
                    // Created with an empty draft, as an assistant: nothing is served until a version is published and served.
                    admin.Db.SkillVersions.Add(new SkillVersion
                    {
                        SkillId = skill.Id, Description = request.Description?.Trim() ?? "",
                        Manifest = Manifest(null, request.Classification, department?.CostCenterCode, []).ToJsonString(),
                        TestQuestions = TestQuestions(null, slug).ToJsonString(),
                        CreatedBy = admin.Actor, CreatedAt = admin.Now, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
                    });
                    return new AdminChange<Skill>(skill, "create", AuditEntityTypes.Skill, skill.Id, null, SkillAudit.Of(skill))
                    {
                        DepartmentId = skill.DepartmentId, Classification = skill.Classification,
                    };
                }, ct);
                return Results.Created($"/api/skills/{created.Id}", await DetailAsync(admin, created, ct));
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("CreateSkill").WithSummary("Create a skill with an empty draft (no department: a platform skill, platform admins only)");

        skills.MapPut("/{id:guid}", async (Guid id, SkillUpdateRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var saved = await admin.WriteAsync(async attempt =>
                {
                    var skill = await LoadWritableAsync(admin, id, attempt);
                    admin.ExpectVersion(skill, request.Version);
                    if (skill.DepartmentId is { } department)
                    {
                        await AssistantEndpoints.CheckTeamAsync(admin, department, request.OwnerTeamId, attempt);
                    }
                    else if (request.OwnerTeamId is not null)
                    {
                        throw AdminFaults.Field("ownerTeamId", AdminErrorCodes.InvalidValue);
                    }

                    var before = SkillAudit.Of(skill);
                    skill.Name = request.Name.Trim();
                    skill.OwnerTeamId = request.OwnerTeamId;
                    Stamp(admin, skill);
                    return new AdminChange<Skill>(skill, "update", AuditEntityTypes.Skill, skill.Id, before, SkillAudit.Of(skill))
                    {
                        DepartmentId = skill.DepartmentId, Classification = skill.Classification,
                    };
                }, ct);
                return await DetailAsync(admin, saved, ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("UpdateSkill").WithSummary("A skill's own fields: display name and owner team");

        skills.MapGet("/{id:guid}/draft", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                var skill = await LoadOwnedAsync(admin, id, ct);
                var draft = await admin.Db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, ct);
                if (draft is null)
                {
                    // No draft since the last publish: the latest version is what the first edit starts from (version null).
                    var latest = await LatestAsync(admin, id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
                    return await DraftDtoAsync(admin, skill, latest, isDraft: false, ct);
                }

                return await DraftDtoAsync(admin, skill, draft, isDraft: true, ct);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillDraft").WithSummary("The draft, or the latest version the next edit starts from");

        skills.MapPut("/{id:guid}/draft", async (Guid id, SkillDraftRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var (skill, draft) = await admin.WriteAsync(async attempt =>
                {
                    var skill = await LoadWritableAsync(admin, id, attempt);
                    var files = (request.Files ?? []).Select(f => new SkillFileInput(f?.Path ?? "", f?.Content ?? "")).ToList();
                    var toolIds = (request.ToolIds ?? []).Distinct().ToList();
                    var problems = SkillPackage.Check(new(skill.Slug, request.Description, request.Instructions, files, toolIds.Count, request.TestQuestions)).ToList();
                    problems.AddRange(ManifestProblems(request.Manifest));
                    if (problems.Count > 0)
                    {
                        throw FormatFault(problems);
                    }

                    var tools = await ToolRefsAsync(admin, toolIds, attempt);
                    if (tools.Count != toolIds.Count)
                    {
                        throw AdminFaults.Field("toolIds", AdminErrorCodes.InvalidValue);
                    }

                    var draft = await admin.Db.SkillVersions.SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, attempt);
                    if (draft is not null)
                    {
                        if (request.Version is null)
                        {
                            throw AdminFaults.Field("version", AdminErrorCodes.InvalidValue);
                        }

                        admin.ExpectVersion(draft, request.Version);
                        admin.Db.SkillVersionFiles.RemoveRange(await admin.Db.SkillVersionFiles.Where(f => f.SkillVersionId == draft.Id).ToListAsync(attempt));
                        admin.Db.SkillVersionLinks.RemoveRange(await admin.Db.SkillVersionLinks.Where(l => l.SkillVersionId == draft.Id).ToListAsync(attempt));
                    }
                    else
                    {
                        // The first edit after a publish: a new draft (one per skill, tools design §3.5).
                        draft = new SkillVersion { SkillId = id, CreatedBy = admin.Actor, CreatedAt = admin.Now };
                        admin.Db.SkillVersions.Add(draft);
                    }

                    var department = skill.DepartmentId is { } d ? await admin.Db.Departments.AsNoTracking().Where(x => x.Id == d).Select(x => x.CostCenterCode).SingleAsync(attempt) : null;
                    draft.Description = request.Description.Trim();
                    draft.Instructions = request.Instructions;
                    draft.License = string.IsNullOrWhiteSpace(request.License) ? null : request.License.Trim();
                    draft.Manifest = Manifest(request.Manifest, request.Classification, department, tools).ToJsonString();
                    draft.TestQuestions = TestQuestions(request.TestQuestions, skill.Slug).ToJsonString();
                    draft.UpdatedAt = admin.Now;
                    draft.UpdatedBy = admin.Actor;
                    await admin.Db.SaveChangesAsync(attempt);
                    admin.Db.SkillVersionFiles.AddRange(files.Select(f => new SkillVersionFile
                    {
                        SkillVersionId = draft.Id, Path = f.Path, MediaType = SkillPackage.MediaTypeOf(f.Path)!, Content = f.Content,
                        Bytes = System.Text.Encoding.UTF8.GetByteCount(f.Content), Sha256 = SkillPackage.FileHash(f.Content),
                    }));
                    admin.Db.SkillVersionLinks.AddRange(toolIds.Select(t => new SkillVersionLink { SkillVersionId = draft.Id, ToolId = t }));
                    return new AdminChange<(Skill, SkillVersion)>((skill, draft), "draft.save", AuditEntityTypes.Skill, skill.Id, null,
                        SkillDraftAudit.Of(draft, files, toolIds))
                    {
                        DepartmentId = skill.DepartmentId, Classification = request.Classification,
                    };
                }, ct);
                return await DraftDtoAsync(admin, skill, draft, isDraft: true, ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("SaveSkillDraft")
            .WithSummary("Save the draft (created on the first edit); format and limits refuse, the cross-rules come back as warnings");

        skills.MapPost("/{id:guid}/draft/validate", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                var skill = await LoadWritableAsync(admin, id, ct, tracked: false);
                var draft = await admin.Db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, ct)
                    ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
                var problems = await SkillRules.CheckAsync(admin, skill, draft, publishing: true, ct);
                return new SkillValidationDto(problems.Count == 0, [.. problems.Select(ProblemDto.Of)], [.. SkillRules.Advice(draft).Select(ProblemDto.Of)],
                    SkillPackage.EstimateTokens(draft.Instructions));
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("ValidateSkillDraft")
            .WithSummary("Check the saved draft as publish would: format, limits, reserved tags, tool links visible to the department, level ≥ links, test questions");

        skills.MapPost("/{id:guid}/draft/publish", async (Guid id, SkillPublishRequest request, AdminContext admin, SkillGateRunner gates, CancellationToken ct) =>
            {
                var published = await admin.WriteAsync(async attempt =>
                {
                    var skill = await LoadWritableAsync(admin, id, attempt);
                    var draft = await admin.Db.SkillVersions.SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, attempt)
                        ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
                    admin.ExpectVersion(draft, request.Version);
                    if (!SkillVersionLabel.TryParse(request.VersionLabel, out var label))
                    {
                        throw AdminFaults.Field("versionLabel", AdminErrorCodes.InvalidValue);
                    }

                    // V18: greater than every existing label, retired ones included.
                    if (await LatestLabelAsync(admin, id, attempt) is { } latest && label <= latest)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.VersionNotIncreasing, new Dictionary<string, string> { ["latest"] = latest.ToString() });
                    }

                    AssistantEndpoints.Refuse(await SkillRules.CheckAsync(admin, skill, draft, publishing: true, attempt));
                    var manifest = JsonNode.Parse(draft.Manifest)!.AsObject();
                    manifest["version"] = label.ToString();
                    draft.Manifest = Ordered(manifest).ToJsonString();
                    var files = await admin.Db.SkillVersionFiles.AsNoTracking().Where(f => f.SkillVersionId == draft.Id).Select(f => new { f.Path, f.Sha256 }).ToListAsync(attempt);
                    var tools = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == draft.Id).Select(l => l.ToolId).ToListAsync(attempt);
                    draft.VersionLabel = label.ToString();
                    (draft.VersionMajor, draft.VersionMinor, draft.VersionPatch) = (label.Major, label.Minor, label.Patch);
                    draft.ContentHash = SkillPackage.ContentHash(skill.Slug, draft.Description, draft.Instructions, draft.License, draft.Manifest, draft.TestQuestions,
                        files.Select(f => (f.Path, f.Sha256)), tools);
                    draft.State = SkillVersionStates.Published;
                    draft.PublishedAt = admin.Now;
                    draft.PublishedBy = admin.Actor;
                    draft.UpdatedAt = admin.Now;
                    draft.UpdatedBy = admin.Actor;
                    // The skill's stamp moves its xmin: the detail's versions changed (admin design §4.3).
                    Stamp(admin, skill);
                    return new AdminChange<SkillVersion>(draft, "publish", AuditEntityTypes.Skill, skill.Id, null,
                        new { version = draft.VersionLabel, contentHash = Convert.ToHexString(draft.ContentHash), files = files.Count, tools = tools.Count })
                    {
                        DepartmentId = skill.DepartmentId, Classification = ClassificationOf(draft.Manifest),
                    };
                }, ct);
                // Tools design §3.7: the gate run starts with the publish (serve waits for it, V18).
                var owner = await admin.Db.Skills.AsNoTracking().SingleAsync(s => s.Id == id, ct);
                await gates.StartAsync(admin.Db, owner, published, ct);
                return await VersionDtoAsync(admin, await admin.Db.SkillVersions.AsNoTracking().SingleAsync(v => v.Id == published.Id, ct), ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("PublishSkill")
            .WithSummary("Publish the draft as an immutable version whose label is greater than every existing one (V18)");

        skills.MapGet("/{id:guid}/versions", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                var skill = await LoadVisibleAsync(admin, id, ct);
                return await VersionsAsync(admin, skill, ct);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListSkillVersions").WithSummary("The published and retired versions, newest first");

        skills.MapGet("/{id:guid}/versions/{label}", async (Guid id, string label, AdminContext admin, CancellationToken ct) =>
            {
                await LoadVisibleAsync(admin, id, ct);
                return await VersionDtoAsync(admin, await LoadVersionAsync(admin, id, label, ct, tracked: false), ct);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillVersion").WithSummary("One version: body, files, tool links, manifest and test questions");

        skills.MapPost("/{id:guid}/serve", async (Guid id, SkillServeRequest request, AdminContext admin, CancellationToken ct) =>
                await DetailAsync(admin, await ServeAsync(admin, id, request, rollback: false, ct), ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("ServeSkill")
            .WithSummary("Serve a newer published version to every linking assistant (V18: refused with the assistants it would break)");

        skills.MapPost("/{id:guid}/rollback", async (Guid id, SkillServeRequest request, AdminContext admin, CancellationToken ct) =>
                await DetailAsync(admin, await ServeAsync(admin, id, request, rollback: true, ct), ct))
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("RollBackSkill")
            .WithSummary("Serve an older published version again (V18, same checks as serve)");

        skills.MapGet("/{id:guid}/versions/{label}/gate", async (Guid id, string label, AdminContext admin, CancellationToken ct) =>
            {
                await LoadVisibleAsync(admin, id, ct);
                var version = await LoadVersionAsync(admin, id, label, ct, tracked: false);
                return version.GateRunId is { } run ? Results.Ok(await GateReportAsync(admin, run, ct)) : Results.NotFound();
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillGate")
            .WithSummary("The version's gate report (tools design §3.7): per model retrieval, tool use and restraint, against the served version's last run");

        skills.MapGet("/{id:guid}/draft/gate-estimate", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                await LoadWritableAsync(admin, id, ct);
                var draft = await admin.Db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, ct)
                    ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
                return await GateEstimateAsync(admin, draft, ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("EstimateSkillGate")
            .WithSummary("What publishing the draft would cost in gate runs (tools design §3.7): questions × models × steps at the models' prices");

        skills.MapPost("/{id:guid}/versions/{label}/gate", async (Guid id, string label, AdminContext admin, SkillGateRunner gates, CancellationToken ct) =>
            {
                var skill = await LoadWritableAsync(admin, id, ct);
                var version = await LoadVersionAsync(admin, id, label, ct, tracked: false);
                if (version.State == SkillVersionStates.Draft)
                {
                    throw AdminFaults.Of(AdminErrorCodes.NotFound);
                }

                var run = await gates.StartAsync(admin.Db, skill, version, ct);
                return await GateReportAsync(admin, run.Id, ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("RunSkillGate")
            .WithSummary("Run again (tools design §3.7): a new gate run of the version, unless one is going");

        skills.MapPost("/{id:guid}/versions/{label}/retire", async (Guid id, string label, SkillVersionRequest request, AdminContext admin, CancellationToken ct) =>
            {
                var skill = await admin.WriteAsync(async attempt =>
                {
                    var skill = await LoadWritableAsync(admin, id, attempt);
                    admin.ExpectVersion(skill, request.Version);
                    var version = await LoadVersionAsync(admin, id, label, attempt);
                    if (version.Id == skill.ServedVersionId)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.SkillVersionServed, new Dictionary<string, string> { ["version"] = version.VersionLabel! });
                    }

                    if (version.State != SkillVersionStates.Published)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.SkillVersionNotServable, new Dictionary<string, string> { ["version"] = version.VersionLabel! });
                    }

                    version.State = SkillVersionStates.Retired;
                    version.UpdatedAt = admin.Now;
                    version.UpdatedBy = admin.Actor;
                    Stamp(admin, skill);
                    return new AdminChange<Skill>(skill, "retire", AuditEntityTypes.Skill, skill.Id, new { version = version.VersionLabel, state = SkillVersionStates.Published },
                        new { version = version.VersionLabel, state = SkillVersionStates.Retired })
                    {
                        DepartmentId = skill.DepartmentId, Classification = skill.Classification,
                    };
                }, ct);
                return await DetailAsync(admin, skill, ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("RetireSkillVersion").WithSummary("Retire a published version that is not served; it can no longer be served");

        skills.MapGet("/{id:guid}/shares", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                await LoadOwnedAsync(admin, id, ct);
                return await SharesAsync(admin, id, ct);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetSkillShares").WithSummary("The departments the skill is shared with");

        skills.MapPut("/{id:guid}/shares", async (Guid id, SkillSharesRequest request, AdminContext admin, CancellationToken ct) =>
            {
                await admin.WriteAsync(async attempt =>
                {
                    var skill = await LoadWritableAsync(admin, id, attempt);
                    admin.ExpectVersion(skill, request.Version);
                    if (skill.DepartmentId is not { } owner)
                    {
                        // A platform skill is usable by every department (tools design §3.6): it has no list.
                        throw AdminFaults.Field("departmentIds", AdminErrorCodes.InvalidValue);
                    }

                    var requested = request.DepartmentIds.Distinct().ToList();
                    var active = await admin.Db.Departments.AsNoTracking().CountAsync(d => requested.Contains(d.Id) && d.IsActive && d.Id != owner, attempt);
                    if (active != requested.Count)
                    {
                        throw AdminFaults.Field("departmentIds", AdminErrorCodes.InvalidValue);
                    }

                    var shares = await admin.Db.SkillShares.Where(s => s.SkillId == id).ToListAsync(attempt);
                    var removed = shares.Select(s => s.DepartmentId).Except(requested).ToList();
                    if (removed.Count > 0)
                    {
                        // Removing a department is refused while one of its assistants links the skill (tools design §3.6).
                        var linking = await LinkingAssistantsAsync(admin, id, removed, attempt);
                        if (linking.Count > 0)
                        {
                            throw AdminFaults.Of(AdminErrorCodes.SkillSharedInUse, new Dictionary<string, string> { ["skill"] = skill.Name },
                                new Dictionary<string, object?>
                                {
                                    ["affected"] = linking.Select(a => $"{a.Name} ({a.DepartmentName})").ToList(),
                                    ["assistants"] = linking,
                                });
                        }
                    }

                    var before = shares.Select(s => s.DepartmentId).Order().ToList();
                    admin.Db.SkillShares.RemoveRange(shares.Where(s => removed.Contains(s.DepartmentId)));
                    admin.Db.SkillShares.AddRange(requested.Where(d => shares.All(s => s.DepartmentId != d))
                        .Select(d => new SkillShare { SkillId = id, DepartmentId = d, SharedBy = admin.Actor, SharedAt = admin.Now }));
                    Stamp(admin, skill);
                    return new AdminChange<Skill>(skill, "share", AuditEntityTypes.Skill, skill.Id, new { departmentIds = before }, new { departmentIds = requested.Order().ToList() })
                    {
                        DepartmentId = skill.DepartmentId, Classification = skill.Classification,
                    };
                }, ct);
                return await SharesAsync(admin, id, ct);
            })
            .RequireAuthorization(AdminPolicies.EditSkills).WithName("SetSkillShares")
            .WithSummary("Set the share list (a department's removal is refused while its assistants link the skill)");

        return api;
    }

    /// <summary>Serve or roll back (tools design §3.5, V18): the version must be published, and no linking assistant may break.</summary>
    private static Task<Skill> ServeAsync(AdminContext admin, Guid id, SkillServeRequest request, bool rollback, CancellationToken ct) =>
        admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(admin, id, attempt);
            admin.ExpectVersion(skill, request.Version);
            var version = await LoadVersionAsync(admin, id, request.VersionLabel, attempt, tracked: false, field: "versionLabel");
            if (version.State != SkillVersionStates.Published)
            {
                throw AdminFaults.Of(AdminErrorCodes.SkillVersionNotServable, new Dictionary<string, string> { ["version"] = version.VersionLabel! });
            }

            var served = skill.ServedVersionId is { } s ? await admin.Db.SkillVersions.AsNoTracking().SingleAsync(v => v.Id == s, attempt) : null;
            var label = Label(version);
            // Serve moves forward, roll back moves back to a version that has been out before (tools design §3.5).
            var direction = served is null ? (rollback ? -1 : 1) : label.CompareTo(Label(served));
            if (rollback ? direction >= 0 : direction <= 0)
            {
                throw AdminFaults.Field("versionLabel", AdminErrorCodes.InvalidValue);
            }

            // V18 (tools design §3.7): serve waits for the version's gate run; a roll back goes to a version that was out before.
            if (!rollback && !await admin.Db.EvaluationRuns.AsNoTracking().AnyAsync(r => r.Id == version.GateRunId && r.FinishedAt != null, attempt))
            {
                throw AdminFaults.Of(AdminErrorCodes.GateNotFinished, new Dictionary<string, string> { ["version"] = version.VersionLabel! });
            }

            var broken = await SkillRules.ServeProblemsAsync(admin, skill, version, attempt);
            if (broken.Count > 0)
            {
                throw AdminFaults.Of(AdminErrorCodes.ServeBreaksAssistants, null, new Dictionary<string, object?>
                {
                    ["affected"] = broken.Select(b => b.Name).ToList(),
                    ["assistants"] = broken.Select(b => new { id = b.Id, name = b.Name, problems = b.Problems.Select(ProblemDto.Of).ToList() }).ToList(),
                });
            }

            var before = new { servedVersion = served?.VersionLabel, classification = skill.Classification };
            skill.ServedVersionId = version.Id;
            // The skill's level is the served version's (tools design §3.10; V4 for every linking assistant above).
            skill.Classification = ClassificationOf(version.Manifest) ?? skill.Classification;
            Stamp(admin, skill);
            return new AdminChange<Skill>(skill, rollback ? "rollback" : "serve", AuditEntityTypes.Skill, skill.Id, before,
                new { servedVersion = version.VersionLabel, classification = skill.Classification })
            {
                DepartmentId = skill.DepartmentId, Classification = skill.Classification,
            };
        }, ct);

    /// <summary>Skills the caller may read: of their departments, shared with one of them, or platform skills (admin design §3.2).</summary>
    internal static IQueryable<Skill> Visible(AdminContext admin)
    {
        if (admin.IsPlatformAdmin)
        {
            return admin.Db.Skills;
        }

        var departments = admin.Departments().Select(d => d.Id);
        return admin.Db.Skills.Where(s => s.DepartmentId == null || departments.Contains(s.DepartmentId.Value) ||
            admin.Db.SkillShares.Any(x => x.SkillId == s.Id && departments.Contains(x.DepartmentId)));
    }

    private static async Task<Skill> LoadVisibleAsync(AdminContext admin, Guid id, CancellationToken ct) =>
        await Visible(admin).AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);

    /// <summary>A skill of the caller's departments (or a platform skill); one only shared with them is 404 (admin design §3.2).</summary>
    private static async Task<Skill> LoadOwnedAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var skill = await LoadVisibleAsync(admin, id, ct);
        return IsOwner(admin, await OwnDepartmentsAsync(admin, ct), skill) ? skill : throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    /// <summary>A skill the caller may write: one of their departments', or a platform skill for a platform admin (else <c>admin_only</c>).</summary>
    internal static async Task<Skill> LoadWritableAsync(AdminContext admin, Guid id, CancellationToken ct, bool tracked = true)
    {
        var query = tracked ? Visible(admin) : Visible(admin).AsNoTracking();
        var skill = await query.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        if (skill.DepartmentId is null)
        {
            return admin.IsPlatformAdmin ? skill : throw AdminFaults.Of(AdminErrorCodes.AdminOnly);
        }

        return IsOwner(admin, await OwnDepartmentsAsync(admin, ct), skill) ? skill : throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    private static async Task<HashSet<Guid>> OwnDepartmentsAsync(AdminContext admin, CancellationToken ct) =>
        admin.IsPlatformAdmin ? [] : [.. await admin.Departments().Select(d => d.Id).ToListAsync(ct)];

    private static bool IsOwner(AdminContext admin, HashSet<Guid> own, Skill skill) =>
        admin.IsPlatformAdmin || (skill.DepartmentId is { } d && own.Contains(d));

    private static async Task<SkillVersion> LoadVersionAsync(AdminContext admin, Guid skillId, string? label, CancellationToken ct, bool tracked = true, string? field = null)
    {
        if (!SkillVersionLabel.TryParse(label, out var parsed))
        {
            throw field is null ? AdminFaults.Of(AdminErrorCodes.NotFound) : AdminFaults.Field(field, AdminErrorCodes.InvalidValue);
        }

        var text = parsed.ToString();
        var query = tracked ? admin.Db.SkillVersions : admin.Db.SkillVersions.AsNoTracking();
        return await query.SingleOrDefaultAsync(v => v.SkillId == skillId && v.VersionLabel == text, ct)
            ?? throw (field is null ? AdminFaults.Of(AdminErrorCodes.NotFound) : AdminFaults.Field(field, AdminErrorCodes.InvalidValue));
    }

    private static SkillVersionLabel Label(SkillVersion v) => new(v.VersionMajor ?? 0, v.VersionMinor ?? 0, v.VersionPatch ?? 0);

    private static async Task<SkillVersionLabel?> LatestLabelAsync(AdminContext admin, Guid skillId, CancellationToken ct) =>
        await LatestAsync(admin, skillId, ct) is { } latest ? Label(latest) : null;

    /// <summary>The version with the greatest label (published or retired), or null before the first publish.</summary>
    private static Task<SkillVersion?> LatestAsync(AdminContext admin, Guid skillId, CancellationToken ct) =>
        admin.Db.SkillVersions.AsNoTracking().Where(v => v.SkillId == skillId && v.State != SkillVersionStates.Draft)
            .OrderByDescending(v => v.VersionMajor).ThenByDescending(v => v.VersionMinor).ThenByDescending(v => v.VersionPatch).FirstOrDefaultAsync(ct);

    private static void Stamp(AdminContext admin, Skill skill)
    {
        skill.UpdatedAt = admin.Now;
        skill.UpdatedBy = admin.Actor;
    }

    /// <summary>The tools <paramref name="ids"/> name, as <c>server/tool</c> for the manifest; unknown ids are left out.</summary>
    private static async Task<List<(Guid Id, string Server, string Tool)>> ToolRefsAsync(AdminContext admin, IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var rows = await (from t in admin.Db.Tools.AsNoTracking()
                          join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                          where ids.Contains(t.Id)
                          select new { t.Id, Server = s.Slug, Tool = t.Name }).ToListAsync(ct);
        return [.. rows.Select(r => (r.Id, r.Server, r.Tool))];
    }

    /// <summary>
    /// <c>kalla.json</c> (tools design §3.2): the editor's manifest (its <c>language</c>; it was checked against the schema) with
    /// the members the platform owns written from the skill: <c>schema</c>, <c>classification</c>, <c>owner</c> (the department's
    /// code; none for a platform skill) and <c>tools</c> from the links. <c>version</c> is written at publish.
    /// </summary>
    private static JsonObject Manifest(JsonObject? given, string classification, string? department, IReadOnlyList<(Guid Id, string Server, string Tool)> tools)
    {
        var manifest = new JsonObject { ["schema"] = ManifestSchema, ["classification"] = classification };
        if (department is not null)
        {
            manifest["owner"] = new JsonObject { ["department"] = department };
        }

        if (given?["language"] is JsonValue language)
        {
            manifest["language"] = language.DeepClone();
        }

        manifest["tools"] = new JsonArray([.. tools.OrderBy(t => t.Server, StringComparer.Ordinal).ThenBy(t => t.Tool, StringComparer.Ordinal)
            .Select(t => (JsonNode?)new JsonObject { ["server"] = t.Server, ["tool"] = t.Tool })]);
        return manifest;
    }

    private static JsonObject Ordered(JsonObject manifest)
    {
        string[] order = ["schema", "version", "classification", "owner", "language", "tools"];
        var ordered = new JsonObject();
        foreach (var key in order.Where(manifest.ContainsKey))
        {
            ordered[key] = manifest[key]!.DeepClone();
        }

        return ordered;
    }

    /// <summary><c>evals/evals.json</c> as stored: the editor's file with <c>skill_name</c> the skill's name; none is an empty list.</summary>
    private static JsonObject TestQuestions(JsonObject? given, string slug)
    {
        var evals = given?.DeepClone().AsObject() ?? new JsonObject { ["evals"] = new JsonArray() };
        evals["skill_name"] = slug;
        return evals;
    }

    /// <summary>The manifest schema's violations as format problems on <c>manifest</c> (a <c>collections</c> member among them).</summary>
    private static IEnumerable<SkillFormatProblem> ManifestProblems(JsonObject? manifest)
    {
        if (manifest is null)
        {
            yield break;
        }

        using var document = JsonDocument.Parse(manifest.ToJsonString());
        foreach (var error in Manifests.Value.Validate(document.RootElement).Take(5))
        {
            var at = string.IsNullOrEmpty(error.InstanceLocation) ? "the manifest" : error.InstanceLocation;
            yield return new("manifest", $"kalla.json does not match {ManifestSchema} ({error.Keyword} at {at})");
        }
    }

    /// <summary>A 400 with every format problem as a field error with the code <c>skill_format</c> (admin design §4.2).</summary>
    internal static ApiFaultException FormatFault(IReadOnlyList<SkillFormatProblem> problems)
    {
        var errors = new Dictionary<string, string[]>(StringComparer.Ordinal);
        var codes = new Dictionary<string, ErrorCodeEntry[]>(StringComparer.Ordinal);
        foreach (var group in problems.GroupBy(p => p.Field))
        {
            errors[group.Key] = [.. group.Select(p => $"The skill breaks a format rule: {p.Rule}.")];
            codes[group.Key] = [.. group.Select(p => new ErrorCodeEntry(AdminErrorCodes.SkillFormat.Code, new Dictionary<string, string> { ["rule"] = p.Rule }))];
        }

        return new ApiFaultException(400, ApiFaultException.ValidationTitle, new Dictionary<string, object?> { ["errors"] = errors, ["errorCodes"] = codes });
    }

    internal static string? ClassificationOf(string manifest) =>
        JsonNode.Parse(manifest)?["classification"] is JsonValue v && v.TryGetValue<string>(out var level) && Classification.IsValid(level) ? level : null;

    /// <summary>Assistants (not deleted) of <paramref name="departments"/> whose published version or draft links the skill.</summary>
    private static async Task<List<LinkingAssistant>> LinkingAssistantsAsync(AdminContext admin, Guid skillId, IReadOnlyList<Guid> departments, CancellationToken ct)
    {
        var assistants = await (from a in admin.Db.Assistants.AsNoTracking()
                                join d in admin.Db.Departments.AsNoTracking() on a.DepartmentId equals d.Id
                                where a.DeletedAt == null && departments.Contains(a.DepartmentId)
                                select new { a.Id, a.Name, DepartmentName = d.Name, a.PublishedVersionId, a.DraftVersionId }).ToListAsync(ct);
        var versionIds = assistants.SelectMany(a => new[] { a.PublishedVersionId, a.DraftVersionId }).OfType<Guid>().ToList();
        var linking = (await admin.Db.AssistantVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).Select(v => new { v.Id, v.Skills }).ToListAsync(ct))
            .Where(v => v.Skills.Any(l => l.SkillId == skillId)).Select(v => v.Id).ToHashSet();
        return [.. assistants.Where(a => (a.PublishedVersionId is { } p && linking.Contains(p)) || (a.DraftVersionId is { } d && linking.Contains(d)))
            .Select(a => new LinkingAssistant(a.Id, a.Name, a.DepartmentName)).OrderBy(a => a.Name, StringComparer.Ordinal)];
    }

    private static async Task<IReadOnlyList<SkillShareDto>> SharesAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var shares = await (from s in admin.Db.SkillShares.AsNoTracking()
                            join d in admin.Db.Departments.AsNoTracking() on s.DepartmentId equals d.Id
                            where s.SkillId == id
                            orderby d.Name
                            select new SkillShareDto(s.DepartmentId, d.Name, s.SharedBy, s.SharedAt)).ToListAsync(ct);
        var names = await ActorNames.OfAsync(admin, [(AuditEntityTypes.Skill, id)], ct);
        return [.. shares.Select(s => s with { SharedByName = names.Name(s.SharedBy) })];
    }

    private static async Task<IReadOnlyList<SkillVersionSummary>> VersionsAsync(AdminContext admin, Skill skill, CancellationToken ct)
    {
        var rows = await admin.Db.SkillVersions.AsNoTracking().Where(v => v.SkillId == skill.Id && v.State != SkillVersionStates.Draft)
            .OrderByDescending(v => v.VersionMajor).ThenByDescending(v => v.VersionMinor).ThenByDescending(v => v.VersionPatch).ToListAsync(ct);
        var names = await ActorNames.OfAsync(admin, [(AuditEntityTypes.Skill, skill.Id)], ct);
        return [.. rows.Select(v => new SkillVersionSummary(v.VersionLabel!, v.State, v.Id == skill.ServedVersionId, ClassificationOf(v.Manifest), v.PublishedAt, v.PublishedBy, v.GateRunId)
        {
            PublishedByName = names.Name(v.PublishedBy),
        })];
    }

    internal static async Task<SkillDto> DetailAsync(AdminContext admin, Skill skill, CancellationToken ct)
    {
        var owner = IsOwner(admin, await OwnDepartmentsAsync(admin, ct), skill);
        var draft = owner
            ? await admin.Db.SkillVersions.AsNoTracking().Where(v => v.SkillId == skill.Id && v.State == SkillVersionStates.Draft)
                .Select(v => new SkillDraftInfo(v.UpdatedAt, v.UpdatedBy, v.Version.ToString(CultureInfo.InvariantCulture))).SingleOrDefaultAsync(ct)
            : null;
        var versions = await VersionsAsync(admin, skill, ct);
        var canEdit = skill.DepartmentId is null ? admin.IsPlatformAdmin : owner;
        return new SkillDto(skill.Id, skill.Slug, skill.Name, skill.DepartmentId, skill.OwnerTeamId, skill.Classification,
            versions.FirstOrDefault(v => v.Served)?.Label, draft, versions, owner && skill.DepartmentId is not null ? await SharesAsync(admin, skill.Id, ct) : [],
            !owner && skill.DepartmentId is not null, canEdit, skill.UpdatedAt, skill.UpdatedBy, skill.Version.ToString(CultureInfo.InvariantCulture));
    }

    private static async Task<SkillDraftDto> DraftDtoAsync(AdminContext admin, Skill skill, SkillVersion v, bool isDraft, CancellationToken ct)
    {
        var files = await FilesAsync(admin, v.Id, ct);
        var tools = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == v.Id).Select(l => l.ToolId).ToListAsync(ct);
        IReadOnlyList<RuleProblem> warnings = isDraft ? [.. await SkillRules.CheckAsync(admin, skill, v, publishing: false, ct)] : [];
        IReadOnlyList<RuleProblem> advice = isDraft ? [.. SkillRules.Advice(v)] : [];
        var next = SkillVersionLabel.Next(await LatestLabelAsync(admin, skill.Id, ct));
        return new SkillDraftDto(isDraft ? v.Version.ToString(CultureInfo.InvariantCulture) : null, v.Description, v.Instructions, v.License,
            ClassificationOf(v.Manifest) ?? skill.Classification, Json(v.Manifest), Json(v.TestQuestions), files, tools,
            SkillPackage.EstimateTokens(v.Instructions), next.ToString(), [.. warnings.Select(ProblemDto.Of)], isDraft ? v.UpdatedAt : null)
        {
            Advice = [.. advice.Select(ProblemDto.Of)],
        };
    }

    /// <summary>
    /// The gate's cost before a publish (tools design §3.7): every test question on every model of the active linking
    /// assistants, each answered in at most <see cref="SkillGateEstimateDto.StepsPerQuestion"/> steps (a tool step and the final
    /// answer when the draft links tools, else one) of about <see cref="SkillGateEstimateDto.InputTokensPerStep"/> input and
    /// <see cref="SkillGateEstimateDto.OutputTokensPerStep"/> output tokens. Null cost when a model's price is unknown.
    /// </summary>
    internal static async Task<SkillGateEstimateDto> GateEstimateAsync(AdminContext admin, SkillVersion draft, CancellationToken ct)
    {
        var questions = SkillGate.Questions(draft.TestQuestions).Count;
        var models = (await SkillGateRunner.AssistantsAsync(admin.Db, draft.SkillId, ct)).Select(a => a.Published.GatewayModel!).ToList();
        var steps = await admin.Db.SkillVersionLinks.AsNoTracking().AnyAsync(l => l.SkillVersionId == draft.Id, ct) ? 2 : 1;
        var prices = await admin.Db.GatewayModels.AsNoTracking().Where(m => models.Contains(m.Name))
            .ToDictionaryAsync(m => m.Name, m => new Kalla.Domain.Access.ModelPricesEntry(m.InputPerMillionUsd, m.CachedInputPerMillionUsd, m.OutputPerMillionUsd), StringComparer.Ordinal, ct);
        decimal? total = 0m;
        foreach (var model in models)
        {
            var perStep = CostEstimate.Calculate(SkillGateEstimateDto.InputTokensPerStep, 0, SkillGateEstimateDto.OutputTokensPerStep, prices.GetValueOrDefault(model));
            total = perStep is { } cost && total is { } sum ? sum + (cost * steps * questions) : null;
        }

        return new SkillGateEstimateDto(questions, models, steps, total is { } t ? Math.Round(t, 4) : null);
    }

    /// <summary>The gate report of run <paramref name="runId"/> (tools design §3.7): per model, against the compared run.</summary>
    internal static async Task<SkillGateReportDto> GateReportAsync(AdminContext admin, Guid runId, CancellationToken ct)
    {
        var run = await admin.Db.EvaluationRuns.AsNoTracking().SingleAsync(r => r.Id == runId, ct);
        var results = await admin.Db.EvaluationResults.AsNoTracking().Where(r => r.RunId == runId).ToListAsync(ct);
        var compared = run.ComparedRunId is { } c ? await admin.Db.EvaluationResults.AsNoTracking().Where(r => r.RunId == c).ToListAsync(ct) : [];
        var comparedVersion = run.ComparedRunId is { } cr
            ? await (from r in admin.Db.EvaluationRuns.AsNoTracking()
                     join v in admin.Db.SkillVersions.AsNoTracking() on r.SubjectId equals v.Id
                     where r.Id == cr
                     select v.VersionLabel).SingleOrDefaultAsync(ct)
            : null;
        var models = results.Select(r => r.Model).OfType<string>().Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).Select(model =>
        {
            var mine = results.Where(r => r.Model == model).ToList();
            var theirs = compared.Where(r => r.Model == model).ToList();
            var (recall, mrr, retrievalCount) = SkillGateReport.Retrieval(mine);
            var (comparedRecall, comparedMrr, _) = SkillGateReport.Retrieval(theirs);
            var tooFew = retrievalCount < SkillGate.MinRetrievalQuestions;
            var (toolUse, toolCount) = SkillGateReport.Share(mine.Select(r => r.ToolUse));
            var (restraint, restraintCount) = SkillGateReport.Share(mine.Select(r => r.Restrained));
            return new SkillGateModelDto(model,
                new SkillGateRetrievalDto(retrievalCount, tooFew, tooFew ? null : recall, tooFew ? null : mrr, comparedRecall, comparedMrr),
                new SkillGateMeasureDto(toolCount, toolUse, SkillGateReport.Share(theirs.Select(r => r.ToolUse)).Share),
                new SkillGateMeasureDto(restraintCount, restraint, SkillGateReport.Share(theirs.Select(r => r.Restrained)).Share));
        }).ToList();
        var worse = SkillGateReport.Changes(results, compared).Where(x => !x.Better).Select(x => new SkillGateChangeDto(x.Question, x.Model, x.Measure)).ToList();
        return new SkillGateReportDto(run.Id, run.FinishedAt is null ? "running" : "finished", run.QuestionCount ?? 0, run.StartedAt, run.FinishedAt, comparedVersion,
            models, worse);
    }

    private static async Task<SkillVersionDto> VersionDtoAsync(AdminContext admin, SkillVersion v, CancellationToken ct)
    {
        var files = await FilesAsync(admin, v.Id, ct);
        var tools = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == v.Id).Select(l => l.ToolId).ToListAsync(ct);
        return new SkillVersionDto(v.VersionLabel!, v.State, v.Description, v.Instructions, v.License, ClassificationOf(v.Manifest), Json(v.Manifest),
            Json(v.TestQuestions), files, tools, v.ContentHash is null ? null : Convert.ToHexString(v.ContentHash).ToLowerInvariant(),
            SkillPackage.EstimateTokens(v.Instructions), v.PublishedAt, v.PublishedBy, v.GateRunId)
        {
            PublishedByName = (await ActorNames.OfAsync(admin, [(AuditEntityTypes.Skill, v.SkillId)], ct)).Name(v.PublishedBy),
        };
    }

    private static async Task<IReadOnlyList<SkillFileDto>> FilesAsync(AdminContext admin, Guid versionId, CancellationToken ct) =>
        await admin.Db.SkillVersionFiles.AsNoTracking().Where(f => f.SkillVersionId == versionId).OrderBy(f => f.Path)
            .Select(f => new SkillFileDto(f.Path, f.MediaType, f.Content, f.Bytes)).ToListAsync(ct);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return document.RootElement.Clone();
    }
}

/// <summary>
/// The skill rules of the admin API (tools design §3.4–§3.6, §3.10; admin design V4, V5, V6, V12, V13, V14, V18, V19): the
/// draft's cross-rules (tool links visible to the department, the skill's level ≥ each tool's result level, enough test
/// questions to publish), and serve's re-check of every assistant whose published version links the skill.
/// </summary>
public static class SkillRules
{
    /// <summary>V12: the skill bodies of an assistant without tools, in estimated tokens (tools design §3.9).</summary>
    public const int MaxRagSkillTokens = AssistantSkills.MaxRagTokens;

    /// <summary>
    /// The draft's problems: the format rules again (the draft may predate a rule), V19 (each linked tool exists, is not removed,
    /// and is granted to the skill's department, or to all departments; a platform skill only links the latter), V4's
    /// <c>skill_below_link</c>, and when <paramref name="publishing"/> at least 5 test questions with one negative.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> CheckAsync(AdminContext admin, Skill skill, SkillVersion draft, bool publishing, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(draft);
        var problems = new List<RuleProblem>();
        var files = await admin.Db.SkillVersionFiles.AsNoTracking().Where(f => f.SkillVersionId == draft.Id)
            .Select(f => new SkillFileInput(f.Path, f.Content)).ToListAsync(ct);
        var toolIds = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == draft.Id).Select(l => l.ToolId).ToListAsync(ct);
        var evals = JsonNode.Parse(string.IsNullOrWhiteSpace(draft.TestQuestions) ? "{}" : draft.TestQuestions);
        problems.AddRange(SkillPackage.Check(new(skill.Slug, draft.Description, draft.Instructions, files, toolIds.Count, evals))
            .Select(p => new RuleProblem(AdminErrorCodes.SkillFormat, new Dictionary<string, string> { ["rule"] = p.Rule, ["field"] = p.Field }, [])));

        var tools = await (from t in admin.Db.Tools.AsNoTracking()
                           join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                           where toolIds.Contains(t.Id)
                           select new { t.Id, t.Name, t.State, t.AllDepartments, Server = s.Slug, s.ResultClassification }).ToListAsync(ct);
        var granted = skill.DepartmentId is { } department
            ? (await admin.Db.ToolDepartmentGrants.AsNoTracking().Where(g => g.DepartmentId == department && toolIds.Contains(g.ToolId)).Select(g => g.ToolId).ToListAsync(ct)).ToHashSet()
            : [];
        var invisible = toolIds.Where(id => tools.SingleOrDefault(t => t.Id == id) is not { } tool || tool.State == ToolStates.Removed ||
            !(tool.AllDepartments || granted.Contains(id))).ToList();
        if (invisible.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolGrantMissing, null,
                [.. invisible.Select(id => tools.SingleOrDefault(t => t.Id == id) is { } t ? $"{t.Server}/{t.Name}" : id.ToString())]));
        }

        // V4 (tools design §3.10): the skill's level is at least what each linked tool's server returns.
        var level = SkillEndpoints.ClassificationOf(draft.Manifest) ?? skill.Classification;
        var above = tools.Where(t => !Kalla.Domain.Access.Levels.AtMost(t.ResultClassification, level)).ToList();
        if (above.Count > 0)
        {
            var highest = above.Select(t => t.ResultClassification).MaxBy(Levels.Rank)!;
            problems.Add(new(AdminErrorCodes.SkillBelowLink, new Dictionary<string, string> { ["level"] = highest }, [.. above.Select(t => $"{t.Server}/{t.Name}")]));
        }

        if (publishing)
        {
            var (count, _) = SkillPackage.CheckTestQuestions(evals);
            if (count.Total < SkillPackage.MinTestQuestionsToPublish || count.Negative < 1)
            {
                problems.Add(new(AdminErrorCodes.SkillTestsTooFew, new Dictionary<string, string>
                {
                    ["total"] = count.Total.ToString(CultureInfo.InvariantCulture), ["negative"] = count.Negative.ToString(CultureInfo.InvariantCulture),
                }, []));
            }
        }

        return problems;
    }

    /// <summary>The editor's advice (tools design §3.1): a description above 300 characters, a body above 12,000. Never a refusal.</summary>
    public static IEnumerable<RuleProblem> Advice(SkillVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (version.Description.Length > SkillPackage.DescriptionWarning)
        {
            yield return new(AdminErrorCodes.SkillFormat, new Dictionary<string, string>
            {
                ["rule"] = $"a description above {SkillPackage.DescriptionWarning} characters is paid on every progressive agent call", ["field"] = "description",
            }, []);
        }

        if (version.Instructions.Length > SkillPackage.BodyWarning)
        {
            yield return new(AdminErrorCodes.SkillFormat, new Dictionary<string, string>
            {
                ["rule"] = $"a body above {SkillPackage.BodyWarning} characters rarely fits the static budget", ["field"] = "instructions",
            }, []);
        }
    }

    /// <summary>
    /// V18: the assistants (active, not deleted) whose published version links <paramref name="skill"/>, each with the problems
    /// it would have with <paramref name="candidate"/> served (V4, V5, V6, V12, V13, V14); only those with a problem.
    /// </summary>
    public static async Task<IReadOnlyList<BrokenAssistant>> ServeProblemsAsync(AdminContext admin, Skill skill, SkillVersion candidate, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(candidate);
        var assistants = await admin.Db.Assistants.AsNoTracking()
            .Where(a => a.DeletedAt == null && a.State == AssistantStates.Active && a.PublishedVersionId != null).ToListAsync(ct);
        var versionIds = assistants.Select(a => a.PublishedVersionId!.Value).ToList();
        var versions = (await admin.Db.AssistantVersions.AsNoTracking().Where(v => versionIds.Contains(v.Id)).ToListAsync(ct))
            .Where(v => v.Skills.Any(l => l.SkillId == skill.Id)).ToDictionary(v => v.Id);
        var broken = new List<BrokenAssistant>();
        foreach (var assistant in assistants.Where(a => versions.ContainsKey(a.PublishedVersionId!.Value)).OrderBy(a => a.Name, StringComparer.Ordinal))
        {
            var problems = await AssistantProblemsAsync(admin, assistant, versions[assistant.PublishedVersionId!.Value],
                new Dictionary<Guid, SkillVersion> { [skill.Id] = candidate }, ct);
            if (problems.Count > 0)
            {
                broken.Add(new(assistant.Id, assistant.Name, problems));
            }
        }

        return broken;
    }

    /// <summary>
    /// The skills of <paramref name="skillIds"/> that an assistant of <paramref name="departmentId"/> may link (V12, tools design
    /// §3.6): its department's own, those shared with it, and platform skills.
    /// </summary>
    public static async Task<HashSet<Guid>> UsableAsync(Kalla.Infrastructure.Persistence.RagDbContext db, Guid departmentId, IReadOnlyList<Guid> skillIds,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(skillIds);
        if (skillIds.Count == 0)
        {
            return [];
        }

        var shared = db.SkillShares.Where(s => s.DepartmentId == departmentId).Select(s => s.SkillId);
        return (await db.Skills.AsNoTracking()
            .Where(s => skillIds.Contains(s.Id) && (s.DepartmentId == null || s.DepartmentId == departmentId || shared.Contains(s.Id)))
            .Select(s => s.Id).ToListAsync(ct)).ToHashSet();
    }

    /// <summary>
    /// An assistant version's skill and direct tool links on draft save (warnings) and on publish and restore (refusals): V34's
    /// skill part (each linked skill exists and, when <paramref name="publishing"/>, a skill the assistant may use has a served
    /// version: always the served version is included, tools design §3.5), V12's direct tool part
    /// (<see cref="ToolLinkRules.ProblemsAsync"/>), then <see cref="AssistantProblemsAsync"/> with each served version and the
    /// direct tools (V4, V5, V6, V12, V13, V14). None without links.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> LinkProblemsAsync(AdminContext admin, Assistant assistant, AssistantVersion version, bool publishing,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        if (version.Skills.Count == 0 && version.Tools.Count == 0)
        {
            return [];
        }

        var problems = new List<RuleProblem>();
        problems.AddRange(await ToolLinkRules.ProblemsAsync(admin, assistant, version, ct));
        var ids = version.Skills.Select(l => l.SkillId).Distinct().ToList();
        var skills = await admin.Db.Skills.AsNoTracking().Where(s => ids.Contains(s.Id)).Select(s => new { s.Id, s.Name, s.ServedVersionId }).ToListAsync(ct);
        var missing = ids.Where(id => skills.All(s => s.Id != id)).ToList();
        if (missing.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "skill" }, [.. missing.Select(m => m.ToString())]));
        }

        if (publishing)
        {
            // Named only when the assistant's department may use the skill; another department's unshared skill is skill_not_shared.
            var usable = await UsableAsync(admin.Db, assistant.DepartmentId, ids, ct);
            var unserved = skills.Where(s => s.ServedVersionId is null && usable.Contains(s.Id)).Select(s => s.Name).ToList();
            if (unserved.Count > 0)
            {
                problems.Add(new(AdminErrorCodes.VersionLinkMissing, new Dictionary<string, string> { ["link"] = "skill" }, unserved));
            }
        }

        problems.AddRange(await AssistantProblemsAsync(admin, assistant, version, new Dictionary<Guid, SkillVersion>(), ct));
        return problems;
    }

    /// <summary>
    /// Whether an assistant version uses tools (admin design §4.5 <c>usesTools</c>, derived, never written;
    /// <see cref="AssistantSkills.UsesTools"/>): it links a tool directly, or a linked skill's served version links a tool the
    /// link does not exclude.
    /// </summary>
    public static async Task<bool> UsesToolsAsync(AdminContext admin, IReadOnlyList<SkillLink> links, IReadOnlyList<ToolLink> direct, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(links);
        ArgumentNullException.ThrowIfNull(direct);
        if (direct.Count > 0)
        {
            return true;
        }

        if (links.Count == 0)
        {
            return false;
        }

        var ids = links.Select(l => l.SkillId).Distinct().ToList();
        var served = await admin.Db.Skills.AsNoTracking().Where(s => ids.Contains(s.Id) && s.ServedVersionId != null)
            .ToDictionaryAsync(s => s.Id, s => s.ServedVersionId!.Value, ct);
        var versionIds = served.Values.ToList();
        var tools = (await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => versionIds.Contains(l.SkillVersionId)).ToListAsync(ct))
            .ToLookup(l => l.SkillVersionId, l => l.ToolId);
        return links.Any(l => served.TryGetValue(l.SkillId, out var v) && tools[v].Any(t => !l.ExcludedToolIds.Contains(t)));
    }

    /// <summary>
    /// The skill and tool rules of one assistant version (V4, V5, V6, V12, V13, V14) with each linked skill's served version, or
    /// the version in <paramref name="served"/> for a skill it names (a serve or rollback being checked), and the tools linked
    /// directly (tools design §5.1, §5.4: the composition is the direct tools and every served skill's tools). A skill not served
    /// yet contributes nothing.
    /// </summary>
    public static async Task<IReadOnlyList<RuleProblem>> AssistantProblemsAsync(AdminContext admin, Assistant assistant, AssistantVersion version,
        IReadOnlyDictionary<Guid, SkillVersion> served, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(served);
        var problems = new List<RuleProblem>();
        var links = version.Skills.DistinctBy(l => l.SkillId).ToList();
        if (links.Count > AssistantVersion.MaxSkills)
        {
            problems.Add(new(AdminErrorCodes.TooManySkills, null, []));
        }

        var skillIds = links.Select(l => l.SkillId).ToList();
        var skills = await admin.Db.Skills.AsNoTracking().Where(s => skillIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        var shared = (await admin.Db.SkillShares.AsNoTracking().Where(s => skillIds.Contains(s.SkillId) && s.DepartmentId == assistant.DepartmentId)
            .Select(s => s.SkillId).ToListAsync(ct)).ToHashSet();
        var foreign = skills.Values.Where(s => s.DepartmentId is { } d && d != assistant.DepartmentId && !shared.Contains(s.Id)).Select(s => s.Name).ToList();
        if (foreign.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.SkillNotShared, null, foreign));
        }

        // Each linked skill's version as it would be served.
        var servedIds = skills.Values.Where(s => !served.ContainsKey(s.Id) && s.ServedVersionId is not null).Select(s => s.ServedVersionId!.Value).ToList();
        var versions = (await admin.Db.SkillVersions.AsNoTracking().Where(v => servedIds.Contains(v.Id)).ToListAsync(ct))
            .Concat(served.Values.Where(v => skills.ContainsKey(v.SkillId))).ToDictionary(v => v.SkillId);

        // V4: the assistant's level is at least each linked skill's.
        var levels = versions.Values.Select(v => (Skill: skills[v.SkillId], Level: SkillEndpoints.ClassificationOf(v.Manifest) ?? skills[v.SkillId].Classification)).ToList();
        var above = levels.Where(s => !Kalla.Domain.Access.Levels.AtMost(s.Level, assistant.Classification)).ToList();
        if (above.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.AssistantBelowSkill,
                new Dictionary<string, string> { ["skill"] = above[0].Skill.Name, ["level"] = above[0].Level }, [.. above.Select(s => s.Skill.Name)]));
        }

        // The tools the assistant reaches: those linked directly (layer 2, user 2026-11-30), then each served version's links less
        // the link's excluded tools (tools design §5.1 layer 3).
        var versionIds = versions.Values.Select(v => v.Id).ToList();
        var linkRows = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => versionIds.Contains(l.SkillVersionId)).ToListAsync(ct);
        var toolIds = ToolLink.Ids(version.Tools).Concat(links.Where(l => versions.ContainsKey(l.SkillId))
            .SelectMany(l => linkRows.Where(r => r.SkillVersionId == versions[l.SkillId].Id && !l.ExcludedToolIds.Contains(r.ToolId)).Select(r => r.ToolId)))
            .Distinct().ToList();
        var tools = await admin.Db.Tools.AsNoTracking().Where(t => toolIds.Contains(t.Id)).ToListAsync(ct);
        var serverIds = tools.Select(t => t.ToolServerId).Distinct().ToList();
        var servers = await admin.Db.ToolServers.AsNoTracking().Where(s => serverIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id, ct);
        // The mode is decided on the links alone (data-model §2.1): a direct link to a tool that no longer exists still makes one.
        var usesTools = tools.Count > 0 || version.Tools.Count > 0;

        // V5 and V6 (tools design §5.3): each reachable server may receive the run's level and returns no more than it.
        var history = await AssistantEndpoints.AudienceClientsAsync(admin, assistant.Id, ct);
        var ceilings = history.Where(c => c.StoresHistory).Select(c => c.ClassificationCeiling).ToList();
        var uncleared = servers.Values.Where(s => !ToolLevels.ClearanceCovers(s.Clearance, assistant.Classification, ceilings)).Select(s => s.Name).ToList();
        if (uncleared.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolClearance, null, uncleared));
        }

        var returnsAbove = servers.Values.Where(s => !Kalla.Domain.Access.Levels.AtMost(s.ResultClassification, assistant.Classification)).Select(s => s.Name).ToList();
        if (returnsAbove.Count > 0)
        {
            problems.Add(new(AdminErrorCodes.ToolResultLevel, null, returnsAbove));
        }

        // V12 (tools design §3.9): without tools, every body goes into the prompt, at most 6,000 estimated tokens together.
        if (!usesTools)
        {
            var tokens = versions.Values.Sum(v => SkillPackage.EstimateTokens(v.Instructions));
            if (tokens > MaxRagSkillTokens)
            {
                problems.Add(new(AdminErrorCodes.SkillBodiesTooLong, new Dictionary<string, string> { ["tokens"] = tokens.ToString(CultureInfo.InvariantCulture) }, []));
            }
        }

        if (usesTools)
        {
            problems.AddRange(await TrifectaAsync(admin, assistant, version, tools, servers, ct));
            // V14: an assistant that uses tools needs a model with tool support and a synced price (tools design §6.4–§6.5).
            var model = await admin.Db.GatewayModels.AsNoTracking().SingleOrDefaultAsync(m => m.Name == version.GatewayModel, ct);
            var name = version.GatewayModel ?? "(none)";
            if (model is not { SupportsTools: true })
            {
                problems.Add(new(AdminErrorCodes.ModelNoTools, new Dictionary<string, string> { ["model"] = name }, [name]));
            }

            if (model is not { InputPerMillionUsd: not null, OutputPerMillionUsd: not null })
            {
                problems.Add(new(AdminErrorCodes.PriceUnknown, new Dictionary<string, string> { ["model"] = name }, [name]));
            }

            // V14: the stored limits within the hard caps (a cap lowered after they were saved; the run lowers them anyway).
            if (AgentLimits.FromQuerySteps(version.QuerySteps)?.FirstAbove(AgentLimits.HardCaps) is { } aboveCap)
            {
                problems.Add(new(AdminErrorCodes.LimitAboveCap, new Dictionary<string, string> { ["field"] = aboveCap }, [aboveCap]));
            }
        }

        return problems;
    }

    private static JsonElement Element(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }

    /// <summary>V13 (tools design §5.4): the composition of the version's collections and the reachable tools.</summary>
    private static async Task<IEnumerable<RuleProblem>> TrifectaAsync(AdminContext admin, Assistant assistant, AssistantVersion version, IReadOnlyList<Tool> tools,
        Dictionary<Guid, ToolServer> servers, CancellationToken ct)
    {
        var collectionIds = version.LinkedCollectionIds().Distinct().ToList();
        var collections = await admin.Db.Collections.AsNoTracking().Where(c => collectionIds.Contains(c.Id) && c.DeletedAt == null)
            .Select(c => new { c.Id, c.Name, c.Classification, ThirdParty = admin.Db.Sources.Any(s => s.CollectionId == c.Id && s.DeletedAt == null && s.ContainsThirdPartyText) })
            .ToListAsync(ct);
        var pinned = tools.Select(t => t.PinnedDefinitionId).OfType<Guid>().ToList();
        var definitions = await admin.Db.ToolDefinitions.AsNoTracking().Where(d => pinned.Contains(d.Id)).ToDictionaryAsync(d => d.Id, ct);
        using var failClosed = JsonDocument.Parse("true");
        var entries = new List<TrifectaToolEntry>();
        foreach (var tool in tools)
        {
            var definition = tool.PinnedDefinitionId is { } p ? definitions.GetValueOrDefault(p) : null;
            // A tool without a pinned definition takes free text and is open-world as far as this check knows (fail closed).
            var schema = definition is null ? failClosed.RootElement.Clone() : Element(definition.InputSchema);
            bool? openWorld = definition?.Annotations is { } annotations && JsonNode.Parse(annotations)?["openWorldHint"] is JsonValue hint &&
                hint.GetValueKind() is JsonValueKind.True or JsonValueKind.False ? hint.GetValue<bool>() : null;
            var server = servers[tool.ToolServerId];
            entries.Add(new(tool.Id, $"{server.Slug}/{tool.Name}", server.ResultClassification, server.ContainsThirdPartyText, tool.RiskLevel, openWorld, schema));
        }

        var result = LethalTrifecta.Evaluate(new(assistant.Classification,
            [.. collections.Select(c => new TrifectaCollectionEntry(c.Id, c.Name, c.Classification, c.ThirdParty))], entries));
        if (!result.Refused)
        {
            return [];
        }

        return [new RuleProblem(AdminErrorCodes.LethalTrifecta, null,
            [.. collections.Where(c => result.Collections.Contains(c.Id)).Select(c => c.Name), .. entries.Where(t => result.Tools.Contains(t.Id)).Select(t => t.Name)])];
    }
}

/// <summary>An assistant serve would break, with its problems (V18).</summary>
public sealed record BrokenAssistant(Guid Id, string Name, IReadOnlyList<RuleProblem> Problems);

/// <summary>An assistant whose version links a skill, for the share list's refusal.</summary>
public sealed record LinkingAssistant(Guid Id, string Name, string DepartmentName);

/// <summary>A rule problem as the API writes it: <c>code</c>, <c>params</c>, <c>affected</c>.</summary>
public sealed record ProblemDto(string Code, IReadOnlyDictionary<string, string>? Params, IReadOnlyList<string> Affected)
{
    public static ProblemDto Of(RuleProblem problem)
    {
        ArgumentNullException.ThrowIfNull(problem);
        return new(problem.Code.Code, problem.Params, problem.Affected);
    }
}

public sealed record SkillSummary(Guid Id, string Slug, string Name, Guid? DepartmentId, string Classification, string? ServedVersion, bool HasDraft, bool Shared,
    DateTimeOffset UpdatedAt);

public sealed record SkillDraftInfo(DateTimeOffset UpdatedAt, string? UpdatedBy, string Version);

public sealed record SkillVersionSummary(string Label, string State, bool Served, string? Classification, DateTimeOffset? PublishedAt, string? PublishedBy, Guid? GateRunId)
{
    /// <summary>The publisher's name from the skill's audit entries (#1317), null when none has it.</summary>
    public string? PublishedByName { get; init; }
}

public sealed record SkillShareDto(Guid DepartmentId, string DepartmentName, string SharedBy, DateTimeOffset SharedAt)
{
    /// <summary>The sharer's name from the skill's audit entries (#1317), null when none has it.</summary>
    public string? SharedByName { get; init; }
}

/// <summary>
/// A skill: <see cref="Shared"/> when the caller sees it through a share (read only, no draft, no share list);
/// <see cref="CanEdit"/> when the caller may write it.
/// </summary>
public sealed record SkillDto(Guid Id, string Slug, string Name, Guid? DepartmentId, Guid? OwnerTeamId, string Classification, string? ServedVersion,
    SkillDraftInfo? Draft, IReadOnlyList<SkillVersionSummary> Versions, IReadOnlyList<SkillShareDto> SharedWith, bool Shared, bool CanEdit,
    DateTimeOffset UpdatedAt, string? UpdatedBy, string Version);

public sealed record SkillFileDto(string Path, string MediaType, string Content, int Bytes);

/// <summary>
/// The draft (or, with <see cref="Version"/> null, the latest version the next edit starts from): the fields, <c>kalla.json</c>,
/// <c>evals/evals.json</c>, the estimated tokens of the body, the label the editor proposes, and the cross-rules as warnings.
/// </summary>
public sealed record SkillDraftDto(string? Version, string Description, string Instructions, string? License, string Classification, JsonElement Manifest,
    JsonElement TestQuestions, IReadOnlyList<SkillFileDto> Files, IReadOnlyList<Guid> ToolIds, int Tokens, string NextLabel, IReadOnlyList<ProblemDto> Warnings,
    DateTimeOffset? UpdatedAt)
{
    /// <summary>What is worth a look but never stops a publish (#1317: kept apart from <see cref="Warnings"/>, which do).</summary>
    public IReadOnlyList<ProblemDto> Advice { get; init; } = [];
}

public sealed record SkillVersionDto(string Label, string State, string Description, string Instructions, string? License, string? Classification,
    JsonElement Manifest, JsonElement TestQuestions, IReadOnlyList<SkillFileDto> Files, IReadOnlyList<Guid> ToolIds, string? ContentHash, int Tokens,
    DateTimeOffset? PublishedAt, string? PublishedBy, Guid? GateRunId)
{
    /// <summary>The publisher's name from the skill's audit entries (#1317), null when none has it.</summary>
    public string? PublishedByName { get; init; }
}

/// <summary>Validate's answer: <see cref="Valid"/> when publish would pass the rules; the advice never blocks.</summary>
public sealed record SkillValidationDto(bool Valid, IReadOnlyList<ProblemDto> Problems, IReadOnlyList<ProblemDto> Advice, int Tokens);

public sealed record SkillAudit(Guid Id, string Slug, string Name, Guid? DepartmentId, Guid? OwnerTeamId, string Classification, Guid? ServedVersionId)
{
    public static SkillAudit Of(Skill s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Id, s.Slug, s.Name, s.DepartmentId, s.OwnerTeamId, s.Classification, s.ServedVersionId);
    }
}

/// <summary>A draft as audited: its text fields, the manifest and test questions, the files by path with size and hash, the tool links.</summary>
public sealed record SkillDraftAudit(Guid Id, string Description, string Instructions, string? License, string Manifest, string TestQuestions,
    IReadOnlyList<SkillFileAudit> Files, IReadOnlyList<Guid> ToolIds)
{
    public static SkillDraftAudit Of(SkillVersion v, IReadOnlyList<SkillFileInput> files, IReadOnlyList<Guid> toolIds)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(files);
        return new(v.Id, v.Description, v.Instructions, v.License, v.Manifest, v.TestQuestions,
            [.. files.Select(f => new SkillFileAudit(f.Path, f.Content.Length, Convert.ToHexString(SkillPackage.FileHash(f.Content)).ToLowerInvariant()))], toolIds);
    }
}

public sealed record SkillFileAudit(string Path, int Characters, string Sha256);

public sealed record SkillCreateRequest : AdminRequest, IValidatableObject
{
    /// <summary>The Agent Skills name; from <see cref="Name"/> when empty (å, ä → a, ö → o).</summary>
    [StringLength(Skill.MaxSlug)]
    public string? Slug { get; init; }

    [Required, StringLength(Skill.MaxName, MinimumLength = 1)]
    public string Name { get; init; } = "";

    /// <summary>The owning department; none for a platform skill (platform admins only).</summary>
    public Guid? DepartmentId { get; init; }

    public Guid? OwnerTeamId { get; init; }

    [Required]
    public string Classification { get; init; } = "";

    [StringLength(SkillVersion.MaxDescription)]
    public string? Description { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Domain.Classification.IsValid(Classification))
        {
            yield return new ValidationResult("The level must be public, internal or sensitive.", [nameof(Classification)]);
        }
    }
}

public sealed record SkillUpdateRequest : AdminRequest
{
    [Required, StringLength(Skill.MaxName, MinimumLength = 1)]
    public string Name { get; init; } = "";

    public Guid? OwnerTeamId { get; init; }

    [Required]
    public string? Version { get; init; }
}

/// <summary>
/// The draft (tools design §3.2, §3.6): description, body (<c>SKILL.md</c> without frontmatter), license, level, files, tool links,
/// test questions (<c>evals/evals.json</c>) and the editor's <c>kalla.json</c>, which is checked against the manifest schema and
/// of which the platform keeps <c>language</c>; <c>classification</c>, <c>owner</c>, <c>tools</c> and <c>version</c> come from the skill.
/// <see cref="Version"/> is the draft's token, null when there is no draft yet.
/// </summary>
public sealed record SkillDraftRequest : AdminRequest, IValidatableObject
{
    public string? Version { get; init; }

    public string Description { get; init; } = "";

    public string Instructions { get; init; } = "";

    [StringLength(SkillVersion.MaxLicense)]
    public string? License { get; init; }

    [Required]
    public string Classification { get; init; } = "";

    public IReadOnlyList<SkillFileRequest>? Files { get; init; } = [];

    public IReadOnlyList<Guid>? ToolIds { get; init; } = [];

    public JsonObject? TestQuestions { get; init; }

    public JsonObject? Manifest { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Domain.Classification.IsValid(Classification))
        {
            yield return new ValidationResult("The level must be public, internal or sensitive.", [nameof(Classification)]);
        }
    }
}

/// <summary>A file of the draft: a path under <c>references/</c> or <c>assets/</c> and its text.</summary>
public sealed record SkillFileRequest
{
    public string Path { get; init; } = "";

    public string Content { get; init; } = "";
}

public sealed record SkillPublishRequest : AdminRequest
{
    /// <summary><c>MAJOR.MINOR.PATCH</c>, greater than every existing label.</summary>
    [Required]
    public string? VersionLabel { get; init; }

    /// <summary>The draft's token.</summary>
    [Required]
    public string? Version { get; init; }
}

public sealed record SkillServeRequest : AdminRequest
{
    [Required]
    public string? VersionLabel { get; init; }

    /// <summary>The skill's token.</summary>
    [Required]
    public string? Version { get; init; }
}

public sealed record SkillVersionRequest : AdminRequest
{
    /// <summary>The skill's token.</summary>
    [Required]
    public string? Version { get; init; }
}

public sealed record SkillSharesRequest : AdminRequest
{
    [MaxLength(500)]
    public IReadOnlyList<Guid> DepartmentIds { get; init; } = [];

    /// <summary>The skill's token.</summary>
    [Required]
    public string? Version { get; init; }
}

/// <summary>A measure on one model: how many questions have it, its value, and the compared run's on the same model.</summary>
public sealed record SkillGateMeasureDto(int Questions, decimal? Value, decimal? Compared);

/// <summary>Retrieval on one model: recall@10 and MRR with counts; <see cref="TooFew"/> below five questions (§3.7).</summary>
public sealed record SkillGateRetrievalDto(int Questions, bool TooFew, decimal? RecallAt10, decimal? Mrr, decimal? ComparedRecallAt10, decimal? ComparedMrr);

/// <summary>One model's report (tools design §3.7).</summary>
public sealed record SkillGateModelDto(string Model, SkillGateRetrievalDto Retrieval, SkillGateMeasureDto ToolUse, SkillGateMeasureDto Restraint);

/// <summary>A question that got worse on a model against the compared run, in one measure.</summary>
public sealed record SkillGateChangeDto(string Question, string Model, string Measure);

/// <summary>
/// The gate report of a version (tools design §3.7, admin design §7.2): the run's state, the version it is compared with,
/// each model's measures, and the questions that got worse.
/// </summary>
public sealed record SkillGateReportDto(Guid RunId, string State, int Questions, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, string? ComparedVersion,
    IReadOnlyList<SkillGateModelDto> Models, IReadOnlyList<SkillGateChangeDto> Worse);

/// <summary>
/// What publishing a draft costs in gate runs (tools design §3.7): its questions, the models they run on, the steps per
/// question and the estimated total in USD (null when a model's price is unknown; zero without a model).
/// </summary>
public sealed record SkillGateEstimateDto(int Questions, IReadOnlyList<string> Models, int StepsPerQuestion, decimal? EstimatedUsd)
{
    /// <summary>The input tokens a step is estimated at: the skill and the question with retrieved passages.</summary>
    public const int InputTokensPerStep = 4_000;

    /// <summary>The output tokens a step is estimated at.</summary>
    public const int OutputTokensPerStep = 500;
}
