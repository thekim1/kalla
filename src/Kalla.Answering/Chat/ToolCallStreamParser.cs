using System.Text;
using System.Text.Json;
using Kalla.Infrastructure.Gateway;

namespace Kalla.Answering.Chat;

/// <summary>Why a streamed call cannot be run (tools design §6.7, §6.10): the loop answers it <c>invalid_arguments</c>.</summary>
public enum ToolCallProblem
{
    /// <summary>The arguments are not valid JSON.</summary>
    InvalidJson,

    /// <summary>The arguments are valid JSON but not an object.</summary>
    NotAnObject,

    /// <summary>The arguments are over <see cref="ToolCallStreamParser.MaxArgumentBytes"/> (UTF-8); they were not kept.</summary>
    TooLarge,

    /// <summary>No fragment named the function.</summary>
    MissingName,
}

/// <summary>
/// A completed call of a step: its <paramref name="Id"/> (<c>call_{index}</c> when no fragment carried one), the function's
/// <paramref name="Name"/> (empty when none came), its <paramref name="Arguments"/> as the JSON string the model wrote (<c>{}</c>
/// when it wrote nothing; empty when too large) and the <paramref name="Problem"/> that keeps it from running, or null.
/// </summary>
public sealed record ParsedToolCall(int Index, string Id, string Name, string Arguments, ToolCallProblem? Problem);

/// <summary>
/// Puts one tool step's stream together (tools design §6.4, §6.7): feed it the events of
/// <see cref="GatewayChatClient.ReadToolStepAsync"/> in order; <see cref="Add"/> returns each text delta, and <see cref="Calls"/>
/// gives the completed calls in the model's call order (by index), each fragment's id and name taken once (the first that
/// carries one) and its argument pieces joined. The result does not depend on where the provider split the fragments. A call
/// whose arguments are not a JSON object, are too large or has no name is reported with its <see cref="ToolCallProblem"/>,
/// never thrown, so the loop can answer it. It keeps no text beyond the step's own and logs nothing.
/// </summary>
public sealed class ToolCallStreamParser(int maxArgumentBytes = ToolCallStreamParser.MaxArgumentBytes)
{
    /// <summary>The largest arguments a call may have (tools design §6.7: 8 KiB), counted in UTF-8 bytes.</summary>
    public const int MaxArgumentBytes = 8 * 1024;

    private readonly StringBuilder _text = new();
    private readonly SortedDictionary<int, Pending> _calls = [];

    /// <summary>The step's text so far.</summary>
    public string Text => _text.ToString();

    /// <summary>Whether a tool-call fragment has arrived (tools design §6.7: the hold-back ends there).</summary>
    public bool HasToolCalls => _calls.Count > 0;

    /// <summary>The step's finish reason (<c>stop</c>, <c>tool_calls</c>, <c>length</c> …), null until it came.</summary>
    public string? FinishReason { get; private set; }

    /// <summary>The step's usage chunk, null until it came.</summary>
    public GatewayTokens? Usage { get; private set; }

    /// <summary>Whether the stream ended (<see cref="GatewayStreamEvent.End"/>); a stream that broke off has no end.</summary>
    public bool Ended { get; private set; }

    /// <summary>The stream's cost from the gateway's comment, null when it wrote none.</summary>
    public decimal? CostUsd { get; private set; }

    /// <summary>Takes one event in; returns the text of a <see cref="GatewayStreamEvent.Delta"/>, null for every other event.</summary>
    public string? Add(GatewayStreamEvent item)
    {
        ArgumentNullException.ThrowIfNull(item);
        switch (item)
        {
            case GatewayStreamEvent.Delta delta:
                _text.Append(delta.Text);
                return delta.Text;
            case GatewayStreamEvent.ToolCallDelta fragment:
                if (!_calls.TryGetValue(fragment.Index, out var call))
                {
                    _calls[fragment.Index] = call = new Pending();
                }

                call.Add(fragment, maxArgumentBytes);
                return null;
            case GatewayStreamEvent.Finish finish:
                FinishReason = finish.Reason;
                return null;
            case GatewayStreamEvent.Usage usage:
                Usage = usage.Tokens;
                return null;
            case GatewayStreamEvent.End end:
                (Ended, CostUsd) = (true, end.CostUsd);
                return null;
            default:
                return null;
        }
    }

    /// <summary>The calls so far in the model's order (complete once the stream has finished).</summary>
    public IReadOnlyList<ParsedToolCall> Calls => [.. _calls.Select(c => c.Value.Complete(c.Key))];

    private sealed class Pending
    {
        private readonly StringBuilder _arguments = new();
        private string? _id;
        private string? _name;
        private int _bytes;
        private bool _tooLarge;

        public void Add(GatewayStreamEvent.ToolCallDelta fragment, int maxBytes)
        {
            _id ??= fragment.Id is { Length: > 0 } id ? id : null;
            _name ??= fragment.Name is { Length: > 0 } name ? name : null;
            if (fragment.Arguments is not { Length: > 0 } piece || _tooLarge)
            {
                return;
            }

            _bytes += Encoding.UTF8.GetByteCount(piece);
            if (_bytes > maxBytes)
            {
                _tooLarge = true;
                _arguments.Clear(); // not kept: memory stays bounded by the limit
                return;
            }

            _arguments.Append(piece);
        }

        public ParsedToolCall Complete(int index)
        {
            var id = _id ?? $"call_{index}";
            var name = _name ?? "";
            if (_tooLarge)
            {
                return new ParsedToolCall(index, id, name, "", ToolCallProblem.TooLarge);
            }

            var arguments = _arguments.ToString();
            if (string.IsNullOrWhiteSpace(arguments))
            {
                arguments = "{}"; // some providers stream nothing for a call without arguments
            }

            var problem = Check(arguments);
            return new ParsedToolCall(index, id, name, arguments, problem ?? (_name is null ? ToolCallProblem.MissingName : null));
        }

        private static ToolCallProblem? Check(string arguments)
        {
            try
            {
                using var json = JsonDocument.Parse(arguments);
                return json.RootElement.ValueKind == JsonValueKind.Object ? null : ToolCallProblem.NotAnObject;
            }
            catch (JsonException)
            {
                return ToolCallProblem.InvalidJson;
            }
        }
    }
}
