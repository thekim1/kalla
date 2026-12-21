using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.AdminApi.Home;
using Kalla.AdminApi.Settings;
using Kalla.AdminApi.Skills;
using Kalla.AdminApi.ToolServers;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// What the assistant routes do (<see cref="AssistantEndpoints"/>; admin design §4.5 "Assistants", §4.6): create, copy, the
/// assistant's own fields, the one draft, publish and restore (V34 and the assistant rules as refusals, then V8 against the
/// gateway, in one transaction), audiences of kind <c>client</c>, versions and their diff, archive, keep, delete, the agent
/// limits and retention. Department-scoped; one per request.
/// </summary>
public sealed class AssistantService(AdminContext admin, GatewayModelCheck models, AssistantTestRunner tests)
{
    public Task<PageDto<AssistantSummary>> ListAsync(PageQuery page, CancellationToken ct) => AssistantQueries.ListAsync(admin, page, ct);

    public async Task<AssistantDto> GetAsync(Guid id, CancellationToken ct) =>
        await AssistantQueries.DetailAsync(admin, await AssistantQueries.LoadAsync(admin, id, ct, tracked: false), ct);

    public async Task<AssistantDto> CreateAsync(AssistantCreateRequest request, CancellationToken ct)
    {
        await models.WarmKeyAsync(ResidencyCeiling.ForLevel(request.Classification), request.GatewayKeyId, request.DepartmentId, ct);
        var created = await admin.WriteAsync(async attempt =>
        {
            if (!await admin.Departments().AnyAsync(d => d.Id == request.DepartmentId, attempt))
            {
                throw AdminFaults.Field("departmentId", AdminErrorCodes.NotInScope);
            }

            await AssistantQueries.CheckTeamAsync(admin, request.DepartmentId, request.OwnerTeamId, attempt);
            // Teams are hidden in create forms: the creator's first team in the department (Decisions "Organisation").
            var ownerTeam = request.OwnerTeamId ?? await admin.DefaultOwnerTeamAsync(request.DepartmentId, attempt);
            var slug = string.IsNullOrWhiteSpace(request.Slug) ? Slugs.From(request.Name) : request.Slug;
            if (await admin.Db.Assistants.AsNoTracking().AnyAsync(a => a.Slug == slug, attempt))
            {
                throw AdminFaults.Field("slug", AdminErrorCodes.AlreadyExists);
            }

            var assistant = new Assistant
            {
                Slug = slug, Name = request.Name.Trim(), DepartmentId = request.DepartmentId, OwnerTeamId = ownerTeam, Classification = request.Classification,
                UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
            };
            request.ApplyTo(assistant);
            // V39 (admin design §4.6): a key chosen at create is checked for status, department and residency; the
            // draft that follows has no models yet.
            RuleProblems.Refuse(await GatewayKeyRules.CheckAsync(admin, assistant.GatewayKeyId, assistant.DepartmentId,
                ResidencyCeiling.ForLevel(assistant.Classification), [], attempt, models));
            admin.Db.Assistants.Add(assistant);
            await admin.Db.SaveChangesAsync(attempt);
            // Created with only a draft: no published version, so no client lists it (admin design §4.5). The draft starts from
            // the chosen template's instructions, not-found texts and query steps, copied with no link kept (admin design §5
            // step 9, P2); without one, from the platform's citizen-service instructions (Settings.Chat.defaultSystemPrompt,
            // P1b item 39).
            var template = request.TemplateId is { } templateId ? await AssistantTemplateEndpoints.ForNewAssistantAsync(admin, templateId, attempt) : null;
            var draft = new AssistantVersion
            {
                AssistantId = assistant.Id, Number = 1, SystemPrompt = template?.SystemPrompt ?? await AssistantQueries.DefaultSystemPromptAsync(admin, attempt),
                NotFound = template?.NotFound ?? "{}", QuerySteps = template?.QuerySteps ?? "{}",
                CreatedBy = admin.Actor, CreatedAt = admin.Now, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
            };
            admin.Db.AssistantVersions.Add(draft);
            await admin.Db.SaveChangesAsync(attempt);
            assistant.DraftVersionId = draft.Id;
            return new AdminChange<Assistant>(assistant, "create", AuditEntityTypes.Assistant, assistant.Id, null, AssistantAudit.Of(assistant))
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return await AssistantQueries.DetailAsync(admin, created, ct);
    }

    // Copy (admin design §4.5, P2; B-55): a new assistant whose only version is a draft equal to the source's published
    // version (its draft when never published), with the source's test questions (B-57). Audiences, the gateway key, the
    // other versions, the test runs and the statistics are not copied. The caller reads the source and edits in the target
    // department; V11/V12 come back as warnings.
    public async Task<AssistantCopyDto> CopyAsync(Guid id, AssistantCopyRequest request, CancellationToken ct)
    {
        var (copy, draft, dropped) = await admin.WriteAsync(async attempt =>
        {
            var source = await AssistantQueries.LoadAsync(admin, id, attempt, tracked: false);
            if (!await admin.Departments().AnyAsync(d => d.Id == request.DepartmentId, attempt))
            {
                throw AdminFaults.Field("departmentId", AdminErrorCodes.NotInScope);
            }

            await AssistantQueries.CheckTeamAsync(admin, request.DepartmentId, request.OwnerTeamId, attempt);
            var ownerTeam = request.OwnerTeamId ?? await admin.DefaultOwnerTeamAsync(request.DepartmentId, attempt);
            var slug = string.IsNullOrWhiteSpace(request.Slug) ? Slugs.From(request.Name) : request.Slug;
            if (await admin.Db.Assistants.AsNoTracking().AnyAsync(a => a.Slug == slug, attempt))
            {
                throw AdminFaults.Field("slug", AdminErrorCodes.AlreadyExists);
            }

            var from = (source.PublishedVersionId ?? source.DraftVersionId) is { } versionId
                ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == versionId, attempt)
                : null;
            // The assistant's own settings come along; who may use it (audiences, origins) and whose budget it runs on
            // (the gateway key) do not.
            var copy = new Assistant
            {
                Slug = slug, Name = request.Name.Trim(), Description = source.Description, ContactName = source.ContactName, ContactEmail = source.ContactEmail,
                DepartmentId = request.DepartmentId, OwnerTeamId = ownerTeam, Classification = source.Classification, HistoryMode = source.HistoryMode,
                RetentionDays = source.RetentionDays, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
            };
            admin.Db.Assistants.Add(copy);
            await admin.Db.SaveChangesAsync(attempt);
            // Only the links the target department may make (V11: its own collections and those shared with it). Another
            // department's unshared knowledge base is left out, so no test of the copy searches it; a link to a deleted one
            // comes along as it is (it reaches nothing, and publish refuses it).
            var sourceLinks = from?.CollectionLinks ?? [];
            var linkable = await CollectionSharing.LinkableAsync(admin.Db, request.DepartmentId, CollectionLink.Ids(sourceLinks), attempt);
            var existing = await admin.Db.Collections.AsNoTracking().Where(c => CollectionLink.Ids(sourceLinks).Contains(c.Id) && c.DeletedAt == null)
                .Select(c => c.Id).ToListAsync(attempt);
            var links = sourceLinks.Where(l => linkable.Contains(l.CollectionId) || !existing.Contains(l.CollectionId)).ToList();
            // The same for skills (V12): only those the target department may use (its own, shared with it, platform skills).
            var sourceSkills = from?.Skills ?? [];
            var usable = await SkillRules.UsableAsync(admin.Db, request.DepartmentId, [.. sourceSkills.Select(l => l.SkillId)], attempt);
            var skills = sourceSkills.Where(l => usable.Contains(l.SkillId)).ToList();
            // And for tools linked directly (V12): only those granted to the target department, or to all departments.
            var sourceTools = from?.Tools ?? [];
            var granted = await ToolLinkRules.GrantedAsync(admin.Db, request.DepartmentId, ToolLink.Ids(sourceTools), attempt);
            var tools = sourceTools.Where(l => granted.Contains(l.ToolId)).ToList();
            var draft = new AssistantVersion
            {
                AssistantId = copy.Id, Number = 1, GatewayModel = from?.GatewayModel, SystemPrompt = from?.SystemPrompt ?? "", QuerySteps = from?.QuerySteps ?? "{}",
                NotFound = from?.NotFound ?? "{}", CollectionLinks = links, Skills = skills, Tools = tools,
                CreatedBy = admin.Actor, CreatedAt = admin.Now, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
            };
            admin.Db.AssistantVersions.Add(draft);
            // The test questions come along (admin design §4.5, §7.4: the set belongs to the assistant); their runs do not.
            var questions = await admin.Db.AssistantTestQuestions.AsNoTracking().Where(q => q.AssistantId == source.Id).ToListAsync(attempt);
            // An expected document in a knowledge base the target department may not link is cleared, so the copy never
            // names another department's document; one that is merely unlinked (V33 marks it) comes along.
            var expected = questions.Select(q => q.ExpectedDocumentId).OfType<Guid>().Distinct().ToList();
            var holders = await (from d in admin.Db.Documents.AsNoTracking()
                                 join s in admin.Db.Sources.AsNoTracking() on d.SourceId equals s.Id
                                 where expected.Contains(d.Id)
                                 select new { d.Id, s.CollectionId }).ToListAsync(attempt);
            var holderLinkable = await CollectionSharing.LinkableAsync(admin.Db, request.DepartmentId, [.. holders.Select(h => h.CollectionId).Distinct()], attempt);
            var reachable = holders.Where(h => holderLinkable.Contains(h.CollectionId)).Select(h => h.Id).ToHashSet();
            admin.Db.AssistantTestQuestions.AddRange(questions.Select(q => new AssistantTestQuestion
            {
                AssistantId = copy.Id, Ordinal = q.Ordinal, Question = q.Question, ExpectedBehaviour = q.ExpectedBehaviour,
                ExpectedDocumentId = q.ExpectedDocumentId is { } document && (reachable.Contains(document) || holders.All(h => h.Id != document)) ? document : null,
                ExpectedPhrase = q.ExpectedPhrase,
                CreatedBy = admin.Actor, CreatedAt = admin.Now, UpdatedAt = admin.Now, UpdatedBy = admin.Actor,
            }));
            await admin.Db.SaveChangesAsync(attempt);
            copy.DraftVersionId = draft.Id;
            var origin = from is null ? $"{source.Slug}" : $"{source.Slug} version {from.Number.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
            var left = new CopyLeftOut(sourceLinks.Count - links.Count,
                questions.Count(q => q.ExpectedDocumentId is { } document && holders.Any(h => h.Id == document) && !reachable.Contains(document)),
                sourceSkills.Count - skills.Count, sourceTools.Count - tools.Count);
            return new AdminChange<(Assistant, AssistantVersion, CopyLeftOut)>((copy, draft, left), "copy", AuditEntityTypes.Assistant, copy.Id, null,
                new { assistant = AssistantAudit.Of(copy), testQuestions = questions.Count, linksLeftOut = left.Links, expectedDocumentsCleared = left.ExpectedDocuments })
            {
                DepartmentId = copy.DepartmentId, Classification = copy.Classification, Reason = $"Copied from {origin} ({source.Id})",
            };
        }, ct);
        return AssistantCopyDto.Of(await AssistantQueries.DetailAsync(admin, copy, ct), await AssistantDrafts.WarningsAsync(admin, copy, draft, ct, models), dropped);
    }

    public async Task<AssistantDto> UpdateAsync(Guid id, AssistantUpdateRequest request, CancellationToken ct)
    {
        await WarmUpdateAsync(id, request, ct);
        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            await AssistantQueries.CheckTeamAsync(admin, assistant.DepartmentId, request.OwnerTeamId, attempt);
            var before = AssistantAudit.Of(assistant);
            var levelChanged = request.Classification != assistant.Classification;
            var keyChanged = request.GatewayKeyId != assistant.GatewayKeyId;
            var confirmed = false;
            assistant.Name = request.Name.Trim();
            assistant.OwnerTeamId = request.OwnerTeamId;
            assistant.Classification = request.Classification;
            request.ApplyTo(assistant);
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            // V39: once the gateway acts as keys, a published assistant's key cannot be cleared: it would then run on
            // kalla-api's credential key, outside its department's budget (#618 review).
            if (keyChanged && assistant.GatewayKeyId is null && assistant.PublishedVersionId is not null && models.ActsAsKeys)
            {
                RuleProblems.Refuse([new(AdminErrorCodes.GatewayKeyRequired, null, [])]);
            }

            if (levelChanged && assistant.PublishedVersionId is { } published)
            {
                // Dependants are re-checked against the published version (admin design §4.6): V3, V7, V9 and V8.
                var version = await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == published, attempt);
                var audience = await AssistantQueries.AudienceClientsAsync(admin, assistant.Id, attempt);
                RuleProblems.Refuse(await AssistantRules.CheckAsync(admin, assistant, version, audience, attempt, confirmGeneralKnowledge: request.ConfirmGeneralKnowledge, asKey: models));
                await models.EnsureServableAsync(version.GatewayModel!, AssistantRules.Ceiling(assistant, audience), attempt, assistant.GatewayKeyId);
                confirmed = AssistantRules.NeedsGeneralKnowledgeConfirmation(assistant, version.QuerySteps);
            }
            else if (keyChanged && (assistant.PublishedVersionId ?? assistant.DraftVersionId) is { } current)
            {
                // V39 on a key save: the key against the models of the version that runs (else the draft) at its ceiling.
                var version = await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == current, attempt);
                var audience = await AssistantQueries.AudienceClientsAsync(admin, assistant.Id, attempt);
                RuleProblems.Refuse(await GatewayKeyRules.CheckAsync(admin, assistant.GatewayKeyId, assistant.DepartmentId, AssistantRules.Ceiling(assistant, audience),
                    await GatewayKeyRules.AssistantModelsAsync(admin, version, attempt), attempt, models));
            }

            object after = confirmed ? new { assistant = AssistantAudit.Of(assistant), generalKnowledgeConfirmed = true } : AssistantAudit.Of(assistant);
            return new AdminChange<Assistant>(assistant, "update", AuditEntityTypes.Assistant, assistant.Id, before, after)
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    public async Task<DraftDto> GetDraftAsync(Guid id, CancellationToken ct)
    {
        var assistant = await AssistantQueries.LoadAsync(admin, id, ct, tracked: false);
        var draft = assistant.DraftVersionId is { } d ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == d, ct) : throw AdminFaults.Of(AdminErrorCodes.NotFound);
        return DraftDto.Of(draft, await AssistantDrafts.WarningsAsync(admin, assistant, draft, ct, models));
    }

    public async Task<DraftDto> SaveDraftAsync(Guid id, DraftRequest request, CancellationToken ct)
    {
        var (assistant, draft) = await AssistantDrafts.SaveDraftAsync(admin, id, request, ct);
        return DraftDto.Of(draft, await AssistantDrafts.WarningsAsync(admin, assistant, draft, ct, models));
    }

    public async Task DiscardDraftAsync(Guid id, string? version, CancellationToken ct)
    {
        await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            var draft = assistant.DraftVersionId is { } d ? await admin.Db.AssistantVersions.SingleAsync(v => v.Id == d, attempt) : throw AdminFaults.Of(AdminErrorCodes.NotFound);
            if (assistant.PublishedVersionId is null)
            {
                throw AdminFaults.Of(AdminErrorCodes.DraftIsOnlyVersion);
            }

            admin.ExpectVersion(draft, version);
            assistant.DraftVersionId = null;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            await admin.Db.SaveChangesAsync(attempt);
            admin.Db.AssistantVersions.Remove(draft);
            return new AdminChange<bool>(true, "draft-discard", AuditEntityTypes.Assistant, assistant.Id, DraftAudit.Of(draft), null)
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
    }

    public async Task<AssistantDto> PublishAsync(Guid id, PublishRequest request, CancellationToken ct)
    {
        await AssistantAudiences.WarmAsync(admin, models, await AssistantQueries.LoadAsync(admin, id, ct, tracked: false), null, ct);
        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            var draft = assistant.DraftVersionId is { } d ? await admin.Db.AssistantVersions.SingleAsync(v => v.Id == d, attempt) : throw AdminFaults.Of(AdminErrorCodes.NoDraft);
            admin.ExpectVersion(draft, request.DraftVersion);
            var published = assistant.PublishedVersionId is { } p ? await admin.Db.AssistantVersions.SingleAsync(v => v.Id == p, attempt) : null;
            if (published is not null && draft.Number < published.Number && !request.ConfirmBaseChanged)
            {
                // With what publishing would change against the published version (P2, B-56), for the confirmation dialog.
                throw AdminFaults.Of(AdminErrorCodes.DraftBaseChanged, extensions: new Dictionary<string, object?>
                {
                    ["diff"] = await DiffAsync(published, draft, toDraft: true, attempt),
                });
            }

            var audience = await AssistantQueries.AudienceClientsAsync(admin, id, attempt);
            RuleProblems.Refuse(await AssistantRules.CheckAsync(admin, assistant, draft, audience, attempt, publishing: true, confirmGeneralKnowledge: request.ConfirmGeneralKnowledge,
                asKey: models));
            await models.EnsureServableAsync(draft.GatewayModel!, AssistantRules.Ceiling(assistant, audience), attempt, assistant.GatewayKeyId);

            var before = AssistantAudit.Of(assistant);
            var confirmed = AssistantRules.NeedsGeneralKnowledgeConfirmation(assistant, draft.QuerySteps);
            if (published is not null)
            {
                published.State = AssistantVersionStates.Superseded;
                await admin.Db.SaveChangesAsync(attempt);
            }

            draft.State = AssistantVersionStates.Published;
            draft.PublishedAt = admin.Now;
            draft.PublishedBy = admin.Actor;
            assistant.PublishedVersionId = draft.Id;
            assistant.DraftVersionId = null;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            object after = confirmed
                ? new { assistant = AssistantAudit.Of(assistant), version = DraftAudit.Of(draft), generalKnowledgeConfirmed = true }
                : new { assistant = AssistantAudit.Of(assistant), version = DraftAudit.Of(draft) };
            return new AdminChange<Assistant>(assistant, "publish", AuditEntityTypes.Assistant, assistant.Id, before, after)
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        await StartTestsAsync(saved, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    public async Task<AssistantDto> SetAudiencesAsync(Guid id, AudiencesRequest request, CancellationToken ct)
    {
        if (await AssistantQueries.LoadAsync(admin, id, ct, tracked: false) is { PublishedVersionId: not null } offered)
        {
            var ids = request.ClientIds.Distinct().ToList();
            await AssistantAudiences.WarmAsync(admin, models, offered, await admin.Db.Clients.AsNoTracking().Where(c => ids.Contains(c.Id)).ToListAsync(ct), ct);
        }

        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            var ids = request.ClientIds.Distinct().ToList();
            var found = await admin.Db.Clients.AsNoTracking().Where(AssistantAudiences.IsApp).Where(c => ids.Contains(c.Id)).ToListAsync(attempt);
            if (found.Count != ids.Count)
            {
                throw AdminFaults.Field("clientIds", AdminErrorCodes.InvalidValue);
            }

            var before = await AssistantAudiences.ApplyAudienceAsync(admin, models, assistant, [.. ids.Select(i => found.Single(c => c.Id == i))], attempt);
            return new AdminChange<Assistant>(assistant, "audiences", AuditEntityTypes.Assistant, assistant.Id, new { clientIds = before }, new { clientIds = ids })
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    public async Task<List<VersionSummary>> ListVersionsAsync(Guid id, CancellationToken ct)
    {
        _ = await AssistantQueries.LoadAsync(admin, id, ct, tracked: false);
        var versions = await admin.Db.AssistantVersions.AsNoTracking().Where(v => v.AssistantId == id).OrderByDescending(v => v.Number).ToListAsync(ct);
        var numbers = versions.ToDictionary(v => v.Id, v => v.Number);
        var names = await ActorNamesAsync(id, ct);
        return versions.Select(v => VersionSummary.Of(v, numbers, names)).ToList();
    }

    public async Task<VersionDto> GetVersionAsync(Guid id, string number, CancellationToken ct)
    {
        _ = await AssistantQueries.LoadAsync(admin, id, ct, tracked: false);
        var version = await VersionAsync(id, number, ct);
        var restoredFrom = version.RestoredFromVersionId is { } from
            ? await admin.Db.AssistantVersions.AsNoTracking().Where(v => v.Id == from).Select(v => (int?)v.Number).SingleOrDefaultAsync(ct)
            : null;
        return VersionDto.Of(version, restoredFrom);
    }

    // The structured diff (admin design §4.5, P2; B-56): from version {number} to `against` (a number or `draft`; without it,
    // the draft when there is one, else the published version).
    public async Task<VersionDiffDto> GetDiffAsync(Guid id, string number, string? against, CancellationToken ct)
    {
        var assistant = await AssistantQueries.LoadAsync(admin, id, ct, tracked: false);
        var from = await VersionAsync(id, number, ct);
        var toDraft = against == "draft" || (against is null && assistant.DraftVersionId is not null);
        AssistantVersion to;
        if (toDraft)
        {
            to = assistant.DraftVersionId is { } d ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == d, ct) : throw AdminFaults.Of(AdminErrorCodes.NotFound);
        }
        else if (against is not null)
        {
            to = await VersionAsync(id, against, ct);
        }
        else
        {
            to = assistant.PublishedVersionId is { } p ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == p, ct) : throw AdminFaults.Of(AdminErrorCodes.NotFound);
        }

        return await DiffAsync(from, to, toDraft, ct);
    }

    public async Task<AssistantDto> RestoreAsync(Guid id, string number, RestoreRequest request, CancellationToken ct)
    {
        await AssistantAudiences.WarmAsync(admin, models, await AssistantQueries.LoadAsync(admin, id, ct, tracked: false), null, ct);
        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            var source = await VersionAsync(id, number, attempt);
            if (source.State == AssistantVersionStates.Draft || source.Id == assistant.PublishedVersionId)
            {
                // Only an earlier published version is restored; the draft is published, the current one is live already.
                throw AdminFaults.Of(AdminErrorCodes.VersionNotRestorable, new Dictionary<string, string> { ["number"] = source.Number.ToString(CultureInfo.InvariantCulture) });
            }

            var next = await admin.Db.AssistantVersions.Where(v => v.AssistantId == id).MaxAsync(v => v.Number, attempt) + 1;
            var restored = new AssistantVersion
            {
                AssistantId = id, Number = next, State = AssistantVersionStates.Published, GatewayModel = source.GatewayModel, SystemPrompt = source.SystemPrompt,
                QuerySteps = source.QuerySteps, NotFound = source.NotFound, CollectionLinks = source.CollectionLinks, Skills = source.Skills, Tools = source.Tools,
                RestoredFromVersionId = source.Id,
                CreatedAt = admin.Now, CreatedBy = admin.Actor, UpdatedAt = admin.Now, UpdatedBy = admin.Actor, PublishedAt = admin.Now, PublishedBy = admin.Actor,
            };

            // Exactly as publish (admin design §4.5): V34, then every assistant rule as refusals and V8's /v1/models call.
            var audience = await AssistantQueries.AudienceClientsAsync(admin, id, attempt);
            RuleProblems.Refuse(await AssistantRules.CheckAsync(admin, assistant, restored, audience, attempt, publishing: true, confirmGeneralKnowledge: request.ConfirmGeneralKnowledge,
                asKey: models));
            await models.EnsureServableAsync(restored.GatewayModel!, AssistantRules.Ceiling(assistant, audience), attempt, assistant.GatewayKeyId);
            var confirmed = AssistantRules.NeedsGeneralKnowledgeConfirmation(assistant, restored.QuerySteps);

            var before = AssistantAudit.Of(assistant);
            if (assistant.PublishedVersionId is { } current)
            {
                var published = await admin.Db.AssistantVersions.SingleAsync(v => v.Id == current, attempt);
                published.State = AssistantVersionStates.Superseded;
                await admin.Db.SaveChangesAsync(attempt);
            }

            // An open draft is kept; its base is now older, so its publish asks for confirmation (draft_base_changed).
            admin.Db.AssistantVersions.Add(restored);
            assistant.PublishedVersionId = restored.Id;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            object after = confirmed
                ? new { assistant = AssistantAudit.Of(assistant), version = DraftAudit.Of(restored), restoredFrom = source.Number, generalKnowledgeConfirmed = true }
                : new { assistant = AssistantAudit.Of(assistant), version = DraftAudit.Of(restored), restoredFrom = source.Number };
            return new AdminChange<Assistant>(assistant, "restore", AuditEntityTypes.Assistant, assistant.Id, before, after)
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        await StartTestsAsync(saved, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    // Keep on Home's unused-assistant item (admin design §4.5, §5.5.1; B-68): not raised again for 90 days.
    public async Task<AssistantDto> KeepAsync(Guid id, VersionRequest request, CancellationToken ct)
    {
        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            var before = AssistantAudit.Of(assistant);
            assistant.UnusedKeptUntil = admin.Now + AttentionList.UnusedKeep;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            return new AdminChange<Assistant>(assistant, "keep", AuditEntityTypes.Assistant, assistant.Id, before, AssistantAudit.Of(assistant))
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    // Decisions "Deleting knowledge bases, sources and assistants": from any state, a soft delete; the name is free at once,
    // no client lists or reaches it, its conversations and statistics stay their own time, and the config retention step
    // purges the row 30 days later once no conversation names it. The draft goes with the delete.
    public async Task DeleteAsync(Guid id, string? version, CancellationToken ct)
    {
        await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, version);
            var before = AssistantAudit.Of(assistant);
            var draft = assistant.DraftVersionId is { } d ? await admin.Db.AssistantVersions.SingleAsync(v => v.Id == d, attempt) : null;
            assistant.DraftVersionId = null;
            assistant.DeletedAt = admin.Now;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            await admin.Db.SaveChangesAsync(attempt);
            if (draft is not null)
            {
                admin.Db.AssistantVersions.Remove(draft);
            }

            return new AdminChange<bool>(true, "delete", AuditEntityTypes.Assistant, assistant.Id, before, null)
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
    }

    public async Task<DraftDto> SetLimitsAsync(Guid id, AgentLimitsRequest request, CancellationToken ct)
    {
        var (assistant, draft) = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            var draft = assistant.DraftVersionId is { } d ? await admin.Db.AssistantVersions.SingleAsync(v => v.Id == d, attempt) : throw AdminFaults.Of(AdminErrorCodes.NoDraft);
            admin.ExpectVersion(draft, request.Version);
            // Tools design §6.5, V14: an assistant may lower the defaults; above them only a platform admin, never above the hard caps.
            var limits = request.Limits;
            switch (Kalla.Domain.Tools.AgentLimits.Check(limits, Kalla.Domain.Tools.AgentLimits.Defaults, Kalla.Domain.Tools.AgentLimits.HardCaps, admin.IsPlatformAdmin))
            {
                case Kalla.Domain.Tools.AgentLimits.Invalid:
                    throw AdminFaults.Field(FirstBelowFloor(limits), AdminErrorCodes.InvalidValue);
                case Kalla.Domain.Tools.AgentLimits.AboveCap:
                    throw AdminFaults.Of(AdminErrorCodes.LimitAboveCap,
                        new Dictionary<string, string> { ["field"] = limits.FirstAbove(Kalla.Domain.Tools.AgentLimits.HardCaps)! });
                case Kalla.Domain.Tools.AgentLimits.AboveDefault:
                    throw AdminFaults.Of(AdminErrorCodes.LimitAboveDefault,
                        new Dictionary<string, string> { ["field"] = limits.FirstAbove(Kalla.Domain.Tools.AgentLimits.Defaults)! });
            }

            var before = Kalla.Domain.Tools.AgentLimits.FromQuerySteps(draft.QuerySteps);
            draft.QuerySteps = limits.WriteTo(draft.QuerySteps);
            draft.UpdatedAt = admin.Now;
            draft.UpdatedBy = admin.Actor;
            return new AdminChange<(Assistant, AssistantVersion)>((assistant, draft), "limits", AuditEntityTypes.Assistant, assistant.Id, before, limits)
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return DraftDto.Of(draft, await AssistantDrafts.WarningsAsync(admin, assistant, draft, ct, models));
    }

    public async Task<AssistantDto> SetRetentionAsync(Guid id, RetentionRequest request, CancellationToken ct)
    {
        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            var policy = await admin.Db.DataProtectionPolicies.AsNoTracking().SingleOrDefaultAsync(p => p.Classification == assistant.Classification, attempt)
                ?? DataProtectionEndpoints.Defaults(assistant.Classification);
            // V10: a mode the level allows (and the schema accepts: none until A1), at most the level's maximum days.
            if (!policy.AllowedHistoryModes.Contains(request.HistoryMode) || !HistoryModes.All.Contains(request.HistoryMode) ||
                request.RetentionDays > policy.RetentionMaxDays)
            {
                throw AdminFaults.Of(AdminErrorCodes.RetentionOutsidePolicy, new Dictionary<string, string>
                {
                    ["level"] = assistant.Classification, ["modes"] = string.Join(", ", policy.AllowedHistoryModes.Where(HistoryModes.All.Contains)),
                    ["maxDays"] = policy.RetentionMaxDays.ToString(CultureInfo.InvariantCulture),
                });
            }

            var before = new { assistant.HistoryMode, assistant.RetentionDays };
            assistant.HistoryMode = request.HistoryMode;
            assistant.RetentionDays = request.RetentionDays;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            return new AdminChange<Assistant>(assistant, "retention", AuditEntityTypes.Assistant, assistant.Id, before,
                new { assistant.HistoryMode, assistant.RetentionDays })
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    /// <summary>The first limit below its floor (one call, one second, $0, one parallel call), for <c>invalid_value</c>'s field.</summary>
    private static string FirstBelowFloor(Kalla.Domain.Tools.AgentLimits limits) =>
        limits.MaxToolCalls < 1 ? "maxToolCalls" : limits.MaxSeconds < 1 ? "maxSeconds" : limits.MaxCostUsd < 0 ? "maxCostUsd" : "maxParallelCalls";

    /// <summary>
    /// The diff of two versions, with the names of the knowledge bases they link that the caller may see: their own
    /// departments' (deleted ones too) and those shared with them. Another department's unshared one shows its id.
    /// </summary>
    private async Task<VersionDiffDto> DiffAsync(AssistantVersion from, AssistantVersion to, bool toDraft, CancellationToken ct)
    {
        var ids = from.LinkedCollectionIds().Concat(to.LinkedCollectionIds()).Distinct().ToList();
        var departments = admin.Departments().Select(d => d.Id);
        var shared = CollectionSharing.SharedWith(admin.Db, departments).Select(c => c.Id);
        var names = await admin.Db.Collections.IgnoreQueryFilters().AsNoTracking()
            .Where(c => ids.Contains(c.Id) && ((c.DepartmentId != null && departments.Contains(c.DepartmentId.Value)) || shared.Contains(c.Id)))
            .ToDictionaryAsync(c => c.Id, c => c.Name, ct);
        // A skill named only when the caller's departments may use it (V12) or it is a platform skill; else by its id.
        var skillIds = from.Skills.Concat(to.Skills).Select(l => l.SkillId).Distinct().ToList();
        var sharedSkills = admin.Db.SkillShares.Where(s => departments.Contains(s.DepartmentId)).Select(s => s.SkillId);
        var skillNames = await admin.Db.Skills.AsNoTracking()
            .Where(s => skillIds.Contains(s.Id) && (s.DepartmentId == null || departments.Contains(s.DepartmentId.Value) || sharedSkills.Contains(s.Id)))
            .ToDictionaryAsync(s => s.Id, s => s.Name, ct);
        // Tools are platform objects (a tool server is registered for every department): named as server/name.
        var toolIds = ToolLink.Ids(from.Tools).Concat(ToolLink.Ids(to.Tools)).Distinct().ToList();
        var toolNames = await (from t in admin.Db.Tools.AsNoTracking()
                               join s in admin.Db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                               where toolIds.Contains(t.Id)
                               select new { t.Id, Name = s.Slug + "/" + t.Name }).ToDictionaryAsync(t => t.Id, t => t.Name, ct);
        return AssistantVersionDiff.Of(from, to, toDraft, names, skillNames, toolNames);
    }

    /// <summary>
    /// The test-question run on the newly published version (admin design §7.4), started after publish and restore: none
    /// without questions, and none while a run is still going (the report then shows that run; Run test questions starts one).
    /// </summary>
    private async Task StartTestsAsync(Assistant assistant, CancellationToken ct)
    {
        if (assistant.PublishedVersionId is not { } published)
        {
            return;
        }

        var version = await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == published, ct);
        try
        {
            _ = await tests.StartAsync(admin.Db, assistant, version, admin.Actor ?? "admin", ct);
        }
        catch (Kalla.ServiceDefaults.ApiFaultException fault) when (fault.Extensions?.TryGetValue("code", out var code) == true && Equals(code, AdminErrorCodes.TestRunRunning.Code))
        {
            // One run per assistant at a time: the running one finishes, and the owner can run the questions again.
        }
    }

    /// <summary>Version <paramref name="number"/> of the assistant, or 404 (the number is parsed here, so any route value reaches the policy first).</summary>
    private async Task<AssistantVersion> VersionAsync(Guid assistantId, string number, CancellationToken ct)
    {
        if (!int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out var n))
        {
            throw AdminFaults.Of(AdminErrorCodes.NotFound);
        }

        return await admin.Db.AssistantVersions.AsNoTracking().SingleOrDefaultAsync(v => v.AssistantId == assistantId && v.Number == n, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    /// <summary>Archive or unarchive (admin design §4.5): only the state changes; an unchanged state is answered without a write.</summary>
    public async Task<AssistantDto> SetStateAsync(Guid id, VersionRequest request, string state, CancellationToken ct)
    {
        var saved = await admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            admin.ExpectVersion(assistant, request.Version);
            var before = AssistantAudit.Of(assistant);
            assistant.State = state;
            assistant.UpdatedAt = admin.Now;
            assistant.UpdatedBy = admin.Actor;
            return new AdminChange<Assistant>(assistant, state == AssistantStates.Archived ? "archive" : "unarchive", AuditEntityTypes.Assistant, assistant.Id, before,
                AssistantAudit.Of(assistant))
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);
        return await AssistantQueries.DetailAsync(admin, saved, ct);
    }

    /// <summary>
    /// <see cref="AssistantAudiences.WarmAsync"/> for <c>PUT /api/assistants/{id}</c>: V8 and V39 on a published assistant's level change, V39 on a key
    /// change, at the ceiling and with the key the request sets.
    /// </summary>
    private async Task WarmUpdateAsync(Guid id, AssistantUpdateRequest request, CancellationToken ct)
    {
        var assistant = await AssistantQueries.LoadAsync(admin, id, ct, tracked: false);
        var servable = request.Classification != assistant.Classification && assistant.PublishedVersionId is not null;
        if (!servable && request.GatewayKeyId == assistant.GatewayKeyId)
        {
            return;
        }

        assistant.Classification = request.Classification;
        assistant.GatewayKeyId = request.GatewayKeyId;
        var ceiling = AssistantRules.Ceiling(assistant, await AssistantQueries.AudienceClientsAsync(admin, id, ct));
        await (servable
            ? models.WarmAsync([(ceiling, assistant.GatewayKeyId, assistant.DepartmentId)], ct)
            : models.WarmKeyAsync(ceiling, assistant.GatewayKeyId, assistant.DepartmentId, ct));
    }

    /// <summary>
    /// Each actor's name from the assistant's own audit entries (indexed by entity), the latest one that has a name: the
    /// versions list shows who published in words, not the subject id.
    /// </summary>
    private async Task<IReadOnlyDictionary<string, string>> ActorNamesAsync(Guid assistantId, CancellationToken ct)
    {
        var entityId = assistantId.ToString();
        var rows = await admin.Db.AuditLog.AsNoTracking()
            .Where(a => a.EntityType == AuditEntityTypes.Assistant && a.EntityId == entityId && a.ActorName != null)
            .GroupBy(a => new { a.Actor, a.ActorName })
            .Select(g => new { g.Key.Actor, g.Key.ActorName, Last = g.Max(a => a.Id) })
            .ToListAsync(ct);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var row in rows.OrderByDescending(r => r.Last))
        {
            names.TryAdd(row.Actor, row.ActorName!);
        }

        return names;
    }
}
