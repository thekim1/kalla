using System.Text.Json;
using Kalla.Domain;

namespace Kalla.Answering.Chat;

/// <summary>
/// A function tool offered to the model (tools design §6.4): <c>{ type: "function", function: { name, description, parameters } }</c>.
/// <paramref name="Parameters"/> is the tool's JSON Schema, sent as it is.
/// </summary>
public sealed record GatewayTool(string Name, string Description, JsonElement Parameters);

/// <summary>A function call the model asked for, as it goes back in the assistant message: its id, name and arguments (a JSON string).</summary>
public sealed record ToolCallRequest(string Id, string Name, string Arguments);

/// <summary><c>tool_choice</c>: <c>auto</c> on a tool step, <c>none</c> on the final step (tools design §6.5).</summary>
public enum ToolChoice
{
    Auto,
    None,
}

/// <summary>
/// One message of a tool step's conversation (tools design §6.4): <c>system</c>, <c>user</c>, an <c>assistant</c> message with its
/// text and the <c>tool_calls</c> it made, or a <c>tool</c> message answering one call by its <c>tool_call_id</c>. The RAG path's
/// <see cref="ChatMessageIn"/> stays as it is; <see cref="From"/> takes one over.
/// </summary>
public sealed record ToolStepMessage
{
    private ToolStepMessage(string role, string? text, IReadOnlyList<ToolCallRequest>? toolCalls, string? toolCallId)
    {
        Role = role;
        Text = text;
        ToolCalls = toolCalls ?? [];
        ToolCallId = toolCallId;
    }

    public string Role { get; }

    /// <summary>The text; null only for an assistant message that made calls and wrote nothing.</summary>
    public string? Text { get; }

    /// <summary>The calls of an assistant message, in the model's order; empty for every other message.</summary>
    public IReadOnlyList<ToolCallRequest> ToolCalls { get; }

    /// <summary>The call a <c>tool</c> message answers; null for every other message.</summary>
    public string? ToolCallId { get; }

    public static ToolStepMessage System(string text) => new("system", text ?? throw new ArgumentNullException(nameof(text)), null, null);

    public static ToolStepMessage User(string text) => new("user", text ?? throw new ArgumentNullException(nameof(text)), null, null);

    /// <summary>An assistant message: its text (null or empty: none) and the calls it made (none: a text answer).</summary>
    public static ToolStepMessage Assistant(string? text, IReadOnlyList<ToolCallRequest>? toolCalls = null) =>
        new("assistant", string.IsNullOrEmpty(text) && toolCalls is { Count: > 0 } ? null : text ?? "", toolCalls, null);

    /// <summary>The answer to the call <paramref name="toolCallId"/> (every call of a step is answered, tools design §6.6).</summary>
    public static ToolStepMessage Tool(string toolCallId, string text)
    {
        ArgumentException.ThrowIfNullOrEmpty(toolCallId);
        ArgumentNullException.ThrowIfNull(text);
        return new("tool", text, null, toolCallId);
    }

    /// <summary>A plain message of the RAG path's shape (history, a frame) as a tool step's message.</summary>
    public static ToolStepMessage From(ChatMessageIn message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return new(message.Role, message.Text, null, null);
    }

    /// <summary>
    /// The message as the request carries it: <c>{role, content}</c>; an assistant message's <c>tool_calls</c> as
    /// <c>{id, type: "function", function: {name, arguments}}</c>, its <c>content</c> left out when it wrote nothing; a tool
    /// message's <c>tool_call_id</c>.
    /// </summary>
    internal static object Wire(ToolStepMessage message) => message switch
    {
        { ToolCallId: { } id } => new { role = message.Role, tool_call_id = id, content = message.Text },
        { ToolCalls.Count: > 0 } => new
        {
            role = message.Role,
            content = message.Text,
            tool_calls = message.ToolCalls.Select(c => new { id = c.Id, type = "function", function = new { name = c.Name, arguments = c.Arguments } }),
        },
        _ => new { role = message.Role, content = message.Text },
    };
}

/// <summary>
/// One tool step's call (tools design §6.4, §17), in plain values so both agent loops use it: the model and the ceiling, the
/// messages, the tools and <c>tool_choice</c>, the whole <c>x-fors-step</c> (<c>agent-3</c>, <c>admin-assistant-2</c>), the run
/// id (<c>x-fors-run-id</c>) and the conversation id (<c>x-fors-session</c>; null: not sent). <see cref="MaxTokens"/> and
/// <see cref="Temperature"/> are left out when null, as on the answer call. The acting key is <see cref="Kalla.Infrastructure.Gateway.GatewayCallScope"/>'s.
/// </summary>
public sealed record ToolStepRequest(
    string Model, Residency Ceiling, IReadOnlyList<ToolStepMessage> Messages, IReadOnlyList<GatewayTool> Tools, ToolChoice ToolChoice, string Step, Guid RunId)
{
    public Guid? SessionId { get; init; }

    public int? MaxTokens { get; init; }

    public double? Temperature { get; init; }
}
