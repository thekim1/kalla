using System.Text.Json;

namespace Kalla.Domain.Entities;

// The serving tables of config (data-model §2.1; simplification pass §15): assistants with their versions and audiences,
// and the gateway model mirror (admin design §4.10). Values the design marks P2 are left out of the CHECK constraints
// until P2 adds them.

/// <summary>Assistant states (data-model §2.1).</summary>
public static class AssistantStates
{
    public const string Active = "active";
    public const string Archived = "archived";

    public static IReadOnlyList<string> All { get; } = [Active, Archived];
}

/// <summary>
/// An assistant, served as an OpenAI model (<c>config."Assistants"</c>, data-model §2.1): identity, owner, audiences,
/// retention and the version pointers. The versioned settings are in <see cref="AssistantVersion"/>; chat reads only
/// the published one, through the view <c>config."PublishedAssistantVersions"</c>. There is no mode column: the mode is
/// derived from the published version's skills (P2).
/// </summary>
public sealed class Assistant
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>The model name clients see.</summary>
    public required string Slug { get; set; }

    public required string Name { get; set; }
    public string? Description { get; set; }

    /// <summary>The contact owner: a person or a functional mailbox (chat design §3.1).</summary>
    public string? ContactName { get; set; }

    public string? ContactEmail { get; set; }
    public Guid DepartmentId { get; set; }
    public Guid? OwnerTeamId { get; set; }

    /// <summary>
    /// The gateway's id of the assigned key every call of its turns and its test panel run as (cost-attribution §4; data-model §2.1): a row of
    /// <see cref="GatewayKey"/>, checked by V39; null = the service's credential key. No FK: a revoked key leaves the mirror.
    /// </summary>
    public Guid? GatewayKeyId { get; set; }
    public required string Classification { get; set; }
    public string HistoryMode { get; set; } = HistoryModes.None;
    public int RetentionDays { get; set; } = 90;
    public string[] AllowedOrigins { get; set; } = [];
    public string State { get; set; } = AssistantStates.Active;

    /// <summary>The version chat serves; null = never published (not listed).</summary>
    public Guid? PublishedVersionId { get; set; }

    /// <summary>The one open draft, if any.</summary>
    public Guid? DraftVersionId { get; set; }

    /// <summary>
    /// Deleted (Decisions "Deleting knowledge bases, sources and assistants"): no client lists or reaches it, its slug is free
    /// for a new assistant, and the config retention step purges the row 30 days later once no conversation names it.
    /// </summary>
    public DateTimeOffset? DeletedAt { get; set; }

    /// <summary>
    /// <b>Keep</b> on Home's unused-assistant attention item (admin design §5.5.1): the item is not raised again before this
    /// time (90 days after the Keep).
    /// </summary>
    public DateTimeOffset? UnusedKeptUntil { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }

    /// <summary>Postgres <c>xmin</c>, the concurrency token of an editable aggregate root (data-model §2.1).</summary>
    public uint Version { get; set; }
}

/// <summary>Assistant version states (data-model §2.1).</summary>
public static class AssistantVersionStates
{
    public const string Draft = "draft";
    public const string Published = "published";
    public const string Superseded = "superseded";

    public static IReadOnlyList<string> All { get; } = [Draft, Published, Superseded];
}

/// <summary>
/// A starting point for new assistants (data-model <c>AssistantTemplates</c>, P2; admin design §4.5), maintained by the
/// platform team: its instructions, not-found texts and query steps are copied into a new assistant's first draft, and
/// no link is kept, so a later change to the template touches no assistant. Read only by <c>kalla-admin</c>.
/// </summary>
public sealed class AssistantTemplate
{
    public const int MaxName = 200;
    public const int MaxDescription = 500;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public required string Name { get; set; }
    public string Description { get; set; } = "";

    /// <summary>The instructions the first draft starts from.</summary>
    public string SystemPrompt { get; set; } = "";

    /// <summary>Not-found texts and contact links (<c>jsonb</c>, as <see cref="AssistantVersion.NotFound"/>).</summary>
    public string NotFound { get; set; } = "{}";

    /// <summary>Query steps (<c>jsonb</c>, as <see cref="AssistantVersion.QuerySteps"/>).</summary>
    public string QuerySteps { get; set; } = "{}";

    /// <summary>Offered when an assistant is created; an inactive template is kept but not offered.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The information class (<see cref="Kalla.Domain.Classification"/>) the create form preselects with this template, which
    /// the admin can change; null preselects none. Only a suggestion: the assistant's own class is what binds.
    /// </summary>
    public string? Classification { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// One of an assistant's test questions (data-model <c>AssistantTestQuestions</c>, admin design §7.4, P2): run against every
/// new published version and on demand. The set belongs to the assistant, not a version. Read only by <c>kalla-admin</c>.
/// </summary>
public sealed class AssistantTestQuestion
{
    /// <summary>V33: at most this many per assistant.</summary>
    public const int MaxPerAssistant = 30;
    public const int MaxText = 2_000;
    public const int MaxPhrase = 200;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssistantId { get; set; }
    public short Ordinal { get; set; }
    public required string Question { get; set; }

    /// <summary>Free text for the judge ("Ska hänvisa till kontaktcenter och inte ange någon avgift").</summary>
    public required string ExpectedBehaviour { get; set; }

    /// <summary>A document that should be cited (→ <c>content."Documents"</c>, no FK).</summary>
    public Guid? ExpectedDocumentId { get; set; }

    /// <summary>A phrase the answer should contain (case-insensitive, after Unicode normalisation).</summary>
    public string? ExpectedPhrase { get; set; }

    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public uint Version { get; set; }
}

/// <summary>
/// A version of an assistant's settings (<c>config."AssistantVersions"</c>, data-model §2.1): at most one open draft and
/// one published version per assistant; published and superseded rows are immutable. A draft carries its own stamps and
/// <c>xmin</c> token, so editing it never touches <see cref="Assistant"/>, and its rows do not bump the config version
/// (data-model §5). Collections, skills and direct tools are linked by id (a self-contained snapshot, §12.24).
/// </summary>
public sealed class AssistantVersion
{
    /// <summary>The most collections a version links (data-model §2.1).</summary>
    public const int MaxCollections = 20;

    /// <summary>The most skills a version links (data-model §2.1; tools design §3.4).</summary>
    public const int MaxSkills = 20;

    /// <summary>The most tools a version links directly (data-model §2.1; admin design V12).</summary>
    public const int MaxTools = 20;

    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssistantId { get; set; }
    public int Number { get; set; }
    public string State { get; set; } = AssistantVersionStates.Draft;

    /// <summary>The answer model; validated against the gateway's <c>/v1/models</c> at the level's ceiling. Required once published.</summary>
    public string? GatewayModel { get; set; }

    /// <summary>The instructions.</summary>
    public string SystemPrompt { get; set; } = "";

    /// <summary>Condense, retrieval, history and answer steps (<c>jsonb</c>, chat design §5–§6, §10.3, §15.2).</summary>
    public string QuerySteps { get; set; } = "{}";

    /// <summary>Not-found texts and contact links (<c>jsonb</c>, chat design §10.1); empty texts fall back to <c>Settings.Chat</c>.</summary>
    public string NotFound { get; set; } = "{}";

    /// <summary>
    /// The direct collections (≤ <see cref="MaxCollections"/>) with their topics (<c>jsonb</c>), the assistant's only knowledge;
    /// no foreign key.
    /// </summary>
    public IReadOnlyList<CollectionLink> CollectionLinks { get; set; } = [];

    public IReadOnlyList<Guid> LinkedCollectionIds() => CollectionLink.Ids(CollectionLinks);

    /// <summary>
    /// The linked skills (≤ <see cref="MaxSkills"/>, <c>jsonb</c>, P2; tools design §5.1 layer 3): always each skill's served
    /// version, less its excluded tools. No foreign key.
    /// </summary>
    public IReadOnlyList<SkillLink> Skills { get; set; } = [];

    /// <summary>
    /// The tools linked directly, without a skill (≤ <see cref="MaxTools"/>, <c>jsonb</c>, P2; tools design §5.1 layer 2, user
    /// 2026-11-30), each granted to the assistant's department (V12). No foreign key.
    /// </summary>
    public IReadOnlyList<ToolLink> Tools { get; set; } = [];

    public Guid? RestoredFromVersionId { get; set; }

    /// <summary>The latest <c>assistant-tests</c> run on this version (admin design §7.4, advisory; → <c>content."EvaluationRuns"</c>, no FK).</summary>
    public Guid? TestRunId { get; set; }
    public string? CreatedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public string? UpdatedBy { get; set; }
    public string? PublishedBy { get; set; }
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Postgres <c>xmin</c>: the draft's own concurrency token (admin design §4.3).</summary>
    public uint Version { get; set; }
}

/// <summary>
/// A collection an assistant version links (<c>AssistantVersions.CollectionLinks</c>, data-model §2.1): retrieval keeps the
/// collection's chunks that carry any of <see cref="Tags"/> (topics, in the chunk tag format of processing design §7); no
/// tags = the whole collection.
/// </summary>
public sealed record CollectionLink(Guid CollectionId, IReadOnlyList<string> Tags)
{
    /// <summary>The most topics a link carries (data-model §2.1; checked by the application).</summary>
    public const int MaxTags = 20;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public IReadOnlyList<string> Tags { get; init; } = Tags ?? [];

    public static CollectionLink Whole(Guid collectionId) => new(collectionId, []);

    public static IReadOnlyList<Guid> Ids(IEnumerable<CollectionLink> links) => [.. links.Select(l => l.CollectionId)];

    /// <summary>The stored form: <c>[{ "collectionId": uuid, "tags": [string] }]</c>.</summary>
    public static string Serialize(IEnumerable<CollectionLink> links) => JsonSerializer.Serialize(links, Json);

    public static IReadOnlyList<CollectionLink> ParseList(string json) => JsonSerializer.Deserialize<CollectionLink[]>(json, Json) ?? [];

    public bool Equals(CollectionLink? other) => other is not null && CollectionId == other.CollectionId && Tags.SequenceEqual(other.Tags);

    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.Add(CollectionId);
        foreach (var tag in Tags)
        {
            hash.Add(tag);
        }

        return hash.ToHashCode();
    }
}

/// <summary>Audience kinds. P1 uses <c>client</c> only (data-model §2.1); <c>department</c> and <c>group</c> come later.</summary>
public static class AssistantAudienceKinds
{
    public const string Client = "client";

    /// <summary>The kinds the schema accepts in P1.</summary>
    public static IReadOnlyList<string> All { get; } = [Client];
}

/// <summary>
/// Who may use an assistant (<c>config."AssistantAudiences"</c>, data-model §2.1): a client or department id, or a
/// group value. Saved through its <see cref="Assistant"/>.
/// </summary>
public sealed class AssistantAudience
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid AssistantId { get; set; }
    public string Kind { get; set; } = AssistantAudienceKinds.Client;

    /// <summary>The client or department id; null for a group.</summary>
    public Guid? SubjectId { get; set; }

    /// <summary>The group claim value; set for a group only (identity design §2.2).</summary>
    public string? GroupValue { get; set; }
}

/// <summary>Gateway model catalogue kinds (data-model §2.1).</summary>
public static class GatewayModelKinds
{
    public const string Model = "model";
    public const string Route = "route";

    public static IReadOnlyList<string> All { get; } = [Model, Route];
}

/// <summary>
/// What a gateway model row serves (data-model §2.1): the catalogue's <c>ModelKind</c> of the deployment; manual route rows
/// are <c>chat</c>. Only chat rows may be an assistant's model (V34) or a platform model setting (V32).
/// </summary>
public static class GatewayModelModelKinds
{
    public const string Chat = "chat";
    public const string Embedding = "embedding";

    /// <summary>A reranker on the gateway's optional <c>/v1/rerank</c> (gateway <c>ModelKind.Rerank</c>; B-16).</summary>
    public const string Rerank = "rerank";

    public static IReadOnlyList<string> All { get; } = [Chat, Embedding, Rerank];
}

/// <summary>Where a gateway model row or one of its values came from (data-model §2.1).</summary>
public static class GatewayModelSources
{
    public const string Catalog = "catalog";
    public const string Manual = "manual";

    public static IReadOnlyList<string> All { get; } = [Catalog, Manual];
}

/// <summary>
/// The gateway's model catalogue, synced every 5 minutes (<c>config."GatewayModels"</c>, data-model §2.1, admin design
/// §4.10). A route alias carries its targets' residencies and is servable at a ceiling when any target is within it.
/// </summary>
public sealed class GatewayModel
{
    public required string Name { get; set; }
    public string Kind { get; set; } = GatewayModelKinds.Model;

    /// <summary><c>chat</c>, <c>embedding</c> or <c>rerank</c> (<see cref="GatewayModelModelKinds"/>).</summary>
    public string ModelKind { get; set; } = GatewayModelModelKinds.Chat;

    /// <summary>The <c>x-fors-residency</c> values (<c>OnPrem</c>, <c>Eu</c>, <c>External</c>) the model or route's targets run at.</summary>
    public string[] Residencies { get; set; } = [];

    public string Source { get; set; } = GatewayModelSources.Catalog;
    public bool SupportsTools { get; set; }
    public string SupportsToolsSource { get; set; } = GatewayModelSources.Manual;
    /// <summary>The model's context window in tokens: from the gateway's <c>fors.context_window</c>, else manual (the Gateway models page).</summary>
    public int? ContextWindow { get; set; }

    /// <summary>
    /// The longest output the model produces, in tokens (Decisions "Answer length from the model"; chat design §6.3): the
    /// answer's <c>max_tokens</c> unless the assistant overrides it. From <c>fors.max_output_tokens</c>, else manual.
    /// </summary>
    public int? MaxOutputTokens { get; set; }

    /// <summary>
    /// Where <see cref="ContextWindow"/> and <see cref="MaxOutputTokens"/> come from (<see cref="GatewayModelSources"/>):
    /// <c>catalog</c> once <c>GET /v1/models</c> sends a limit for the model (then the sync sets both and the manual fields
    /// go), <c>manual</c> while it sends none.
    /// </summary>
    public string LimitsSource { get; set; } = GatewayModelSources.Manual;

    public decimal? InputPerMillionUsd { get; set; }
    public decimal? CachedInputPerMillionUsd { get; set; }
    public decimal? OutputPerMillionUsd { get; set; }
    public DateTimeOffset? SyncedAt { get; set; }
}
