using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.Infrastructure.Security;
using Kalla.ServiceDefaults;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Security;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// The admin assistant's pending actions (admin design §18.11, data-model §2.1 <c>PendingAdminActions</c>): a write call's preview
/// stored with its validated arguments for <see cref="Lifetime"/>, at most one unconsumed per conversation (a new proposal replaces
/// the old one), consumed by the statement that reads it for the caller's session and subject. No message is kept.
/// </summary>
public sealed class AdminAssistantActions(RagDbContext db, TimeProvider time)
{
    /// <summary>How long a proposal can be confirmed (§18.11: five minutes).</summary>
    public static TimeSpan Lifetime { get; } = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Stores <paramref name="proposal"/> for <paramref name="conversationId"/>, of <paramref name="sessionId"/> and
    /// <paramref name="actor"/>, after marking the conversation's unconsumed one <c>replaced</c>; returns the card to show (whose
    /// <c>Preview</c> is stored as it is shown) and the tools of the proposals it replaced.
    /// </summary>
    public async Task<(AdminAssistantConfirmation Card, IReadOnlyList<string> Replaced)> ProposeAsync(Guid conversationId, string sessionId, string actor,
        AdminToolProposal proposal, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var now = time.GetUtcNow();
        var waiting = db.PendingAdminActions.Where(a => a.ConversationId == conversationId && a.ConsumedAt == null);
        List<string> replaced = await waiting.Select(a => a.Tool).ToListAsync(ct);
        if (replaced.Count > 0)
        {
            await waiting.ExecuteUpdateAsync(u => u.SetProperty(a => a.ConsumedAt, now).SetProperty(a => a.Decision, PendingAdminActionDecisions.Replaced), ct);
        }

        var row = new PendingAdminAction
        {
            ConversationId = conversationId, SessionId = sessionId, Actor = actor, Tool = proposal.Tool.Name, Arguments = proposal.Arguments.GetRawText(),
            TargetType = proposal.Preview.Target.Type, TargetId = proposal.Preview.Target.Id, ExpectedVersion = proposal.Preview.ExpectedVersion, Preview = "{}",
            CreatedAt = now, ExpiresAt = now + Lifetime,
        };
        var card = AdminAssistantConfirmation.Of(row.Id, proposal.Tool.Name, proposal.Preview, row.ExpiresAt);
        row.Preview = AdminAssistantSse.Payload(card);
        db.PendingAdminActions.Add(row);
        await db.SaveChangesAsync(ct);
        db.Entry(row).State = EntityState.Detached;
        return (card, replaced);
    }

    /// <summary>
    /// Consumes action <paramref name="id"/> with <paramref name="decision"/> when it is of <paramref name="sessionId"/> and
    /// <paramref name="actor"/>, unconsumed and unexpired, in the one statement that reads it, so a double click or a replay finds
    /// nothing; null otherwise (§18.11: <c>action_gone</c>).
    /// </summary>
    public async Task<ConsumedAdminAction?> ConsumeAsync(Guid id, string sessionId, string actor, string decision, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var rows = await db.Database.SqlQuery<ConsumedAdminAction>($"""
            UPDATE config."PendingAdminActions" SET "ConsumedAt" = {now}, "Decision" = {decision}
            WHERE "Id" = {id} AND "SessionId" = {sessionId} AND "Actor" = {actor} AND "ConsumedAt" IS NULL AND "ExpiresAt" > {now}
            RETURNING "Id", "Tool", "Arguments"::text AS "Arguments", "ExpectedVersion"
            """).ToListAsync(ct);
        return rows.Count == 0 ? null : rows[0];
    }

    /// <summary>Why action <paramref name="id"/> could not be consumed by <paramref name="sessionId"/> and <paramref name="actor"/>, and its tool.</summary>
    public async Task<(AdminActionGone Reason, string? Tool)> WhyGoneAsync(Guid id, string sessionId, string actor, CancellationToken ct)
    {
        var row = await db.PendingAdminActions.AsNoTracking().Where(a => a.Id == id)
            .Select(a => new { a.SessionId, a.Actor, a.Tool, a.ConsumedAt, a.ExpiresAt }).SingleOrDefaultAsync(ct);
        return row is null ? (AdminActionGone.Missing, null)
            : row.SessionId != sessionId || row.Actor != actor ? (AdminActionGone.NotOwn, row.Tool)
            : row.ConsumedAt is null ? (AdminActionGone.Expired, row.Tool)
            : (AdminActionGone.Consumed, row.Tool);
    }

    /// <summary>
    /// Clears the decision of an apply that did not go through (a change since the preview, a refusal): the action stays consumed,
    /// and the frame's line on the last proposal says it was not made.
    /// </summary>
    public Task UndecideAsync(Guid id) =>
        db.PendingAdminActions.Where(a => a.Id == id).ExecuteUpdateAsync(u => u.SetProperty(a => a.Decision, (string?)null), CancellationToken.None);

    /// <summary>
    /// The frame's line on what happened to the conversation's last proposal (§18.11): applied, rejected, expired, replaced, not
    /// made, or still waiting; null when it has none. It names the tool only, never a value.
    /// </summary>
    public async Task<string?> LastProposalLineAsync(Guid conversationId, CancellationToken ct)
    {
        var last = await db.PendingAdminActions.AsNoTracking().Where(a => a.ConversationId == conversationId)
            .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id)
            .Select(a => new { a.Tool, a.ConsumedAt, a.Decision, a.ExpiresAt }).FirstOrDefaultAsync(ct);
        if (last is null)
        {
            return null;
        }

        var what = last.Decision switch
        {
            PendingAdminActionDecisions.Apply => "was applied by the user",
            PendingAdminActionDecisions.Reject => "was rejected by the user; it was not made",
            PendingAdminActionDecisions.Replaced => "was replaced by a newer proposal; it was not made",
            _ when last.ConsumedAt is not null => "was confirmed but not made: the object had changed since, or the change was refused",
            _ when last.ExpiresAt <= time.GetUtcNow() => "expired before the user confirmed it; it was not made",
            _ => "still waits for the user's confirmation on its card; it is not made yet",
        };
        return $"The last change you proposed in this conversation ({last.Tool}) {what}.";
    }
}

/// <summary>A consumed action as the confirmation route runs it: the stored tool, arguments and expected version.</summary>
public sealed record ConsumedAdminAction(Guid Id, string Tool, string Arguments, string ExpectedVersion);

/// <summary>Why a confirmation found no action of its own to consume.</summary>
public enum AdminActionGone
{
    Missing,
    NotOwn,
    Expired,
    Consumed,
}

/// <summary><c>rag.admin.assistant.actions</c>' outcomes (admin design §18.14).</summary>
public static class AdminAssistantActionOutcomes
{
    public const string Proposed = "proposed";
    public const string Applied = "applied";
    public const string Rejected = "rejected";
    public const string Expired = "expired";
    public const string Replaced = "replaced";
    public const string ConcurrentChange = "concurrent_change";
    public const string Invalid = "invalid";
}

/// <summary>
/// <c>POST /api/admin-assistant/actions/{id}</c> (admin design §18.11): the user's click on a proposal card. Policy <c>Read</c>
/// (the tool's own policy is decided inside), behind the antiforgery check, rate policy <see cref="AdminAssistantEndpoints.RatePolicy"/>.
/// The browser sends the action's id and a decision, never arguments; no model call is made.
/// </summary>
public static class AdminAssistantActionEndpoints
{
    /// <summary>The method and path a confirmation that fails ownership raises 6006 with (§18.14).</summary>
    public const string RefusedMethod = "POST";

    public const string RefusedPath = "admin-assistant/actions";

    public static RouteGroupBuilder MapAdminAssistantActions(this RouteGroupBuilder group)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.MapPost("/actions/{id:guid}", ConfirmAsync)
            .RequireAuthorization(AdminPolicies.Read).RequireRateLimiting(AdminAssistantEndpoints.RatePolicy).WithName("ConfirmAdminAssistantAction")
            .WithSummary("Apply or reject a change the admin assistant proposed: the stored arguments run as the caller through the route's own write; no model call")
            .Produces<AdminAssistantActionResult>().Produces(StatusCodes.Status204NoContent);
        return group;
    }

    /// <summary>
    /// The confirmation: off is 409 <c>admin_assistant_writes_off</c>; an action that is not the caller's session's and subject's,
    /// unexpired and unconsumed is 404 <c>action_gone</c> (6006 when it is another session's or subject's); <c>reject</c> consumes it
    /// (204); <c>apply</c> decides the tool's policy again, then runs the tool's change on the stored arguments with the stored
    /// expected version, under the request's <see cref="AdminWriteOrigin"/>: a change since the preview is the route's 409
    /// <c>concurrent_change</c>, a refusal the route's own.
    /// </summary>
    private static async Task<IResult> ConfirmAsync(Guid id, AdminAssistantActionRequest request, HttpContext http, AdminContext admin, AdminAssistantActions actions,
        AdminToolPolicy policy, AdminToolRegistry registry, AdminToolCatalog catalog, AdminAssistantMetrics metrics, AccessDeniedThrottle denied, ILoggerFactory loggers,
        IOptions<Microsoft.AspNetCore.Http.Json.JsonOptions> json, CancellationToken ct)
    {
        var settings = AdminAssistantConfig.Parse(await admin.Db.Settings.AsNoTracking().Select(s => s.AdminAssistant).SingleOrDefaultAsync(ct));
        if (!settings.WritesOn)
        {
            throw AdminFaults.Of(AdminErrorCodes.AdminAssistantWritesOff);
        }

        if (http.User.FindFirstValue(AdminClaims.Session) is not { Length: > 0 } session)
        {
            return Results.Unauthorized();
        }

        var decision = request.Decision == AdminAssistantActionRequest.Apply ? PendingAdminActionDecisions.Apply : PendingAdminActionDecisions.Reject;
        var action = await actions.ConsumeAsync(id, session, admin.Actor, decision, ct);
        if (action is null)
        {
            var (reason, gone) = await actions.WhyGoneAsync(id, session, admin.Actor, ct);
            if (reason == AdminActionGone.NotOwn)
            {
                NotOwn(http, denied, loggers);
            }
            else if (reason == AdminActionGone.Expired && catalog.Find(gone!) is not null)
            {
                metrics.Action(gone!, AdminAssistantActionOutcomes.Expired);
            }

            throw AdminFaults.Of(AdminErrorCodes.ActionGone);
        }

        if (decision == PendingAdminActionDecisions.Reject)
        {
            metrics.Action(action.Tool, AdminAssistantActionOutcomes.Rejected);
            return Results.NoContent();
        }

        // Roles can change within a session: the tool is decided again, as the loop decided it at the preview.
        var tool = (await policy.VisibleAsync(http.User, writes: true, ct)).FirstOrDefault(t => string.Equals(t.Name, action.Tool, StringComparison.Ordinal));
        using var arguments = JsonDocument.Parse(action.Arguments);
        if (tool?.Execute is null || !tool.Validator.IsValid(arguments.RootElement))
        {
            await actions.UndecideAsync(action.Id);
            registry.Refused(http, action.Tool);
            metrics.Action(catalog.Find(action.Tool) is null ? "unknown" : action.Tool, AdminAssistantActionOutcomes.Invalid);
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        AdminWriteOrigin.Set(http, new AdminWriteOrigin(AuditOrigins.AdminAssistant, action.Id));
        try
        {
            var applied = await tool.Execute(new AdminToolCall(http, admin, arguments.RootElement, json.Value.SerializerOptions), action.ExpectedVersion, ct);
            metrics.Action(tool.Name, AdminAssistantActionOutcomes.Applied);
            return Results.Ok(new AdminAssistantActionResult(applied.Target, applied.Route, AdminAssistantToolTexts.Applied(tool.Name)));
        }
        catch (ApiFaultException fault)
        {
            await actions.UndecideAsync(action.Id);
            metrics.Action(tool.Name, AdminToolRegistry.CodeOf(fault) == AdminErrorCodes.ConcurrentChange.Code
                ? AdminAssistantActionOutcomes.ConcurrentChange
                : AdminAssistantActionOutcomes.Invalid);
            throw;
        }
        catch
        {
            // Anything else that stopped the change (the database, a cancelled request): the action must not read as applied.
            await actions.UndecideAsync(action.Id);
            throw;
        }
    }

    /// <summary>6006 for a confirmation of another session's or subject's action, through the refusals' throttle (§18.14).</summary>
    private static void NotOwn(HttpContext http, AccessDeniedThrottle denied, ILoggerFactory loggers)
    {
        if (!denied.ShouldLog(AdminActor.SubjectOf(http.User), out var count))
        {
            return;
        }

        var actor = AdminActor.Of(http);
        SecurityEvents.AdminAccessDenied(SecurityEvents.CreateLogger(loggers), actor.Subject, RefusedMethod, RefusedPath, count, actor.SourceAddress, actor.Roles);
    }
}

/// <summary><c>POST /api/admin-assistant/actions/{id}</c>'s body: <c>apply</c> or <c>reject</c>, and nothing else.</summary>
public sealed record AdminAssistantActionRequest : AdminRequest
{
    public const string Apply = "apply";
    public const string Reject = "reject";

    [Required, AllowedValues(Apply, Reject)]
    public string Decision { get; init; } = "";
}

/// <summary>
/// An applied change (admin design §18.11): the object changed (<c>{ id, name, route }</c>), the page to show now, and a fixed
/// English sentence (<see cref="AdminAssistantToolTexts.Applied"/>).
/// </summary>
public sealed record AdminAssistantActionResult(AdminToolRef Target, string Route, string Summary);
