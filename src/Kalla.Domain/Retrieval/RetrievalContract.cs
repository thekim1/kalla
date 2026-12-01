namespace Kalla.Domain.Retrieval;

/// <summary>Section expansion (knowledge design §9).</summary>
public enum ExpandMode { None, Section }

/// <summary>Who asks, for the action checked and for metrics.</summary>
public enum RetrievalPurpose { Chat, Http, Mcp, TestPanel }

/// <summary>
/// A retrieval (knowledge design §2.2, §3.1). <c>AssistantId</c> (chat, <c>rag-internal</c>) searches the published
/// version's collections (§4.2); <c>CollectionIds</c> narrows, each must be visible (404 otherwise); <c>RunId</c> is sent
/// to the gateway as <c>x-fors-run-id</c> (chat: the message id). <c>RerankCeiling</c> asks for the rerank call (knowledge design
/// §6.7) at that ceiling with <c>Reranker</c>: chat passes the turn's ceiling and the assistant's reranker when the assistant
/// reranks; null (every other caller) keeps the fused order. <c>Topics</c> (chat only: <c>kalla.topics</c>, chat design §3.8) narrows the
/// assistant's links for this search (§4.2): a link with topics keeps those also asked for and leaves the scope when none is, a
/// link without topics gets the asked ones; null or empty leaves the links as they are; ignored without <c>AssistantId</c>.
/// </summary>
public sealed record RetrievalRequest(
    string Query,
    Guid? AssistantId,
    IReadOnlyList<Guid>? CollectionIds,
    int TopK = 10,
    RetrievalMode Mode = RetrievalMode.Hybrid,
    RetrievalFilters? Filters = null,
    ExpandMode Expand = ExpandMode.None,
    RetrievalPurpose Purpose = RetrievalPurpose.Chat,
    bool AllowDegraded = true,
    Guid? RunId = null,
    Residency? RerankCeiling = null,
    RerankerKind Reranker = RerankerKind.ChatModel,
    IReadOnlyList<string>? Topics = null);

/// <summary>
/// Which reranker a search asks for (B-16; Decisions "Rerank pulled forward", "Gateway release 1 and shared Keycloak as
/// built"): <see cref="ChatModel"/>, a listwise rerank through the gateway's chat endpoint with
/// <c>Settings.Retrieval.rerankModel</c>; <see cref="Gateway"/>, the gateway's <c>/v1/rerank</c> with
/// <c>Settings.Retrieval.gatewayRerankModel</c>. Rerank is optional: with the kind's model unset no call is made.
/// </summary>
public enum RerankerKind { ChatModel, Gateway }

/// <summary>The <c>QuerySteps.retrieval.rerank</c> values of an assistant (absent is off).</summary>
public static class RerankerKinds
{
    public const string Off = "off";
    public const string ChatModel = "chat";
    public const string Gateway = "gateway";

    public static IReadOnlyList<string> All { get; } = [Off, ChatModel, Gateway];

    /// <summary>The kind of a stored value; null for <c>off</c>, absent or anything else.</summary>
    public static RerankerKind? Parse(string? value) => value switch
    {
        ChatModel => RerankerKind.ChatModel,
        Gateway => RerankerKind.Gateway,
        _ => null,
    };

    public static string ToValue(RerankerKind kind) => kind == RerankerKind.Gateway ? Gateway : ChatModel;
}

/// <summary>Stage milliseconds, for metrics and the test panel (never in production response headers, §3.2).</summary>
public sealed record RetrievalTimings(double PolicyMs, double KeywordMs, double EmbeddingMs, double VectorMs, double HydrateMs, double TotalMs);

/// <summary>
/// A citation (knowledge design §10.1, JSON <c>document</c>). <c>SourceType</c>: <c>web</c> (<c>url</c>), <c>file</c>
/// (<c>upload</c>), <c>sharepoint</c> (P2). <c>DownloadUrl</c>: the grant link of a document without a public URL (§4.6),
/// null for <c>url</c> documents. <c>Modified</c>: when the source last changed by its own date, the chunk's
/// <c>SourceModifiedAt</c>, else the document's, else for an upload its upload time (<c>FetchedAt</c>); null for a crawled
/// page that states no date. <c>Checked</c>: a crawled page's <c>FetchedAt</c>, the last crawl run that confirmed it; null
/// for an upload (Decisions "Source dates on citations"). <c>Parent</c>: the e-mail an attachment was attached to (§10.3);
/// null for every other document. An attachment's <c>Url</c>, <c>DownloadUrl</c> and <c>SourceType</c> follow the e-mail
/// at the top of its chain.
/// </summary>
public sealed record Citation(
    Guid Id, string Title, string? DisplayName, string? Url, string? DownloadUrl, string SourceType, string? DocumentType, string? MediaType,
    string? Language, DateTimeOffset? Modified, DateTimeOffset? Checked = null, CitationParent? Parent = null);

/// <summary>The e-mail an attachment was attached to (knowledge design §10.1 <c>parent</c>): its id and its title, the subject.</summary>
public sealed record CitationParent(Guid Id, string Title);

/// <summary>
/// Macro-enabled Office files (parser design §3.1; knowledge design §3.5): read as text, never served. Every macro-enabled
/// OOXML type has <c>macroEnabled</c> in its name (<c>.docm</c>, <c>.xlsm</c>, <c>.pptm</c>, the templates and add-ins,
/// <c>.xlsb</c>), and the worker's sniffer names an unknown one <c>application/vnd.ms-office.macroenabled</c>.
/// </summary>
public static class MacroEnabledMediaTypes
{
    public static bool Contains(string? mediaType) => mediaType is not null && mediaType.Contains("macroenabled", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// One result (knowledge design §2.2): the chunk text without its heading prefix, scores and citation, and the chunk's topic
/// <see cref="Tags"/> as stored (processing design §7; empty for none), which the chat extension shows (chat design §9.7, §9.11).
/// </summary>
public sealed record RetrievedChunk(
    int Rank, Guid ChunkId, Guid DocumentId, byte[] TextHash, string Text, string HeadingPath, int? Page, int? PageEnd, double Score,
    ChunkScores Scores, int? SectionRef, Guid CollectionId, string CollectionSlug, string Level, Citation Citation)
{
    public IReadOnlyList<string> Tags { get; init; } = [];
}

/// <summary>An expanded section (knowledge design §9); empty unless <see cref="ExpandMode.Section"/>.</summary>
public sealed record SectionText(
    int Id, Guid DocumentId, string HeadingPath, string Text, int TokenEstimate, int? PageStart, int? PageEnd, IReadOnlyList<Guid> ChunkIds, bool Truncated);

/// <summary>
/// The outcome of a retrieval (knowledge design §2.2). <c>SearchedTopics</c>: with <see cref="RetrievalRequest.Topics"/>, the
/// asked topics that at least one searched link searched, in the request's order (chat design §3.8); null without.
/// </summary>
public sealed record RetrievalResult(
    IReadOnlyList<RetrievedChunk> Results,
    IReadOnlyList<SectionText> Sections,
    Coverage Coverage,
    string? Degraded,
    long ConfigVersion,
    RetrievalTimings Timings,
    IReadOnlyList<string>? SearchedTopics = null);

/// <summary>
/// A document's citation plus its page count (<c>GET /v1/documents/{id}</c>, §3.4). <c>ContentServed</c>: its stored original
/// is served (§3.5), so a grant's link may be shown.
/// </summary>
public sealed record DocumentInfo(Citation Citation, int? PageCount, Guid CollectionId, string CollectionSlug, bool ContentServed = false);

/// <summary>A collection the caller may search (<c>GET /v1/collections</c>, §3.3).</summary>
public sealed record CollectionInfo(Guid Id, string Slug, string Name, string Classification, string? Department, DateTimeOffset? PublishedAt);

/// <summary>Stable problem codes of the knowledge routes (knowledge design §3.6).</summary>
public static class KnowledgeCodes
{
    public const string InvalidRequest = "invalid_request";
    public const string AssistantIdNotAllowed = "assistant_id_not_allowed";
    public const string CollectionNotFound = "collection_not_found";
    public const string NotFound = "not_found";
    public const string EmbeddingUnavailable = "embedding_unavailable";
    public const string SearchUnavailable = "search_unavailable";
    public const string ContentNotServed = "content_not_served";
    public const string ContentUnavailable = "content_unavailable";
    public const string GrantInvalid = "grant_invalid";
    public const string GrantExpired = "grant_expired";
}

/// <summary>
/// A refused retrieval (knowledge design §2.2): the HTTP routes answer it as a problem with <see cref="Code"/>; the chat
/// role translates it (404 → <c>model_not_found</c>).
/// </summary>
public sealed class RetrievalDeniedException(int status, string code, string? subject = null)
    : Exception($"Retrieval refused: {status} {code}.")
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    /// <summary>What the caller sent and may see echoed (an invisible slug, §4.4); never a hidden name.</summary>
    public string? Subject { get; } = subject;

    /// <summary>The real reason behind a 404 <c>not_found</c>, for event 5002 only; never sent to the caller (§4.4, §4.6).</summary>
    public string? Reason { get; init; }

    /// <summary>For events 5002/5005: the policy step that denied (<c>7</c> = ceiling), when the policy decided.</summary>
    public string? Step { get; init; }

    /// <summary>For events 5002/5005: <c>collection</c>, <c>assistant</c> or <c>document</c>, and its id.</summary>
    public string? ResourceType { get; init; }

    public string? ResourceId { get; init; }

    /// <summary>For events 5002/5005: the action asked for (<c>Search</c>, <c>Chat</c>, <c>ReadDocument</c>).</summary>
    public string? Action { get; init; }

    /// <summary>An explicit denial that events 5002/5005 record (a policy decision, an invisible requested resource, a grant re-check).</summary>
    public bool IsAccessDenial => Reason is not null && ResourceType is not null;
}
