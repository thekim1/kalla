using System.Collections.Immutable;
using System.Net;
using System.Runtime.CompilerServices;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Access;

/// <summary>An assistant's published version as the api sees it (<c>config."PublishedAssistantVersions"</c>; never a draft).</summary>
/// <remarks>
/// The chat fields (chat design §5–§10): <see cref="SystemPrompt"/>, <see cref="QuerySteps"/> and <see cref="NotFound"/> as
/// stored (<c>jsonb</c> text, parsed by the chat role), and <see cref="PublishedAt"/>.
/// </remarks>
public sealed record PublishedVersionEntry(Guid Id, int Number, string GatewayModel, IReadOnlyList<CollectionLink> CollectionLinks, string SystemPrompt = "",
    string QuerySteps = "{}", string NotFound = "{}", DateTimeOffset? PublishedAt = null)
{
    /// <summary>The linked collections' ids, without their topics.</summary>
    public IReadOnlyList<Guid> CollectionIds => CollectionLink.Ids(CollectionLinks);

    /// <summary>The linked skills in link order (<c>AssistantVersions.Skills</c>, P2; tools design §5.1 layer 3); empty: none.</summary>
    public IReadOnlyList<AssistantSkillLink> Skills { get; init; } = [];

    /// <summary>
    /// The tools linked directly, in link order (<c>AssistantVersions.Tools</c>, P2; tools design §5.1 layer 2, user 2026-11-30);
    /// empty: none.
    /// </summary>
    public IReadOnlyList<Guid> ToolIds { get; init; } = [];
}

/// <summary>An audience row (<c>AssistantAudiences</c>): <c>client</c> (P1), <c>department</c>/<c>group</c> (P2).</summary>
public sealed record AudienceEntry(string Kind, Guid? SubjectId, string? GroupValue);

/// <summary>
/// An assistant with its access fields, its published version (null: none yet) and its audiences. <see cref="GatewayKeyId"/>
/// is the assigned gateway key its turns run as (B-36, B-42), null for the service's credential key.
/// </summary>
public sealed record AssistantEntry(
    Guid Id, string Slug, string Name, string Classification, string HistoryMode, string State, Guid DepartmentId, Guid? OwnerTeamId,
    PublishedVersionEntry? Published, IReadOnlyList<AudienceEntry> Audiences, string? Description = null, string? ContactName = null,
    string? ContactEmail = null,
    int RetentionDays = 90,
    Guid? GatewayKeyId = null);

/// <summary>A collection: level, profile, settings, publication, deletion and its gateway key (data-model §2.1).</summary>
public sealed record CollectionEntry(
    Guid Id, string Slug, string Name, Guid DepartmentId, string Classification, Guid EmbeddingProfileId, string RetrievalSettings,
    DateTimeOffset? PublishedAt, bool Deleted, Guid? GatewayKeyId = null)
{
    /// <summary>
    /// A source of it comes from a site that is not open to everyone, or did until the last document of it was purged
    /// (<c>Sources.Closed</c>, deleted rows included).
    /// </summary>
    public bool Closed { get; init; }

    /// <summary><c>Collections.McpAllowedAt</c>: a platform admin let token callers search it although it is closed.</summary>
    public bool McpAllowed { get; init; }

    /// <summary>
    /// Whether a caller that gets the text itself (<c>/mcp</c>, the knowledge routes, a link they gave) may have it at all: not a closed
    /// collection until a platform admin allows it, whatever its audiences say. The text would go to another product's model.
    /// </summary>
    public bool OpenToTokenCallers => !Closed || McpAllowed;

    /// <summary>Live for the data plane: not deleted and published (knowledge design §4.5).</summary>
    public bool IsLive => !Deleted && PublishedAt is not null;
}

/// <summary>
/// A source of a collection. <see cref="WithheldFrom"/>: when its content leaves the answers, 90 days after a closed source's approval ended
/// (<see cref="SourceApprovalTerms.WithheldAfter"/>); null for an open source, or a closed one that was never approved.
/// </summary>
public sealed record SourceEntry(Guid Id, DateTimeOffset? WithheldFrom = null)
{
    public bool IsWithheld(DateTimeOffset now) => WithheldFrom <= now;
}

/// <summary>An embedding profile (data-model §2.1).</summary>
public sealed record EmbeddingProfileEntry(
    Guid Id, string Name, string GatewayModel, int Dimensions, Residency MaxResidency, string State, string? CanaryText, bool RequestDimensions = false)
{
    /// <summary>The <c>dimensions</c> to send on an embedding call (#142), or null when the profile must not send it.</summary>
    public int? DimensionsParameter => RequestDimensions ? Dimensions : null;
}

/// <summary>
/// A gateway model's limits from the <c>GatewayModels</c> mirror (Decisions "Answer length from the model"; chat design §6.3):
/// null when unknown.
/// </summary>
public sealed record ModelLimitsEntry(int? ContextWindow, int? MaxOutputTokens);

/// <summary>
/// A gateway model's prices per million tokens from the <c>GatewayModels</c> mirror, for the estimate of a call the gateway
/// gave no cost for (chat design §8.3): null when unknown.
/// </summary>
public sealed record ModelPricesEntry(decimal? InputPerMillionUsd, decimal? CachedInputPerMillionUsd, decimal? OutputPerMillionUsd);

/// <summary>
/// A row of the gateway keys mirror (<c>config."GatewayKeys"</c>, data-model §2.1) as chat's step 7 needs it (chat design §3.6):
/// its status, whether its owner is active and whether the gateway calls it usable.
/// </summary>
public sealed record GatewayKeyEntry(Guid Id, string Status, bool OwnerActive, bool Usable)
{
    /// <summary>
    /// Why the key cannot be used now, as the admin's V39 (only <c>Active</c> is usable): <c>disabled</c>, <c>expired</c>,
    /// <c>revoked</c>, <c>not_active</c> (another status), <c>owner_inactive</c> or <c>unusable</c> (no residency in common); null when usable.
    /// </summary>
    public string? UnusableReason => Status switch
    {
        "Active" when !OwnerActive => "owner_inactive",
        "Active" when !Usable => "unusable",
        "Active" => null,
        "Disabled" => "disabled",
        "Expired" => "expired",
        "Revoked" => "revoked",
        _ => "not_active",
    };
}

/// <summary>A level's data-protection policy fields the policy needs (identity §4.3 step 9).</summary>
public sealed record LevelPolicyEntry(string Classification, IReadOnlyList<string> AllowedHistoryModes, bool ClientsWithoutHistoryOnly);

/// <summary>
/// The config snapshot decisions are made on (identity design §4.2, data-model §5): everything the policy and the
/// knowledge role read from <c>config</c>, at one version. Built once per config version and never changed.
/// </summary>
public sealed record PolicySnapshot(
    long Version,
    IReadOnlyDictionary<Guid, ClientEntry> Clients,
    IReadOnlyDictionary<Guid, AssistantEntry> Assistants,
    IReadOnlyDictionary<Guid, CollectionEntry> Collections,
    IReadOnlyDictionary<Guid, IReadOnlyList<SourceEntry>> SourcesByCollection,
    IReadOnlyDictionary<Guid, EmbeddingProfileEntry> EmbeddingProfiles,
    IReadOnlyDictionary<string, LevelPolicyEntry> LevelPolicies,
    IReadOnlyDictionary<Guid, string> DepartmentNames,
    string? RetrievalSettings,
    string? ChatSettings = null)
{
    private static readonly ConditionalWeakTable<IReadOnlyDictionary<Guid, CollectionEntry>, IReadOnlyDictionary<string, CollectionEntry>> BySlug = new();

    /// <summary>
    /// Collections by slug, built once per <see cref="Collections"/> instance: keyed on the dictionary rather than stored
    /// in the record, so a <c>with</c> copy that replaces the collections never carries a stale index. A slug is unique
    /// among the collections that are not deleted (data-model §2.1), so a deleted one may share it with a new one: the one
    /// not deleted wins. A slug only deleted collections have still resolves, so the policy refuses it with its own
    /// reason (identity §4.3 step 5).
    /// </summary>
    public IReadOnlyDictionary<string, CollectionEntry> CollectionsBySlug =>
        BySlug.GetValue(Collections, static c => c.Values.OrderBy(e => e.Deleted).GroupBy(e => e.Slug, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal));

    /// <summary>
    /// The sources of <paramref name="collectionId"/> whose content answers at <paramref name="now"/>. The time is asked for, since a closed
    /// source's content leaves the answers with no change of the configuration.
    /// </summary>
    public IEnumerable<Guid> SourcesOf(Guid collectionId, DateTimeOffset now) =>
        SourcesByCollection.GetValueOrDefault(collectionId, []).Where(s => !s.IsWithheld(now)).Select(s => s.Id);

    /// <summary>The sources of <paramref name="collectionId"/> whose content is out of the answers at <paramref name="now"/>.</summary>
    public IEnumerable<Guid> WithheldOf(Guid collectionId, DateTimeOffset now) =>
        SourcesByCollection.GetValueOrDefault(collectionId, []).Where(s => s.IsWithheld(now)).Select(s => s.Id);

    /// <summary>
    /// <c>Sources.DemoteRules</c> (jsonb, the crawl's <c>demote</c> list) by source id, for sources that have some
    /// (knowledge design §6.5; weakness review §3). Compiled by the knowledge role once per version.
    /// </summary>
    public IReadOnlyDictionary<Guid, string> DemoteRules { get; init; } = new Dictionary<Guid, string>();

    /// <summary>
    /// <c>Settings.TrustedProxies</c>, parsed (invalid entries skipped): the reverse proxies whose <c>X-Forwarded-For</c> the
    /// api believes (identity §1.2, as the admin's and the gateway's). Empty = the connection address is the client.
    /// </summary>
    public ImmutableArray<IPNetwork> TrustedProxies { get; init; } = [];

    /// <summary>
    /// <c>CollectionAudiences</c> by collection id (knowledge design §4.2): which token callers may search a collection
    /// directly. A collection without rows is reached only by <c>internal</c> clients, download grants and assistants.
    /// </summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<AudienceEntry>> CollectionAudiences { get; init; } = new Dictionary<Guid, IReadOnlyList<AudienceEntry>>();

    /// <summary>The known limits of the mirror's models by name; a model without any is absent (chat design §6.3).</summary>
    public IReadOnlyDictionary<string, ModelLimitsEntry> ModelLimits { get; init; } = new Dictionary<string, ModelLimitsEntry>(StringComparer.Ordinal);

    /// <summary>The gateway keys mirror by id (chat design §3.6, step 7); a key missing here is unusable.</summary>
    public IReadOnlyDictionary<Guid, GatewayKeyEntry> GatewayKeys { get; init; } = new Dictionary<Guid, GatewayKeyEntry>();

    /// <summary>The known prices of the mirror's models by name; a model without any is absent (chat design §8.3).</summary>
    public IReadOnlyDictionary<string, ModelPricesEntry> ModelPrices { get; init; } = new Dictionary<string, ModelPricesEntry>(StringComparer.Ordinal);

    /// <summary>Skills, tool servers, tools and their definitions (tools design §4.1, §5); empty until they are loaded.</summary>
    public ToolCatalog ToolCatalog { get; init; } = ToolCatalog.Empty;

    /// <summary>An empty snapshot (before the first load; every decision refuses).</summary>
    public static PolicySnapshot Empty { get; } = new(-1, new Dictionary<Guid, ClientEntry>(), new Dictionary<Guid, AssistantEntry>(),
        new Dictionary<Guid, CollectionEntry>(), new Dictionary<Guid, IReadOnlyList<SourceEntry>>(), new Dictionary<Guid, EmbeddingProfileEntry>(),
        new Dictionary<string, LevelPolicyEntry>(StringComparer.Ordinal), new Dictionary<Guid, string>(), null);
}
