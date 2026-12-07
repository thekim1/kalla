using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Tools.Connections;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.ToolServers;

public sealed record ObservationQuery
{
    public Guid? ServerId { get; init; }

    public Guid? ToolId { get; init; }

    public long? After { get; init; }

    public int? Limit { get; init; }
}

public sealed record ToolQuery
{
    public Guid? ServerId { get; init; }
}

/// <summary>Register or update a tool server (tools design §4.4 registration row; V22).</summary>
public sealed record ToolServerRequest : AdminRequest, IValidatableObject
{
    /// <summary>The most system owners a server lists.</summary>
    public const int MaxSystemOwners = 20;

    [Required, StringLength(ToolServer.MaxName, MinimumLength = 1)]
    public string Name { get; init; } = "";

    /// <summary>The model-name prefix (tools design §6.4).</summary>
    [Required, StringLength(ToolServer.MaxSlug, MinimumLength = 1), RegularExpression(ToolServer.SlugPattern)]
    public string Slug { get; init; } = "";

    [Required, StringLength(ToolServer.MaxUrl, MinimumLength = 1)]
    public string Url { get; init; } = "";

    /// <summary><c>AuthSettings.scope</c> for <c>client-credentials</c> (tools design §4.6).</summary>
    [StringLength(500)]
    public string? Scope { get; init; }

    [Required]
    public string Clearance { get; init; } = "";

    [Required]
    public string ResultClassification { get; init; } = "";

    [Required]
    public string Residency { get; init; } = "";

    /// <summary>Defaults to true (tools design §5.4); a platform admin sets it false for municipal data.</summary>
    public bool ContainsThirdPartyText { get; init; } = true;

    public Guid OwnerDepartmentId { get; init; }

    public Guid? OwnerTeamId { get; init; }

    [MaxLength(MaxSystemOwners)]
    public IReadOnlyList<string> SystemOwnerSubjects { get; init; } = [];

    [Range(1, ToolServer.MaxTimeoutMs)]
    public int? TimeoutMs { get; init; }

    [Range(1_024, 10_485_760)]
    public int? MaxResponseBytes { get; init; }

    [Range(1, 64)]
    public short? MaxConcurrentCalls { get; init; }

    /// <summary>Update only: <c>active</c> or <c>disabled</c>.</summary>
    public string? State { get; init; }

    /// <summary>Update only: the server's token.</summary>
    public string? Version { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!Domain.Classification.IsValid(Clearance))
        {
            yield return new ValidationResult("The clearance must be public, internal or sensitive.", [nameof(Clearance)]);
        }

        if (!Domain.Classification.IsValid(ResultClassification))
        {
            yield return new ValidationResult("The result level must be public, internal or sensitive.", [nameof(ResultClassification)]);
        }

        if (OwnerDepartmentId == Guid.Empty)
        {
            yield return new ValidationResult("The owner department is required.", [nameof(OwnerDepartmentId)]);
        }

        if (SystemOwnerSubjects.Any(s => string.IsNullOrWhiteSpace(s) || s.Length > 200))
        {
            yield return new ValidationResult("Each system owner is a subject (oid) of at most 200 characters.", [nameof(SystemOwnerSubjects)]);
        }
    }
}

/// <summary>A golden <c>tools/list</c>: the result object or its <c>tools</c> array.</summary>
public sealed record PreRegistrationRequest : AdminRequest
{
    public JsonElement Tools { get; init; }
}

public sealed record ToolApprovalRequest : AdminRequest
{
    /// <summary><c>platform-admin</c> or <c>system-owner</c>.</summary>
    [Required]
    public string ApproverKind { get; init; } = "";

    [StringLength(ToolApproval.MaxComment)]
    public string? Comment { get; init; }

    /// <summary>The platform admin confirms the tool is read-only (tools design §5.5); required for <c>platform-admin</c>.</summary>
    public bool ReadOnlyConfirmed { get; init; }
}

public sealed record ToolUpdateRequest : AdminRequest
{
    public bool IsAllowed { get; init; }

    public bool AllDepartments { get; init; }

    [Range(1, 100_000)]
    public int? CallsPerMinute { get; init; }

    [Range(1, 10_000)]
    public int? CallsPerMinutePerUser { get; init; }
}

/// <summary>A server in the list; <see cref="Url"/> only for platform admins and its system owners, the counts of the tools the caller reads.</summary>
public sealed record ToolServerSummary(Guid Id, string Name, string Slug, string? Url, string State, string Clearance, string ResultClassification, string Residency,
    bool ContainsThirdPartyText, Guid OwnerDepartmentId, int Tools, int NotActive, DateTimeOffset? LastDiscoveredAt, DateTimeOffset UpdatedAt);

/// <summary>
/// A tool server; <see cref="Url"/>, <see cref="Scope"/>, <see cref="OwnerTeamId"/>, <see cref="SystemOwnerSubjects"/>, <see cref="ServerInfo"/>,
/// <see cref="UpdatedBy"/>, the tools' pending definitions and <see cref="Instructions"/> (never sent to a model) only for platform admins and its
/// system owners, who also read every tool; anyone else reads the tools granted to its departments (#1295).
/// </summary>
public sealed record ToolServerDto(Guid Id, string Name, string Slug, string? Url, string Hosting, string AuthMode, string? Scope, string Clearance,
    string ResultClassification, string Residency, bool ContainsThirdPartyText, int TimeoutMs, int MaxResponseBytes, short MaxConcurrentCalls,
    Guid OwnerDepartmentId, Guid? OwnerTeamId, IReadOnlyList<string> SystemOwnerSubjects, string? ProtocolVersion, JsonElement? ServerInfo, string? Instructions,
    DateTimeOffset? LastDiscoveredAt, string State, bool IsSystemOwner, IReadOnlyList<ToolDto> Tools, DateTimeOffset UpdatedAt, string? UpdatedBy, string Version)
{
    /// <summary>The system owners' names by subject, from the audit entries of the server and its tools (#1325); an owner with none is left out.</summary>
    public IReadOnlyDictionary<string, string> SystemOwnerNames { get; init; } = new Dictionary<string, string>();

    public string? UpdatedByName { get; init; }
}

/// <summary>
/// A tool; <see cref="PendingDefinitionIds"/> are its definitions that wait for approval (new, drifted or pre-registered, not
/// superseded and not yet approved; as Home counts them).
/// </summary>
public sealed record ToolDto(Guid Id, Guid ServerId, string ServerSlug, string Name, string? Title, string State, string RiskLevel, bool IsAllowed,
    bool AllDepartments, int CallsPerMinute, int CallsPerMinutePerUser, Guid? PinnedDefinitionId)
{
    public IReadOnlyList<Guid> PendingDefinitionIds { get; init; } = [];

    public static ToolDto Of(Tool t, ToolServer s)
    {
        ArgumentNullException.ThrowIfNull(t);
        ArgumentNullException.ThrowIfNull(s);
        return new(t.Id, s.Id, s.Slug, t.Name, t.Title, t.State, t.RiskLevel, t.IsAllowed, t.AllDepartments, t.CallsPerMinute, t.CallsPerMinutePerUser,
            t.PinnedDefinitionId);
    }
}

public sealed record ToolServerTestTool(string Name, bool Registered, string? State, bool MatchesPinned);

/// <summary>A connection test: <see cref="Error"/> is a short reason (<see cref="ToolServerProbe.ReasonOf"/>), never the server's text.</summary>
public sealed record ToolServerTestDto(bool Ok, string? Error, string? ProtocolVersion, JsonElement? ServerInfo, IReadOnlyList<ToolServerTestTool> Tools,
    bool InstructionsChanged);

public sealed record ToolApprovalDto(string ApproverKind, string Approver, string? Comment, DateTimeOffset ApprovedAt)
{
    public string? ApproverName { get; init; }
}

public sealed record PinnedDefinitionDto(Guid Id, string? Title, string? Description, JsonElement InputSchema, JsonElement? Annotations);

public sealed record ToolDefinitionDto(Guid Id, Guid ToolId, string ToolName, Guid ServerId, string ServerSlug, string ToolState, string? Title, string? Description,
    JsonElement InputSchema, JsonElement? OutputSchema, JsonElement? Annotations, string Hash, string RiskLevel, bool PreRegistered, string? PreRegisteredBy,
    DateTimeOffset CapturedAt, long? ObservationId, bool Pinned, bool Approved, IReadOnlyList<ToolApprovalDto> Approvals,
    IReadOnlyList<ToolDefinitionWarning> Warnings, PinnedDefinitionDto? PinnedDefinition)
{
    public string? PreRegisteredByName { get; init; }
}

public sealed record ToolWithdrawalDto(ToolDefinitionDto Definition, IReadOnlyList<BrokenAssistantDto> Affected);

public sealed record PreRegistrationDto(Guid DefinitionId, Guid ToolId, string ToolName, string? PreRegisteredBy, DateTimeOffset CapturedAt, DateTimeOffset? ApprovedAt)
{
    public string? PreRegisteredByName { get; init; }
}

/// <summary>A department grant; <see cref="GrantedBy"/> only for platform admins and the server's system owners.</summary>
public sealed record ToolGrantDto(Guid DepartmentId, string DepartmentName, string? GrantedBy, DateTimeOffset GrantedAt)
{
    public string? GrantedByName { get; init; }
}

public sealed record ToolGrantsDto(Guid ToolId, bool AllDepartments, IReadOnlyList<ToolGrantDto> Grants);

public sealed record ToolObservationDto(long Id, Guid ToolServerId, Guid? ToolId, string? ToolName, string Kind, byte[]? ObservedHash, string? Definition,
    DateTimeOffset ObservedAt);

public sealed record ToolServerAudit(Guid Id, string Name, string Slug, string Url, string AuthSettings, string Clearance, string ResultClassification,
    string Residency, bool ContainsThirdPartyText, int TimeoutMs, int MaxResponseBytes, short MaxConcurrentCalls, Guid OwnerDepartmentId, Guid? OwnerTeamId,
    IReadOnlyList<string> SystemOwnerSubjects, string State)
{
    public static ToolServerAudit Of(ToolServer s)
    {
        ArgumentNullException.ThrowIfNull(s);
        return new(s.Id, s.Name, s.Slug, s.Url, s.AuthSettings, s.Clearance, s.ResultClassification, s.Residency, s.ContainsThirdPartyText, s.TimeoutMs,
            s.MaxResponseBytes, s.MaxConcurrentCalls, s.OwnerDepartmentId, s.OwnerTeamId, [.. s.SystemOwnerSubjects], s.State);
    }
}

public sealed record ToolAudit(Guid Id, string Name, string State, string RiskLevel, bool IsAllowed, bool AllDepartments, int CallsPerMinute,
    int CallsPerMinutePerUser, Guid? PinnedDefinitionId)
{
    public static ToolAudit Of(Tool t)
    {
        ArgumentNullException.ThrowIfNull(t);
        return new(t.Id, t.Name, t.State, t.RiskLevel, t.IsAllowed, t.AllDepartments, t.CallsPerMinute, t.CallsPerMinutePerUser, t.PinnedDefinitionId);
    }
}
