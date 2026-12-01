using System.Text.Json;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Entities;

// The skills and tools tables of config (data-model §2.1; tools design §3.3, §4.4, §4.5), P2. The rules the design calls
// application rules (labels increasing, the two approvers differ, write tools refused while they are off, the limits of
// tools design §3.4) are the admin API's; the schema checks only what a row alone can show.

/// <summary>Skill version states (tools design §3.5).</summary>
public static class SkillVersionStates
{
    /// <summary>One per skill, mutable; not a version yet (no label needed).</summary>
    public const string Draft = "draft";

    /// <summary>Immutable; may be served.</summary>
    public const string Published = "published";

    /// <summary>Cannot be served.</summary>
    public const string Retired = "retired";

    public static IReadOnlyList<string> All { get; } = [Draft, Published, Retired];
}

/// <summary>
/// A skill's identity and its <b>served pointer</b> (<c>config."Skills"</c>, data-model §2.1; tools design §3.5): every
/// assistant linking the skill uses the served version, and a rollback moves the pointer. An editable aggregate root.
/// </summary>
public sealed class Skill
{
    /// <summary>The Agent Skills <c>name</c>: ASCII, lowercase, hyphen-separated (tools design §3.1).</summary>
    public const string SlugPattern = "^[a-z0-9]+(-[a-z0-9]+)*$";

    public const int MaxSlug = 64;
    public const int MaxName = 200;

    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>= the Agent Skills <c>name</c> (<see cref="SlugPattern"/>, ≤ <see cref="MaxSlug"/>); unique.</summary>
    public required string Slug { get; set; }

    /// <summary>The display name.</summary>
    public required string Name { get; set; }

    /// <summary>The owning department; null = a platform skill (the platform team's).</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>The owner team for edit scoping (<c>DepartmentSettings.EditOwnerTeamOnly</c>); null for platform skills.</summary>
    public Guid? OwnerTeamId { get; set; }

    /// <summary>≥ every linked tool's server result level and the body's own sensitivity (tools design §3.10).</summary>
    public required string Classification { get; set; }

    /// <summary>The version every linking assistant uses; null until the first serve.</summary>
    public Guid? ServedVersionId { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary>Postgres <c>xmin</c>, the concurrency token of an editable aggregate root (data-model §2.1).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// A version of a skill (<c>config."SkillVersions"</c>, data-model §2.1; tools design §3.3, §3.5): the frontmatter fields,
/// the body, the <c>kalla.json</c> manifest and <c>evals/evals.json</c>. A draft is mutable and carries its own stamps and
/// token, as an assistant's draft; a published version is immutable and has its <c>MAJOR.MINOR.PATCH</c> label, content
/// hash and publish stamps.
/// </summary>
public sealed class SkillVersion
{
    public const int MaxVersion = 50;
    public const int MaxDescription = 1_024;
    public const int MaxLicense = 200;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid SkillId { get; set; }

    /// <summary>The display label <c>MAJOR.MINOR.PATCH</c>; null on a draft, which is not a version yet.</summary>
    public string? VersionLabel { get; set; }

    public int? VersionMajor { get; set; }
    public int? VersionMinor { get; set; }
    public int? VersionPatch { get; set; }

    /// <summary>The Agent Skills <c>description</c> (≤ <see cref="MaxDescription"/> characters).</summary>
    public string Description { get; set; } = "";

    /// <summary>The body of <c>SKILL.md</c> without its frontmatter.</summary>
    public string Instructions { get; set; } = "";

    /// <summary>The Agent Skills <c>license</c>, if any.</summary>
    public string? License { get; set; }

    /// <summary>The Agent Skills <c>metadata</c> (<c>jsonb</c>, string → string).</summary>
    public string Metadata { get; set; } = "{}";

    /// <summary>The platform manifest <c>kalla.json</c> (<c>jsonb</c>, <c>contracts/skill/v1/manifest.schema.json</c>).</summary>
    public string Manifest { get; set; } = "{}";

    /// <summary><c>evals/evals.json</c>, the test questions (<c>jsonb</c>).</summary>
    public string TestQuestions { get; set; } = "{}";

    /// <summary>SHA-256 of the version's content; set when it is published.</summary>
    public byte[]? ContentHash { get; set; }

    public string State { get; set; } = SkillVersionStates.Draft;

    /// <summary>The latest skill-gate run (tools design §3.7, advisory; → <c>content."EvaluationRuns"</c>, no FK).</summary>
    public Guid? GateRunId { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public string? PublishedBy { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Postgres <c>xmin</c>: the draft's own concurrency token.</summary>
    public uint Version { get; set; }
}

/// <summary>
/// A text reference or asset file of a skill version (<c>config."SkillVersionFiles"</c>, tools design §3.3): no blobs,
/// written in the publish transaction with the version and immutable after it.
/// </summary>
public sealed class SkillVersionFile
{
    public const int MaxPath = 200;
    public const int MaxMediaType = 100;

    public Guid SkillVersionId { get; set; }

    /// <summary>Relative, under <c>references/</c> or <c>assets/</c> (tools design §3.4).</summary>
    public required string Path { get; set; }

    public required string MediaType { get; set; }
    public required string Content { get; set; }

    /// <summary>The UTF-8 size of <see cref="Content"/>.</summary>
    public int Bytes { get; set; }

    /// <summary>SHA-256 of the UTF-8 content; the key of <c>read_skill_file</c>'s cache.</summary>
    public required byte[] Sha256 { get; set; }
}

/// <summary>A tool a skill version links (<c>config."SkillVersionLinks"</c>): a skill carries know-how and tools, never collections.</summary>
public sealed class SkillVersionLink
{
    public Guid SkillVersionId { get; set; }
    public Guid ToolId { get; set; }
}

/// <summary>A department a skill is shared with (<c>config."SkillShares"</c>, tools design §3.6).</summary>
public sealed class SkillShare
{
    public Guid SkillId { get; set; }
    public Guid DepartmentId { get; set; }
    public required string SharedBy { get; set; }
    public DateTimeOffset SharedAt { get; set; }
}

/// <summary>
/// A skill an assistant version links (<c>AssistantVersions.Skills</c>, data-model §2.1; tools design §5.1 layer 3): always
/// the skill's served version, less the tools in <see cref="ExcludedToolIds"/>.
/// </summary>
public sealed record SkillLink(Guid SkillId, IReadOnlyList<Guid> ExcludedToolIds)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<Guid> ExcludedToolIds { get; init; } = ExcludedToolIds ?? [];

    /// <summary>The stored form: <c>[{ "skillId": uuid, "excludedToolIds": [uuid] }]</c>.</summary>
    public static string Serialize(IEnumerable<SkillLink> links) => JsonSerializer.Serialize(links, Json);

    public static IReadOnlyList<SkillLink> ParseList(string json) => JsonSerializer.Deserialize<SkillLink[]>(json, Json) ?? [];

    public bool Equals(SkillLink? other) => other is not null && SkillId == other.SkillId && ExcludedToolIds.SequenceEqual(other.ExcludedToolIds);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(SkillId);
        foreach (var id in ExcludedToolIds)
        {
            hash.Add(id);
        }

        return hash.ToHashCode();
    }
}

/// <summary>
/// A tool an assistant version links directly, without a skill (<c>AssistantVersions.Tools</c>, data-model §2.1; tools design
/// §5.1 layer 2, user 2026-11-30): it passes layers 2 and 3, and layer 1 (usable, granted, levels) still applies.
/// </summary>
public sealed record ToolLink(Guid ToolId)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>The stored form: <c>[{ "toolId": uuid }]</c>.</summary>
    public static string Serialize(IEnumerable<ToolLink> links) => JsonSerializer.Serialize(links, Json);

    public static IReadOnlyList<ToolLink> ParseList(string json) => JsonSerializer.Deserialize<ToolLink[]>(json, Json) ?? [];

    public static IReadOnlyList<Guid> Ids(IEnumerable<ToolLink> links) => [.. links.Select(l => l.ToolId)];
}

/// <summary>Where a tool server runs (data-model §2.1); P2 has <c>hosted</c> only.</summary>
public static class ToolServerHostings
{
    public const string Hosted = "hosted";

    public static IReadOnlyList<string> All { get; } = [Hosted];
}

/// <summary>How the hub authenticates to a tool server (tools design §4.6); P2 has <c>client-credentials</c> only.</summary>
public static class ToolServerAuthModes
{
    public const string ClientCredentials = "client-credentials";

    public static IReadOnlyList<string> All { get; } = [ClientCredentials];
}

/// <summary>Tool server states (data-model §2.1).</summary>
public static class ToolServerStates
{
    public const string PendingApproval = "pending-approval";
    public const string Active = "active";
    public const string Disabled = "disabled";

    public static IReadOnlyList<string> All { get; } = [PendingApproval, Active, Disabled];
}

/// <summary>
/// A registered MCP server (<c>config."ToolServers"</c>, data-model §2.1; tools design §4.4, §5.3). Its
/// <see cref="Clearance"/> is the highest level of conversation data it may receive, and the database refuses a clearance
/// the residency cannot hold (<c>CK_ToolServers_Clearance</c>). An editable aggregate root; its tools are child rows.
/// </summary>
public sealed class ToolServer
{
    /// <summary>The model-name prefix (tools design §6.4): lowercase letters, digits and single hyphens.</summary>
    public const string SlugPattern = "^[a-z0-9]+(-[a-z0-9]+)*$";

    public const int MaxName = 200;
    public const int MaxSlug = 20;
    public const int MaxUrl = 500;
    public const int DefaultTimeoutMs = 10_000;
    public const int MaxTimeoutMs = 30_000;
    public const int DefaultMaxResponseBytes = 262_144;
    public const short DefaultMaxConcurrentCalls = 8;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public required string Slug { get; set; }
    public required string Url { get; set; }
    public string Hosting { get; set; } = ToolServerHostings.Hosted;
    public string AuthMode { get; set; } = ToolServerAuthModes.ClientCredentials;

    /// <summary>The mode's settings (<c>jsonb</c>, e.g. <c>scope</c>); never a credential (tools design §4.6).</summary>
    public string AuthSettings { get; set; } = "{}";

    /// <summary>The highest level of conversation data the server may receive.</summary>
    public required string Clearance { get; set; }

    /// <summary>The level of what the server returns.</summary>
    public required string ResultClassification { get; set; }

    /// <summary><c>OnPrem</c>, <c>Eu</c> or <c>External</c> (<see cref="ResidencyCeiling.ToHeader"/>).</summary>
    public required string Residency { get; set; }

    /// <summary>Set at approval; feeds the lethal-trifecta check (tools design §5.4).</summary>
    public bool ContainsThirdPartyText { get; set; } = true;

    public int TimeoutMs { get; set; } = DefaultTimeoutMs;
    public int MaxResponseBytes { get; set; } = DefaultMaxResponseBytes;

    /// <summary>The bulkhead per server.</summary>
    public short MaxConcurrentCalls { get; set; } = DefaultMaxConcurrentCalls;

    public Guid OwnerDepartmentId { get; set; }
    public Guid? OwnerTeamId { get; set; }

    /// <summary>The system owners' subjects (<c>oid</c> values), who give the <c>system-owner</c> approval (tools design §4.5).</summary>
    public string[] SystemOwnerSubjects { get; set; } = [];

    public string? ProtocolVersion { get; set; }

    /// <summary>The server's <c>serverInfo</c> from the last discovery (<c>jsonb</c>).</summary>
    public string? ServerInfo { get; set; }

    /// <summary>The server's instructions at the last discovery; shown to admins only, never to a model.</summary>
    public string? InstructionsSnapshot { get; set; }

    public byte[]? InstructionsHash { get; set; }
    public DateTimeOffset? LastDiscoveredAt { get; set; }
    public string State { get; set; } = ToolServerStates.PendingApproval;

    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary>Postgres <c>xmin</c>, the concurrency token of an editable aggregate root (data-model §2.1).</summary>
    public uint Version { get; set; }
}

/// <summary>Tool risk levels (tools design §5.5).</summary>
public static class ToolRiskLevels
{
    public const string Read = "read";
    public const string Write = "write";

    public static IReadOnlyList<string> All { get; } = [Read, Write];

    /// <summary>
    /// The risk level the pinned annotations allow (tools design §5.5): <c>read</c> only when <c>ReadOnlyHint</c> is true
    /// and <c>DestructiveHint</c> is not true; a missing hint means <c>write</c>. The platform admin's confirmation at
    /// approval comes on top.
    /// </summary>
    public static string FromAnnotations(ToolAnnotationsEntry annotations) =>
        annotations is { ReadOnlyHint: true } && annotations.DestructiveHint != true ? Read : Write;
}

/// <summary>Tool states (data-model §2.1; tools design §4.4).</summary>
public static class ToolStates
{
    public const string Active = "active";
    public const string PendingApproval = "pending-approval";
    public const string DisabledChanged = "disabled-changed";
    public const string Removed = "removed";

    public static IReadOnlyList<string> All { get; } = [Active, PendingApproval, DisabledChanged, Removed];
}

/// <summary>
/// One tool of a server (<c>config."Tools"</c>, data-model §2.1). It is callable only at its pinned definition, once that
/// definition has both approvals (tools design §4.4, §4.5).
/// </summary>
public sealed class Tool
{
    /// <summary>The MCP specification's longest tool name.</summary>
    public const int MaxName = 128;

    public const int MaxTitle = 200;
    public const int DefaultCallsPerMinute = 600;
    public const int DefaultCallsPerMinutePerUser = 30;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ToolServerId { get; set; }
    public required string Name { get; set; }
    public string? Title { get; set; }

    /// <summary><c>read</c> only if the pinned definition says read-only and not destructive, confirmed at approval.</summary>
    public string RiskLevel { get; set; } = ToolRiskLevels.Read;

    public bool IsAllowed { get; set; }
    public bool RunsWithoutConfirmation { get; set; }

    /// <summary>Every department may use it (otherwise <see cref="ToolDepartmentGrant"/> rows).</summary>
    public bool AllDepartments { get; set; }

    public int CallsPerMinute { get; set; } = DefaultCallsPerMinute;
    public int CallsPerMinutePerUser { get; set; } = DefaultCallsPerMinutePerUser;

    /// <summary>The approved definition calls are made at; set when it is approved.</summary>
    public Guid? PinnedDefinitionId { get; set; }

    public string State { get; set; } = ToolStates.PendingApproval;
}

/// <summary>
/// A tool definition (<c>config."ToolDefinitions"</c>, tools design §4.4): captured at discovery or after drift, or
/// pre-registered by the server's owner before a deploy.
/// </summary>
public sealed class ToolDefinition
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ToolId { get; set; }

    /// <summary>SHA-256 of the canonical definition (tools design §4.4).</summary>
    public required byte[] DefinitionHash { get; set; }

    public string? Title { get; set; }
    public string? Description { get; set; }

    /// <summary>The input JSON schema (<c>jsonb</c>).</summary>
    public string InputSchema { get; set; } = "{}";

    public string? OutputSchema { get; set; }

    /// <summary>The MCP annotations (<c>jsonb</c>).</summary>
    public string? Annotations { get; set; }

    /// <summary>The drift observation it was created from (→ <c>audit."ToolDefinitionObservations"</c>, no FK).</summary>
    public long? ObservationId { get; set; }

    /// <summary>The owner's expected definition before a deploy: one approval suffices (tools design §4.5).</summary>
    public bool PreRegistered { get; set; }

    public string? PreRegisteredBy { get; set; }
    public DateTimeOffset CapturedAt { get; set; }
}

/// <summary>The two kinds of approval a definition needs (tools design §4.5).</summary>
public static class ToolApproverKinds
{
    public const string PlatformAdmin = "platform-admin";
    public const string SystemOwner = "system-owner";

    public static IReadOnlyList<string> All { get; } = [PlatformAdmin, SystemOwner];
}

/// <summary>An approval of one definition (<c>config."ToolApprovals"</c>, tools design §4.5); never inherited by a new definition.</summary>
public sealed class ToolApproval
{
    public const int MaxComment = 1_000;

    public Guid ToolDefinitionId { get; set; }
    public required string ApproverKind { get; set; }

    /// <summary>The approver's subject (<c>oid</c>).</summary>
    public required string Approver { get; set; }

    public string? Comment { get; set; }
    public DateTimeOffset ApprovedAt { get; set; }
}

/// <summary>A department allowed to use a tool (<c>config."ToolDepartmentGrants"</c>, tools design §4.5).</summary>
public sealed class ToolDepartmentGrant
{
    public Guid ToolId { get; set; }
    public Guid DepartmentId { get; set; }
    public required string GrantedBy { get; set; }
    public DateTimeOffset GrantedAt { get; set; }
}
