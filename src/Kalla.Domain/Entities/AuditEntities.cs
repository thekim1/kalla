namespace Kalla.Domain.Entities;

/// <summary>
/// A change or privileged read in <c>audit."AuditLog"</c>: the gateway's <c>AuditLogEntry</c> columns plus
/// <see cref="Service"/>, <see cref="Reason"/>, <see cref="ConfigVersion"/>, <see cref="Classification"/> and
/// <see cref="DepartmentId"/> (data-model §2.4). Every service appends; only the admin reads.
/// </summary>
public sealed class AuditLogEntry
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }

    /// <summary>The admin's <c>oid</c> (fallback <c>sub</c>), or <c>system:&lt;job&gt;</c> for jobs.</summary>
    public required string Actor { get; set; }

    public required string Action { get; set; }
    public required string EntityType { get; set; }
    public string? EntityId { get; set; }

    /// <summary>JSON details; secrets are always masked before being written.</summary>
    public string? Details { get; set; }

    /// <summary>The actor's display name or e-mail when the entry was written; the subject alone may be gone from the IdP later.</summary>
    public string? ActorName { get; set; }

    /// <summary>The actor's admin roles at the time, comma-separated.</summary>
    public string? ActorRoles { get; set; }

    /// <summary>The actor's department codes at the time, comma-separated.</summary>
    public string? ActorDepartments { get; set; }

    /// <summary>The actor's client address behind trusted proxies.</summary>
    public string? SourceAddress { get; set; }

    /// <summary>The sign-in session (a random id from sign-in, never the cookie): ties entries of one session together.</summary>
    public string? SessionId { get; set; }

    /// <summary>The request's trace id, to find it in logs and traces.</summary>
    public string? RequestId { get; set; }

    /// <summary>The browser or client, at most 200 characters.</summary>
    public string? UserAgent { get; set; }

    /// <summary>When the row was written (database transaction start, set by Postgres).</summary>
    public DateTimeOffset RecordedAt { get; set; }

    /// <summary>The writing service: <c>kalla-admin</c>, <c>kalla-api</c>, <c>kalla-worker</c>, <c>kalla-migrate</c>.</summary>
    public string? Service { get; set; }

    /// <summary>The reason an admin gave (required for some actions, e.g. clearing a personal-data flag).</summary>
    public string? Reason { get; set; }

    /// <summary>The config version the change produced or ran under (data-model §5).</summary>
    public long? ConfigVersion { get; set; }

    public string? Classification { get; set; }

    /// <summary>Lets department admins see their departments' entries (admin design §9.1).</summary>
    public Guid? DepartmentId { get; set; }

    /// <summary>
    /// Where the change came from (admin design §18.14): <see cref="AuditOrigins.AdminAssistant"/> for a write the user confirmed on
    /// the admin assistant's proposal card, null for the pages.
    /// </summary>
    public string? Origin { get; set; }
}

/// <summary><c>audit."AuditLog"."Origin"</c>'s values (data-model §2.4).</summary>
public static class AuditOrigins
{
    public const string AdminAssistant = "admin-assistant";
}

/// <summary>Tool-call outcomes (tools design §4.11); the audit's <c>Outcome</c> is the hub's outcome.</summary>
public static class ToolCallOutcomes
{
    public const string Ok = "ok";
    public const string ToolError = "tool_error";
    public const string InvalidArguments = "invalid_arguments";
    public const string Denied = "denied";
    public const string RateLimited = "rate_limited";
    public const string Timeout = "timeout";
    public const string Unavailable = "unavailable";
    public const string AuthFailed = "auth_failed";
    public const string TooLarge = "too_large";
    public const string ProtocolError = "protocol_error";
    public const string LevelRefused = "level_refused";

    public static IReadOnlyList<string> All { get; } =
        [Ok, ToolError, InvalidArguments, Denied, RateLimited, Timeout, Unavailable, AuthFailed, TooLarge, ProtocolError, LevelRefused];
}

/// <summary>
/// One tool-hub call, whatever its outcome (<c>audit."ToolCallEvents"</c>, data-model §2.4; tools design §9.1): metadata
/// and a keyed HMAC of the arguments, never arguments or results. Written by the process that ran the call.
/// </summary>
public sealed class ToolCallEvent
{
    public long Id { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    public Guid AssistantId { get; set; }
    public Guid ToolServerId { get; set; }
    public Guid ToolId { get; set; }

    /// <summary>The definition the call named (tools design §4.4, "At call time").</summary>
    public Guid DefinitionId { get; set; }

    /// <summary>The served skill version the tool came through, at the run's config version (tools design §3.5).</summary>
    public Guid? SkillVersionId { get; set; }

    public required string SubjectId { get; set; }
    public Guid ClientId { get; set; }
    public Guid? ConversationId { get; set; }

    /// <summary>The message id; joins the gateway's usage records by <c>x-fors-run-id</c>.</summary>
    public Guid RunId { get; set; }

    public short CallIndex { get; set; }

    /// <summary>The run's effective level.</summary>
    public required string Classification { get; set; }

    /// <summary>The server's result level.</summary>
    public string? ResultLevel { get; set; }

    public int DurationMs { get; set; }
    public required string Outcome { get; set; }
    public string? ErrorCode { get; set; }
    public bool Truncated { get; set; }
    public int ArgumentsBytes { get; set; }
    public int? ResultBytes { get; set; }

    /// <summary>HMAC-SHA-256 of the arguments with <c>Security:ToolAuditKey</c>, because arguments are often guessable.</summary>
    public byte[]? ArgumentsHmac { get; set; }
}

/// <summary>What a process saw that differs from a server's pinned definitions (tools design §4.4).</summary>
public static class ToolObservationKinds
{
    public const string Changed = "changed";
    public const string Removed = "removed";
    public const string Added = "added";
    public const string InstructionsChanged = "instructions-changed";

    public static IReadOnlyList<string> All { get; } = [Changed, Removed, Added, InstructionsChanged];
}

/// <summary>
/// A definition the tool hub saw differing from the pinned one (<c>audit."ToolDefinitionObservations"</c>, data-model §2.4;
/// tools design §4.4): the tool is disabled in memory at once and re-approval is shown in the admin.
/// </summary>
public sealed class ToolDefinitionObservation
{
    public long Id { get; set; }
    public Guid ToolServerId { get; set; }

    /// <summary>Null for <c>added</c> and <c>instructions-changed</c>.</summary>
    public Guid? ToolId { get; set; }

    /// <summary>The tool's name as listed; null for <c>instructions-changed</c>.</summary>
    public string? ToolName { get; set; }

    public required string Kind { get; set; }

    /// <summary>SHA-256 of the observed canonical definition (or instructions); null for <c>removed</c>.</summary>
    public byte[]? ObservedHash { get; set; }

    /// <summary>The observed definition (<c>jsonb</c>); null for <c>removed</c>.</summary>
    public string? Definition { get; set; }

    public DateTimeOffset ObservedAt { get; set; }
}
