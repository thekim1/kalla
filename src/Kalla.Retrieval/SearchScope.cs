namespace Kalla.Retrieval;

/// <summary>
/// What a search may see, resolved by the caller (knowledge design §2.1): the core reads no config and knows no
/// principals. The knowledge role passes the caller's visible, published collections and allowed levels; the
/// evaluator one collection with every level (processing §13.5).
/// </summary>
/// <param name="EmbeddingProfileId">
/// The profile of every collection in the scope. It is inlined into the statements as a literal (data-model §3.3), so
/// it must come from config, never from user input; a <see cref="Guid"/> cannot carry SQL.
/// </param>
/// <param name="Dimensions">The profile's <c>Dimensions</c> (README §1: from the profile row, not a constant).</param>
/// <param name="Collections">The searched collections with their resolved settings.</param>
/// <param name="AllowedLevels">The levels the caller may see (defence in depth on every statement).</param>
/// <param name="Platform">The platform values of <c>Settings.Retrieval</c>.</param>
public sealed record SearchScope(
    Guid EmbeddingProfileId,
    int Dimensions,
    IReadOnlyList<CollectionInScope> Collections,
    IReadOnlyList<string> AllowedLevels,
    RetrievalPlatformSettings Platform)
{
    public IReadOnlyList<Guid> CollectionIds { get; } = [.. Collections.Select(c => c.CollectionId)];

    /// <summary>
    /// One (collection, tag) pair per topic of a collection linked with topics (knowledge design §6.2); a collection
    /// without topics adds none and is searched whole.
    /// </summary>
    public IReadOnlyList<(Guid CollectionId, string Tag)> TopicLinks { get; } =
        [.. Collections.SelectMany(c => c.Topics.Distinct(StringComparer.Ordinal).Select(tag => (c.CollectionId, tag)))];

    /// <summary>
    /// The sources whose content is out of the answers: closed ones that nobody has approved, or approved again, for 90 days, or that a platform
    /// admin took out (<see cref="Domain.Entities.SourceApprovalTerms.WithheldFrom"/>). Nothing of them is a candidate, so nothing of them reaches a ranking,
    /// a reranker or the coverage. Every caller says which there are; none is said, not left out.
    /// </summary>
    public required IReadOnlyList<Guid> Withheld { get; init; }

    /// <summary>The compiled <c>demote</c> patterns of the scope's sources that have any (<see cref="DemoteAdjuster"/>).</summary>
    public IReadOnlyDictionary<Guid, IReadOnlyList<DemotePattern>> Demote { get; init; } = new Dictionary<Guid, IReadOnlyList<DemotePattern>>();

    /// <summary>
    /// The keyword stop list: lexemes statement K drops from the query (knowledge design §6.2, §20; Decisions "Keyword stop
    /// list before the pilot crawl"). <see cref="RetrievalEngine"/> sets it from <see cref="ScopeSizeCache.StopLexemesAsync"/>;
    /// callers leave it empty.
    /// </summary>
    public IReadOnlyList<string> KeywordStopLexemes { get; init; } = [];

    /// <summary>
    /// The settings that act on the whole ranking (weights, candidate depth, per-document cap): the collections' values
    /// when all agree, else the platform defaults (knowledge design §6.5: one coherent ranking).
    /// </summary>
    public RetrievalSettings Ranking
    {
        get
        {
            if (Collections.Count == 0)
            {
                return Platform.Defaults;
            }

            var first = Collections[0].Settings;
            var agree = Collections.All(c =>
                c.Settings.VectorWeight.Equals(first.VectorWeight) && c.Settings.KeywordWeight.Equals(first.KeywordWeight) &&
                c.Settings.Candidates == first.Candidates && c.Settings.MaxChunksPerDocument == first.MaxChunksPerDocument);
            return agree ? first : Platform.Defaults;
        }
    }

    /// <summary>Throws when the scope cannot be searched as given.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Dimensions, 1, nameof(Dimensions));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(Dimensions, 4000, nameof(Dimensions));
        if (EmbeddingProfileId == Guid.Empty)
        {
            throw new ArgumentException("The scope needs its embedding profile.", nameof(EmbeddingProfileId));
        }

        if (CollectionIds.Distinct().Count() != CollectionIds.Count)
        {
            throw new ArgumentException("A collection appears twice in the scope.", nameof(Collections));
        }
    }
}

/// <summary>One searched collection and its resolved <c>RetrievalSettings</c>.</summary>
public sealed record CollectionInScope(Guid CollectionId, RetrievalSettings Settings)
{
    /// <summary>
    /// The topic tags of the collection's link (knowledge design §4.2): only chunks carrying one of them are searched;
    /// empty = the whole collection.
    /// </summary>
    public IReadOnlyList<string> Topics { get; init; } = [];
}
