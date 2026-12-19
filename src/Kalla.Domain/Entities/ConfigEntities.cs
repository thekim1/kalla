namespace Kalla.Domain.Entities;

/// <summary>
/// The single row of <c>config."ConfigVersion"</c> (data-model §5). Bumped once per config transaction by the trigger
/// function <c>config.rag_config_changed()</c>; admin transactions lock it <c>FOR UPDATE</c> first, so versions are
/// monotonic in commit order. The <c>LastTransactionId xid8</c> column is written only by the trigger and not mapped.
/// </summary>
public sealed class ConfigVersion
{
    public const short SingletonId = 1;

    public short Id { get; set; } = SingletonId;
    public long Version { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>One changed config row (R7, data-model §5). Written only by the trigger; readers reload by entity type.</summary>
public sealed class ConfigOutboxEntry
{
    public long Id { get; set; }
    public long Version { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public required string EntityType { get; set; }
    public string? EntityId { get; set; }

    /// <summary><c>I</c>, <c>U</c> or <c>D</c>.</summary>
    public required string Operation { get; set; }

    public bool SecurityRelevant { get; set; }
}

/// <summary>
/// An admin BFF session (data-model §2.1 <c>AdminSessions</c>): the cookie's random id and the Data-Protection-encrypted
/// ticket. A read ignores expired rows; sign-out deletes the row; the retention step deletes expired ones.
/// </summary>
public sealed class AdminSession
{
    public required string SessionId { get; set; }
    public required byte[] Value { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>
/// One conversation with the admin assistant (data-model §2.1 <c>AdminAssistantConversations</c>, admin design §18.7): the
/// sign-in session it belongs to (<see cref="SessionId"/>, the id the audit log carries, not the cookie's), its subject and the
/// residency ceiling it runs at. No content: no message, no tool call, no result. A read ignores expired rows and rows of
/// another session or subject; sign-out deletes the session's rows, the retention step expired ones.
/// </summary>
public sealed class AdminAssistantConversation
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string SessionId { get; set; }
    public required string Actor { get; set; }

    /// <summary><c>Eu</c> or <c>OnPrem</c>; set to <c>OnPrem</c> once the conversation touches a <c>sensitive</c> object, never loosened.</summary>
    public required string Ceiling { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>
    /// The one-turn lock (admin design §18.11): set when a turn starts, cleared at its end, stale after the turn's hard limit, so
    /// every kalla-admin instance on the database holds it together. Null: no turn runs.
    /// </summary>
    public DateTimeOffset? TurnStartedAt { get; set; }
}

/// <summary>
/// A change the admin assistant proposed and the user has not yet confirmed (data-model §2.1 <c>PendingAdminActions</c>, admin
/// design §18.11): what the confirmation route runs, bound to the conversation's session and subject, for five minutes, once.
/// No message: <see cref="Arguments"/> are the validated configuration values a page would take, <see cref="Preview"/> what the
/// card showed. Removed with its conversation, and by the retention step once consumed and older than a day.
/// </summary>
public sealed class PendingAdminAction
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid ConversationId { get; set; }
    public required string SessionId { get; set; }
    public required string Actor { get; set; }

    /// <summary>The write tool's registered name.</summary>
    public required string Tool { get; set; }

    /// <summary>The arguments as validated and previewed (<c>jsonb</c>).</summary>
    public required string Arguments { get; set; }

    public required string TargetType { get; set; }
    public Guid TargetId { get; set; }

    /// <summary>The target's concurrency token at the preview; the write expects it.</summary>
    public required string ExpectedVersion { get; set; }

    /// <summary>What the card showed (<c>jsonb</c>): fixed texts and stored values, never model output.</summary>
    public required string Preview { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public DateTimeOffset? ConsumedAt { get; set; }

    /// <summary>One of <see cref="PendingAdminActionDecisions"/>; null while unconsumed, or after an apply that did not go through.</summary>
    public string? Decision { get; set; }
}

/// <summary><c>PendingAdminActions.Decision</c>'s values (data-model §2.1).</summary>
public static class PendingAdminActionDecisions
{
    public const string Apply = "apply";
    public const string Reject = "reject";
    public const string Replaced = "replaced";

    public static IReadOnlyList<string> All { get; } = [Apply, Reject, Replaced];
}

/// <summary>
/// One day of handbook searches by the admin assistant (data-model §2.1 <c>HandbookSearchDays</c>, admin design §19.3): how many found
/// something and how many missed, by Europe/Stockholm day. Counts only: no query, no page, no user. A search adds one to its day's
/// row; the retention step removes rows older than two years.
/// </summary>
public sealed class HandbookSearchDay
{
    public DateOnly Day { get; set; }
    public int Found { get; set; }
    public int Missed { get; set; }
}

/// <summary>
/// One running (or gone) instance of kalla-api, kalla-admin or a worker as the health page shows it (K-1; proposal health-page):
/// the service writes its own row every 30 s with its readiness checks; the config retention step removes a row silent for
/// 24 hours. <c>content."WorkerInstances"</c> stays the worker's lease table.
/// </summary>
public sealed class ServiceInstance
{
    /// <summary>A new v7 id per process start.</summary>
    public Guid InstanceId { get; set; }

    /// <summary>The database role the service connects as (<c>kalla_api</c>, <c>kalla_admin</c>, <c>kalla_worker</c>): the row rule's key.</summary>
    public required string Role { get; set; }

    /// <summary>The deployment's instance name (<c>OTEL_SERVICE_INSTANCE_ID</c>, e.g. <c>kalla-api-b</c>), else <c>OTEL_SERVICE_NAME</c>, else the host name.</summary>
    public required string Slot { get; set; }

    public required string BuildVersion { get; set; }
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>The database's clock at the last heartbeat.</summary>
    public DateTimeOffset LastHeartbeatAt { get; set; }

    /// <summary>The readiness checks (<c>jsonb</c>): <c>[{"name", "status", "description"}]</c>, no exception text.</summary>
    public required string Checks { get; set; }
}

/// <summary>
/// Mirror of a gateway department (data-model §2.1), synced from the gateway's <c>/v1/fors/context</c> (admin design §4.10).
/// The id is the gateway's. <see cref="MemberGroups"/> are group-claim values that place a signed-in admin in this
/// department (identity design §2.1): the context's <c>member_groups</c>, never edited in Källa.
/// </summary>
public sealed class Department
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public required string CostCenterCode { get; set; }
    public string[] MemberGroups { get; set; } = [];
    public bool IsActive { get; set; } = true;
    public DateTimeOffset SyncedAt { get; set; }
    public List<Team> Teams { get; set; } = [];
}

/// <summary>Mirror of a gateway team (data-model §2.1), from <c>/v1/fors/context</c>; <see cref="Code"/> is for display.</summary>
public sealed class Team
{
    public Guid Id { get; set; }
    public Guid DepartmentId { get; set; }
    public Department? Department { get; set; }
    public required string Name { get; set; }
    public string? Code { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset SyncedAt { get; set; }
}

/// <summary>
/// Mirror of an assigned gateway key of the integration (data-model §2.1 <c>GatewayKeys</c>, admin design §4.10), from
/// <c>/v1/fors/context</c> <c>assigned_keys</c>: the key picker's list and the read-only settings on an assistant or knowledge
/// base. The id is the gateway's key id; never a secret. A revoked key's row is deleted.
/// </summary>
public sealed class GatewayKey
{
    public Guid Id { get; set; }
    public required string Name { get; set; }
    public Guid TeamId { get; set; }

    /// <summary>The key's team's department; null when the gateway names none.</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>The gateway's status: <c>Active</c>, <c>InGracePeriod</c>, <c>Disabled</c>, <c>Expired</c>, …</summary>
    public required string Status { get; set; }

    /// <summary>The key's team and department are active.</summary>
    public bool OwnerActive { get; set; }

    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Empty = every model.</summary>
    public string[] AllowedModels { get; set; } = [];

    /// <summary>The key's own residencies (<c>OnPrem</c>, <c>Eu</c>, <c>External</c>); empty = all.</summary>
    public string[] AllowedResidencies { get; set; } = [];

    public required string PiiPolicy { get; set; }
    public required string ContentGuardPolicy { get; set; }
    public int? RequestsPerMinute { get; set; }
    public int? TokensPerMinute { get; set; }
    public int? MaxConcurrentRequests { get; set; }

    /// <summary>The key's and its team's request policy combined, as the gateway applies it.</summary>
    public int? MaxOutputTokens { get; set; }

    public bool HasSystemPrompt { get; set; }

    /// <summary>The gateway's: false when kalla-admin's credential key and this key allow no residency in common.</summary>
    public bool Usable { get; set; }

    public DateTimeOffset SyncedAt { get; set; }
}
