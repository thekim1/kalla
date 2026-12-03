using System.Text.Json;
using Kalla.Domain.Entities;

namespace Kalla.Domain.Tools;

/// <summary><c>Clients.ToolPolicy</c> (tools design §5.1 layer 4): P2 values <c>none</c> and <c>read</c>; P3 adds <c>confirm</c>.</summary>
public static class ClientToolPolicies
{
    public const string None = "none";
    public const string Read = "read";

    public static IReadOnlyList<string> All { get; } = [None, Read];

    /// <summary>
    /// The value a new client of <paramref name="clientKind"/> starts with (tools design §5.1): <c>open-webui</c>,
    /// <c>own-client</c>, <c>teams</c> and <c>widget</c> <c>read</c>; every other kind <c>none</c>, raised by a platform admin.
    /// </summary>
    public static string DefaultFor(string clientKind) => clientKind switch
    {
        Entities.ClientKinds.OpenWebUi or Entities.ClientKinds.OwnClient or Entities.ClientKinds.Teams or Entities.ClientKinds.Widget => Read,
        _ => None,
    };
}

/// <summary>The MCP tool annotations of a pinned definition (tools design §4.4); null = the hint is absent.</summary>
public sealed record ToolAnnotationsEntry(bool? ReadOnlyHint = null, bool? DestructiveHint = null, bool? IdempotentHint = null, bool? OpenWorldHint = null)
{
    public static ToolAnnotationsEntry None { get; } = new();
}

/// <summary>One approval of a definition (<c>ToolApprovals</c>): its kind and the approver's <c>sub</c>.</summary>
public sealed record ToolApprovalEntry(string ApproverKind, string Approver);

/// <summary>
/// A registered MCP server (<c>ToolServers</c>, data-model §2.1) as the policy and the hub need it: slug (the model-name
/// prefix), state, clearance, result level, residency and <c>ContainsThirdPartyText</c> (tools design §5.3, §5.4); the
/// URL, hosting, auth mode and the scope from <c>AuthSettings</c> (§4.2, §4.6), the call limits (§4.7) and the hash of the
/// instructions at the last discovery (§4.4).
/// </summary>
public sealed record ToolServerEntry(
    Guid Id, string Slug, string Name, string State, string Clearance, string ResultClassification, Residency Residency, bool ContainsThirdPartyText = true)
{
    public string Url { get; init; } = "";
    public string Hosting { get; init; } = ToolServerHostings.Hosted;
    public string AuthMode { get; init; } = ToolServerAuthModes.ClientCredentials;

    /// <summary><c>AuthSettings.scope</c>: the scope the token is asked for (Keycloak: the client scope <c>kalla-mcp-&lt;name&gt;</c>).</summary>
    public string? AuthScope { get; init; }

    public int TimeoutMs { get; init; } = ToolServer.DefaultTimeoutMs;
    public int MaxResponseBytes { get; init; } = ToolServer.DefaultMaxResponseBytes;
    public int MaxConcurrentCalls { get; init; } = ToolServer.DefaultMaxConcurrentCalls;

    /// <summary>SHA-256 of the instructions at the last discovery; null before one.</summary>
    public byte[]? InstructionsHash { get; init; }
}

/// <summary>
/// A tool (<c>Tools</c>): its server, MCP name, approved title, state, risk level, <c>IsAllowed</c>, the department grants
/// (<c>ToolDepartmentGrants</c>, or <see cref="AllDepartments"/>), the pinned definition, and its two rate limits
/// (tools design §4.9).
/// </summary>
public sealed record ToolEntry(
    Guid Id, Guid ServerId, string Name, string Title, string State, string RiskLevel, bool IsAllowed, bool AllDepartments,
    IReadOnlySet<Guid> GrantedDepartments, Guid? PinnedDefinitionId)
{
    /// <summary><c>Tools.CallsPerMinute</c>: calls of this tool a minute over every user (protects the wrapped system).</summary>
    public int CallsPerMinute { get; init; } = Tool.DefaultCallsPerMinute;

    /// <summary><c>Tools.CallsPerMinutePerUser</c>: calls of this tool a minute by one subject.</summary>
    public int CallsPerMinutePerUser { get; init; } = Tool.DefaultCallsPerMinutePerUser;
}

/// <summary>
/// A definition (<c>ToolDefinitions</c>): what the model sees of a tool (description and input schema, tools design §6.4),
/// its annotations, whether its owner pre-registered it, and its approvals.
/// </summary>
public sealed record ToolDefinitionEntry(
    Guid Id, Guid ToolId, string Description, JsonElement InputSchema, ToolAnnotationsEntry Annotations, bool PreRegistered,
    IReadOnlyList<ToolApprovalEntry> Approvals)
{
    /// <summary><c>DefinitionHash</c> (tools design §4.4); empty when unknown, which matches nothing.</summary>
    public byte[] Hash { get; init; } = [];

    /// <summary>
    /// Approved by the rule of tools design §4.5: a pre-registered definition needs a <c>platform-admin</c> approval; any
    /// other needs both kinds, by two different people.
    /// </summary>
    public bool IsApproved
    {
        get
        {
            var admin = Approvals.FirstOrDefault(a => a.ApproverKind == ToolApproverKinds.PlatformAdmin);
            if (admin is null || string.IsNullOrEmpty(admin.Approver))
            {
                return false;
            }

            if (PreRegistered)
            {
                return true;
            }

            var owner = Approvals.FirstOrDefault(a => a.ApproverKind == ToolApproverKinds.SystemOwner);
            return owner is not null && !string.IsNullOrEmpty(owner.Approver) && !string.Equals(owner.Approver, admin.Approver, StringComparison.Ordinal);
        }
    }
}

/// <summary>A skill (<c>Skills</c>): slug, level and the served version (null: none served).</summary>
public sealed record SkillEntry(Guid Id, string Slug, string Classification, Guid? ServedVersionId);

/// <summary>
/// A skill version (<c>SkillVersions</c>): its linked tools (<c>SkillVersionLinks</c>), whether it has files, its label and
/// its body (the <c>SKILL.md</c> text after the frontmatter, tools design §3.1), which the RAG path and a static agent include
/// as <c>&lt;skill_content&gt;</c> (§3.9).
/// </summary>
public sealed record SkillVersionEntry(Guid Id, Guid SkillId, IReadOnlyList<Guid> ToolIds, bool HasFiles = false, string? Label = null, string Instructions = "")
{
    /// <summary>The version's <c>description</c>, the progressive catalogue's line (tools design §3.8, §6.2).</summary>
    public string Description { get; init; } = "";

    /// <summary>The version's files by path, in path order (<c>SkillVersionFiles</c>; the contents are read on demand, §3.3).</summary>
    public IReadOnlyList<SkillFileEntry> Files { get; init; } = [];
}

/// <summary>A skill version's file in the snapshot (tools design §3.3): its path and the SHA-256 of its content (hex), the cache key.</summary>
public sealed record SkillFileEntry(string Path, string Sha256);

/// <summary>A link of an assistant's published version to a skill (<c>AssistantVersions.Skills</c>, tools design §5.1 layer 3).</summary>
public sealed record AssistantSkillLink(Guid SkillId, IReadOnlyList<Guid> ExcludedToolIds)
{
    /// <summary>The most skills an assistant version links (data-model §2.1).</summary>
    public const int MaxLinks = 20;
}

/// <summary>
/// The skills and tools part of the config snapshot (tools design §4.1; data-model §5), at the snapshot's version. Built once
/// per version and never changed; empty until the tool tables exist.
/// </summary>
public sealed record ToolCatalog(
    IReadOnlyDictionary<Guid, ToolServerEntry> Servers,
    IReadOnlyDictionary<Guid, ToolEntry> Tools,
    IReadOnlyDictionary<Guid, ToolDefinitionEntry> Definitions,
    IReadOnlyDictionary<Guid, SkillEntry> Skills,
    IReadOnlyDictionary<Guid, SkillVersionEntry> SkillVersions)
{
    public static ToolCatalog Empty { get; } = new(new Dictionary<Guid, ToolServerEntry>(), new Dictionary<Guid, ToolEntry>(),
        new Dictionary<Guid, ToolDefinitionEntry>(), new Dictionary<Guid, SkillEntry>(), new Dictionary<Guid, SkillVersionEntry>());
}
