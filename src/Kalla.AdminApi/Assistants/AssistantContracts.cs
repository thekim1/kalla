using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.Json;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// A list row (admin design §5.5.4). <see cref="GeneralKnowledge"/>: the published version's <c>answer.generalKnowledge</c>,
/// null before the first publish; <see cref="Collections"/> and <see cref="Model"/>: the published version's, else the
/// draft's; <see cref="PublishedVersion"/> and <see cref="PublishedAt"/>: null before the first publish;
/// <see cref="Questions7d"/>: the messages of the last 7 Europe/Stockholm days, today included.
/// </summary>
public sealed record AssistantSummary(Guid Id, string Slug, string Name, Guid DepartmentId, string Classification, string State, bool Published, bool HasDraft,
    string? GeneralKnowledge, IReadOnlyList<AssistantCollectionRef> Collections, string? Model, int? PublishedVersion, DateTimeOffset? PublishedAt, int Questions7d)
{
    /// <summary>The hosts of its knowledge bases' websites that aren't open to everyone, for whoever offers it to an app; empty: none.</summary>
    public IReadOnlyList<string> ClosedHosts { get; init; } = [];
}

/// <summary>A knowledge base an assistant's version links.</summary>
public sealed record AssistantCollectionRef(Guid Id, string Name);

public sealed record DraftInfo(int Number, DateTimeOffset UpdatedAt, bool BaseChanged, string Version);

public sealed record AssistantDto(
    Guid Id, string Slug, string Name, string? Description, string? ContactName, string? ContactEmail, Guid DepartmentId, Guid? OwnerTeamId, string Classification,
    string HistoryMode, int RetentionDays, string State, int? PublishedVersion, DraftInfo? Draft, IReadOnlyList<Guid> AudienceClientIds, DateTimeOffset UpdatedAt,
    string? UpdatedBy, string Version, string? GeneralKnowledge, IReadOnlyList<string> Rerankers, int? MaxAnswerTokens = null, Guid? GatewayKeyId = null,
    bool UsesTools = false)
{
    /// <summary>The hosts of the published version's and the draft's knowledge bases whose websites aren't open to everyone; empty: none.</summary>
    public IReadOnlyList<string> ClosedHosts { get; init; } = [];
}

/// <summary>
/// A draft save previewed (<see cref="AssistantDrafts.ProposeDraftAsync"/>): the assistant, the draft as it is (<see cref="From"/>; without
/// a draft the copy of the published version a save starts from), the request, the draft it would leave, every V-rule finding on that
/// draft, and the version a confirmed save expects: <c>draft:</c> and the draft's when there is one, else <c>assistant:</c> and the
/// assistant's (a save without a draft creates one and changes the assistant).
/// </summary>
public sealed record DraftProposal(Assistant Assistant, AssistantVersion From, DraftRequest Request, AssistantVersion Proposed, IReadOnlyList<RuleProblem> Warnings,
    string ExpectedVersion)
{
    public const string DraftPrefix = "draft:";
    public const string AssistantPrefix = "assistant:";
}

public sealed record DraftDto(int Number, string? GatewayModel, string SystemPrompt, JsonElement QuerySteps, JsonElement NotFound, IReadOnlyList<CollectionLink> CollectionLinks,
    IReadOnlyList<SkillLink> Skills, IReadOnlyList<ToolLink> Tools, IReadOnlyList<object> Warnings, DateTimeOffset UpdatedAt, string Version)
{
    public static DraftDto Of(AssistantVersion v, IReadOnlyList<RuleProblem> warnings)
    {
        ArgumentNullException.ThrowIfNull(v);
        using var steps = JsonDocument.Parse(v.QuerySteps);
        using var notFound = JsonDocument.Parse(v.NotFound);
        return new(v.Number, v.GatewayModel, v.SystemPrompt, steps.RootElement.Clone(), notFound.RootElement.Clone(), v.CollectionLinks, v.Skills, v.Tools,
            [.. warnings.Select(w => (object)new { code = w.Code.Code, @params = w.Params, affected = w.Affected })], v.UpdatedAt, v.Version.ToString(CultureInfo.InvariantCulture));
    }
}

public sealed record AssistantAudit(
    Guid Id, string Slug, string Name, string? Description, string? ContactName, string? ContactEmail, Guid DepartmentId, Guid? OwnerTeamId, string Classification,
    string State, Guid? PublishedVersionId, Guid? DraftVersionId, Guid? GatewayKeyId, DateTimeOffset? UnusedKeptUntil)
{
    public static AssistantAudit Of(Assistant a) => new(a.Id, a.Slug, a.Name, a.Description, a.ContactName, a.ContactEmail, a.DepartmentId, a.OwnerTeamId,
        a.Classification, a.State, a.PublishedVersionId, a.DraftVersionId, a.GatewayKeyId, a.UnusedKeptUntil);
}

public sealed record DraftAudit(
    Guid Id, int Number, string State, string? GatewayModel, string SystemPrompt, string QuerySteps, string NotFound, IReadOnlyList<CollectionLink> CollectionLinks,
    IReadOnlyList<SkillLink> Skills, IReadOnlyList<ToolLink> Tools)
{
    public static DraftAudit Of(AssistantVersion v) =>
        new(v.Id, v.Number, v.State, v.GatewayModel, v.SystemPrompt, v.QuerySteps, v.NotFound, v.CollectionLinks, v.Skills, v.Tools);
}

public record AssistantFields : AdminRequest, IValidatableObject
{
    [Required, StringLength(200, MinimumLength = 1)]
    public string Name { get; init; } = "";

    public Guid? OwnerTeamId { get; init; }

    [Required]
    public string Classification { get; init; } = "";

    [StringLength(500)]
    public string? Description { get; init; }

    [StringLength(200)]
    public string? ContactName { get; init; }

    [StringLength(254), EmailAddress]
    public string? ContactEmail { get; init; }

    /// <summary>The assigned gateway key its calls run as (V39; null = the service's credential key).</summary>
    public Guid? GatewayKeyId { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Domain.Classification.IsValid(Classification))
        {
            yield return new ValidationResult($"The level must be one of {string.Join(", ", Domain.Classification.All)}.", [nameof(Classification)]);
        }
    }

    public void ApplyTo(Assistant assistant)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        assistant.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        assistant.ContactName = string.IsNullOrWhiteSpace(ContactName) ? null : ContactName.Trim();
        assistant.ContactEmail = string.IsNullOrWhiteSpace(ContactEmail) ? null : ContactEmail.Trim();
        assistant.GatewayKeyId = GatewayKeyId;
    }
}

public sealed record AssistantCreateRequest : AssistantFields
{
    [Required]
    public Guid DepartmentId { get; init; }

    [StringLength(100), RegularExpression(Slugs.Pattern)]
    public string? Slug { get; init; }

    /// <summary>
    /// The assistant template the first draft starts from (admin design §5 step 9): its instructions, not-found texts and
    /// query steps are copied, and no link is kept. Without one, the draft starts from <c>Settings.Chat.defaultSystemPrompt</c>.
    /// </summary>
    public Guid? TemplateId { get; init; }
}

/// <summary><c>POST /api/assistants/{id}/copy</c> (admin design §4.5): the copy's name, slug, department and owner team.</summary>
public sealed record AssistantCopyRequest : AdminRequest
{
    [Required, StringLength(200, MinimumLength = 1)]
    public string Name { get; init; } = "";

    [StringLength(100), RegularExpression(Slugs.Pattern)]
    public string? Slug { get; init; }

    [Required]
    public Guid DepartmentId { get; init; }

    public Guid? OwnerTeamId { get; init; }
}

/// <summary>
/// The copy and its draft's V-rule warnings for the target department (V11, V12 and the others a draft save returns), shaped as
/// a draft's, and what was left out: <see cref="CopyLeftOut.Links"/> knowledge bases the target
/// department may not link, <see cref="CopyLeftOut.ExpectedDocuments"/> test questions' expected documents in one of them.
/// </summary>
public sealed record AssistantCopyDto(AssistantDto Assistant, IReadOnlyList<object> Warnings, CopyLeftOut LeftOut)
{
    public static AssistantCopyDto Of(AssistantDto assistant, IReadOnlyList<RuleProblem> warnings, CopyLeftOut leftOut) =>
        new(assistant, [.. warnings.Select(w => (object)new { code = w.Code.Code, @params = w.Params, affected = w.Affected })], leftOut);
}

/// <summary>
/// What a copy into another department left out; counts only, no names of another department's objects: knowledge bases,
/// expected documents, and skills the target department may not use and tools not granted to it (V12).
/// </summary>
public sealed record CopyLeftOut(int Links, int ExpectedDocuments, int Skills = 0, int Tools = 0);

public sealed record AssistantUpdateRequest : AssistantFields
{
    [Required]
    public string? Version { get; init; }

    /// <summary>V36 (#445): confirms general knowledge on an assistant whose level changes to <c>public</c>.</summary>
    public bool ConfirmGeneralKnowledge { get; init; }
}

/// <summary>
/// <c>PUT /api/assistants/{id}/limits</c> (admin design §4.5; tools design §6.5): the draft's agent limits and its <c>version</c>.
/// <c>maxParallelCalls</c> absent keeps the default's 4.
/// </summary>
public sealed record AgentLimitsRequest : AdminRequest
{
    [Required]
    public int? MaxToolCalls { get; init; }

    [Required]
    public int? MaxSeconds { get; init; }

    [Required]
    public decimal? MaxCostUsd { get; init; }

    public int? MaxParallelCalls { get; init; }

    [Required]
    public string? Version { get; init; }

    public Kalla.Domain.Tools.AgentLimits Limits => new(MaxToolCalls ?? 0, MaxSeconds ?? 0, MaxCostUsd ?? -1m,
        MaxParallelCalls ?? Kalla.Domain.Tools.AgentLimits.Defaults.MaxParallelCalls);
}

public sealed record DraftRequest : AdminRequest
{
    [StringLength(200)]
    public string? GatewayModel { get; init; }

    [StringLength(20_000)]
    public string SystemPrompt { get; init; } = "";

    /// <summary>Chat design §15.2: condense, retrieval, history, answer.</summary>
    public JsonElement? QuerySteps { get; init; }

    /// <summary>Chat design §10.1: <c>sv</c>, <c>en</c>, <c>links[]{title,url}</c>.</summary>
    public JsonElement? NotFound { get; init; }

    /// <summary>The linked collections with their topics (<c>[{ collectionId, tags[] }]</c>; no tags = the whole collection; V11).</summary>
    [MaxLength(AssistantVersion.MaxCollections)]
    public IReadOnlyList<CollectionLinkRequest> CollectionLinks { get; init; } = [];

    /// <summary>
    /// The linked skills in link order with their excluded tools (<c>[{ skillId, excludedToolIds[] }]</c>, tools design §5.1 layer
    /// 3; V4, V12 as warnings); always each skill's served version. Absent (null): the draft's links stay as they are.
    /// </summary>
    [MaxLength(AssistantVersion.MaxSkills)]
    public IReadOnlyList<SkillLinkRequest>? Skills { get; init; }

    /// <summary>
    /// The tools linked directly, without a skill, in link order (<c>[{ toolId }]</c>, P2; tools design §5.1 layer 2; V12 as
    /// warnings, and more than 20 refused as <c>too_many_tools</c>). Absent (null): the draft's links stay as they are.
    /// </summary>
    public IReadOnlyList<ToolLinkRequest>? Tools { get; init; }

    /// <summary>The draft's <c>version</c>; required once a draft exists (none for the first edit after a publish).</summary>
    public string? Version { get; init; }

    public void ApplyTo(AssistantVersion draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        draft.GatewayModel = string.IsNullOrWhiteSpace(GatewayModel) ? null : GatewayModel.Trim();
        draft.SystemPrompt = SystemPrompt;
        // QuerySteps.agent is written only by PUT /api/assistants/{id}/limits (tools design §6.5): a draft save keeps the draft's.
        draft.QuerySteps = Kalla.Domain.Tools.AgentLimits.KeepMember(QuerySteps is { ValueKind: JsonValueKind.Object } steps ? steps.GetRawText() : "{}", draft.QuerySteps);
        draft.NotFound = NotFound is { ValueKind: JsonValueKind.Object } notFound ? notFound.GetRawText() : "{}";
        // One link per collection (the first wins); topics trimmed and de-duplicated in order. Their format is V11's, a warning here.
        draft.CollectionLinks = [.. CollectionLinks.Where(l => l is not null).DistinctBy(l => l.CollectionId).Select(l => new CollectionLink(l.CollectionId,
            [.. (l.Tags ?? []).Where(t => t is not null).Select(t => t.Trim()).Where(t => t.Length > 0).Distinct(StringComparer.Ordinal)]))];
        // One link per skill (the first wins), its excluded tools de-duplicated in order.
        if (Skills is not null)
        {
            draft.Skills = [.. Skills.Where(l => l is not null).DistinctBy(l => l.SkillId)
                .Select(l => new SkillLink(l.SkillId, [.. (l.ExcludedToolIds ?? []).Distinct()]))];
        }

        // One link per tool (the first wins).
        if (Tools is not null)
        {
            draft.Tools = [.. Tools.Where(l => l is not null).Select(l => l.ToolId).Distinct().Select(t => new ToolLink(t))];
        }
    }
}

/// <summary>One tool a draft links directly (tools design §5.1 layer 2).</summary>
public sealed record ToolLinkRequest : AdminRequest
{
    [Required]
    public Guid ToolId { get; init; }
}

/// <summary>One skill link of a draft: the skill and the tools of its served version the assistant does not use.</summary>
public sealed record SkillLinkRequest : AdminRequest
{
    [Required]
    public Guid SkillId { get; init; }

    [MaxLength(SkillPackage.MaxToolLinks)]
    public IReadOnlyList<Guid>? ExcludedToolIds { get; init; }
}

/// <summary>One collection link of a draft.</summary>
public sealed record CollectionLinkRequest : AdminRequest
{
    [Required]
    public Guid CollectionId { get; init; }

    [MaxLength(100)]
    public IReadOnlyList<string>? Tags { get; init; }
}

public sealed record PublishRequest : AdminRequest
{
    [Required]
    public string? Version { get; init; }

    [Required]
    public string? DraftVersion { get; init; }

    public bool ConfirmBaseChanged { get; init; }

    /// <summary>V36 (#445): confirms general knowledge on a <c>public</c> assistant.</summary>
    public bool ConfirmGeneralKnowledge { get; init; }
}

/// <summary>A restore's body: the assistant's <c>version</c> and the V36 confirmation (#445).</summary>
public sealed record RestoreRequest : AdminRequest
{
    [Required]
    public string? Version { get; init; }

    public bool ConfirmGeneralKnowledge { get; init; }
}

public sealed record AudiencesRequest : AdminRequest
{
    [MaxLength(50)]
    public IReadOnlyList<Guid> ClientIds { get; init; } = [];

    [Required]
    public string? Version { get; init; }
}

/// <summary>A version in the list: number, state, who and when, and the number it was restored from.</summary>
/// <remarks>
/// <see cref="CreatedByName"/> and <see cref="PublishedByName"/> are the person's name from the assistant's latest audit entry
/// by that actor (admin design §5.7: who did it, in words); null when the audit log has none, and the UI shows the actor.
/// </remarks>
public sealed record VersionSummary(
    int Number, string State, DateTimeOffset CreatedAt, string? CreatedBy, string? CreatedByName, DateTimeOffset? PublishedAt, string? PublishedBy,
    string? PublishedByName, int? RestoredFrom)
{
    public static VersionSummary Of(AssistantVersion v, IReadOnlyDictionary<Guid, int> numbers, IReadOnlyDictionary<string, string> names)
    {
        ArgumentNullException.ThrowIfNull(v);
        ArgumentNullException.ThrowIfNull(numbers);
        ArgumentNullException.ThrowIfNull(names);
        return new(v.Number, v.State, v.CreatedAt, v.CreatedBy, NameOf(v.CreatedBy), v.PublishedAt, v.PublishedBy, NameOf(v.PublishedBy),
            v.RestoredFromVersionId is { } from && numbers.TryGetValue(from, out var n) ? n : null);

        string? NameOf(string? actor) => actor is not null && names.TryGetValue(actor, out var name) ? name : null;
    }
}

/// <summary>One version's settings (the draft's fields, admin design §4.5) with its state and history.</summary>
public sealed record VersionDto(
    int Number, string State, string? GatewayModel, string SystemPrompt, JsonElement QuerySteps, JsonElement NotFound, IReadOnlyList<CollectionLink> CollectionLinks,
    IReadOnlyList<SkillLink> Skills, IReadOnlyList<ToolLink> Tools, int? RestoredFrom, DateTimeOffset CreatedAt, string? CreatedBy, DateTimeOffset? PublishedAt,
    string? PublishedBy)
{
    public static VersionDto Of(AssistantVersion v, int? restoredFrom)
    {
        ArgumentNullException.ThrowIfNull(v);
        using var steps = JsonDocument.Parse(v.QuerySteps);
        using var notFound = JsonDocument.Parse(v.NotFound);
        return new(v.Number, v.State, v.GatewayModel, v.SystemPrompt, steps.RootElement.Clone(), notFound.RootElement.Clone(), v.CollectionLinks, v.Skills, v.Tools, restoredFrom, v.CreatedAt,
            v.CreatedBy, v.PublishedAt, v.PublishedBy);
    }
}

public sealed record RetentionRequest : AdminRequest
{
    [Required, StringLength(20)]
    public string HistoryMode { get; init; } = HistoryModes.None;

    [Range(1, 3650)]
    public int RetentionDays { get; init; } = 90;

    [Required]
    public string? Version { get; init; }
}
