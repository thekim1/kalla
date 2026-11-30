namespace Kalla.Domain.Tools;

/// <summary>
/// An agent run's limits (tools design §6.5; <c>QuerySteps.agent</c>): tool calls per user message (built-ins included, the
/// prefetch excluded), seconds until the final answer starts streaming, estimated model cost in USD, and parallel calls.
/// </summary>
public sealed record AgentLimits(int MaxToolCalls, int MaxSeconds, decimal MaxCostUsd, int MaxParallelCalls)
{
    /// <summary><c>Settings.Tools.AgentDefaults</c>' code default: 8 calls, 60 s, $0.05, 4 in parallel.</summary>
    public static AgentLimits Defaults { get; } = new(8, 60, 0.05m, 4);

    /// <summary>
    /// <c>Settings.Tools.AgentHardCaps</c>' code default: 20 calls, 120 s, $0.25. The design names no cap for parallel calls,
    /// so it stays the default's 4.
    /// </summary>
    public static AgentLimits HardCaps { get; } = new(20, 120, 0.25m, 4);

    /// <summary>The system note of the final step (tools design §6.5).</summary>
    public const string FinalStepNote = "Gränsen för verktygsanrop är nådd. Svara med det underlag du har.";

    /// <summary><c>Agent:StepTimeEstimate</c>'s default (tools design §6.5).</summary>
    public static TimeSpan DefaultStepTimeEstimate { get; } = TimeSpan.FromSeconds(8);

    /// <summary>Every value at least its floor (one call, one second, $0, one parallel call).</summary>
    public bool IsPositive => MaxToolCalls >= 1 && MaxSeconds >= 1 && MaxCostUsd >= 0 && MaxParallelCalls >= 1;

    /// <summary>Whether every value is at most <paramref name="other"/>'s.</summary>
    public bool Within(AgentLimits other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return MaxToolCalls <= other.MaxToolCalls && MaxSeconds <= other.MaxSeconds && MaxCostUsd <= other.MaxCostUsd && MaxParallelCalls <= other.MaxParallelCalls;
    }

    /// <summary>
    /// Why an assistant's limits cannot be saved, or null (tools design §6.5): an assistant may lower the defaults; raising
    /// above them is a platform-admin action, up to the hard caps. Error codes: <c>agent_limits_invalid</c>,
    /// <c>agent_limits_above_cap</c>, <c>agent_limits_platform_admin</c>.
    /// </summary>
    public static string? Check(AgentLimits limits, AgentLimits defaults, AgentLimits hardCaps, bool platformAdmin)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(hardCaps);
        if (!limits.IsPositive)
        {
            return "agent_limits_invalid";
        }

        if (!limits.Within(hardCaps))
        {
            return "agent_limits_above_cap";
        }

        return limits.Within(defaults) || platformAdmin ? null : "agent_limits_platform_admin";
    }

    /// <summary>
    /// The limits a run uses: the stored ones (null: the defaults), each value capped at the hard cap, so a lowered cap
    /// takes effect on versions saved before it.
    /// </summary>
    public static AgentLimits Effective(AgentLimits? stored, AgentLimits defaults, AgentLimits hardCaps)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(hardCaps);
        var l = stored ?? defaults;
        return new AgentLimits(Math.Min(l.MaxToolCalls, hardCaps.MaxToolCalls), Math.Min(l.MaxSeconds, hardCaps.MaxSeconds),
            Math.Min(l.MaxCostUsd, hardCaps.MaxCostUsd), Math.Min(l.MaxParallelCalls, hardCaps.MaxParallelCalls));
    }

    /// <summary>
    /// Whether another tool step is allowed (tools design §6.5): calls &lt; max ∧ elapsed + step estimate ≤ max seconds ∧
    /// spent + next + reserve ≤ max cost. An unknown price (<paramref name="next"/> or <paramref name="reserve"/> null) is
    /// costed at <paramref name="hardCapUsd"/>, so no further tool step is allowed (fail closed). When false the loop takes
    /// its final step, which is always allowed once.
    /// </summary>
    public bool AllowsToolStep(int calls, TimeSpan elapsed, TimeSpan stepTimeEstimate, decimal spentUsd, decimal? next, decimal? reserve, decimal hardCapUsd) =>
        calls < MaxToolCalls && elapsed + stepTimeEstimate <= TimeSpan.FromSeconds(MaxSeconds) &&
        spentUsd + (next ?? hardCapUsd) + (reserve ?? hardCapUsd) <= MaxCostUsd;
}
