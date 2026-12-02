using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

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

    /// <summary>A value below its floor: the admin API's <c>invalid_value</c>.</summary>
    public const string Invalid = "invalid_value";

    /// <summary>V14: a value above <c>Settings.Tools.AgentHardCaps</c>.</summary>
    public const string AboveCap = "limit_above_cap";

    /// <summary>V14: a value above <c>Settings.Tools.AgentDefaults</c>, set by someone who is not a platform admin.</summary>
    public const string AboveDefault = "limit_above_default";

    /// <summary>The member of <c>QuerySteps</c> that holds the limits (tools design §6.5).</summary>
    public const string QueryStepsMember = "agent";

    /// <summary>Every value at least its floor (one call, one second, $0, one parallel call).</summary>
    public bool IsPositive => MaxToolCalls >= 1 && MaxSeconds >= 1 && MaxCostUsd >= 0 && MaxParallelCalls >= 1;

    /// <summary>Whether every value is at most <paramref name="other"/>'s.</summary>
    public bool Within(AgentLimits other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return MaxToolCalls <= other.MaxToolCalls && MaxSeconds <= other.MaxSeconds && MaxCostUsd <= other.MaxCostUsd && MaxParallelCalls <= other.MaxParallelCalls;
    }

    /// <summary>The first value above <paramref name="other"/>'s by its <c>QuerySteps.agent</c> name, or null when every value is within.</summary>
    public string? FirstAbove(AgentLimits other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return MaxToolCalls > other.MaxToolCalls ? "maxToolCalls"
            : MaxSeconds > other.MaxSeconds ? "maxSeconds"
            : MaxCostUsd > other.MaxCostUsd ? "maxCostUsd"
            : MaxParallelCalls > other.MaxParallelCalls ? "maxParallelCalls"
            : null;
    }

    /// <summary>
    /// Why an assistant's limits cannot be saved, or null (tools design §6.5): an assistant may lower the defaults; raising
    /// above them is a platform-admin action, up to the hard caps. Error codes (admin design V14): <see cref="Invalid"/>,
    /// <see cref="AboveCap"/>, <see cref="AboveDefault"/>.
    /// </summary>
    public static string? Check(AgentLimits limits, AgentLimits defaults, AgentLimits hardCaps, bool platformAdmin)
    {
        ArgumentNullException.ThrowIfNull(limits);
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(hardCaps);
        if (!limits.IsPositive)
        {
            return Invalid;
        }

        if (!limits.Within(hardCaps))
        {
            return AboveCap;
        }

        return limits.Within(defaults) || platformAdmin ? null : AboveDefault;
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

    /// <summary>
    /// The limits stored in a version's <c>QuerySteps.agent</c> (<c>{ maxToolCalls, maxSeconds, maxCostUsd, maxParallelCalls }</c>),
    /// or null when the member is absent or not an object: then the defaults apply. A value that is missing or not a number of
    /// the right kind takes the default's (the admin API writes all four, <c>PUT /api/assistants/{id}/limits</c>).
    /// </summary>
    public static AgentLimits? FromQuerySteps(string? querySteps, AgentLimits? defaults = null)
    {
        defaults ??= Defaults;
        JsonObject? agent;
        try
        {
            agent = string.IsNullOrWhiteSpace(querySteps) ? null : (JsonNode.Parse(querySteps) as JsonObject)?[QueryStepsMember] as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }

        if (agent is null)
        {
            return null;
        }

        return new AgentLimits(Int(agent["maxToolCalls"]) ?? defaults.MaxToolCalls, Int(agent["maxSeconds"]) ?? defaults.MaxSeconds,
            agent["maxCostUsd"] is JsonValue c && c.GetValueKind() == JsonValueKind.Number && c.TryGetValue<decimal>(out var cost) ? cost : defaults.MaxCostUsd,
            Int(agent["maxParallelCalls"]) ?? defaults.MaxParallelCalls);

        static int? Int(JsonNode? node) =>
            node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && decimal.TryParse(v.ToJsonString(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) &&
            d is >= int.MinValue and <= int.MaxValue ? (int)d : null;
    }

    /// <summary><paramref name="querySteps"/> with its <c>agent</c> member set to these limits (other members kept as they are).</summary>
    public string WriteTo(string? querySteps)
    {
        JsonObject steps;
        try
        {
            steps = (string.IsNullOrWhiteSpace(querySteps) ? null : JsonNode.Parse(querySteps) as JsonObject) ?? [];
        }
        catch (JsonException)
        {
            steps = [];
        }

        steps[QueryStepsMember] = new JsonObject
        {
            ["maxToolCalls"] = MaxToolCalls, ["maxSeconds"] = MaxSeconds, ["maxCostUsd"] = MaxCostUsd, ["maxParallelCalls"] = MaxParallelCalls,
        };
        return steps.ToJsonString();
    }

    /// <summary>
    /// <paramref name="querySteps"/> with the <c>agent</c> member of <paramref name="keepFrom"/> (or none), so a draft save that
    /// sends its query steps never writes the limits: only <c>PUT /api/assistants/{id}/limits</c> does (admin design §4.5).
    /// </summary>
    public static string KeepMember(string querySteps, string? keepFrom)
    {
        ArgumentNullException.ThrowIfNull(querySteps);
        JsonObject steps;
        JsonNode? kept = null;
        try
        {
            steps = JsonNode.Parse(querySteps) as JsonObject ?? [];
            kept = string.IsNullOrWhiteSpace(keepFrom) ? null : (JsonNode.Parse(keepFrom) as JsonObject)?[QueryStepsMember]?.DeepClone();
        }
        catch (JsonException)
        {
            return querySteps;
        }

        if (!steps.ContainsKey(QueryStepsMember) && kept is null)
        {
            return querySteps;
        }

        steps.Remove(QueryStepsMember);
        if (kept is not null)
        {
            steps[QueryStepsMember] = kept;
        }

        return steps.ToJsonString();
    }
}
