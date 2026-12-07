using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http.Features;

namespace Kalla.AdminApi.AdminAssistant;

/// <summary>
/// An event of a turn's stream (admin design §18.2): its SSE name and its payload, whose members are exactly those of §18.2's
/// table.
/// </summary>
public abstract record AdminAssistantEvent([property: JsonIgnore] string Name);

/// <summary><c>status</c>: one activity line, updated in place; <see cref="Description"/> is a fixed English sentence, never model output.</summary>
public sealed record AdminAssistantStatus(string Step, string Description, bool Done) : AdminAssistantEvent("status");

/// <summary>
/// <c>tool_read</c>: a tool that read something, a fixed summary, the objects it read as admin routes (<see cref="Links"/>, for
/// the disclosure), and every admin route its result gave the model (<see cref="Routes"/>): the panel renders a link in the
/// answer only when its path is one of these, so a route the model built or mistyped is never a link (admin design §18.9).
/// </summary>
public sealed record AdminAssistantToolRead(string CallId, string Tool, string Summary, IReadOnlyList<AdminToolLink> Links, IReadOnlyList<string> Routes)
    : AdminAssistantEvent("tool_read");

/// <summary><c>delta</c>: text appended to the answer.</summary>
public sealed record AdminAssistantDelta(string Text) : AdminAssistantEvent("delta");

/// <summary>
/// <c>done</c>: the end of the turn. <see cref="Outcome"/> is one of <see cref="AdminAssistantOutcomes"/>; <see cref="Residency"/>
/// where the answer ran and <see cref="Ceiling"/> the conversation's ceiling after the turn (<c>Eu</c> or <c>OnPrem</c>);
/// <see cref="CostUsd"/> null when a step's cost is unknown (no gateway cost and no price), <see cref="CostEstimated"/> true when
/// any part of it is the mirror's estimate.
/// </summary>
public sealed record AdminAssistantDone(
    Guid ConversationId, Guid TurnId, string Outcome, string Model, string Residency, string Ceiling, long InputTokens, long OutputTokens, decimal? CostUsd,
    bool CostEstimated) : AdminAssistantEvent("done");

/// <summary>
/// <c>confirmation_required</c> (admin design §18.11): a proposal card. <see cref="Title"/>, the changes' labels and
/// <see cref="Warnings"/> are fixed English texts the server chooses per tool and field (<see cref="AdminAssistantToolTexts"/>);
/// <see cref="Target"/>'s name and the changes' before and after are stored values, shown as text (a state's or phase's code in the
/// UI's words, <see cref="AdminAssistantToolTexts.Value"/>). Model output never appears on it. <see cref="Target"/>'s route counts as a route the conversation was given, for the panel's link guard (§18.9).
/// </summary>
public sealed record AdminAssistantConfirmation(
    Guid ActionId, string Tool, string Title, AdminAssistantCardTarget Target, IReadOnlyList<AdminAssistantCardChange> Changes, IReadOnlyList<string> Warnings,
    DateTimeOffset ExpiresAt) : AdminAssistantEvent("confirmation_required")
{
    /// <summary>The card of <paramref name="tool"/>'s <paramref name="preview"/> for action <paramref name="actionId"/>, all texts the server's.</summary>
    public static AdminAssistantConfirmation Of(Guid actionId, string tool, AdminToolPreview preview, DateTimeOffset expiresAt)
    {
        ArgumentNullException.ThrowIfNull(preview);
        return new(actionId, tool, AdminAssistantToolTexts.Title(tool), new AdminAssistantCardTarget(preview.Target.Name, preview.Target.Route),
            [.. preview.Changes.Select(c => new AdminAssistantCardChange(AdminAssistantToolTexts.Label(tool, c.Field),
                AdminAssistantToolTexts.Value(c.Field, c.Before), AdminAssistantToolTexts.Value(c.Field, c.After)))],
            [.. preview.Warnings.Select(AdminAssistantToolTexts.Warning).Distinct(StringComparer.Ordinal)], expiresAt);
    }
}

/// <summary>A card's target: the object's stored name and its admin UI path.</summary>
public sealed record AdminAssistantCardTarget(string Name, string Route);

/// <summary>One row of a card: a fixed label, and the stored values before and after.</summary>
public sealed record AdminAssistantCardChange(string Label, string? Before, string? After);

/// <summary><c>error</c>: the turn ended without an answer; <see cref="Code"/> one of <see cref="AdminAssistantStreamCodes"/>, an English message.</summary>
public sealed record AdminAssistantError(string Code, string Message) : AdminAssistantEvent("error")
{
    public static AdminAssistantError Of(AdminAssistantStreamCode code)
    {
        ArgumentNullException.ThrowIfNull(code);
        return new(code.Code, code.Message);
    }
}

/// <summary><c>done.outcome</c>'s values (admin design §18.2).</summary>
public static class AdminAssistantOutcomes
{
    /// <summary>The model answered within the limits.</summary>
    public const string Answered = "answered";

    /// <summary>A limit was reached and the final step (<c>tool_choice: none</c>) answered with what it had (§18.5).</summary>
    public const string Limited = "limited";

    /// <summary>A write call stored a proposal (<c>confirmation_required</c>) and the final step said what it proposed (§18.11).</summary>
    public const string Proposed = "proposed";

    public static IReadOnlyList<string> All { get; } = [Answered, Limited, Proposed];
}

/// <summary>An <c>error</c> event's code and its English message.</summary>
public sealed record AdminAssistantStreamCode(string Code, string Message);

/// <summary>The stream's error codes (admin design §18.2, §18.7), each with its English message.</summary>
public static class AdminAssistantStreamCodes
{
    /// <summary>The conversation is <c>OnPrem</c> and the model cannot be served there (§18.7: the sentence is the design's).</summary>
    public static AdminAssistantStreamCode ResidencyNotMet { get; } =
        new("residency_not_met", "This chat touched sensitive content, which needs an on-prem model. None is available.");

    /// <summary>The gateway could not be reached, refused the call or broke off the answer.</summary>
    public static AdminAssistantStreamCode GatewayUnavailable { get; } = new("gateway_unavailable", "The AI gateway could not be reached. Try again in a moment.");

    /// <summary>The key's budget in the gateway is spent (as chat's <c>budget_exceeded</c>).</summary>
    public static AdminAssistantStreamCode BudgetExceeded { get; } = new("budget_exceeded", "The AI gateway's budget for the assistant is used up. Try again later.");

    /// <summary>Even the final step could not give an answer: it wrote nothing, or the conversation no longer fits the model.</summary>
    public static AdminAssistantStreamCode LimitReached { get; } =
        new("limit_reached", "The question needed more work than one answer may use. Ask something narrower, or start a new chat.");

    public static IReadOnlyList<AdminAssistantStreamCode> All { get; } = [ResidencyNotMet, GatewayUnavailable, BudgetExceeded, LimitReached];
}

/// <summary>
/// A turn's response as <c>text/event-stream</c> (admin design §18.2): <c>event: &lt;name&gt;\ndata: &lt;json&gt;\n\n</c>, one flush per
/// event, camel-case members. The loop writes from its one flow only, never from a parallel tool call.
/// </summary>
public sealed class AdminAssistantSse(HttpResponse response)
{
    public const string ContentType = "text/event-stream; charset=utf-8";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public async Task StartAsync(CancellationToken ct)
    {
        response.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
        response.StatusCode = StatusCodes.Status200OK;
        response.ContentType = ContentType;
        response.Headers.CacheControl = "no-cache, no-store";
        response.Headers["X-Accel-Buffering"] = "no";
        await response.StartAsync(ct);
    }

    public async Task WriteAsync(AdminAssistantEvent item, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(item);
        await response.Body.WriteAsync(Encoding.UTF8.GetBytes(Format(item)), ct);
        await response.Body.FlushAsync(ct);
    }

    /// <summary>One event as it goes on the wire.</summary>
    public static string Format(AdminAssistantEvent item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return "event: " + item.Name + "\ndata: " + Payload(item) + "\n\n";
    }

    /// <summary>An event's payload as the stream writes it (a card is stored this way, as it was shown).</summary>
    public static string Payload(AdminAssistantEvent item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return JsonSerializer.Serialize(item, item.GetType(), Json);
    }
}
