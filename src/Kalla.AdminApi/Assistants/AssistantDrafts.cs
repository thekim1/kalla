using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Gateway;
using Kalla.ServiceDefaults;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// The assistant's one draft, shared by its route and the admin assistant's <c>save_assistant_draft</c>: the save, its
/// preview, and the V-rules as warnings.
/// </summary>
public static class AssistantDrafts
{
    /// <summary>
    /// Saves the draft (created on the first edit after a publish, as a copy of the published version with the next number): the
    /// write of <c>PUT /api/assistants/{id}/draft</c> and the change of the admin assistant's <c>save_assistant_draft</c> (admin
    /// design §18.12). It never publishes. <paramref name="expected"/> is the tool's <see cref="DraftProposal.ExpectedVersion"/>
    /// (null for the route, whose <see cref="DraftRequest.Version"/> is the draft's): a draft that came or went since the preview
    /// is <c>concurrent_change</c>, and without a draft the assistant's version is expected.
    /// </summary>
    internal static Task<(Assistant Assistant, AssistantVersion Draft)> SaveDraftAsync(AdminContext admin, Guid id, DraftRequest request, CancellationToken ct,
        string? expected = null) =>
        admin.WriteAsync(async attempt =>
        {
            var assistant = await AssistantQueries.LoadAsync(admin, id, attempt);
            CheckDraft(request);
            AssistantVersion draft;
            if (assistant.DraftVersionId is { } existing)
            {
                if (expected is not null && !expected.StartsWith(DraftProposal.DraftPrefix, StringComparison.Ordinal))
                {
                    throw AdminFaults.Of(AdminErrorCodes.ConcurrentChange);
                }

                draft = await admin.Db.AssistantVersions.SingleAsync(v => v.Id == existing, attempt);
                if (request.Version is null)
                {
                    throw AdminFaults.Field("version", AdminErrorCodes.InvalidValue);
                }

                admin.ExpectVersion(draft, request.Version);
            }
            else
            {
                if (expected is not null && !expected.StartsWith(DraftProposal.AssistantPrefix, StringComparison.Ordinal))
                {
                    throw AdminFaults.Of(AdminErrorCodes.ConcurrentChange);
                }

                draft = await NewDraftAsync(admin, assistant, attempt);
                admin.Db.AssistantVersions.Add(draft);
                await admin.Db.SaveChangesAsync(attempt);
                if (expected is not null)
                {
                    admin.ExpectVersion(assistant, expected[DraftProposal.AssistantPrefix.Length..]);
                }

                assistant.DraftVersionId = draft.Id;
                assistant.UpdatedAt = admin.Now;
                assistant.UpdatedBy = admin.Actor;
            }

            request.ApplyTo(draft);
            draft.UpdatedAt = admin.Now;
            draft.UpdatedBy = admin.Actor;
            return new AdminChange<(Assistant, AssistantVersion)>((assistant, draft), "draft", AuditEntityTypes.Assistant, assistant.Id, null, DraftAudit.Of(draft))
            {
                DepartmentId = assistant.DepartmentId, Classification = assistant.Classification,
            };
        }, ct);

    /// <summary>
    /// What a draft save would leave, without saving (the preview half of <see cref="SaveDraftAsync"/>, admin design §18.12): the
    /// caller's assistant <paramref name="id"/> (404 outside the caller's departments), its draft or, without one, the copy of the
    /// published version a save would start from; <paramref name="request"/> made from that draft, checked as the route checks
    /// its body and the draft (the request's field rules, V12's cap); the draft it would leave, and every V-rule finding on it, with
    /// <paramref name="asKey"/> checked as the key, as the draft's own route lists them (<see cref="WarningsAsync"/>).
    /// </summary>
    internal static async Task<DraftProposal> ProposeDraftAsync(AdminContext admin, Guid id, Func<AssistantVersion, DraftRequest> request, CancellationToken ct,
        GatewayModelCheck? asKey = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        var assistant = await AssistantQueries.LoadAsync(admin, id, ct, tracked: false);
        var current = assistant.DraftVersionId is { } existing ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == existing, ct) : null;
        var from = current ?? await NewDraftAsync(admin, assistant, ct);
        var made = request(from) with { Version = current?.Version.ToString(CultureInfo.InvariantCulture) };
        if (AdminValidationFilter.Errors(made).FirstOrDefault() is { Key: { } field })
        {
            throw AdminFaults.Field(field, AdminErrorCodes.InvalidValue);
        }

        CheckDraft(made);
        var proposed = new AssistantVersion
        {
            Id = from.Id, AssistantId = from.AssistantId, Number = from.Number, State = from.State, GatewayModel = from.GatewayModel, SystemPrompt = from.SystemPrompt,
            QuerySteps = from.QuerySteps, NotFound = from.NotFound, CollectionLinks = from.CollectionLinks, Skills = from.Skills, Tools = from.Tools,
        };
        made.ApplyTo(proposed);
        var expected = current is null
            ? DraftProposal.AssistantPrefix + assistant.Version.ToString(CultureInfo.InvariantCulture)
            : DraftProposal.DraftPrefix + current.Version.ToString(CultureInfo.InvariantCulture);
        return new DraftProposal(assistant, from, made, proposed, await WarningsAsync(admin, assistant, proposed, ct, asKey), expected);
    }

    /// <summary>
    /// V12: at most 20 tools linked directly; the column's check holds no more, so a draft cannot keep them either. The built-in handbook is
    /// never linked, a draft included (admin design §19.1: it cannot be linked to an assistant).
    /// </summary>
    private static void CheckDraft(DraftRequest request)
    {
        if (request.Tools?.Where(l => l is not null).Select(l => l.ToolId).Distinct().Count() > AssistantVersion.MaxTools)
        {
            throw AdminFaults.Field("tools", AdminErrorCodes.TooManyTools);
        }

        if (request.CollectionLinks.Any(l => l is not null && HandbookKnowledgeBase.Is(l.CollectionId)))
        {
            throw AdminFaults.Field("collectionLinks", AdminErrorCodes.CollectionBuiltIn);
        }
    }

    /// <summary>The first edit after a publish: a copy of the published version (none: an empty draft) with the next number, not added.</summary>
    private static async Task<AssistantVersion> NewDraftAsync(AdminContext admin, Assistant assistant, CancellationToken ct)
    {
        var published = assistant.PublishedVersionId is { } p ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(v => v.Id == p, ct) : null;
        var next = await admin.Db.AssistantVersions.AsNoTracking().Where(v => v.AssistantId == assistant.Id).MaxAsync(v => (int?)v.Number, ct) ?? 0;
        return new AssistantVersion
        {
            AssistantId = assistant.Id, Number = next + 1, GatewayModel = published?.GatewayModel, SystemPrompt = published?.SystemPrompt ?? "",
            QuerySteps = published?.QuerySteps ?? "{}", NotFound = published?.NotFound ?? "{}", CollectionLinks = published?.CollectionLinks ?? [],
            Skills = published?.Skills ?? [], Tools = published?.Tools ?? [],
            CreatedBy = admin.Actor, CreatedAt = admin.Now,
        };
    }

    /// <summary>
    /// The draft's problem list: every V-rule publish checks, and V39's warnings (no key, a key with a system prompt). With
    /// <paramref name="asKey"/> the key is checked as publish checks it (V39, user 2026-12-13): as the key at the gateway, so
    /// <c>gateway_key_embedding_residency</c> and the other refusals of the key show before <i>Publish</i>. A gateway that does
    /// not answer that check is one more problem (<c>gateway_unavailable</c>, or <c>gateway_key_missing</c>), and the other
    /// rules are listed without it.
    /// </summary>
    internal static async Task<IReadOnlyList<RuleProblem>> WarningsAsync(AdminContext admin, Assistant assistant, AssistantVersion draft, CancellationToken ct,
        GatewayModelCheck? asKey = null)
    {
        var audience = await AssistantQueries.AudienceClientsAsync(admin, assistant.Id, ct);
        IReadOnlyList<RuleProblem> rules;
        try
        {
            rules = await AssistantRules.CheckAsync(admin, assistant, draft, audience, ct, publishing: true, asKey: asKey);
        }
        catch (ApiFaultException fault) when (asKey is not null && GatewayFaultOf(fault, draft.GatewayModel) is { } problem)
        {
            // Without the gateway the key's model part would come from the mirror, which publish never uses once it checks as the
            // key: that part is left out, so the list names no refusal publish would not give.
            var mirrored = await AssistantRules.CheckAsync(admin, assistant, draft, audience, ct, publishing: true);
            rules = [.. mirrored.Where(r => r.Code != AdminErrorCodes.GatewayKeyModel), problem];
        }

        // V39's warnings; gateway_key_required only once when the check as the key already names it.
        var warnings = await GatewayKeyRules.WarningsAsync(admin, assistant.GatewayKeyId, ct);
        return [.. rules, .. warnings.Where(w => !rules.Any(r => r.Code == w.Code))];
    }

    /// <summary>The gateway's fault of the check as the key as a problem of the list, or null for any other fault.</summary>
    /// <remarks>The check as the key names no model; the message names the draft's answer model.</remarks>
    private static RuleProblem? GatewayFaultOf(ApiFaultException fault, string? model)
    {
        var code = fault.Extensions?.TryGetValue("code", out var c) == true ? c as string : null;
        var given = fault.Extensions?.TryGetValue("params", out var p) == true ? p as IReadOnlyDictionary<string, string> : null;
        var parameters = given is null ? null : new Dictionary<string, string>(given);
        if (parameters is not null && string.IsNullOrEmpty(parameters.GetValueOrDefault("model")))
        {
            parameters["model"] = model ?? "";
        }

        return code == AdminErrorCodes.GatewayUnavailable.Code ? new RuleProblem(AdminErrorCodes.GatewayUnavailable, parameters, [])
            : code == AdminErrorCodes.GatewayKeyMissing.Code ? new RuleProblem(AdminErrorCodes.GatewayKeyMissing, parameters, [])
            : null;
    }
}
