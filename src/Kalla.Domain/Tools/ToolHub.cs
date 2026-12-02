using System.Text.Json;
using Kalla.Domain.Access;

namespace Kalla.Domain.Tools;

/// <summary>
/// The only way a process reaches a tool server (tools design §2.3). The in-process hub re-runs
/// <see cref="ToolPolicy.Authorize"/> against the run's own state and snapshot before every call, then validates,
/// limits, calls, normalises and audits (§4.7). Every call returns an outcome; none throws for a tool's failure.
/// </summary>
public interface IToolHub
{
    Task<ToolCallOutcome> CallAsync(ToolCallRequest request, CancellationToken cancellationToken);
}

/// <summary>
/// One tool call of a run (tools design §2.3): the model's call id (≤ 64 characters), the tool and the pinned definition
/// the model saw (the hub refuses another, §4.4), and the arguments, validated against that definition's input schema
/// before anything is sent (§4.7).
/// </summary>
public sealed record ToolCallRequest(string CallId, Guid ToolId, Guid DefinitionId, JsonElement Arguments, ToolCallContext Context);

/// <summary>
/// The run a call belongs to (tools design §2.3): the policy state and snapshot the model's tools list was built from, so
/// the hub repeats <see cref="ToolPolicy.Authorize"/> over the same state (§5.2); the skill version that brought the tool
/// (audit); the conversation, the run (message id, joins the gateway's usage by <c>x-fors-run-id</c>), the call's index
/// within the run, and the run's deadline (§4.7 step 4).
/// </summary>
public sealed record ToolCallContext(
    RunPolicyState Run, PolicySnapshot Config, Guid? SkillVersionId, Guid? ConversationId, Guid RunId, int CallIndex, DateTimeOffset Deadline)
{
    public Guid AssistantId => Run.Assistant.Id;

    public Guid ClientId => Run.Who.Client.Id;

    public SubjectKind SubjectKind => Run.Who.Kind;

    public string SubjectId => Run.Who.SubjectId;

    public Guid DepartmentId => Run.DepartmentId;

    /// <summary>The run's effective level, fixed at its start (§5.3).</summary>
    public string EffectiveLevel => Run.EffectiveLevel;
}

/// <summary>
/// What a call came to (tools design §2.3, §4.11): the outcome (<see cref="Entities.ToolCallOutcomes"/>), the text the
/// model sees (normalised, labelled and capped for a result, a fixed Swedish text otherwise), the capped structured
/// content, whether anything was cut, the response's size, the duration, the server's result level and an error code for
/// logs and the audit (never server text).
/// </summary>
/// <remarks>
/// <see cref="Structured"/> is the server's own JSON (<c>structuredContent</c>), capped at 32 KB but neither normalised nor
/// neutralised: untrusted, for code that reads fields from it, <b>never</b> to be put in a model's context. The model gets
/// <see cref="ModelText"/> only.
/// </remarks>
public sealed record ToolCallOutcome(
    string Outcome, string ModelText, JsonElement? Structured, bool Truncated, int ResultBytes, int DurationMs, string? ResultLevel, string? ErrorCode);
