using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Kalla.Domain.Retrieval;

namespace Kalla.Retrieval.Postgres;

/// <summary>
/// Which optional filter fragments a statement carries (knowledge design §6.2: appended only when present). <see cref="Topics"/>
/// comes from the scope's collection links, <see cref="Withheld"/> from its sources, the others from the request's filters.
/// </summary>
[Flags]
public enum FilterFragments
{
    None = 0,
    Tags = 1,
    DocumentTypes = 2,
    ModifiedAfter = 4,
    Topics = 8,
    Withheld = 16,
    All = Tags | DocumentTypes | ModifiedAfter | Topics | Withheld,
}

/// <summary>
/// The search vector statement K matches and ranks on (#509). <see cref="Stored"/> is production's: the generated
/// <c>SearchVector</c> column. <see cref="WithoutDecompounder"/> is the <c>hybrid-no-decompounder</c> evaluation variant's
/// (processing design §13.4): the generated column's expression with <c>"Text"</c> for <c>"SearchText"</c>, computed in
/// the statement.
/// </summary>
public enum KeywordVector
{
    Stored,
    WithoutDecompounder,
}

/// <summary>
/// The texts of statements K and V (knowledge design §6.2; data-model §3.3), one per variant: K or V × exact or
/// approximate × 2⁵ filter combinations, per profile and candidate depth. Parameters: <c>$1</c> the query search text (K) or the query
/// vector (V), <c>$2 uuid[]</c> the scope, <c>$3 text[]</c> the allowed levels, for K <c>$4 text[]</c> the stop lexemes, then
/// only the filters present (from <c>$4</c> in V, <c>$5</c> in K) in the order tags, document types, modified after, topic
/// links (two parallel arrays, collection ids and tags), withheld sources. The profile id, the dimensions and the candidate depth (<c>LIMIT</c>) are inlined literals from config (a
/// <see cref="Guid"/> and an <see cref="int"/>, never user input), so a generic plan still matches the per-profile
/// partial indexes; the vector is always a parameter. Texts are cached per variant, so each distinct text is one
/// auto-prepared statement per connection.
/// </summary>
public static class RetrievalStatements
{
    private static readonly ConcurrentDictionary<(char Kind, Guid Profile, int Dimensions, int Limit, FilterFragments Filters), string> Cache = new();

    public static FilterFragments FragmentsOf(SearchScope scope, RetrievalFilters? filters)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return (filters?.HasTags == true ? FilterFragments.Tags : 0)
            | (filters?.HasDocumentTypes == true ? FilterFragments.DocumentTypes : 0)
            | (filters?.HasModifiedAfter == true ? FilterFragments.ModifiedAfter : 0)
            | (scope.TopicLinks.Count > 0 ? FilterFragments.Topics : 0)
            | (scope.Withheld.Count > 0 ? FilterFragments.Withheld : 0);
    }

    /// <summary>
    /// K: chunks matching any lexeme of the query search text (<c>content.rag_or_query</c>, OR semantics), ranked by
    /// <c>ts_rank_cd</c>, on the partial GIN index (<c>"Kind" = 'child' AND "DeletedAt" IS NULL</c>). The query CTE is
    /// <c>MATERIALIZED</c>: inlined, a generic plan (auto-prepared statements) evaluates
    /// <c>rag_or_query(to_tsvector($1))</c> once per candidate row in the filter and in <c>ts_rank_cd</c>, which more
    /// than doubled K at 100k chunks (to-verify #5); materialised it runs once and feeds the GIN index scan.
    /// <c>$4</c> is the scope's keyword stop list (<see cref="SearchScope.KeywordStopLexemes"/>, empty for none): its
    /// lexemes are removed from the query vector before the OR, so a term in most chunks neither matches nor is ranked
    /// (knowledge design §6.2, §20). A query of stop lexemes only gives no query and no candidates, like stop words.
    /// <para>
    /// <paramref name="vector"/> picks the vector matched and ranked (<see cref="KeywordVector"/>). A computed vector still
    /// goes through the stored one's GIN index first: without the decompounder <c>SearchText</c> is <c>Text</c> with the
    /// compound parts appended, so the stored vector matches a superset of the chunks the computed one matches, and the
    /// computed vector is evaluated only for those.
    /// </para>
    /// </summary>
    public static string Keyword(Guid profileId, int limit, FilterFragments filters, KeywordVector vector = KeywordVector.Stored) =>
        Cache.GetOrAdd((vector == KeywordVector.Stored ? 'K' : 'N', profileId, 0, limit, filters), static key =>
        {
            var (match, rank) = key.Kind == 'K'
                ? ("", StoredSearchVector)
                : ($"\n      AND {WithoutDecompounderSearchVector} @@ q.tsq", WithoutDecompounderSearchVector);
            return $"""
            WITH q AS MATERIALIZED (
                SELECT content.rag_or_query(ts_delete(to_tsvector('swedish', $1), $4::text[])) AS tsq
            ), kw AS MATERIALIZED (
                SELECT c."Id", c."DocumentId", c."ChunkSetId", c."Ordinal", c."TextHash", c."CollectionId", c."Classification",
                       c."DocumentType", c."SourceModifiedAt",
                       ts_rank_cd({rank}, q.tsq)::double precision AS score
                FROM content."Chunks" c, q
                WHERE c."SearchVector" @@ q.tsq{match}
                  AND c."Kind" = 'child' AND c."DeletedAt" IS NULL
                  AND c."EmbeddingProfileId" = {ProfileLiteral(key.Profile)}
                  AND c."CollectionId" = ANY ($2)
                  AND c."Classification" = ANY ($3){Filters(key.Filters, first: 5)}
                ORDER BY score DESC, c."Id"
                LIMIT {Limit(key.Limit)}
            )
            SELECT kw."Id", kw."DocumentId", kw."ChunkSetId", kw."Ordinal", kw."TextHash", kw."CollectionId", kw."Classification",
                   kw."DocumentType", kw."SourceModifiedAt", kw.score, d."IdentityKind", d."IdentityHash", d."SourceId", d."Url"
            FROM kw JOIN content."Documents" d ON d."Id" = kw."DocumentId"
            """;
        });

    /// <summary>The generated column K searches in production (migration <c>IngestionSchema</c>).</summary>
    public const string StoredSearchVector = "c.\"SearchVector\"";

    /// <summary>
    /// The generated column's expression (<c>setweight(heading path, A) || setweight(search text, B)</c>, migration
    /// <c>IngestionSchema</c>) over <c>"Text"</c>: the chunk's search vector had the decompounder added no compound parts.
    /// </summary>
    public const string WithoutDecompounderSearchVector =
        """(setweight(to_tsvector('swedish'::regconfig, coalesce(c."HeadingPath", '')), 'A') || setweight(to_tsvector('swedish'::regconfig, c."Text"), 'B'))""";

    /// <summary>
    /// V, approximate: the profile's partial HNSW index on <c>("Embedding"::halfvec(N))</c> (data-model §3.2); the
    /// distance is the half-precision one the index orders by. HNSW settings are role defaults (§6.4), no <c>SET</c>.
    /// </summary>
    public static string VectorApproximate(Guid profileId, int dimensions, int limit, FilterFragments filters) =>
        Cache.GetOrAdd(('A', profileId, dimensions, limit, filters), static key =>
        {
            var distance = $"""c."Embedding"::halfvec({Dims(key.Dimensions)}) <=> $1::halfvec({Dims(key.Dimensions)})""";
            return Vector(key.Profile, key.Limit, key.Filters, distance, distance);
        });

    /// <summary>
    /// V, exact: full-precision distance, ordered by <c>distance + 0</c>, which is no index ordering, so the plan is the
    /// <c>IX_Chunks_CollectionId</c> B-tree and a top-N sort (knowledge design §6.4). The HNSW index is on the
    /// half-precision expression and cannot serve the <c>vector</c> operator either.
    /// </summary>
    public static string VectorExact(Guid profileId, int dimensions, int limit, FilterFragments filters) =>
        Cache.GetOrAdd(('E', profileId, dimensions, limit, filters), static key =>
            Vector(key.Profile, key.Limit, key.Filters, $"""(c."Embedding"::vector({Dims(key.Dimensions)}) <=> $1) + 0""", "distance"));

    /// <summary>
    /// Searchable child chunks per (profile, collection, tag set), for the exact/HNSW rule (§6.4; summed per collection
    /// and per profile in .NET, so a scope's share of its profile's index is known, and per link topics, so a link with
    /// topics counts only its tagged chunks: Decisions "M-2 open design calls"). One row per distinct <c>Tags</c> array of
    /// a collection; a null array is untagged.
    /// </summary>
    public const string CountChunks = """
        SELECT "EmbeddingProfileId", "CollectionId", "Tags", count(*)
        FROM content."Chunks"
        WHERE "DeletedAt" IS NULL AND "Kind" = 'child' AND "EmbeddingProfileId" IS NOT NULL
        GROUP BY 1, 2, 3
        """;

    /// <summary>
    /// The keyword stop list's statistics (knowledge design §6.2, §20): the rows the worker keeps in
    /// <c>content."KeywordStatistics"</c> (A-29). A small table (lexemes in at least 10 % of a collection's chunks), read
    /// every 10 minutes; kalla-api runs no <c>ts_stat</c> (#499 step 2).
    /// </summary>
    public const string KeywordStatistics = """
        SELECT "EmbeddingProfileId", "CollectionId", "Lexeme", "Ndoc", "ChunkCount"
        FROM content."KeywordStatistics"
        """;

    /// <summary>
    /// H: the hits and their section neighbours (knowledge design §6.3). <c>$1</c> hit ids, <c>$2</c> allowed levels,
    /// <c>$3</c> the neighbour radius (0 for <c>expand = none</c>: the hit row only), <c>$4</c> the scope. Re-checks
    /// scope, levels and <c>DeletedAt</c>, and that the hit's set is still its document's live set (a candidate whose set
    /// was swapped out between V and H drops out). Neighbours come only from that live set and with <c>DeletedAt</c> null,
    /// so a section never brings back a held, superseded or soft-deleted chunk; their level is not re-checked because every
    /// chunk of a set carries its document's level (the chunk writer, <c>ContentJobHandlers</c>). <c>Tags</c> is the chunk's topic
    /// tags as stored (processing §7; null for none): the hit's go on its result (chat design §9.7, §9.11).
    /// </summary>
    public const string Hits = """
        WITH hit AS (
            SELECT h."Id", h."ChunkSetId", h."Ordinal", h."HeadingPath"
            FROM content."Chunks" h
            JOIN content."Documents" hd ON hd."Id" = h."DocumentId"
                                       AND hd."LiveChunkSetId" = h."ChunkSetId"
            WHERE h."Id" = ANY ($1) AND h."Classification" = ANY ($2)
              AND h."DeletedAt" IS NULL AND h."CollectionId" = ANY ($4)
        )
        SELECT hit."Id" AS "HitId", n."Id", n."Ordinal", n."HeadingPath", n."Text", n."OverlapChars", n."TokenCount",
               n."Page", n."PageEnd", n."SourceModifiedAt", n."DocumentType", n."ChunkSetId", n."Tags"
        FROM hit
        JOIN LATERAL (
            SELECT n.* FROM content."Chunks" n
            WHERE n."ChunkSetId" = hit."ChunkSetId"
              AND n."Ordinal" BETWEEN hit."Ordinal" - $3 AND hit."Ordinal" + $3
              AND n."DeletedAt" IS NULL
              AND (n."HeadingPath" IS NOT DISTINCT FROM hit."HeadingPath"
                   OR starts_with(n."HeadingPath", hit."HeadingPath" || ' › '))
        ) n ON true
        ORDER BY hit."Id", n."Ordinal"
        """;

    /// <summary>
    /// D: the hits' documents (knowledge design §6.3). <c>$1</c> document ids, <c>$2</c> allowed levels, <c>$3</c> the
    /// ids of the sources the caller may see; <c>Visible</c> needs one of them and a live chunk set.
    /// </summary>
    public const string Documents = $"""
        SELECT {DocumentColumns}
        {DocumentChain}
        WHERE d."Id" = ANY ($1) AND d."Classification" = ANY ($2) AND d."DeletedAt" IS NULL
        """;

    /// <summary>
    /// The columns of a cited document (<c>HydratedDocument</c>, in this order; <c>$3</c> is the visible sources). An
    /// e-mail's attachment (knowledge design §10.3, connectors design §10) is visible only while the e-mails above it are
    /// live in its source at an allowed level (its access is its e-mail's), and reads its parent's title and the identity kind and
    /// URL of the e-mail at the top of the chain (depth is at most 2, so two joins reach it).
    /// </summary>
    public const string DocumentColumns = """
        d."Id", d."Title", d."Url", d."IdentityKind", d."MediaType", d."Language", d."SourceModifiedAt",
               d."FetchedAt", d."PageCount", d."SourceId", d."DisplayName",
               d."SourceId" = ANY ($3)
                 AND EXISTS (SELECT 1 FROM content."ChunkSets" cs
                             WHERE cs."Id" = d."LiveChunkSetId" AND cs."State" = 'live')
                 AND (d."ParentDocumentId" IS NULL OR p."Id" IS NOT NULL AND (p."ParentDocumentId" IS NULL OR g."Id" IS NOT NULL)) AS "Visible",
               d."ParentDocumentId", p."Title" AS "ParentTitle", p."DisplayName" AS "ParentDisplayName",
               CASE WHEN g."Id" IS NOT NULL THEN g."IdentityKind" ELSE p."IdentityKind" END AS "TopIdentityKind",
               CASE WHEN g."Id" IS NOT NULL THEN g."Url" ELSE p."Url" END AS "TopUrl"
        """;

    /// <summary>
    /// The document <c>d</c> with its parent <c>p</c> and the parent's parent <c>g</c>, each live in <c>d</c>'s source and at an allowed
    /// level (<c>$2</c>): an e-mail and its attachments are at two levels while the source's new one reaches them (engine design §15).
    /// </summary>
    public const string DocumentChain = """
        FROM content."Documents" d
        LEFT JOIN content."Documents" p ON p."Id" = d."ParentDocumentId" AND p."DeletedAt" IS NULL
                                         AND p."SourceId" = d."SourceId" AND p."Classification" = ANY ($2)
        LEFT JOIN content."Documents" g ON g."Id" = p."ParentDocumentId" AND g."DeletedAt" IS NULL
                                         AND g."SourceId" = d."SourceId" AND g."Classification" = ANY ($2)
        """;

    /// <summary>The texts the reranker scores (§6.7): searchable chunks in the scope at an allowed level.</summary>
    public const string Texts = """
        SELECT c."Id", c."Text"
        FROM content."Chunks" c
        WHERE c."Id" = ANY ($1) AND c."Classification" = ANY ($2) AND c."CollectionId" = ANY ($3) AND c."DeletedAt" IS NULL
        """;

    private static string Vector(Guid profile, int limit, FilterFragments filters, string distance, string orderBy) => $"""
        WITH vec AS MATERIALIZED (
            SELECT c."Id", c."DocumentId", c."ChunkSetId", c."Ordinal", c."TextHash", c."CollectionId", c."Classification",
                   c."DocumentType", c."SourceModifiedAt",
                   {distance} AS distance
            FROM content."Chunks" c
            WHERE c."EmbeddingProfileId" = {ProfileLiteral(profile)}
              AND c."DeletedAt" IS NULL
              AND c."CollectionId" = ANY ($2)
              AND c."Classification" = ANY ($3){Filters(filters, first: 4)}
            ORDER BY {orderBy}
            LIMIT {Limit(limit)}
        )
        SELECT vec."Id", vec."DocumentId", vec."ChunkSetId", vec."Ordinal", vec."TextHash", vec."CollectionId", vec."Classification",
               vec."DocumentType", vec."SourceModifiedAt", vec.distance, d."IdentityKind", d."IdentityHash", d."SourceId", d."Url"
        FROM vec JOIN content."Documents" d ON d."Id" = vec."DocumentId"
        """;

    /// <summary>
    /// The optional predicates, numbered from <paramref name="first"/> in the order tags, document types, modified after,
    /// topic links, withheld sources. The topic predicate keeps every chunk of a collection linked without topics (its id is in no pair) and,
    /// of a collection linked with topics, the chunks carrying one of its tags; the scope (<c>$2</c>) is unchanged. The withheld predicate
    /// leaves out the chunks of the documents of those sources, a primary-key lookup per chunk, and only in a scope that has such a source.
    /// </summary>
    private static string Filters(FilterFragments filters, int first)
    {
        var sql = new StringBuilder();
        var next = first;
        if (filters.HasFlag(FilterFragments.Tags))
        {
            sql.Append(CultureInfo.InvariantCulture, $"\n      AND c.\"Tags\" && ${next++}");
        }

        if (filters.HasFlag(FilterFragments.DocumentTypes))
        {
            sql.Append(CultureInfo.InvariantCulture, $"\n      AND c.\"DocumentType\" = ANY (${next++})");
        }

        if (filters.HasFlag(FilterFragments.ModifiedAfter))
        {
            sql.Append(CultureInfo.InvariantCulture, $"\n      AND c.\"SourceModifiedAt\" >= ${next++}");
        }

        if (filters.HasFlag(FilterFragments.Topics))
        {
            var (ids, tags) = (next++, next++);
            sql.Append(CultureInfo.InvariantCulture,
                $"\n      AND (c.\"CollectionId\" <> ALL (${ids}::uuid[]) OR EXISTS (SELECT 1 FROM unnest(${ids}::uuid[], ${tags}::text[]) AS l(cid, tag) WHERE l.cid = c.\"CollectionId\" AND l.tag = ANY (c.\"Tags\")))");
        }

        if (filters.HasFlag(FilterFragments.Withheld))
        {
            sql.Append(CultureInfo.InvariantCulture,
                $"\n      AND NOT EXISTS (SELECT 1 FROM content.\"Documents\" w WHERE w.\"Id\" = c.\"DocumentId\" AND w.\"SourceId\" = ANY (${next}::uuid[]))");
        }

        return sql.ToString();
    }

    private static string Limit(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 1000);
        return limit.ToString(CultureInfo.InvariantCulture);
    }

    private static string ProfileLiteral(Guid profileId) => "'" + profileId.ToString("D", CultureInfo.InvariantCulture) + "'::uuid";

    private static string Dims(int dimensions)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(dimensions, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(dimensions, 4000);
        return dimensions.ToString(CultureInfo.InvariantCulture);
    }
}
