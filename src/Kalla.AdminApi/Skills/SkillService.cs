using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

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
public sealed class SkillService(AdminContext admin, SkillGateRunner gates)
{
    /// <summary>Skills of the caller's departments, shared with them, and platform skills.</summary>
    public async Task<PageDto<SkillSummary>> ListAsync(PageQuery page, CancellationToken ct)
    {
        var query = Visible();
        if (!string.IsNullOrWhiteSpace(page.Q))
        {
            var q = Like.Contains(page.Q.Trim());
            query = query.Where(s => EF.Functions.ILike(s.Name, q, Like.EscapeCharacter) || EF.Functions.ILike(s.Slug, q, Like.EscapeCharacter));
        }

        var total = await query.CountAsync(ct);
        var rows = await query.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).Skip(page.Skip).Take(page.Take).ToListAsync(ct);
        var own = await OwnDepartmentsAsync(ct);
        var ids = rows.Select(s => s.Id).ToList();
        var versions = await admin.Db.SkillVersions.AsNoTracking().Where(v => ids.Contains(v.SkillId))
            .Select(v => new { v.Id, v.SkillId, v.VersionLabel, v.State }).ToListAsync(ct);
        return new PageDto<SkillSummary>([.. rows.Select(s => new SkillSummary(s.Id, s.Slug, s.Name, s.DepartmentId, s.Classification,
            versions.SingleOrDefault(v => v.Id == s.ServedVersionId)?.VersionLabel,
            versions.Any(v => v.SkillId == s.Id && v.State == SkillVersionStates.Draft), s.DepartmentId is not null && !IsOwner(own, s), s.UpdatedAt))], total);
    }

    /// <summary>One skill: its fields, served version, versions and share list.</summary>
    public async Task<SkillDto> GetAsync(Guid id, CancellationToken ct) => await DetailAsync(await LoadVisibleAsync(id, ct), ct);

    /// <summary>Create a skill with an empty draft (no department: a platform skill, platform admins only).</summary>
    public async Task<SkillDto> CreateAsync(SkillCreateRequest request, CancellationToken ct)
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
                throw SkillManifest.FormatFault([new SkillFormatProblem("slug", SkillPackage.NameRule)]);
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
                Manifest = SkillManifest.Build(null, request.Classification, department?.CostCenterCode, []).ToJsonString(),
                TestQuestions = SkillManifest.TestQuestions(null, slug).ToJsonString(),
                CreatedBy = admin.Actor, CreatedAt = admin.Now, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
            });
            return new AdminChange<Skill>(skill, "create", AuditEntityTypes.Skill, skill.Id, null, SkillAudit.Of(skill))
            {
                DepartmentId = skill.DepartmentId, Classification = skill.Classification,
            };
        }, ct);
        return await DetailAsync(created, ct);
    }

    /// <summary>A skill's own fields: display name and owner team.</summary>
    public async Task<SkillDto> UpdateAsync(Guid id, SkillUpdateRequest request, CancellationToken ct)
    {
        var saved = await admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(id, attempt);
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
            Stamp(skill);
            return new AdminChange<Skill>(skill, "update", AuditEntityTypes.Skill, skill.Id, before, SkillAudit.Of(skill))
            {
                DepartmentId = skill.DepartmentId, Classification = skill.Classification,
            };
        }, ct);
        return await DetailAsync(saved, ct);
    }

    /// <summary>The draft, or the latest version the next edit starts from.</summary>
    public async Task<SkillDraftDto> GetDraftAsync(Guid id, CancellationToken ct)
    {
        var skill = await LoadOwnedAsync(id, ct);
        var draft = await admin.Db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, ct);
        if (draft is null)
        {
            // No draft since the last publish: the latest version is what the first edit starts from (version null).
            var latest = await LatestAsync(id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
            return await DraftDtoAsync(skill, latest, isDraft: false, ct);
        }

        return await DraftDtoAsync(skill, draft, isDraft: true, ct);
    }

    /// <summary>Save the draft (created on the first edit); format and limits refuse, the cross-rules come back as warnings.</summary>
    public async Task<SkillDraftDto> SaveDraftAsync(Guid id, SkillDraftRequest request, CancellationToken ct)
    {
        var (skill, draft) = await admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(id, attempt);
            var files = (request.Files ?? []).Select(f => new SkillFileInput(f?.Path ?? "", f?.Content ?? "")).ToList();
            var toolIds = (request.ToolIds ?? []).Distinct().ToList();
            var problems = SkillPackage.Check(new(skill.Slug, request.Description, request.Instructions, files, toolIds.Count, request.TestQuestions)).ToList();
            problems.AddRange(SkillManifest.Problems(request.Manifest));
            if (problems.Count > 0)
            {
                throw SkillManifest.FormatFault(problems);
            }

            var tools = await ToolRefsAsync(toolIds, attempt);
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
            draft.Manifest = SkillManifest.Build(request.Manifest, request.Classification, department, tools).ToJsonString();
            draft.TestQuestions = SkillManifest.TestQuestions(request.TestQuestions, skill.Slug).ToJsonString();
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
        return await DraftDtoAsync(skill, draft, isDraft: true, ct);
    }

    /// <summary>Check the saved draft as publish would.</summary>
    public async Task<SkillValidationDto> ValidateDraftAsync(Guid id, CancellationToken ct)
    {
        var skill = await LoadWritableAsync(id, ct, tracked: false);
        var draft = await admin.Db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
        var problems = await SkillRules.CheckAsync(admin, skill, draft, publishing: true, ct);
        return new SkillValidationDto(problems.Count == 0, [.. problems.Select(ProblemDto.Of)], [.. SkillRules.Advice(draft).Select(ProblemDto.Of)],
            SkillPackage.EstimateTokens(draft.Instructions));
    }

    /// <summary>Publish the draft as an immutable version whose label is greater than every existing one (V18).</summary>
    public async Task<SkillVersionDto> PublishAsync(Guid id, SkillPublishRequest request, CancellationToken ct)
    {
        var published = await admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(id, attempt);
            var draft = await admin.Db.SkillVersions.SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, attempt)
                ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
            admin.ExpectVersion(draft, request.Version);
            if (!SkillVersionLabel.TryParse(request.VersionLabel, out var label))
            {
                throw AdminFaults.Field("versionLabel", AdminErrorCodes.InvalidValue);
            }

            // V18: greater than every existing label, retired ones included.
            if (await LatestLabelAsync(id, attempt) is { } latest && label <= latest)
            {
                throw AdminFaults.Of(AdminErrorCodes.VersionNotIncreasing, new Dictionary<string, string> { ["latest"] = latest.ToString() });
            }

            AssistantEndpoints.Refuse(await SkillRules.CheckAsync(admin, skill, draft, publishing: true, attempt));
            var manifest = JsonNode.Parse(draft.Manifest)!.AsObject();
            manifest["version"] = label.ToString();
            draft.Manifest = SkillManifest.Ordered(manifest).ToJsonString();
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
            Stamp(skill);
            return new AdminChange<SkillVersion>(draft, "publish", AuditEntityTypes.Skill, skill.Id, null,
                new { version = draft.VersionLabel, contentHash = Convert.ToHexString(draft.ContentHash), files = files.Count, tools = tools.Count })
            {
                DepartmentId = skill.DepartmentId, Classification = SkillManifest.ClassificationOf(draft.Manifest),
            };
        }, ct);
        // Tools design §3.7: the gate run starts with the publish (serve waits for it, V18).
        var owner = await admin.Db.Skills.AsNoTracking().SingleAsync(s => s.Id == id, ct);
        await gates.StartAsync(admin.Db, owner, published, ct);
        return await VersionDtoAsync(await admin.Db.SkillVersions.AsNoTracking().SingleAsync(v => v.Id == published.Id, ct), ct);
    }

    /// <summary>The published and retired versions, newest first.</summary>
    public async Task<IReadOnlyList<SkillVersionSummary>> ListVersionsAsync(Guid id, CancellationToken ct)
    {
        var skill = await LoadVisibleAsync(id, ct);
        return await VersionsAsync(skill, ct);
    }

    /// <summary>One version: body, files, tool links, manifest and test questions.</summary>
    public async Task<SkillVersionDto> GetVersionAsync(Guid id, string label, CancellationToken ct)
    {
        await LoadVisibleAsync(id, ct);
        return await VersionDtoAsync(await LoadVersionAsync(id, label, ct, tracked: false), ct);
    }

    /// <summary>Serve a newer published version, or with <paramref name="rollback"/> an older one again (V18).</summary>
    public async Task<SkillDto> ServeAsync(Guid id, SkillServeRequest request, bool rollback, CancellationToken ct) =>
        await DetailAsync(await ServeVersionAsync(id, request, rollback, ct), ct);

    /// <summary>The version's gate report (tools design §3.7), or null when the version has no gate run.</summary>
    public async Task<SkillGateReportDto?> GetGateAsync(Guid id, string label, CancellationToken ct)
    {
        await LoadVisibleAsync(id, ct);
        var version = await LoadVersionAsync(id, label, ct, tracked: false);
        return version.GateRunId is { } run ? await GateReportAsync(run, ct) : null;
    }

    /// <summary>What publishing the draft would cost in gate runs (tools design §3.7).</summary>
    public async Task<SkillGateEstimateDto> GateEstimateAsync(Guid id, CancellationToken ct)
    {
        await LoadWritableAsync(id, ct);
        var draft = await admin.Db.SkillVersions.AsNoTracking().SingleOrDefaultAsync(v => v.SkillId == id && v.State == SkillVersionStates.Draft, ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NoDraft);
        return await EstimateGateAsync(draft, ct);
    }

    /// <summary>A new gate run of the version, unless one is going (tools design §3.7).</summary>
    public async Task<SkillGateReportDto> RunGateAsync(Guid id, string label, CancellationToken ct)
    {
        var skill = await LoadWritableAsync(id, ct);
        var version = await LoadVersionAsync(id, label, ct, tracked: false);
        if (version.State == SkillVersionStates.Draft)
        {
            throw AdminFaults.Of(AdminErrorCodes.NotFound);
        }

        var run = await gates.StartAsync(admin.Db, skill, version, ct);
        return await GateReportAsync(run.Id, ct);
    }

    /// <summary>Retire a published version that is not served; it can no longer be served.</summary>
    public async Task<SkillDto> RetireAsync(Guid id, string label, SkillVersionRequest request, CancellationToken ct)
    {
        var skill = await admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(id, attempt);
            admin.ExpectVersion(skill, request.Version);
            var version = await LoadVersionAsync(id, label, attempt);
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
            Stamp(skill);
            return new AdminChange<Skill>(skill, "retire", AuditEntityTypes.Skill, skill.Id, new { version = version.VersionLabel, state = SkillVersionStates.Published },
                new { version = version.VersionLabel, state = SkillVersionStates.Retired })
            {
                DepartmentId = skill.DepartmentId, Classification = skill.Classification,
            };
        }, ct);
        return await DetailAsync(skill, ct);
    }

    /// <summary>The departments the skill is shared with.</summary>
    public async Task<IReadOnlyList<SkillShareDto>> GetSharesAsync(Guid id, CancellationToken ct)
    {
        await LoadOwnedAsync(id, ct);
        return await SharesAsync(id, ct);
    }

    /// <summary>Set the share list (a department's removal is refused while its assistants link the skill).</summary>
    public async Task<IReadOnlyList<SkillShareDto>> SetSharesAsync(Guid id, SkillSharesRequest request, CancellationToken ct)
    {
        await admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(id, attempt);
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
                var linking = await LinkingAssistantsAsync(id, removed, attempt);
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
            Stamp(skill);
            return new AdminChange<Skill>(skill, "share", AuditEntityTypes.Skill, skill.Id, new { departmentIds = before }, new { departmentIds = requested.Order().ToList() })
            {
                DepartmentId = skill.DepartmentId, Classification = skill.Classification,
            };
        }, ct);
        return await SharesAsync(id, ct);
    }

    /// <summary>Serve or roll back (tools design §3.5, V18): the version must be published, and no linking assistant may break.</summary>
    private Task<Skill> ServeVersionAsync(Guid id, SkillServeRequest request, bool rollback, CancellationToken ct) =>
        admin.WriteAsync(async attempt =>
        {
            var skill = await LoadWritableAsync(id, attempt);
            admin.ExpectVersion(skill, request.Version);
            var version = await LoadVersionAsync(id, request.VersionLabel, attempt, tracked: false, field: "versionLabel");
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
            skill.Classification = SkillManifest.ClassificationOf(version.Manifest) ?? skill.Classification;
            Stamp(skill);
            return new AdminChange<Skill>(skill, rollback ? "rollback" : "serve", AuditEntityTypes.Skill, skill.Id, before,
                new { servedVersion = version.VersionLabel, classification = skill.Classification })
            {
                DepartmentId = skill.DepartmentId, Classification = skill.Classification,
            };
        }, ct);

    /// <summary>Skills the caller may read: of their departments, shared with one of them, or platform skills (admin design §3.2).</summary>
    private IQueryable<Skill> Visible()
    {
        if (admin.IsPlatformAdmin)
        {
            return admin.Db.Skills;
        }

        var departments = admin.Departments().Select(d => d.Id);
        return admin.Db.Skills.Where(s => s.DepartmentId == null || departments.Contains(s.DepartmentId.Value) ||
            admin.Db.SkillShares.Any(x => x.SkillId == s.Id && departments.Contains(x.DepartmentId)));
    }

    private async Task<Skill> LoadVisibleAsync(Guid id, CancellationToken ct) =>
        await Visible().AsNoTracking().SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);

    /// <summary>A skill of the caller's departments (or a platform skill); one only shared with them is 404 (admin design §3.2).</summary>
    private async Task<Skill> LoadOwnedAsync(Guid id, CancellationToken ct)
    {
        var skill = await LoadVisibleAsync(id, ct);
        return IsOwner(await OwnDepartmentsAsync(ct), skill) ? skill : throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    /// <summary>A skill the caller may write: one of their departments', or a platform skill for a platform admin (else <c>admin_only</c>).</summary>
    private async Task<Skill> LoadWritableAsync(Guid id, CancellationToken ct, bool tracked = true)
    {
        var query = tracked ? Visible() : Visible().AsNoTracking();
        var skill = await query.SingleOrDefaultAsync(s => s.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        if (skill.DepartmentId is null)
        {
            return admin.IsPlatformAdmin ? skill : throw AdminFaults.Of(AdminErrorCodes.AdminOnly);
        }

        return IsOwner(await OwnDepartmentsAsync(ct), skill) ? skill : throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    private async Task<HashSet<Guid>> OwnDepartmentsAsync(CancellationToken ct) =>
        admin.IsPlatformAdmin ? [] : [.. await admin.Departments().Select(d => d.Id).ToListAsync(ct)];

    private bool IsOwner(HashSet<Guid> own, Skill skill) =>
        admin.IsPlatformAdmin || (skill.DepartmentId is { } d && own.Contains(d));

    private async Task<SkillVersion> LoadVersionAsync(Guid skillId, string? label, CancellationToken ct, bool tracked = true, string? field = null)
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

    private async Task<SkillVersionLabel?> LatestLabelAsync(Guid skillId, CancellationToken ct) =>
        await LatestAsync(skillId, ct) is { } latest ? Label(latest) : null;

    /// <summary>The version with the greatest label (published or retired), or null before the first publish.</summary>
    private Task<SkillVersion?> LatestAsync(Guid skillId, CancellationToken ct) =>
        admin.Db.SkillVersions.AsNoTracking().Where(v => v.SkillId == skillId && v.State != SkillVersionStates.Draft)
            .OrderByDescending(v => v.VersionMajor).ThenByDescending(v => v.VersionMinor).ThenByDescending(v => v.VersionPatch).FirstOrDefaultAsync(ct);

    private void Stamp(Skill skill)
    {
        skill.UpdatedAt = admin.Now;
        skill.UpdatedBy = admin.Actor;
    }

    /// <summary>The tools <paramref name="ids"/> name, as <c>server/tool</c> for the manifest; unknown ids are left out.</summary>
    private async Task<List<(Guid Id, string Server, string Tool)>> ToolRefsAsync(IReadOnlyList<Guid> ids, CancellationToken ct)
    {
        var rows = await (from t in admin.Db.Tools.AsNoTracking()
                          join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                          where ids.Contains(t.Id)
                          select new { t.Id, Server = s.Slug, Tool = t.Name }).ToListAsync(ct);
        return [.. rows.Select(r => (r.Id, r.Server, r.Tool))];
    }

    /// <summary>Assistants (not deleted) of <paramref name="departments"/> whose published version or draft links the skill.</summary>
    private async Task<List<LinkingAssistant>> LinkingAssistantsAsync(Guid skillId, IReadOnlyList<Guid> departments, CancellationToken ct)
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

    private async Task<IReadOnlyList<SkillShareDto>> SharesAsync(Guid id, CancellationToken ct)
    {
        var shares = await (from s in admin.Db.SkillShares.AsNoTracking()
                            join d in admin.Db.Departments.AsNoTracking() on s.DepartmentId equals d.Id
                            where s.SkillId == id
                            orderby d.Name
                            select new SkillShareDto(s.DepartmentId, d.Name, s.SharedBy, s.SharedAt)).ToListAsync(ct);
        var names = await ActorNames.OfAsync(admin, [(AuditEntityTypes.Skill, id)], ct);
        return [.. shares.Select(s => s with { SharedByName = names.Name(s.SharedBy) })];
    }

    private async Task<IReadOnlyList<SkillVersionSummary>> VersionsAsync(Skill skill, CancellationToken ct)
    {
        var rows = await admin.Db.SkillVersions.AsNoTracking().Where(v => v.SkillId == skill.Id && v.State != SkillVersionStates.Draft)
            .OrderByDescending(v => v.VersionMajor).ThenByDescending(v => v.VersionMinor).ThenByDescending(v => v.VersionPatch).ToListAsync(ct);
        var names = await ActorNames.OfAsync(admin, [(AuditEntityTypes.Skill, skill.Id)], ct);
        return [.. rows.Select(v => new SkillVersionSummary(v.VersionLabel!, v.State, v.Id == skill.ServedVersionId, SkillManifest.ClassificationOf(v.Manifest), v.PublishedAt, v.PublishedBy, v.GateRunId)
        {
            PublishedByName = names.Name(v.PublishedBy),
        })];
    }

    private async Task<SkillDto> DetailAsync(Skill skill, CancellationToken ct)
    {
        var owner = IsOwner(await OwnDepartmentsAsync(ct), skill);
        var draft = owner
            ? await admin.Db.SkillVersions.AsNoTracking().Where(v => v.SkillId == skill.Id && v.State == SkillVersionStates.Draft)
                .Select(v => new SkillDraftInfo(v.UpdatedAt, v.UpdatedBy, v.Version.ToString(CultureInfo.InvariantCulture))).SingleOrDefaultAsync(ct)
            : null;
        var versions = await VersionsAsync(skill, ct);
        var canEdit = skill.DepartmentId is null ? admin.IsPlatformAdmin : owner;
        return new SkillDto(skill.Id, skill.Slug, skill.Name, skill.DepartmentId, skill.OwnerTeamId, skill.Classification,
            versions.FirstOrDefault(v => v.Served)?.Label, draft, versions, owner && skill.DepartmentId is not null ? await SharesAsync(skill.Id, ct) : [],
            !owner && skill.DepartmentId is not null, canEdit, skill.UpdatedAt, skill.UpdatedBy, skill.Version.ToString(CultureInfo.InvariantCulture));
    }

    private async Task<SkillDraftDto> DraftDtoAsync(Skill skill, SkillVersion v, bool isDraft, CancellationToken ct)
    {
        var files = await FilesAsync(v.Id, ct);
        var tools = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == v.Id).Select(l => l.ToolId).ToListAsync(ct);
        IReadOnlyList<RuleProblem> warnings = isDraft ? [.. await SkillRules.CheckAsync(admin, skill, v, publishing: false, ct)] : [];
        IReadOnlyList<RuleProblem> advice = isDraft ? [.. SkillRules.Advice(v)] : [];
        var next = SkillVersionLabel.Next(await LatestLabelAsync(skill.Id, ct));
        return new SkillDraftDto(isDraft ? v.Version.ToString(CultureInfo.InvariantCulture) : null, v.Description, v.Instructions, v.License,
            SkillManifest.ClassificationOf(v.Manifest) ?? skill.Classification, Json(v.Manifest), Json(v.TestQuestions), files, tools,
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
    private async Task<SkillGateEstimateDto> EstimateGateAsync(SkillVersion draft, CancellationToken ct)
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
    private async Task<SkillGateReportDto> GateReportAsync(Guid runId, CancellationToken ct)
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

    private async Task<SkillVersionDto> VersionDtoAsync(SkillVersion v, CancellationToken ct)
    {
        var files = await FilesAsync(v.Id, ct);
        var tools = await admin.Db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == v.Id).Select(l => l.ToolId).ToListAsync(ct);
        return new SkillVersionDto(v.VersionLabel!, v.State, v.Description, v.Instructions, v.License, SkillManifest.ClassificationOf(v.Manifest), Json(v.Manifest),
            Json(v.TestQuestions), files, tools, v.ContentHash is null ? null : Convert.ToHexString(v.ContentHash).ToLowerInvariant(),
            SkillPackage.EstimateTokens(v.Instructions), v.PublishedAt, v.PublishedBy, v.GateRunId)
        {
            PublishedByName = (await ActorNames.OfAsync(admin, [(AuditEntityTypes.Skill, v.SkillId)], ct)).Name(v.PublishedBy),
        };
    }

    private async Task<IReadOnlyList<SkillFileDto>> FilesAsync(Guid versionId, CancellationToken ct) =>
        await admin.Db.SkillVersionFiles.AsNoTracking().Where(f => f.SkillVersionId == versionId).OrderBy(f => f.Path)
            .Select(f => new SkillFileDto(f.Path, f.MediaType, f.Content, f.Bytes)).ToListAsync(ct);

    private static JsonElement Json(string json)
    {
        using var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(json) ? "{}" : json);
        return document.RootElement.Clone();
    }
}
