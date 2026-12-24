namespace Kalla.Domain.Entities;

/// <summary>
/// The platform's run-time settings, one row (<c>config."Settings"</c>, data-model §2.1; settings rule: run-time values
/// are <c>Settings.&lt;Section&gt;.&lt;Key&gt;</c>, deployment knobs are configuration). No row means the defaults below, as
/// the gateway's <c>GatewaySettings</c>. Sections that are groups of values are <c>jsonb</c> (strings here, as
/// <see cref="Job.Payload"/>); their shapes belong to the code that reads them. Deferred and left out:
/// <c>ChatShreddingEnabled</c> (when A1 allows stored chat content, data-model §15) and <c>Tools</c> (P2 tool hub).
/// </summary>
public sealed class PlatformSettings
{
    public const short SingletonId = 1;

    public short Id { get; set; } = SingletonId;

    /// <summary>Reverse proxies whose <c>X-Forwarded-For</c> the admin believes (single addresses or CIDR), as the gateway's.</summary>
    public string[] TrustedProxies { get; set; } = [];

    /// <summary>The deletion guard trips when more than this share of a source's live documents would go (connectors §13.2).</summary>
    public short DeletionGuardPercent { get; set; } = 20;

    public int DeletionGuardMinCount { get; set; } = 5;
    public int DeletionGuardMaxCount { get; set; } = 500;

    /// <summary>Days audit entries are kept (minimum 90); null keeps them for ever.</summary>
    public int? AuditRetentionDays { get; set; } = 730;

    /// <summary>Days a blob tombstone waits before the purge (= the Postgres backup retention, data-model §9).</summary>
    public int BlobPurgeDelayDays { get; set; } = 35;

    public int QuarantineRetentionDays { get; set; } = 30;
    public DateTimeOffset? RetentionLastRunAt { get; set; }
    public string? RetentionLastRunError { get; set; }

    /// <summary>A run is <c>degraded</c> above this failure ratio (engine design §10.3).</summary>
    public decimal DegradedFailureRatio { get; set; } = 0.05m;

    public int ScheduleJitterMinutes { get; set; } = 90;
    public decimal PreviewMaxUsd { get; set; } = 0.50m;

    /// <summary>Default cron schedules per source type (<c>jsonb</c>, engine design §9.6).</summary>
    public string DefaultSchedules { get; set; } = "{}";

    /// <summary>Crawl politeness, hosts, limits and windows (<c>jsonb</c>, connectors design §3.1, §4–§7).</summary>
    public string Crawl { get; set; } = "{}";

    /// <summary>Personal-data flag rules (<c>jsonb</c>, processing design §9).</summary>
    public string PiiFlagRules { get; set; } = "{}";

    /// <summary>
    /// <c>Settings.Identity.RoleGroups</c> (<c>jsonb</c>, role name → IdP group names; Decisions "Role groups as a setting",
    /// M-17 C10): read at each sign-in and merged with the break-glass <c>Oidc:RoleGroups</c>.
    /// </summary>
    public string IdentityRoleGroups { get; set; } = "{}";

    /// <summary>
    /// <c>Settings.Identity.Oidc</c> (<c>jsonb</c>, identity design §19): kalla-admin's sign-in values set in the setup wizard; a
    /// value the deployment's <c>Oidc:*</c> sets wins. The client secret is not in it but in <see cref="IdentityOidcEncryptedClientSecret"/>.
    /// </summary>
    public string IdentityOidc { get; set; } = "{}";

    /// <summary>The wizard's client secret, protected with Data Protection under its own purpose (identity design §19); never in a response or the audit.</summary>
    public string? IdentityOidcEncryptedClientSecret { get; set; }

    public DateTimeOffset? IdentityOidcClientSecretSetAt { get; set; }

    /// <summary>
    /// <c>Settings.OpenWebUi.Oidc</c> (<c>jsonb</c>, identity design §19): Open WebUI's sign-in values set in the setup wizard (provider
    /// address, client id, provider name); a value the deployment's <c>OpenWebUi:Oidc:*</c> sets wins. The client secret is apart, in
    /// <see cref="OpenWebUiOidcEncryptedClientSecret"/>.
    /// </summary>
    public string OpenWebUiOidc { get; set; } = "{}";

    /// <summary>Open WebUI's client secret from the wizard, protected under its own purpose (identity design §19); kalla-api unprotects it for Open WebUI only.</summary>
    public string? OpenWebUiOidcEncryptedClientSecret { get; set; }

    public DateTimeOffset? OpenWebUiOidcClientSecretSetAt { get; set; }

    /// <summary>When setup was last completed (identity design §19, "Setup state"); null while setup has never been completed.</summary>
    public DateTimeOffset? SetupCompletedAt { get; set; }

    /// <summary>The current setup opening's random nonce, the setup code's HMAC input (identity design §19); null while setup is closed.</summary>
    public string? SetupNonce { get; set; }

    /// <summary>When the opening of <see cref="SetupNonce"/> started; it lasts one hour.</summary>
    public DateTimeOffset? SetupOpenedAt { get; set; }

    /// <summary>The last <c>Setup:Reopen</c> value consumed, at the opening it started (identity design §19).</summary>
    public string? SetupReopenConsumed { get; set; }

    public string[] PiiOwnDomains { get; set; } = [];
    public decimal NerMinScore { get; set; } = 0.80m;
    public string? EvaluationModel { get; set; }
    public string? EvaluationJudgeModel { get; set; }
    public int EvaluationMaxQuestions { get; set; } = 100;

    /// <summary>
    /// The nightly answer run's questions per assistant and night (0–100; 0 = the run is off for every assistant; Decisions
    /// "Nightly answer run", processing design §14.8).
    /// </summary>
    public int EvaluationAnswerQuestions { get; set; } = 100;

    /// <summary>Platform <c>RetrievalSettings</c> defaults and platform-only retrieval values (<c>jsonb</c>, knowledge §12.1).</summary>
    public string Retrieval { get; set; } = "{}";

    /// <summary>Chat defaults (<c>jsonb</c>, chat design §5, §9.4, §10.1).</summary>
    public string Chat { get; set; } = "{}";

    /// <summary>
    /// <c>Settings.AdminAssistant</c> (<c>jsonb</c>, admin design §18.6): <c>model</c>, <c>ceiling</c>, <c>gatewayKeyId</c>,
    /// <c>limits</c>. Empty means the assistant is off.
    /// </summary>
    public string AdminAssistant { get; set; } = "{}";

    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary>Postgres <c>xmin</c>, the concurrency token of an editable aggregate root (data-model §2.1).</summary>
    public uint Version { get; set; }
}

/// <summary>Chat history modes (plan §8a). P1 allows only <see cref="None"/> (weakness review §4, data-model §15).</summary>
public static class HistoryModes
{
    public const string None = "none";

    /// <summary>The modes the schema accepts until A1 allows stored chat content.</summary>
    public static IReadOnlyList<string> All { get; } = [None];
}

/// <summary>The plan §8a matrix, one row per level (<c>config."DataProtectionPolicies"</c>, data-model §2.1).</summary>
public sealed class DataProtectionPolicy
{
    public required string Classification { get; set; }
    public string[] AllowedHistoryModes { get; set; } = [HistoryModes.None];
    public string DefaultHistoryMode { get; set; } = HistoryModes.None;
    public int RetentionDefaultDays { get; set; }
    public int RetentionMaxDays { get; set; }
    public bool EncryptionRequired { get; set; }
    public bool ReviewSecondApprover { get; set; }
    public bool ClientsWithoutHistoryOnly { get; set; }

    /// <summary>The blob master key (<c>rag-blob-internal</c>); null for <c>public</c>, whose blobs are not envelope-encrypted.</summary>
    public string? BlobMasterKeyName { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }

    /// <summary>
    /// A level's policy while its row is not saved (data-model §2.1: no seeded rows; the admin shows and saves these, the
    /// api's snapshot and the blob key policy apply them): history <c>none</c>, 90 days (<c>sensitive</c> 30),
    /// encryption and <c>rag-blob-&lt;level&gt;</c> except for <c>public</c>, and for <c>sensitive</c> a second approver
    /// and clients without history only.
    /// </summary>
    public static DataProtectionPolicy DefaultFor(string level)
    {
        var sensitive = level == Domain.Classification.Sensitive;
        return new DataProtectionPolicy
        {
            Classification = level,
            AllowedHistoryModes = [HistoryModes.None],
            DefaultHistoryMode = HistoryModes.None,
            RetentionDefaultDays = sensitive ? 30 : 90,
            RetentionMaxDays = sensitive ? 30 : 90,
            EncryptionRequired = level != Domain.Classification.Public,
            ReviewSecondApprover = sensitive,
            ClientsWithoutHistoryOnly = sensitive,
            BlobMasterKeyName = level == Domain.Classification.Public ? null : $"rag-blob-{level}",
        };
    }
}

/// <summary>Embedding profile states (data-model §2.1).</summary>
public static class EmbeddingProfileStates
{
    public const string Active = "active";
    public const string Building = "building";
    public const string Retired = "retired";

    public static IReadOnlyList<string> All { get; } = [Active, Building, Retired];
}

/// <summary>
/// An embedding profile (R3 registry, <c>config."EmbeddingProfiles"</c>). Its chunks get a partial HNSW index of their
/// own on <c>("Embedding"::halfvec(Dimensions))</c>, created by <c>content.rag_ensure_profile_index</c> (data-model §3.2).
/// <see cref="MaxResidency"/> is the ceiling every embed and query-embed call of the profile sends (P1 README §8 O1).
/// The <c>CanaryEmbedding vector</c> column is created by the migration and not mapped (the Pgvector EF plugin is not
/// registered yet); it is read and written with SQL.
/// </summary>
public sealed class EmbeddingProfile
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }

    /// <summary>The gateway model or route alias.</summary>
    public required string GatewayModel { get; set; }

    public int Dimensions { get; set; }

    /// <summary>
    /// Send <c>"dimensions": Dimensions</c> on every embedding call with this profile (OpenAI's parameter, for a model that
    /// shortens its vectors, e.g. text-embedding-3-large at 1024; U-b, #142). False for models that must never get it
    /// (BGE-M3, gateway-changes §6).
    /// </summary>
    public bool RequestDimensions { get; set; }

    /// <summary><c>cosine</c>, the only distance the per-profile index supports.</summary>
    public string Distance { get; set; } = "cosine";

    public int MaxInputTokens { get; set; }
    public string? CanaryText { get; set; }

    /// <summary>When a platform admin last ran the canary check (processing design §11); null = never checked.</summary>
    public DateTimeOffset? CanaryCheckedAt { get; set; }

    /// <summary>The cosine of the last check against the recorded canary; below 0.999 the worker refuses the profile.</summary>
    public float? CanarySimilarity { get; set; }

    public bool IsDefault { get; set; }
    public string State { get; set; } = EmbeddingProfileStates.Active;
    public Residency MaxResidency { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>The verdict of an embedding canary check (processing design §11).</summary>
public static class EmbeddingCanaryThreshold
{
    /// <summary>Below this cosine against the recorded canary the gateway serves another model and the profile is refused.</summary>
    public const double MinCosine = 0.999;
}

/// <summary>The canary of a profile (processing design §11): a fixed Swedish text whose embedding is recorded once.</summary>
public static class EmbeddingCanaryText
{
    /// <summary>Seeded on every profile; changing it needs a new canary embedding for every profile (P3 profile migration).</summary>
    public const string Default = "Bygglov för altan och plank i Umeå kommun: vad gäller när du vill bygga nära tomtgränsen?";
}

/// <summary>
/// A collection (admin: kunskapsbank): search scope, access and level (<c>config."Collections"</c>, data-model §2.1). Content rows copy its id
/// without a foreign key.
/// </summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix",
    Justification = "The domain's name for a search scope (data-model §2.1), not a .NET collection type.")]
public sealed class Collection
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Slug { get; set; }
    public required string Name { get; set; }

    /// <summary>
    /// The owning department; null = platform-owned, which only the handbook's row is (<see cref="HandbookKnowledgeBase"/>; data-model
    /// §2.1, admin design §19.1). A department scope (<c>departments.Contains(c.DepartmentId)</c>) never matches null.
    /// </summary>
    public Guid? DepartmentId { get; set; }

    /// <summary><see cref="CollectionKinds"/>: <c>standard</c>, or <c>handbook</c> for the built-in one (admin design §19.1).</summary>
    public string Kind { get; set; } = CollectionKinds.Standard;

    public Guid? OwnerTeamId { get; set; }

    /// <summary>
    /// The gateway's id of the assigned key its indexing, re-embedding and evaluation run as (cost-attribution §4; data-model §2.1): a row of
    /// <see cref="GatewayKey"/>, checked by V39; null = the service's credential key. No FK: a revoked key leaves the mirror.
    /// </summary>
    public Guid? GatewayKeyId { get; set; }
    public required string Classification { get; set; }
    public Guid EmbeddingProfileId { get; set; }

    /// <summary><c>RetrievalSettings</c> (<c>jsonb</c>, knowledge design §12.1); unset values fall back to <c>Settings.Retrieval</c>.</summary>
    public string RetrievalSettings { get; set; } = "{}";

    /// <summary>Null until its owner publishes it; unpublished collections are invisible to retrieval except the test panel.</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Who may link it besides the owning department (<see cref="CollectionSharingLevels"/>; admin design §3.2).</summary>
    public string SharedWith { get; set; } = CollectionSharingLevels.Department;

    /// <summary>
    /// When a platform admin let token callers (<c>/mcp</c> and the knowledge routes) search it although it is closed; null: not. It says
    /// nothing while no source of it is closed, and marking a source closed clears it: the decision was about the content known then.
    /// </summary>
    public DateTimeOffset? McpAllowedAt { get; set; }

    public string? McpAllowedBy { get; set; }

    /// <summary>The responsible person or a functional mailbox, shown to the departments that may link it.</summary>
    public string? ContactName { get; set; }

    public string? ContactEmail { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>A collection's kind (<c>Collections.Kind</c>; admin design §19.1).</summary>
public static class CollectionKinds
{
    /// <summary>Every knowledge base a department makes; it has a department.</summary>
    public const string Standard = "standard";

    /// <summary>The built-in handbook (<see cref="HandbookKnowledgeBase"/>): platform-owned, no department, read-only.</summary>
    public const string Handbook = "handbook";

    public static IReadOnlyList<string> All { get; } = [Standard, Handbook];
}

/// <summary>
/// The handbook's built-in knowledge base (admin design §19.1; data-model §2.1): one <see cref="Collection"/> with these fixed
/// values and one system-managed <c>upload</c> source, created and filled by kalla-admin's handbook sync from the bundle the image
/// carries. Nobody edits, shares, publishes or links it; only the handbook search reads it.
/// </summary>
public static class HandbookKnowledgeBase
{
    public static readonly Guid Id = new("0193f5a0-6b00-7000-8000-00000000b116");

    /// <summary>The id of its one <c>upload</c> source.</summary>
    public static readonly Guid SourceId = new("0193f5a0-6b00-7000-8000-00000001b116");

    public const string Slug = "kalla-handbook";
    public const string Name = "Källa handbook";
    public const string SourceName = "Handbook";

    /// <summary>True for the handbook's collection id.</summary>
    public static bool Is(Guid collectionId) => collectionId == Id;
}

/// <summary>A collection's sharing level (data-model §2.1 <c>Collections.SharedWith</c>).</summary>
public static class CollectionSharingLevels
{
    /// <summary>Only the owning department.</summary>
    public const string Department = "department";

    /// <summary>Also the departments in <c>CollectionShares</c>.</summary>
    public const string Selected = "selected";

    /// <summary>Every active department.</summary>
    public const string Municipality = "municipality";

    public static IReadOnlyList<string> All { get; } = [Department, Selected, Municipality];
}

/// <summary>The kinds of a <see cref="CollectionAudience"/> (data-model §2.1).</summary>
public static class CollectionAudienceKinds
{
    public const string Client = "client";
    public const string Department = "department";
    public const string Group = "group";

    public static IReadOnlyList<string> All { get; } = [Client, Department, Group];
}

/// <summary>
/// Which token callers may search a collection over HTTP or MCP (<c>config."CollectionAudiences"</c>, P2; data-model
/// §2.1, knowledge design §4.2): a client, a department or a group claim value. Chat reaches a collection through its
/// assistant instead, and <c>internal</c> clients and download grants need no row.
/// </summary>
public sealed class CollectionAudience
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid CollectionId { get; set; }
    public string Kind { get; set; } = CollectionAudienceKinds.Client;

    /// <summary>The client or department id; null for a group.</summary>
    public Guid? SubjectId { get; set; }

    /// <summary>The group claim value; set for a group only (identity design §2.2).</summary>
    public string? GroupValue { get; set; }
}

/// <summary>
/// A department a collection is shared with when its level is <see cref="CollectionSharingLevels.Selected"/>
/// (<c>config."CollectionShares"</c>, data-model §2.1); rows are kept but unused at the other levels.
/// </summary>
public sealed class CollectionShare
{
    public Guid CollectionId { get; set; }
    public Guid DepartmentId { get; set; }
    public required string SharedBy { get; set; }
    public DateTimeOffset SharedAt { get; set; }
}

/// <summary>Source types of P1 (data-model §2.1). <c>sharepoint</c> is P2.</summary>
public static class SourceTypes
{
    public const string UrlList = "url-list";
    public const string Crawl = "crawl";
    public const string Upload = "upload";

    public static IReadOnlyList<string> All { get; } = [UrlList, Crawl, Upload];
}

/// <summary>Source states (data-model §2.1).</summary>
public static class SourceStates
{
    public const string Active = "active";
    public const string Paused = "paused";

    public static IReadOnlyList<string> All { get; } = [Active, Paused];
}

/// <summary>Who can read a closed source's pages at the site today (<c>Sources.Readers</c>).</summary>
public static class SourceReaders
{
    /// <summary>Everyone who works here: the one answer a source is saved with.</summary>
    public const string Everyone = "everyone";

    /// <summary>Some departments or groups; refused while an assistant can't be offered to departments or groups.</summary>
    public const string Some = "some";

    /// <summary>It differs from page to page, or is not known; refused.</summary>
    public const string Mixed = "mixed";

    /// <summary>The answers a source can be saved with.</summary>
    public static IReadOnlyList<string> Accepted { get; } = [Everyone];
}

/// <summary>
/// One connector instance, in exactly one collection for life (<c>config."Sources"</c>, data-model §2.1): chunks copy
/// <see cref="CollectionId"/>, so moving a source is a new source.
/// </summary>
public sealed class Source
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid CollectionId { get; set; }
    public required string Type { get; set; }
    public required string Name { get; set; }
    public required string Classification { get; set; }

    /// <summary>Connector settings (<c>jsonb</c>, <c>contracts/sources/v1</c>), fields tagged with their effect.</summary>
    public string Settings { get; set; } = "{}";

    /// <summary>Cron expression; null = the platform default for the source type.</summary>
    public string? Schedule { get; set; }

    public Guid PipelineId { get; set; }
    public bool ContainsThirdPartyText { get; set; } = true;

    /// <summary>
    /// <c>jsonb GENERATED ALWAYS AS ("Settings" -> 'demote') STORED</c> (weakness review §3, #102): the crawl's demote
    /// patterns, readable by retrieval without a grant on <c>Settings</c>. Read-only.
    /// </summary>
    public string? DemoteRules { get; private set; }

    /// <summary>
    /// The site is not open to everyone. Never <c>public</c>, and neither the source's level nor its collection's can be lowered; it can't
    /// be taken back (<c>config.rag_closed_source_guard</c>). A column, not a setting: a save of the settings never touches it. The collection is
    /// closed while a row with the mark is left in it, deleted or not: the row goes after the last document (data-model §8).
    /// </summary>
    public bool Closed { get; set; }

    /// <summary>Who can read the pages at the site (<see cref="SourceReaders"/>); set with the mark.</summary>
    public string? Readers { get; set; }

    /// <summary>When and by whom the source was marked closed and its confirmations given.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public string? ClosedBy { get; set; }

    /// <summary>Who agreed for the site's owner that the pages are read, and the day.</summary>
    public string? OwnerAgreedBy { get; set; }

    public DateOnly? OwnerAgreedOn { get; set; }

    /// <summary>
    /// A platform admin's approval of the connection: when, by whom, until when (an approval that was ended ends then), and what it covers:
    /// the hosts, the method and who can read the pages. The settings and <see cref="Readers"/> are compared with it each time
    /// (<c>Kalla.Pipelines.Sources.SourceApproval</c>), so it stops holding when they become others.
    /// </summary>
    public DateTimeOffset? ApprovedAt { get; set; }

    public string? ApprovedBy { get; set; }

    public DateTimeOffset? ApprovedUntil { get; set; }

    public string[] ApprovedHosts { get; set; } = [];

    public string? ApprovedMethod { get; set; }

    public string? ApprovedReaders { get; set; }

    /// <summary>When and by which platform admin the approval was ended before its time; null: it was not.</summary>
    public DateTimeOffset? ApprovalEndedAt { get; set; }

    public string? ApprovalEndedBy { get; set; }

    /// <summary>
    /// When and by which platform admin the content was taken out of the answers at once; null: it leaves them by its date
    /// (<see cref="WithheldFrom"/>). Only a new approval takes it back (<c>config.rag_withheld_guard</c>).
    /// </summary>
    public DateTimeOffset? WithheldAt { get; set; }

    public string? WithheldBy { get; set; }

    /// <summary>When the content leaves the answers (<see cref="SourceApprovalTerms.WithheldFrom"/>); null: an open source, which has no such day.</summary>
    public DateTimeOffset? WithheldFrom => SourceApprovalTerms.WithheldFrom(ClosedAt, ApprovedUntil, WithheldAt);

    /// <summary>
    /// The hosts no other source may fetch: every host it was approved for, until neither an approval covers it nor a page of it is left
    /// (<c>config.rag_release_reserved_hosts</c>). They go with the row, which stays until the last document is purged.
    /// </summary>
    public string[] ReservedHosts { get; set; } = [];

    public string State { get; set; } = SourceStates.Active;
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>Set by the database (<c>DEFAULT now()</c>); the scheduler counts a never-run source's first schedule from it.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>How long a platform admin's approval of a closed source lasts, and when its content leaves the answers.</summary>
public static class SourceApprovalTerms
{
    public const int Months = 12;

    /// <summary>How long before the end the admins are reminded.</summary>
    public static readonly TimeSpan RemindBefore = TimeSpan.FromDays(30);

    /// <summary>How long the content goes on answering after the end, or after the mark while nobody has approved the source.</summary>
    public static readonly TimeSpan AnswersAfter = TimeSpan.FromDays(90);

    /// <summary>The end of an approval given at <paramref name="at"/>.</summary>
    public static DateTimeOffset EndOf(DateTimeOffset at) => at.AddMonths(Months);

    /// <summary>
    /// The one rule of when a source's content leaves the answers, until a new approval: the moment a platform admin took it out
    /// (<paramref name="withheldAt"/>), else <see cref="AnswersAfter"/> after the approval's end (<paramref name="until"/>), else, never approved,
    /// after it was marked closed (<paramref name="closedAt"/>). Null for an open source.
    /// </summary>
    public static DateTimeOffset? WithheldFrom(DateTimeOffset? closedAt, DateTimeOffset? until, DateTimeOffset? withheldAt) =>
        withheldAt ?? (until ?? closedAt) + AnswersAfter;
}

/// <summary>
/// A parameter set for a source type's fixed pipeline template (<c>config."Pipelines"</c>, data-model §2.1); rows with
/// no department are the platform defaults.
/// </summary>
public sealed class Pipeline
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Null = a platform default.</summary>
    public Guid? DepartmentId { get; set; }

    public required string Name { get; set; }
    public required string TemplateId { get; set; }
    public Guid? PublishedVersionId { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>Pipeline version states (data-model §2.1).</summary>
public static class PipelineVersionStates
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Superseded = "superseded";

    public static IReadOnlyList<string> All { get; } = [Draft, Published, Superseded];
}

/// <summary>
/// A pipeline version: template id, template version and parameters as JSON (<c>contracts/pipeline/v2</c>), immutable
/// once published (<c>config."PipelineVersions"</c>, data-model §2.1). Saved through its <see cref="Pipeline"/>.
/// </summary>
public sealed class PipelineVersion
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid PipelineId { get; set; }
    public int Number { get; set; }
    public string State { get; set; } = PipelineVersionStates.Draft;

    /// <summary>The definition (<c>jsonb</c>, engine design §3.1).</summary>
    public required string Definition { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>The publish report run (<c>content."EvaluationRuns"</c>, no FK).</summary>
    public Guid? EvaluationRunId { get; set; }
}
