using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Gateway;
using ToolCallRequest = Kalla.Answering.Chat.ToolCallRequest;

namespace Kalla.Answering.Agent;

/// <summary>
/// One agent run's inputs in plain values (tools design §6.1 step 11, §17): the model and the ceiling, the run id
/// (<c>x-fors-run-id</c>) and the conversation (<c>x-fors-session</c>), the first prompt (system, history, the question with
/// the prefetched sources), the tools offered (or <see cref="ToolSet"/>, step by step), the limits, the context <c>C</c> and
/// every step's output limit <c>R</c> (§6.9, chat design §6.3; null: left out), the price of a deployment by name (null:
/// unknown) and the clock since the turn was received. The acting key is <see cref="GatewayCallScope"/>'s.
/// </summary>
public sealed record AgentLoopRequest(
    string Model, Residency Ceiling, Guid RunId, IReadOnlyList<ToolStepMessage> Messages, IReadOnlyList<IAgentTool> Tools, AgentLimits Limits,
    int ContextTokens, int? OutputLimit, Func<string, ModelPricesEntry?> Price, Func<TimeSpan> Elapsed)
{
    public Guid? SessionId { get; init; }

    public double? Temperature { get; init; }

    /// <summary><c>Agent:StepTimeEstimate</c> (§6.5).</summary>
    public TimeSpan StepTimeEstimate { get; init; } = AgentLimits.DefaultStepTimeEstimate;

    /// <summary><c>Agent:FinalReserveTokens</c> (§6.5): the final answer's floor.</summary>
    public int FinalReserveTokens { get; init; } = AgentLimits.DefaultFinalReserveTokens;

    /// <summary><c>Agent:StepMinTokens</c> (§6.5): what a tool step must still buy after the floor.</summary>
    public int StepMinTokens { get; init; } = AgentLimits.DefaultStepMinTokens;

    /// <summary>
    /// The tools step by step (§5.2, §3.8): the list each step offers and the end of a step. Null: <see cref="Tools"/> on every
    /// step.
    /// </summary>
    public IAgentToolSet? ToolSet { get; init; }

    /// <summary>
    /// Where the run's progress goes while it runs (§6.7): the first step's checks passed, each call's status, and the text a
    /// client may see. Null: the run is read only when it has ended.
    /// </summary>
    public IAgentStreamSink? Sink { get; init; }

    /// <summary>Every step's <c>x-fors-step</c> when set (the skill gate's <c>skill-gate</c>, tools §3.7); null: <c>agent-{n}</c>.</summary>
    public string? StepName { get; init; }

    /// <summary><c>Agent:HoldBackChars</c> (§6.7): a step's text is held until a call delta, this many characters, or its end.</summary>
    public int HoldBackChars { get; init; } = AgentLoop.DefaultHoldBackChars;

    /// <summary>What an unknown price costs a step (§6.5: <c>AgentHardCaps.maxCostUsd</c>), so no further tool step is allowed.</summary>
    public decimal HardCapUsd { get; init; } = AgentLimits.HardCaps.MaxCostUsd;

    /// <summary>Each step's usage record as the step ends or breaks off (chat design §8.3).</summary>
    public Action<GatewayCallUsage>? Usage { get; init; }
}

/// <summary>The limit that ended an agent run's tool steps (tools design §6.5, §10 <c>rag.agent.runs</c>'s <c>limit_*</c> outcomes).</summary>
public static class AgentLimitReasons
{
    public const string Calls = "calls";
    public const string Time = "time";
    public const string Cost = "cost";
}

/// <summary>How one call of a step ended (tools design §4.11, §6.10), as the loop decided it.</summary>
public static class AgentCallOutcomes
{
    public const string Ok = "ok";
    public const string InvalidArguments = "invalid_arguments";
    public const string Denied = "denied";
    public const string Unavailable = "unavailable";
    public const string Repeated = "repeated";
    public const string LimitReached = "limit_reached";
}

/// <summary>
/// One call the model made: the step, its id, name and arguments, the outcome and what the model got back; for a server tool
/// also the tool, its definition, the skill version that brought it, the duration and the response's size (§6.11).
/// </summary>
public sealed record AgentCallRecord(int Step, string Id, string Name, string Arguments, string Outcome, string Result)
{
    /// <summary>The call's index within the run (<c>chat."ToolCalls".CallIndex</c>).</summary>
    public int Index { get; init; }

    public Guid? ToolServerId { get; init; }

    public Guid? ToolId { get; init; }

    public Guid? DefinitionId { get; init; }

    public Guid? SkillVersionId { get; init; }

    public int? DurationMs { get; init; }

    public int? ResultBytes { get; init; }
}

/// <summary>
/// The end of a run: the final answer's text (empty: the final step wrote nothing, §6.10), the steps made, the calls counted
/// against the limit, the tokens of every step together, the estimated spend, whether a limit forced the final step, whether a
/// price was unknown, and every call.
/// </summary>
public sealed record AgentLoopResult(string Text, string FinishReason, int Steps, int ToolCalls, long PromptTokens, long CompletionTokens, decimal SpentUsd, bool LimitHit,
    bool CostUnknown, IReadOnlyList<AgentCallRecord> Calls)
{
    /// <summary>Steps whose held text was never shown because a call followed it (§6.7, <c>rag.agent.holdback_discarded</c>).</summary>
    public int HoldBackDiscarded { get; init; }

    /// <summary>Which limit sent the run to its final step (<see cref="AgentLimitReasons"/>), null when none did.</summary>
    public string? LimitReason { get; init; }

    /// <summary>The skill versions <c>load_skill</c> loaded in the run, in load order (§3.8; the test panel's skill inclusion).</summary>
    public IReadOnlyList<Guid> LoadedSkillVersionIds { get; init; } = [];

    /// <summary>
    /// The run failed or was cancelled before its answer: what it did until then (steps, calls, tokens, spend), which the turn
    /// still records (§6.10, §6.11); its text is empty.
    /// </summary>
    public bool Broken { get; init; }
}

/// <summary>
/// What a client sees of a run while it runs (tools design §6.7): <see cref="Opened"/> once the first step's status, residency
/// and key echo are checked (no byte goes out before it); a call's status as it starts and as it ends; and the text the hold-back
/// releases, in order. Called from the loop, one call at a time.
/// </summary>
public interface IAgentStreamSink
{
    void Opened();

    void Status(string description, bool done);

    void Text(string text);

    /// <summary>
    /// The addresses of a call's result the answer may show from here on (tools design §6.8), before the text of any later step.
    /// </summary>
    void Links(IReadOnlyList<string> addresses)
    {
    }

    /// <summary>The run failed or was cancelled after it started: what it did until then (<see cref="AgentLoopResult.Broken"/>).</summary>
    void Broken(AgentLoopResult partial)
    {
    }
}

/// <summary>
/// The agent loop (tools design §6.1 step 11, §6.4–§6.6, §6.9, §6.10), shared by every caller that runs tools through the
/// gateway: before each step the limit decision (<see cref="AgentLimits.AllowsToolStep"/> with <see cref="CostEstimate"/>),
/// then a streamed tool step through <see cref="GatewayChatClient.OpenToolStepAsync"/> (status, residency and the key echo
/// checked before a byte is read), read with <see cref="ToolCallStreamParser"/>. A step that ends with calls runs them (up to
/// <c>maxParallelCalls</c> at once, results in the model's order, every call answered) and goes on; a step with text only
/// is the answer. When a limit is reached the last step is made once with <c>tool_choice: "none"</c> and the system note; any
/// calls it still asks for are ignored. Every step is buffered: nothing of a step is shown before the run has its answer
/// (the hold-back and status events of §6.7 are B-94's).
/// </summary>
public sealed partial class AgentLoop(GatewayChatClient gateway, ILogger? logger = null)
{
    /// <summary>
    /// The name a call without one is echoed with in the assistant message (as the admin loop's): a provider may refuse an empty
    /// function name in the next step's history.
    /// </summary>
    public const string UnknownToolName = "unknown";

    /// <summary><c>Agent:HoldBackChars</c>' default (tools design §6.7).</summary>
    public const int DefaultHoldBackChars = 200;

    /// <summary>The status of a call whose tool names none.</summary>
    public const string DefaultStatus = "Använder ett verktyg …";

    /// <summary>A tool result's characters at most (§4.8 <c>Tools:MaxResultChars</c>).</summary>
    public const int MaxResultChars = 16_000;

    /// <summary>All tool results of a run, in characters, at most (§6.9).</summary>
    public const int MaxRunResultChars = 48_000;

    /// <summary>The <c>x-fors-step</c> of step <paramref name="n"/> (§6.4).</summary>
    public static string StepName(int n) => "agent-" + n.ToString(CultureInfo.InvariantCulture);

    public async Task<AgentLoopResult> RunAsync(AgentLoopRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var messages = request.Messages.ToList();
        var questionIndex = messages.FindLastIndex(m => m.Role == "user");
        var set = request.ToolSet ?? new FixedToolSet(request.Tools);
        var keys = new List<string>();
        var records = new List<AgentCallRecord>();
        var calls = 0;
        var spent = 0m;
        var costUnknown = false;
        var limitHit = false;
        long promptTokens = 0, completionTokens = 0;
        var discarded = 0;
        string? limitReason = null;
        var price = request.Price(request.Model);
        var step = 1;
        try
        {
            return await StepsAsync();
        }
        catch when (request.Sink is not null)
        {
            // §6.10, §6.11: a run broken off (a failure, a client that left) still records the calls it made.
            request.Sink.Broken(new AgentLoopResult("", "error", step, calls, promptTokens, completionTokens, spent, limitHit, costUnknown, [.. records])
            {
                HoldBackDiscarded = discarded,
                LimitReason = limitReason,
                Broken = true,
            });
            throw;
        }

        async Task<AgentLoopResult> StepsAsync()
        {
            for (; ; step++)
            {
                ct.ThrowIfCancellationRequested();
                // §5.2: the step's tools from the state it starts with; every call of the step is authorised against this list.
                var offered = set.ForStep();
                var tools = offered.ToDictionary(t => t.Definition.Name, StringComparer.Ordinal);
                var definitions = offered.Select(t => t.Definition).OrderBy(d => d.Name, StringComparer.Ordinal).ToList();
                // §6.9, §6.5: the tools list is part of every step's prompt, so it counts in the context fit and in the cost estimate.
                var toolChars = definitions.Sum(d => (long)d.Name.Length + d.Description.Length + d.Parameters.GetRawText().Length);
                var toolTokens = (int)Math.Min(int.MaxValue, toolChars / PromptBuilder.CharsPerToken + definitions.Count * 4);
                var final = definitions.Count == 0;
                var maxTokens = request.OutputLimit;
                // §6.9: the prompt fits C − R (R left out: the final answer's floor).
                var budget = request.ContextTokens - (request.OutputLimit ?? request.FinalReserveTokens) - toolTokens;
                questionIndex = Fit(messages, questionIndex, budget);
                if (!final)
                {
                    // §6.5: every step gets what the cost limit leaves, at most R; the final answer never less than the floor.
                    var plan = request.Limits.PlanStep(calls, request.Elapsed(), request.StepTimeEstimate, spent, Characters(messages) + toolChars, price,
                        request.OutputLimit, request.FinalReserveTokens, request.StepMinTokens);
                    maxTokens = plan.MaxTokens;
                    if (!plan.ToolStep)
                    {
                        final = true;
                        limitHit = true;
                        // §10 rag.agent.runs: which limit ended the tool steps (the call count, the clock, else the cost).
                        limitReason = calls >= request.Limits.MaxToolCalls ? AgentLimitReasons.Calls
                            : request.Elapsed() + request.StepTimeEstimate > TimeSpan.FromSeconds(request.Limits.MaxSeconds) ? AgentLimitReasons.Time
                            : AgentLimitReasons.Cost;
                        costUnknown |= plan.CostUnknown;
                        messages.Add(ToolStepMessage.System(AgentLimits.FinalStepNote));
                        questionIndex = Fit(messages, questionIndex, budget);
                    }
                }

                var read = await StepAsync(request, messages, definitions, step, final, maxTokens, ct);
                discarded += read.Discarded ? 1 : 0;
                promptTokens += read.Tokens.InputTokens;
                completionTokens += read.Tokens.OutputTokens;
                var answered = request.Price(read.Model);
                var cost = CostEstimate.Calculate(read.Tokens.InputTokens, read.Tokens.CachedInputTokens, read.Tokens.OutputTokens, answered);
                costUnknown |= cost is null;
                spent += cost ?? request.HardCapUsd;
                price = answered;
                var parsed = read.Parser.Calls;
                if (final || parsed.Count == 0)
                {
                    // A final step that still asks for tools: its calls are ignored, its text delivered (§6.10).
                    return new AgentLoopResult(read.Parser.Text, read.Parser.FinishReason is null or "tool_calls" ? "stop" : read.Parser.FinishReason, step, calls,
                        promptTokens, completionTokens, spent, limitHit, costUnknown, records) { HoldBackDiscarded = discarded, LimitReason = limitReason };
                }

                // A malformed call goes back cleaned (§6.10): the unknown name for none, "{}" for arguments that cannot run; the tool
                // message answers it as invalid all the same.
                messages.Add(ToolStepMessage.Assistant(read.Parser.Text,
                    [.. parsed.Select(c => new ToolCallRequest(c.Id, c.Name.Length == 0 ? UnknownToolName : c.Name, c.Problem is null ? c.Arguments : "{}"))]));
                var results = await CallsAsync(request, tools, parsed, step, keys, records, request.Limits.MaxToolCalls - calls, ct);
                calls += results.Counted;
                messages.AddRange(results.Messages);
                set.StepEnded();
                CapRun(messages, questionIndex);
            }
        }
    }

    private sealed record StepRead(ToolCallStreamParser Parser, GatewayTokens Tokens, string Model, bool Discarded = false);

    private async Task<StepRead> StepAsync(AgentLoopRequest request, List<ToolStepMessage> messages, IReadOnlyList<GatewayTool> tools, int step, bool final,
        int? maxTokens, CancellationToken ct)
    {
        var name = request.StepName ?? StepName(step);
        var call = new ToolStepRequest(request.Model, request.Ceiling, [.. messages], tools, final ? ToolChoice.None : ToolChoice.Auto, name, request.RunId)
        {
            SessionId = request.SessionId,
            MaxTokens = maxTokens,
            Temperature = request.Temperature,
        };
        using var response = await gateway.OpenToolStepAsync(call, ct);
        if (step == 1)
        {
            // §6.1: the first call's checks passed; from here a client may get bytes.
            request.Sink?.Opened();
        }

        var model = GatewayChatClient.AnsweringModel(response) ?? request.Model;
        var parser = new ToolCallStreamParser();
        var recorded = false;
        var sink = request.Sink;
        // §6.7 hold-back: a step's text is held until a call delta (then it stays hidden, kept in the transcript), more than
        // HoldBackChars (then it and the rest are shown), or the step's end without a call; text shown before a late call stays.
        var held = new System.Text.StringBuilder();
        var released = false;
        var called = false;
        try
        {
            await foreach (var item in gateway.ReadToolStepAsync(response, ct))
            {
                called |= item is GatewayStreamEvent.ToolCallDelta;
                // A final step's calls are ignored, so its text after a stray call is still the answer (§6.10).
                if (parser.Add(item) is not { } text || sink is null || (called && !final))
                {
                    continue;
                }

                if (released)
                {
                    sink.Text(text);
                    continue;
                }

                held.Append(text);
                if (held.Length > request.HoldBackChars)
                {
                    sink.Text(held.ToString());
                    held.Clear();
                    released = true;
                }
            }

            var discarded = false;
            if (sink is not null && held.Length > 0)
            {
                // A final step's calls are ignored, so its text is the answer (§6.10).
                if (!called || final)
                {
                    sink.Text(held.ToString());
                }
                else
                {
                    discarded = true;
                }
            }

            var tokens = parser.Usage ?? new GatewayTokens(Characters(messages) / CostEstimate.CharactersPerToken, 0, 0);
            request.Usage?.Invoke(new GatewayCallUsage(name, model, tokens, parser.CostUsd));
            recorded = true;
            return new StepRead(parser, tokens, model, discarded);
        }
        finally
        {
            if (!recorded)
            {
                // Broken off: the prompt estimate as input, no output (chat design §8.3).
                request.Usage?.Invoke(new GatewayCallUsage(name, model, new GatewayTokens(Characters(messages) / CostEstimate.CharactersPerToken, 0, 0), null));
            }
        }
    }

    private sealed record StepCalls(IReadOnlyList<ToolStepMessage> Messages, int Counted);

    /// <summary>
    /// The calls of one step (§6.6, §6.10): beyond the remaining budget the limit text, uncounted; otherwise counted, and a
    /// malformed call, a tool not offered or the third identical call answered without running; the rest run up to
    /// <c>maxParallelCalls</c> at once. Each result is cut to 16,000 characters. Results in the model's call order.
    /// </summary>
    private async Task<StepCalls> CallsAsync(AgentLoopRequest request, Dictionary<string, IAgentTool> tools, IReadOnlyList<ParsedToolCall> parsed,
        int step, List<string> keys, List<AgentCallRecord> records, int remaining, CancellationToken ct)
    {
        var answers = new (string Outcome, Task<AgentToolRun>? Run, string? Text)[parsed.Count];
        var statuses = new string?[parsed.Count];
        var first = records.Count;
        var counted = 0;
        using var gate = new SemaphoreSlim(Math.Max(1, request.Limits.MaxParallelCalls));
        for (var i = 0; i < parsed.Count; i++)
        {
            var call = parsed[i];
            if (counted >= remaining)
            {
                answers[i] = (AgentCallOutcomes.LimitReached, null, AgentToolTexts.LimitReached);
                continue;
            }

            counted++;
            var key = RepeatedToolCalls.Key(call.Name, call.Arguments);
            var repeated = RepeatedToolCalls.IsRepeat(keys, key);
            keys.Add(key);
            if (call.Problem is { } problem)
            {
                answers[i] = (AgentCallOutcomes.InvalidArguments, null, problem switch
                {
                    ToolCallProblem.TooLarge => AgentToolTexts.TooLarge,
                    ToolCallProblem.MissingName => AgentToolTexts.MissingName,
                    _ => AgentToolTexts.InvalidJson,
                });
            }
            else if (!tools.TryGetValue(call.Name, out var tool))
            {
                answers[i] = (AgentCallOutcomes.Denied, null, AgentToolTexts.Denied);
            }
            else if (repeated)
            {
                answers[i] = (AgentCallOutcomes.Repeated, null, AgentToolTexts.Repeated);
            }
            else
            {
                statuses[i] = tool.Status ?? DefaultStatus;
                request.Sink?.Status(statuses[i]!, false);
                answers[i] = (AgentCallOutcomes.Ok, RunAsync(tool, new AgentToolCall(call.Id, first + i, default), call.Arguments, gate, ct), null);
            }
        }

        var messages = new List<ToolStepMessage>(parsed.Count);
        for (var i = 0; i < parsed.Count; i++)
        {
            var (outcome, run, text) = answers[i];
            AgentToolRun? ran = null;
            if (run is not null)
            {
                try
                {
                    ran = await run;
                    outcome = ran.Outcome;
                    text = ran.Text();
                }
                catch (AgentToolArgumentException invalid)
                {
                    (outcome, text) = (AgentCallOutcomes.InvalidArguments, invalid.Message);
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    // The type only: a message may carry what the tool was asked or found.
                    if (logger is not null)
                    {
                        LogToolFailed(logger, parsed[i].Name, ex.GetType().Name, step);
                    }

                    (outcome, text) = (AgentCallOutcomes.Unavailable, AgentToolTexts.Unavailable);
                }
            }

            if (statuses[i] is { } status)
            {
                request.Sink?.Status(status, true);
            }

            text ??= "";
            if (ran is not { Capped: true })
            {
                text = Cut(text, MaxResultChars);
            }

            if (ran is { Links.Count: > 0 })
            {
                request.Sink?.Links(ran.Links);
            }

            records.Add(new AgentCallRecord(step, parsed[i].Id, parsed[i].Name, parsed[i].Arguments, outcome, text)
            {
                Index = first + i,
                ToolServerId = ran?.ToolServerId,
                ToolId = ran?.ToolId,
                DefinitionId = ran?.DefinitionId,
                SkillVersionId = ran?.SkillVersionId,
                DurationMs = ran?.DurationMs,
                ResultBytes = ran?.ResultBytes,
            });
            messages.Add(ToolStepMessage.Tool(parsed[i].Id, text));
        }

        return new StepCalls(messages, counted);
    }

    private static async Task<AgentToolRun> RunAsync(IAgentTool tool, AgentToolCall call, string arguments, SemaphoreSlim gate, CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            using var json = JsonDocument.Parse(arguments);
            return await tool.CallAsync(call with { Arguments = json.RootElement.Clone() }, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>A result cut at a line boundary to <paramref name="max"/> characters with the marker of §4.8.</summary>
    public static string Cut(string text, int max)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.Length <= max)
        {
            return text;
        }

        var room = Math.Max(0, max - AgentToolTexts.Cut.Length - 1);
        if (room > 0 && char.IsHighSurrogate(text[room - 1]))
        {
            room--; // never half a surrogate pair
        }

        var cut = text[..room];
        var line = cut.LastIndexOf('\n');
        return (line > room / 2 ? cut[..line] : cut) + "\n" + AgentToolTexts.Cut;
    }

    /// <summary>
    /// The token budget (§6.9): while the prompt is over <paramref name="budget"/> estimated tokens, the oldest tool result is
    /// replaced by the placeholder, then the oldest history message goes (never the system message with the skills, nor the
    /// question with its sources). Returns the question's index after it.
    /// </summary>
    public static int Fit(List<ToolStepMessage> messages, int questionIndex, int budget)
    {
        while (Tokens(messages) > budget)
        {
            var oldest = messages.FindIndex(m => m.ToolCallId is not null && m.Text != AgentToolTexts.Omitted);
            if (oldest >= 0)
            {
                messages[oldest] = ToolStepMessage.Tool(messages[oldest].ToolCallId!, AgentToolTexts.Omitted);
                continue;
            }

            if (questionIndex > 1)
            {
                messages.RemoveAt(1);
                questionIndex--;
                continue;
            }

            return questionIndex;
        }

        return questionIndex;
    }

    /// <summary>All tool results of the run at most 48,000 characters (§6.9): the oldest are replaced by the placeholder first.</summary>
    private static void CapRun(List<ToolStepMessage> messages, int questionIndex)
    {
        while (messages.Skip(questionIndex + 1).Where(m => m.ToolCallId is not null).Sum(m => m.Text!.Length) > MaxRunResultChars)
        {
            var oldest = messages.FindIndex(m => m.ToolCallId is not null && m.Text != AgentToolTexts.Omitted);
            if (oldest < 0)
            {
                return;
            }

            messages[oldest] = ToolStepMessage.Tool(messages[oldest].ToolCallId!, AgentToolTexts.Omitted);
        }
    }

    private static long Characters(IEnumerable<ToolStepMessage> messages) =>
        messages.Sum(m => (long)(m.Text?.Length ?? 0) + m.ToolCalls.Sum(c => c.Name.Length + c.Arguments.Length));

    private static int Tokens(IEnumerable<ToolStepMessage> messages) =>
        messages.Sum(m => PromptBuilder.Tokens((m.Text ?? "") + string.Concat(m.ToolCalls.Select(c => c.Name + c.Arguments))));

    [LoggerMessage(Level = LogLevel.Warning, Message = "An agent tool failed: {Tool}, {ExceptionType}, step {Step}")]
    private static partial void LogToolFailed(ILogger logger, string tool, string exceptionType, int step);
}
