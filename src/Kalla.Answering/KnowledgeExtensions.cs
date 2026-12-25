using System.Text;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Kalla.Domain.Access;
using Kalla.Infrastructure;
using Kalla.Infrastructure.Access;
using Kalla.Infrastructure.Config;
using Kalla.Retrieval;
using Kalla.Retrieval.Postgres;

namespace Kalla.Answering;

/// <summary>Knowledge role settings (<c>Knowledge:*</c>, knowledge design §2.3).</summary>
public sealed class KnowledgeOptions
{
    public const string SectionName = "Knowledge";

    /// <summary>Client kinds the knowledge routes are open to (step 1a); P1 <c>internal</c>.</summary>
    public string[] OpenToClientKinds { get; set; } = ["internal"];

    /// <summary>Lifetime of a download grant for <c>public</c> and <c>internal</c> (§4.6); <c>sensitive</c> is 1 hour.</summary>
    public TimeSpan DownloadGrantLifetime { get; set; } = TimeSpan.FromDays(7);

    /// <summary>The origin citation download links use (the staff-network address of <c>kalla-api</c>); unset: relative links.</summary>
    public Uri? PublicBaseUrl { get; set; }

    /// <summary>Content downloads per minute per client address (§3.5); in process per instance in P1.</summary>
    public int DownloadsPerMinutePerAddress { get; set; } = 120;

    /// <summary>OpenAPI document and Scalar at <c>/scalar</c> (§3.7); off in production until P2.</summary>
    public bool PublishApiReference { get; set; } = true;
}

/// <summary>Registration of the knowledge role's core (<see cref="KnowledgeService"/>).</summary>
public static class KnowledgeExtensions
{
    /// <summary>
    /// The snapshot (a config change handler), the policy, engine (<c>Retrieval:MaxConcurrentSearches</c>, <c>Retrieval:SlotWait</c>,
    /// <c>Retrieval:RerankTimeout</c>, <c>Retrieval:GatewayRerankTimeout</c>) with the assistant's reranker (<see cref="RerankRouter"/>:
    /// <see cref="ChatModelReranker"/> or <see cref="GatewayReranker"/>) on gateway client <see cref="ChatModelReranker.HttpClientName"/>
    /// and the hydrator as its text reader (§6.7), hydrator, the query embedder on gateway client
    /// <see cref="GatewayQueryEmbedder.HttpClientName"/> with <c>Security:CacheKeyPepper</c> (≥ 32 bytes), the retrieval counter,
    /// the section window <c>Retrieval:ExpandNeighbourChunks</c> (8), the download grants (<c>Security:DownloadGrantKeys:&lt;kid&gt;</c>,
    /// at least one of ≥ 32 bytes; <c>Knowledge:DownloadGrantLifetime</c>, <c>Knowledge:PublicBaseUrl</c>)
    /// and <see cref="KnowledgeService"/>. Retrieval runs on the process's one <c>ragdb</c> pool (knowledge §6.6, data-model §1.1),
    /// so call <c>AddRagDatabase</c> with <see cref="RetrievalDataSource.Configure"/> first for auto-prepare (checked here), and <c>AddRagConfigMonitor</c>.
    /// </summary>
    public static IHostApplicationBuilder AddRagKnowledge(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (!builder.Services.Any(d => d.ServiceType == typeof(Npgsql.NpgsqlDataSource) && !d.IsKeyedService))
        {
            throw new InvalidOperationException("AddRagKnowledge needs the ragdb NpgsqlDataSource: call AddRagDatabase with RetrievalDataSource.Configure first.");
        }

        var configuration = builder.Configuration;
        var pepper = configuration["Security:CacheKeyPepper"] is { Length: >= 32 } value
            ? Encoding.UTF8.GetBytes(value)
            : throw new InvalidOperationException("Security:CacheKeyPepper must be set (at least 32 characters).");
        var knowledge = configuration.GetSection(KnowledgeOptions.SectionName).Get<KnowledgeOptions>() ?? new KnowledgeOptions();
        var embedding = configuration.GetSection("Retrieval").Get<QueryEmbeddingOptions>() ?? new QueryEmbeddingOptions();
        var engineOptions = configuration.GetSection("Retrieval").Get<RetrievalEngineOptions>() ?? new RetrievalEngineOptions();
        var grantKeys = configuration.GetSection("Security:DownloadGrantKeys").GetChildren()
            .Where(k => !string.IsNullOrEmpty(k.Value)).ToDictionary(k => k.Key, k => Encoding.UTF8.GetBytes(k.Value!), StringComparer.Ordinal);
        var grants = new DownloadGrants(new DownloadGrantOptions
        {
            Keys = grantKeys, Lifetime = knowledge.DownloadGrantLifetime, PublicBaseUrl = knowledge.PublicBaseUrl,
        }, TimeProvider.System);
        var neighbourRadius = configuration.GetValue("Retrieval:ExpandNeighbourChunks", SectionAssembler.DefaultNeighbourRadius);
        if (neighbourRadius is < 0 or > 32)
        {
            throw new InvalidOperationException("Retrieval:ExpandNeighbourChunks must be between 0 and 32.");
        }

        builder.AddGatewayClient(GatewayQueryEmbedder.HttpClientName, retryFailed: false); // its own retry (knowledge §5.3)
        builder.AddGatewayClient(ChatModelReranker.HttpClientName);
        var services = builder.Services;
        services.AddOptions<KnowledgeOptions>().BindConfiguration(KnowledgeOptions.SectionName);
        services.AddSingleton<PolicySnapshotStore>(sp => new PolicySnapshotStore(sp.GetRequiredService<Npgsql.NpgsqlDataSource>(),
            sp.GetRequiredService<ConfigVersionState>(), sp.GetRequiredService<ILogger<PolicySnapshotStore>>()));
        services.AddSingleton<IConfigChangeHandler>(sp => sp.GetRequiredService<PolicySnapshotStore>());
        services.AddSingleton<IPolicySnapshotSource>(sp => sp.GetRequiredService<PolicySnapshotStore>());
        services.AddSingleton<IAccessPolicy>(new AccessPolicy(new HashSet<string>(knowledge.OpenToClientKinds, StringComparer.Ordinal)));

        static Npgsql.NpgsqlDataSource Pool(IServiceProvider sp) => sp.GetRequiredService<Npgsql.NpgsqlDataSource>();
        services.AddSingleton(sp => new PostgresSearchIndex(Pool(sp)));
        services.AddSingleton<RetrievalMetrics>();
        services.AddSingleton(sp => new ScopeSizeCache(sp.GetRequiredService<PostgresSearchIndex>(), TimeProvider.System, metrics: sp.GetRequiredService<RetrievalMetrics>(),
            logger: sp.GetRequiredService<ILogger<ScopeSizeCache>>()));
        services.AddSingleton(sp => new RerankRouter(
            new ChatModelReranker(sp.GetRequiredService<IHttpClientFactory>(), ChatModelReranker.HttpClientName, sp.GetRequiredService<ILogger<ChatModelReranker>>()),
            new GatewayReranker(sp.GetRequiredService<IHttpClientFactory>(), ChatModelReranker.HttpClientName, sp.GetRequiredService<ILogger<GatewayReranker>>())));
        services.AddSingleton(sp => new RetrievalEngine(sp.GetRequiredService<PostgresSearchIndex>(), sp.GetRequiredService<ScopeSizeCache>(), engineOptions,
            sp.GetRequiredService<RerankRouter>(), sp.GetRequiredService<PostgresHydrator>(), metrics: sp.GetRequiredService<RetrievalMetrics>()));
        // The counts and stop-list statistics read at start; readiness waits for that one attempt (#333).
        services.AddSingleton(sp => new RetrievalWarmup(sp.GetRequiredService<ScopeSizeCache>(), sp.GetRequiredService<ILogger<RetrievalWarmup>>(), TimeProvider.System));
        services.AddHostedService(sp => sp.GetRequiredService<RetrievalWarmup>());
        services.AddHealthChecks().Add(new Microsoft.Extensions.Diagnostics.HealthChecks.HealthCheckRegistration(
            "retrieval-warmup", sp => sp.GetRequiredService<RetrievalWarmup>(), failureStatus: null, tags: null));
        services.AddSingleton(sp => new PostgresHydrator(Pool(sp)));
        services.AddSingleton(sp => new GatewayQueryEmbedder(sp.GetRequiredService<IHttpClientFactory>(), embedding, pepper, TimeProvider.System,
            sp.GetRequiredService<ILogger<GatewayQueryEmbedder>>()));
        services.AddSingleton(sp => new RetrievalCounter(Pool(sp), TimeProvider.System, sp.GetRequiredService<ILogger<RetrievalCounter>>()));
        services.AddHostedService(sp => sp.GetRequiredService<RetrievalCounter>());
        services.AddSingleton(grants);
        services.AddSingleton<IDownloadLinks>(new GrantDownloadLinks(grants));
        services.AddSingleton<IDocumentContentReader, EnvelopeContentReader>(); // needs IBlobEnvelope (AddRagBlobStore + AddRagBlobEnvelope)
        services.AddSingleton(sp => new KnowledgeService(sp.GetRequiredService<IPolicySnapshotSource>(), sp.GetRequiredService<IAccessPolicy>(),
            sp.GetRequiredService<RetrievalEngine>(), sp.GetRequiredService<PostgresHydrator>(), sp.GetRequiredService<GatewayQueryEmbedder>(),
            sp.GetRequiredService<RetrievalCounter>(), Pool(sp), sp.GetRequiredService<IDownloadLinks>(),
            sp.GetService<TimeProvider>() ?? TimeProvider.System, sp.GetRequiredService<ILogger<KnowledgeService>>(),
            neighbourRadius));
        return builder;
    }
}
