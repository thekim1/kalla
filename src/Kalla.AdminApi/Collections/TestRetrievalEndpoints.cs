using System.ComponentModel.DataAnnotations;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Kalla.Answering;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Retrieval;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Persistence;
using Kalla.Retrieval;
using Kalla.Retrieval.Postgres;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Handbook;

namespace Kalla.AdminApi.Collections;

/// <summary>
/// The retrieval-only test panel (admin design §4.5 "Collections and retrieval", §4.9): one collection, published or not,
/// searched as the knowledge role searches it (<see cref="RetrievalEngine"/> with the collection's resolved settings, its
/// sources' <c>demote</c> patterns and every level), hydrated, and shown with the per-list scores and coverage. Nothing is
/// stored; no audit entry and no 6007 (the content is the caller's own department's, §4.9). The query embedding runs at
/// the profile's residency ceiling with the in-process cache only, keyed with a per-process random key (§4.9).
/// </summary>
public static class TestRetrievalEndpoints
{
    /// <summary>The candidate text shown per hit (§4.9: 600 characters, expandable through the document's chunks).</summary>
    public const int TextLength = 600;

    public static RouteGroupBuilder MapTestRetrieval(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapPost("/collections/{id:guid}/test-retrieval", async (Guid id, TestRetrievalRequest request, AdminContext admin, AdminRetrieval retrieval,
                    CancellationToken ct) =>
                await retrieval.RunAsync(admin, id, request, ct))
            // Nothing is stored: a platform admin also tests the handbook's search (admin design §19.3 mirrors this core).
            .WithTags("Collections").RequireAuthorization(AdminPolicies.EditOrEditPipelines).WithName("TestRetrieval").WithMetadata(new AllowsBuiltInHandbookAttribute())
            .WithSummary("Search one collection (also unpublished) as the knowledge role does; nothing is stored");
        return api;
    }
}

/// <summary>The search core for the admin's retrieval test, on the process's one data source (issue #22).</summary>
public sealed class AdminRetrieval(NpgsqlDataSource dataSource, IHttpClientFactory clients, TimeProvider time, ILogger<GatewayQueryEmbedder> logger,
    IConfiguration configuration, ILogger<ChatModelReranker> rerankLogger, ILogger<GatewayReranker> gatewayRerankLogger) : IDisposable
{
    private readonly PostgresHydrator _hydrator = new(dataSource);
    private readonly RetrievalEngine _engine = CreateEngine(dataSource, new PostgresHydrator(dataSource),
        new RerankRouter(new ChatModelReranker(clients, ChatModelReranker.HttpClientName, rerankLogger),
            new GatewayReranker(clients, ChatModelReranker.HttpClientName, gatewayRerankLogger)),
        configuration.GetSection("Retrieval").Get<RetrievalEngineOptions>() ?? new RetrievalEngineOptions());

    /// <summary>
    /// The search core, shared with the test panel's knowledge service (<see cref="AdminTestPanel"/>): the panel reranks as
    /// chat does when the tested assistant reranks, with its <see cref="ChatModelReranker"/> or <see cref="GatewayReranker"/>
    /// (<c>Retrieval:RerankTimeout</c>, <c>Retrieval:GatewayRerankTimeout</c>, §6.7) and not at all while the platform has
    /// no model for it.
    /// </summary>
    public RetrievalEngine Engine => _engine;

    public PostgresHydrator Hydrator => _hydrator;

    public GatewayQueryEmbedder Embedder => _embedder;

    // §4.9: query embeddings use the in-process cache only, keyed with a per-process random key. Their limits are the Retrieval
    // section's, as in kalla-api (Retrieval:AttemptTimeout, Retrieval:TotalTimeout).
    private readonly GatewayQueryEmbedder _embedder = new(clients, configuration.GetSection("Retrieval").Get<QueryEmbeddingOptions>() ?? new QueryEmbeddingOptions(),
        RandomNumberGenerator.GetBytes(32), time, logger);

    private static RetrievalEngine CreateEngine(NpgsqlDataSource dataSource, PostgresHydrator texts, IReranker reranker, RetrievalEngineOptions options)
    {
        var index = new PostgresSearchIndex(dataSource);
        return new RetrievalEngine(index, new ScopeSizeCache(index, TimeProvider.System), options, reranker, texts);
    }

    public async Task<TestRetrievalResult> RunAsync(AdminContext admin, Guid id, TestRetrievalRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(request);
        // A read: for a platform admin also the built-in handbook (the core its search mirrors, admin design §19.3).
        var collection = await CollectionEndpoints.Readable(admin).AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var run = await SearchAsync(admin.Db, collection, request.Question, request.TopK, request.Mode, ct);
        var candidates = run.Hits.Select((h, i) => new TestRetrievalCandidate(i + 1, h.Document.Id, h.Chunk.ChunkId, h.Document.Title ?? h.Document.DisplayName,
                h.Document.Url, h.Document.DisplayName, h.Chunk.HeadingPath,
                h.Chunk.Text.Length <= TestRetrievalEndpoints.TextLength ? h.Chunk.Text : h.Chunk.Text[..TestRetrievalEndpoints.TextLength],
                h.Chunk.Text.Length > TestRetrievalEndpoints.TextLength, h.Hit.Scores.VectorDistance, h.Hit.Scores.VectorRank, h.Hit.Scores.KeywordScore,
                h.Hit.Scores.KeywordRank, h.Hit.Scores.Fused, h.Hit.Score))
            .ToList();
        var search = run.Search;
        return new TestRetrievalResult(new TestRetrievalTarget(id, collection.Name, collection.PublishedAt is not null), search.NormalizedQuery, search.Coverage,
            search.Degraded, candidates, search.Timings);
    }

    /// <summary>
    /// The search core (admin design §4.9), for a <paramref name="collection"/> the caller has already decided may be read: its embedding
    /// profile and resolved settings, its sources' <c>demote</c> patterns, every level; the query embedding as the collection's gateway key
    /// (B-42) at the profile's ceiling; the hits hydrated, a stale one dropped. Also the handbook search's (<see cref="HandbookSearch"/>,
    /// §19.3), which is why it returns the gateway calls' usage. Throws the route's faults: <c>no_embedding_profile</c>,
    /// <c>gateway_key_missing</c>, <c>search_unavailable</c>, and <c>invalid_value</c> on <c>question</c>.
    /// </summary>
    public async Task<AdminRetrievalRun> SearchAsync(RagDbContext db, Collection collection, string question, int topK, RetrievalMode mode, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(collection);
        var id = collection.Id;
        var profile = await db.EmbeddingProfiles.AsNoTracking().Where(p => p.Id == collection.EmbeddingProfileId)
            .Select(p => new EmbeddingProfileEntry(p.Id, p.Name, p.GatewayModel, p.Dimensions, p.MaxResidency, p.State, p.CanaryText, p.RequestDimensions))
            .SingleOrDefaultAsync(ct) ?? throw AdminFaults.Of(AdminErrorCodes.NoEmbeddingProfile);
        var platform = RetrievalSettingsResolver.Platform(await db.Settings.AsNoTracking().Select(s => s.Retrieval).SingleOrDefaultAsync(ct));
        var settings = RetrievalSettingsResolver.Collection(platform, collection.RetrievalSettings);
        var sources = await db.Sources.AsNoTracking().Where(s => s.CollectionId == id && s.DeletedAt == null)
            .Select(s => new { s.Id, s.DemoteRules, s.ClosedAt, s.ApprovedUntil, s.WithheldAt }).ToListAsync(ct);
        // As the knowledge role: what is out of the answers is out of the test of them.
        var withheld = sources.Where(s => SourceApprovalTerms.WithheldFrom(s.ClosedAt, s.ApprovedUntil, s.WithheldAt) <= time.GetUtcNow()).Select(s => s.Id).ToList();
        var scope = new SearchScope(profile.Id, profile.Dimensions, [new CollectionInScope(id, settings)], Classification.All, platform)
        {
            Withheld = withheld,
            Demote = sources.Select(s => (s.Id, Patterns: DemoteAdjuster.Compile(s.DemoteRules))).Where(s => s.Patterns.Count > 0)
                .ToDictionary(s => s.Id, s => s.Patterns),
        };

        SearchResult search;
        GatewayCallUsage? embedding = null;
        // B-42 (cost-attribution §4.1): the query embedding runs as the collection's gateway key.
        using var acting = GatewayCallScope.Begin(new GatewayCall(collection.GatewayKeyId, CollectionId: collection.Id));
        try
        {
            search = await _engine.SearchAsync(new SearchRequest(question, scope, topK, mode,
                Embed: mode == RetrievalMode.Keyword ? null : async (query, token) =>
                {
                    var embedded = await _embedder.EmbedAsync(profile, query, null, token);
                    embedding = embedded.Usage;
                    return embedded.Vector;
                }), ct);
        }
        catch (GatewayKeyMissingException missing)
        {
            // A configuration gap of this process (#237): said as such, not as an outage.
            throw AdminFaults.Of(AdminErrorCodes.GatewayKeyMissing,
                new Dictionary<string, string> { ["model"] = profile.GatewayModel, ["ceiling"] = ResidencyCeiling.ToHeader(missing.Ceiling) });
        }
        catch (Exception ex) when (ex is SearchUnavailableException or QueryEmbeddingUnavailableException)
        {
            throw AdminFaults.Of(AdminErrorCodes.SearchUnavailable);
        }
        catch (ArgumentException)
        {
            throw AdminFaults.Field("question", AdminErrorCodes.InvalidValue);
        }

        var hydration = await _hydrator.HydrateAsync(new HydrationRequest([.. search.Hits.Select(h => h.Candidate.ChunkId)],
            [.. search.Hits.Select(h => h.Candidate.DocumentId).Distinct()], Classification.All, [id], [.. sources.Select(s => s.Id).Except(withheld)]), ct);
        var chunks = hydration.Chunks.Where(c => c.ChunkId == c.HitId).ToDictionary(c => c.HitId);
        var documents = hydration.Documents.Where(d => d.Visible).ToDictionary(d => d.Id);
        var hits = new List<AdminRetrievalHit>();
        foreach (var hit in search.Hits)
        {
            // A hit missing from the hydration is stale (swapped out or deleted meanwhile) and is dropped, as the knowledge role does.
            if (chunks.TryGetValue(hit.Candidate.ChunkId, out var chunk) && documents.TryGetValue(hit.Candidate.DocumentId, out var document))
            {
                hits.Add(new AdminRetrievalHit(hit, chunk, document));
            }
        }

        return new AdminRetrievalRun(search, hits, [.. new[] { embedding, search.RerankUsage }.OfType<GatewayCallUsage>()]);
    }

    public void Dispose()
    {
        _engine.Dispose();
        _embedder.Dispose();
    }
}

/// <summary>A hit of <see cref="AdminRetrieval.SearchAsync"/> in final order, hydrated: the engine's hit, its chunk and its document.</summary>
public sealed record AdminRetrievalHit(SearchHit Hit, HydratedChunk Chunk, HydratedDocument Document);

/// <summary>
/// <see cref="AdminRetrieval.SearchAsync"/>'s result: the engine's search (query, coverage, degradation, timings), the hydrated hits, and
/// the usage of the gateway calls this search made (the query embedding unless it came from the cache, the rerank when there was one).
/// </summary>
public sealed record AdminRetrievalRun(SearchResult Search, IReadOnlyList<AdminRetrievalHit> Hits, IReadOnlyList<GatewayCallUsage> Calls);

public sealed record TestRetrievalRequest : AdminRequest
{
    [Required, StringLength(1000, MinimumLength = 1)]
    public string Question { get; init; } = "";

    [Range(1, SearchRequest.MaxTopK)]
    public int TopK { get; init; } = 10;

    /// <summary><c>Hybrid</c> (default), <c>Vector</c> or <c>Keyword</c>.</summary>
    public RetrievalMode Mode { get; init; } = RetrievalMode.Hybrid;
}

/// <summary>The searched collection; <see cref="Published"/> false is the "not published" flag of §4.9.</summary>
public sealed record TestRetrievalTarget(Guid Id, string Name, bool Published);

/// <summary>
/// One candidate in final order: the document (title, URL or file name), heading path, the first 600 characters
/// (<see cref="Truncated"/> when there is more), and the scores per list (§4.9).
/// </summary>
public sealed record TestRetrievalCandidate(
    int Rank, Guid DocumentId, Guid ChunkId, string? Title, string? Url, string? FileName, string? HeadingPath, string Text, bool Truncated,
    double? Distance, int? VectorRank, double? KeywordScore, int? KeywordRank, double? Fused, double Score);

public sealed record TestRetrievalResult(
    TestRetrievalTarget Collection, string NormalizedQuery, Coverage Coverage, string? Degraded, IReadOnlyList<TestRetrievalCandidate> Candidates,
    SearchTimings Timings);
