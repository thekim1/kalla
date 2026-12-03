using System.Diagnostics.Metrics;

namespace Kalla.Answering.Agent;

/// <summary>
/// The agent loop's metrics (tools design §10), low-cardinality only (no tool names on these): <c>rag.agent.runs</c> by outcome,
/// level and client kind; per run <c>rag.agent.steps</c>, <c>rag.agent.tool_calls</c>, <c>rag.agent.duration</c> (ms) and
/// <c>rag.agent.cost_usd</c> by level; <c>rag.agent.holdback_discarded</c> and <c>rag.agent.repeat_calls</c>; and
/// <c>rag.skills.mode</c> per run that has skills.
/// </summary>
internal sealed class AgentMetrics
{
    public const string Answered = "answered";
    public const string Error = "error";
    public const string Cancelled = "cancelled";

    private readonly Counter<long> _runs;
    private readonly Histogram<long> _steps;
    private readonly Histogram<long> _toolCalls;
    private readonly Histogram<double> _duration;
    private readonly Histogram<double> _cost;
    private readonly Counter<long> _discarded;
    private readonly Counter<long> _repeats;
    private readonly Counter<long> _skillMode;

    public AgentMetrics(IMeterFactory meters)
    {
        var meter = meters.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName);
        _runs = meter.CreateCounter<long>("rag.agent.runs", description: "Agent runs by outcome, level and client kind");
        _steps = meter.CreateHistogram<long>("rag.agent.steps", description: "Model calls per agent run");
        _toolCalls = meter.CreateHistogram<long>("rag.agent.tool_calls", description: "Tool calls per agent run (built-ins included)");
        _duration = meter.CreateHistogram<double>("rag.agent.duration", unit: "ms", description: "Agent run time from receipt to the end of its last step");
        _cost = meter.CreateHistogram<double>("rag.agent.cost_usd", unit: "USD", description: "Estimated model cost per agent run");
        _discarded = meter.CreateCounter<long>("rag.agent.holdback_discarded", description: "Steps whose held text was never shown because a tool call followed");
        _repeats = meter.CreateCounter<long>("rag.agent.repeat_calls", description: "Identical tool calls answered without running");
        _skillMode = meter.CreateCounter<long>("rag.skills.mode", description: "Runs with skills by inclusion mode");
    }

    /// <summary>
    /// The <c>rag.agent.runs</c> outcome of a run that ended: <c>error</c> when its final answer has no visible text (the user
    /// gets the fixed sentence, §6.10), else <c>limit_calls</c>, <c>limit_time</c>, <c>limit_cost</c> or <c>answered</c>.
    /// </summary>
    public static string OutcomeOf(AgentLoopResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return AgentAnswerStrategy.NoAnswerText(result.Text, null, null) is not null ? Error
            : result.LimitReason is { } reason ? "limit_" + reason : Answered;
    }

    public void Ran(AgentLoopResult result, string outcome, string level, string clientKind, TimeSpan elapsed)
    {
        var byLevel = new KeyValuePair<string, object?>("level", level);
        _runs.Add(1, new KeyValuePair<string, object?>("outcome", outcome), byLevel, new KeyValuePair<string, object?>("client_kind", clientKind));
        _steps.Record(result.Steps, byLevel);
        _toolCalls.Record(result.ToolCalls, byLevel);
        _duration.Record(elapsed.TotalMilliseconds, byLevel);
        if (!result.CostUnknown)
        {
            // A step of unknown price is charged the hard cap to stop further tool steps (§6.5); that is no estimate of cost.
            _cost.Record((double)result.SpentUsd, byLevel);
        }
        if (result.HoldBackDiscarded > 0)
        {
            _discarded.Add(result.HoldBackDiscarded);
        }

        if (result.Calls.Count(c => c.Outcome == AgentCallOutcomes.Repeated) is > 0 and var repeats)
        {
            _repeats.Add(repeats);
        }
    }

    /// <summary>A run that ended in an error or was cancelled (§6.10).</summary>
    public void Ended(string outcome, string level, string clientKind) =>
        _runs.Add(1, new KeyValuePair<string, object?>("outcome", outcome), new KeyValuePair<string, object?>("level", level),
            new KeyValuePair<string, object?>("client_kind", clientKind));

    /// <summary><c>rag.skills.mode</c>: one per run of an assistant with skills.</summary>
    public void SkillMode(string mode) => _skillMode.Add(1, new KeyValuePair<string, object?>("mode", mode));
}
