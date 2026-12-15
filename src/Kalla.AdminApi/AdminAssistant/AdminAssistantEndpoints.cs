using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Security;
using Kalla.AdminApi.Sources;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// The admin assistant's routes (admin design §18.2, §18.11), policy <c>Read</c>, the unsafe ones behind the antiforgery check as
/// every unsafe route: <c>GET /api/admin-assistant/capabilities</c> (no model call), <c>POST /api/admin-assistant/chat</c>, one turn
/// as <c>text/event-stream</c> (<see cref="AdminAssistantSse"/>), and <c>POST /api/admin-assistant/actions/{id}</c>, a proposal's
/// confirmation (<see cref="AdminAssistantActionEndpoints"/>); the last two under rate policy <see cref="RatePolicy"/>.
/// </summary>
public static class AdminAssistantEndpoints
{
    /// <summary>The chat route's rate limiter policy: <see cref="TurnsPerMinute"/> turns a minute per user (§18.2).</summary>
    public const string RatePolicy = "admin-assistant";

    public const int TurnsPerMinute = 15;

    public static RouteGroupBuilder MapAdminAssistant(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var group = api.MapGroup("/admin-assistant").WithTags("Admin assistant");
        group.MapGet("/capabilities", async (AdminContext admin, AdminToolRegistry registry, CancellationToken ct) =>
            {
                var settings = await SettingsAsync(admin, ct);
                return settings.Enabled
                    ? new AdminAssistantCapabilities(true, settings.Model, settings.Ceiling, settings.WritesOn,
                        [.. (await registry.VisibleAsync(admin.User, settings.WritesOn, ct)).Select(t => t.Name)])
                    : AdminAssistantCapabilities.Off;
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetAdminAssistantCapabilities")
            .WithSummary("Whether the admin assistant is on, its model and ceiling, whether it may propose changes, and the caller's tools; off: { enabled: false } only");

        group.MapPost("/chat", async (AdminAssistantChatRequest request, HttpContext http, AdminContext admin, AdminAssistantConversations conversations,
                AdminAgentLoop loop, IAuthorizationService authorization, IOptions<AdminOptions> options, CancellationToken ct) =>
            {
                var settings = await SettingsAsync(admin, ct);
                if (!settings.Enabled)
                {
                    throw AdminFaults.Of(AdminErrorCodes.AdminAssistantOff);
                }

                if (request.ConversationId is null && request.Messages.Count != 1)
                {
                    throw AdminFaults.Of(AdminErrorCodes.ConversationRequired);
                }

                // The conversation is bound to the sign-in session the audit log carries (§18.7); every admin session has one.
                if (http.User.FindFirstValue(AdminClaims.Session) is not { Length: > 0 } session)
                {
                    return Results.Unauthorized();
                }

                var (pageLine, pageLevel) = await PageContextAsync(admin, request.PageContext, ct);
                var user = await FrameUserAsync(admin, authorization, ct);
                Domain.Entities.AdminAssistantConversation conversation;
                if (request.ConversationId is { } id)
                {
                    conversation = await conversations.FindAsync(id, session, admin.Actor, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                }
                else
                {
                    conversation = await conversations.CreateAsync(session, admin.Actor, settings.Ceiling!, await SessionEndAsync(http, admin.Now, options.Value), ct);
                }

                // One turn at a time, in the conversation's row, so every instance holds it together (§18.11).
                var hold = await conversations.TryBeginTurnAsync(conversation.Id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.TurnInProgress);
                var turn = new AdminTurn(http, settings, conversation.Id, AdminAssistantCeilings.Parse(conversation.Ceiling) ?? Residency.OnPrem,
                    () => conversations.TightenAsync(conversation.Id), [.. request.Messages.Select(m => new AdminTurnMessage(m.Role, m.Content))], pageLine, pageLevel, user,
                    request.PageContext?.Route, request.PageContext?.Tab);
                IResult result = new AdminAssistantTurnResult(loop, turn, hold);
                return result;
            })
            .RequireAuthorization(AdminPolicies.Read).RequireRateLimiting(RatePolicy).WithName("AdminAssistantChat")
            .WithSummary("One turn of the admin assistant as text/event-stream (status, tool_read, confirmation_required, delta, done, error); nothing is stored but the conversation's row and a proposed change")
            .Produces(StatusCodes.Status200OK, contentType: AdminAssistantSse.ContentType);
        group.MapAdminAssistantActions();
        return api;
    }

    /// <summary><c>Settings.AdminAssistant</c> as stored now (no row: off).</summary>
    private static async Task<AdminAssistantConfig> SettingsAsync(AdminContext admin, CancellationToken ct) =>
        AdminAssistantConfig.Parse(await admin.Db.Settings.AsNoTracking().Select(s => s.AdminAssistant).SingleOrDefaultAsync(ct));

    /// <summary>
    /// When the conversation expires: the sign-in session's absolute limit (it never outlives a session that is extended), else the
    /// session's expiry, else one session lifetime from now. Sign-out removes it earlier.
    /// </summary>
    private static async Task<DateTimeOffset> SessionEndAsync(HttpContext http, DateTimeOffset now, AdminOptions options)
    {
        var auth = await http.AuthenticateAsync();
        return AdminSessionLimit.LimitOf(auth.Properties, TimeSpan.FromHours(options.MaxSessionHours)) ?? auth.Properties?.ExpiresUtc ?? now + AdminSessionLimit.Lifetime;
    }

    /// <summary>
    /// The page context as one line of the frame and its level (§18.2, §18.7): the object loaded through <see cref="AdminContext"/>
    /// as its page loads it; one the caller cannot read is dropped without a word, and then only the route is named.
    /// </summary>
    internal static async Task<(string? Line, string Level)> PageContextAsync(AdminContext admin, AdminAssistantPageContext? page, CancellationToken ct)
    {
        if (page is null)
        {
            return (null, Classification.Internal);
        }

        var route = AdminAgentLoop.OneLine(page.Route);
        (string Kind, string Name, string Level)? found = null;
        if (page.EntityId is { } id)
        {
            found = page.EntityType switch
            {
                "assistant" => await AssistantQueries.Scoped(admin).AsNoTracking().Where(a => a.Id == id)
                    .Select(a => new { a.Name, a.Classification }).SingleOrDefaultAsync(ct) is { } a ? ("assistant", a.Name, a.Classification) : null,
                "collection" => await CollectionSharing.Visible(admin).AsNoTracking().Where(c => c.Id == id)
                    .Select(c => new { c.Name, c.Classification }).SingleOrDefaultAsync(ct) is { } c ? ("knowledge base", c.Name, c.Classification) : null,
                "source" => await SourceEndpoints.Scoped(admin).AsNoTracking().Where(s => s.Id == id)
                    .Select(s => new { s.Name, s.Classification }).SingleOrDefaultAsync(ct) is { } s ? ("source", s.Name, s.Classification) : null,
                "run" => await RunOfAsync(admin, id, ct),
                _ => null,
            };
        }

        return found is { } f
            ? ($"The user is looking at {f.Kind} \"{AdminAgentLoop.OneLine(f.Name)}\" (id {page.EntityId:D}, page {route}).", f.Level)
            : ($"The user is looking at the page {route}.", Classification.Internal);
    }

    private static async Task<(string Kind, string Name, string Level)?> RunOfAsync(AdminContext admin, Guid id, CancellationToken ct)
    {
        var sources = SourceEndpoints.Scoped(admin);
        var run = await admin.Db.Runs.AsNoTracking().Where(r => r.Id == id)
            .Join(sources, r => r.SourceId, s => s.Id, (r, s) => new { SourceName = s.Name, r.Classification, r.StartedAt }).SingleOrDefaultAsync(ct);
        return run is null ? null : ("run", $"{run.SourceName}, {run.StartedAt:yyyy-MM-dd HH:mm} UTC", run.Classification);
    }

    /// <summary>The user as the frame names them (§18.5): name, rag-* roles, the policies they hold, their departments.</summary>
    private static async Task<AdminFrameUser> FrameUserAsync(AdminContext admin, IAuthorizationService authorization, CancellationToken ct)
    {
        var user = admin.User;
        List<string> policies = [];
        foreach (var policy in AdminPolicies.All)
        {
            if ((await authorization.AuthorizeAsync(user, policy)).Succeeded)
            {
                policies.Add(policy);
            }
        }

        var departments = admin.IsPlatformAdmin
            ? "every department"
            : string.Join(", ", await admin.Departments().AsNoTracking().OrderBy(d => d.Name).Select(d => d.Name).Take(20).ToListAsync(ct)) is { Length: > 0 } names
                ? names
                : "none";
        return new AdminFrameUser(user.Identity?.Name ?? user.FindFirstValue("email") ?? "-",
            [.. user.FindAll(AdminClaims.Roles).Select(c => c.Value).Order(StringComparer.Ordinal)], policies, departments);
    }
}

/// <summary>The turn as the response: the stream, the loop, and the conversation's one-turn lock released at the end.</summary>
public sealed partial class AdminAssistantTurnResult(AdminAgentLoop loop, AdminTurn turn, IAsyncDisposable hold) : IResult
{
    public async Task ExecuteAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        await using (hold)
        {
            var ct = httpContext.RequestAborted;
            var stream = new AdminAssistantSse(httpContext.Response);
            try
            {
                await stream.StartAsync(ct);
                await loop.RunAsync(turn, e => stream.WriteAsync(e, ct), ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                // The browser closed the connection: the turn is cancelled and nothing more is written.
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // After the first byte a failure is the stream's error event; only the type is logged, never a message.
                LogTurnFailed(httpContext.RequestServices.GetRequiredService<ILogger<AdminAssistantTurnResult>>(), ex.GetType().Name);
                await stream.WriteAsync(AdminAssistantError.Of(AdminAssistantStreamCodes.GatewayUnavailable), CancellationToken.None);
            }
        }
    }

    [LoggerMessage(LogLevel.Error, "An admin assistant turn failed ({ExceptionType})")]
    private static partial void LogTurnFailed(ILogger logger, string exceptionType);
}

/// <summary>
/// <c>GET /api/admin-assistant/capabilities</c> (§18.2, §18.11): on, the model's name, the configured ceiling, whether writes are on,
/// and the caller's visible tools by name (write tools only with writes on); off, <c>{ "enabled": false }</c> and nothing else.
/// </summary>
public sealed record AdminAssistantCapabilities(
    bool Enabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Model,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Ceiling,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Writes,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Tools)
{
    public static AdminAssistantCapabilities Off { get; } = new(false, null, null, null, null);
}

/// <summary>
/// <c>POST /api/admin-assistant/chat</c>'s body (§18.2): user and assistant text only, oldest first, the last the user's new
/// message, at most 40; without <see cref="ConversationId"/> exactly one message.
/// </summary>
public sealed record AdminAssistantChatRequest : AdminRequest, IValidatableObject
{
    public const int MaxMessages = 40;

    public Guid? ConversationId { get; init; }

    [Required, MinLength(1), MaxLength(MaxMessages)]
    public IReadOnlyList<AdminAssistantChatMessage> Messages { get; init; } = [];

    public AdminAssistantPageContext? PageContext { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Messages is { Count: > 0 } && Messages[^1] is { } last && last.Role != AdminAssistantChatMessage.User)
        {
            yield return new ValidationResult("The last message is the user's new message.", [nameof(Messages)]);
        }
    }
}

/// <summary>One message's text: a user message at most 4,000 characters (not blank), an assistant message at most 16,000.</summary>
public sealed record AdminAssistantChatMessage : AdminRequest, IValidatableObject
{
    public const string User = "user";
    public const string Assistant = "assistant";
    public const int MaxUserChars = 4_000;
    public const int MaxAssistantChars = 16_000;

    [Required, AllowedValues(User, Assistant)]
    public string Role { get; init; } = User;

    [MaxLength(MaxAssistantChars)]
    public string Content { get; init; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Role == User && (string.IsNullOrWhiteSpace(Content) || Content.Length > MaxUserChars))
        {
            yield return new ValidationResult($"A user message holds 1 to {MaxUserChars} characters.", [nameof(Content)]);
        }
    }
}

/// <summary>
/// The page the user is on (§18.2): its route without the query string, the page's <c>tab</c> query value when it has one (no other
/// query value), and an object by id; never the object's content. The tab only orders the handbook files the frame names (§19.3).
/// </summary>
public sealed record AdminAssistantPageContext : AdminRequest
{
    [Required, MaxLength(500)]
    public string Route { get; init; } = "";

    [MaxLength(100)]
    public string? Tab { get; init; }

    [AllowedValues(null, "assistant", "collection", "source", "run")]
    public string? EntityType { get; init; }

    public Guid? EntityId { get; init; }
}
