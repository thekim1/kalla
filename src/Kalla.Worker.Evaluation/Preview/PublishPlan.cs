using System.Text.Json;
using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Definitions;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Preview;

/// <summary>
/// <c>publish-plan</c> (engine design §12.1 step 2, §12.2; admin design §6.6 step 2): the re-processing plan of publishing,
/// or rolling back to, a version of the pipeline, by effect tags (P2). Each live document of the sources that use the
/// pipeline gets its route from its stored media type and its first affected stage from the parameters and stage versions
/// that differ between the published and the candidate version (<see cref="PublishPlanning.FirstAffectedStage"/>); none
/// means its live set is only re-keyed. Documents are grouped by that stage, in stage order, each group with its parser
/// pages (parser-bound documents from <c>parse</c> or earlier), its embedding tokens (the live chunks' tokens, from
/// <c>embed</c> or earlier) and the time those take at the rates below. The estimated cost prices those embedding tokens at
/// the input price of each source's knowledge base's embedding model in the model mirror (<c>config."GatewayModels"</c>,
/// which the worker reads); when one of those models has no price the cost is unknown
/// (<see cref="PublishPlanResult.EstimatedCostUnknown"/>), and parser pages cost nothing (the parser runs on-prem).
/// Read-only.
/// </summary>
internal sealed partial class PublishPlan(JobDatabase database, ILogger<PublishPlan> logger)
{
    public const string VersionUnknown = "plan.version_unknown";

    public const string VersionInvalid = "plan.version_invalid";

    /// <summary>Worker stages per document: the R1 target's 10,000 pages per hour (engine design §18), rounded up.</summary>
    public const double SecondsPerDocument = 0.5;

    /// <summary>One parser page on one slot with OCR, the slow case (an assumption until per-class throughput is measured).</summary>
    public const double SecondsPerParserPage = 3;

    /// <summary>A quarter of the 10,000 tokens/s planning figure of the on-prem embedding model (engine design §18).</summary>
    public const double EmbeddingTokensPerSecond = 2_500;

    private static readonly PipelineValidator Validator = new(TemplateCatalog.BuiltIn);

    // The candidate's definition and the pipeline's published one (null before a first publish).
    private const string VersionSql = """
        SELECT v."Definition"::text, pv."Definition"::text
        FROM config."PipelineVersions" v
        JOIN config."Pipelines" p ON p."Id" = v."PipelineId"
        LEFT JOIN config."PipelineVersions" pv ON pv."Id" = p."PublishedVersionId"
        WHERE v."Id" = $1 AND v."PipelineId" = $2
        """;

    // Live documents as a reprocess run iterates them (not soft-deleted, with content), per source of the pipeline and
    // stored media type, with their pages and live chunk tokens. A source without documents gives one row with a null type.
    private const string PlanSql = """
        SELECT s."Id", d."MediaType", count(d."Id"), coalesce(sum(coalesce(d."PageCount", 1)), 0)::bigint, coalesce(sum(t.tokens), 0)::bigint
        FROM config."Sources" s
        LEFT JOIN content."Documents" d ON d."SourceId" = s."Id" AND d."DeletedAt" IS NULL AND d."ContentHash" IS NOT NULL
        LEFT JOIN LATERAL (SELECT sum(c."TokenCount") AS tokens FROM content."Chunks" c WHERE c."ChunkSetId" = d."LiveChunkSetId") t ON true
        WHERE s."PipelineId" = $1 AND s."DeletedAt" IS NULL
        GROUP BY s."Id", d."MediaType"
        ORDER BY s."Id", d."MediaType"
        """;

    // The input price per million tokens of each source's embedding model (null: the model has no price in the mirror).
    private const string PriceSql = """
        SELECT s."Id", m."InputPerMillionUsd"
        FROM config."Sources" s
        JOIN config."Collections" c ON c."Id" = s."CollectionId"
        JOIN config."EmbeddingProfiles" p ON p."Id" = c."EmbeddingProfileId"
        LEFT JOIN config."GatewayModels" m ON m."Name" = p."GatewayModel"
        WHERE s."PipelineId" = $1 AND s."DeletedAt" IS NULL
        """;

    public async Task<JobResult> RunAsync(LeasedJob job, PublishPlanPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(payload);
        await using var connection = await database.OpenAsync(cancellationToken);
        string candidateJson;
        string? publishedJson;
        await using (var version = new NpgsqlCommand(VersionSql, connection) { Parameters = { Db.P(payload.PipelineVersionId), Db.P(payload.PipelineId) } })
        await using (var reader = await version.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                return new JobResult.FatalError(VersionUnknown);
            }

            candidateJson = reader.GetString(0);
            publishedJson = reader.IsDBNull(1) ? null : reader.GetString(1);
        }

        if (Resolve(candidateJson) is not { } candidate)
        {
            return new JobResult.FatalError(VersionInvalid);
        }

        // A version that no longer validates (or none yet) cannot say what changed: every document from the first keyed stage.
        var published = publishedJson is null ? null : Resolve(publishedJson);
        var prices = new Dictionary<Guid, decimal?>();
        await using (var price = new NpgsqlCommand(PriceSql, connection) { Parameters = { Db.P(payload.PipelineId) } })
        await using (var reader = await price.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                prices[reader.GetGuid(0)] = reader.IsDBNull(1) ? null : reader.GetDecimal(1);
            }
        }

        var cohorts = new List<PlanCohort>();
        await using (var plan = new NpgsqlCommand(PlanSql, connection) { Parameters = { Db.P(payload.PipelineId) } })
        await using (var reader = await plan.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                var route = reader.IsDBNull(1) ? null : RouteName(ProcessingMediaTypes.Route(reader.GetString(1)));
                var fromStage = published is null
                    ? PublishPlanning.Earliest(candidate.Template.Template.Stages.Keys)
                    : PublishPlanning.FirstAffectedStage(published, candidate, route);
                var sourceId = reader.GetGuid(0);
                cohorts.Add(new PlanCohort(sourceId, route, fromStage, reader.GetInt64(2), reader.GetInt64(3), reader.GetInt64(4),
                    prices.GetValueOrDefault(sourceId)));
            }
        }

        var result = Build(payload.PipelineVersionId, cohorts);
        LogPlanned(logger, job.Id, payload.PipelineVersionId, result.Documents, result.Groups.Count, result.RekeyedOnly, result.EstimatedMinutes);
        return new JobResult.Success(ContractJson.Serialize(result));
    }

    /// <summary>
    /// The plan from documents counted per source, route and first affected stage (null: re-keyed only): one group per
    /// stage in stage order, its sums, the documents per source, and the embedding tokens priced at each cohort's price;
    /// one of them without a price makes the cost unknown.
    /// </summary>
    internal static PublishPlanResult Build(Guid pipelineVersionId, IReadOnlyList<PlanCohort> cohorts)
    {
        var groups = new List<PublishPlanGroup>();
        var cost = 0m;
        var unpriced = false;
        foreach (var stage in StageNames.Order)
        {
            var members = cohorts.Where(c => c.Documents > 0 && string.Equals(c.FromStage, stage, StringComparison.Ordinal)).ToList();
            if (members.Count == 0)
            {
                continue;
            }

            var documents = members.Sum(c => c.Documents);
            var pages = Before(stage, StageNames.Parse) ? members.Where(c => c.Route == ParseRoutes.Parser).Sum(c => c.Pages) : 0;
            var embeds = Before(stage, StageNames.Embed);
            var tokens = embeds ? members.Sum(c => c.Tokens) : 0;
            if (embeds)
            {
                cost += members.Sum(c => c.Tokens * (c.EmbeddingUsdPerMillion ?? 0m) / 1_000_000m);
                unpriced |= members.Any(c => c.Tokens > 0 && c.EmbeddingUsdPerMillion is null);
            }

            var seconds = documents * SecondsPerDocument + pages * SecondsPerParserPage + tokens / EmbeddingTokensPerSecond;
            groups.Add(new PublishPlanGroup
            {
                FromStage = stage,
                Documents = Clamp(documents),
                ParserPages = Clamp(pages),
                EmbeddingTokens = Clamp(tokens),
                LlmTokens = 0,
                EstimatedMinutes = Clamp((long)Math.Ceiling(seconds / 60)),
            });
        }

        return new PublishPlanResult
        {
            PipelineVersionId = pipelineVersionId,
            Documents = Clamp(cohorts.Sum(c => c.Documents)),
            RekeyedOnly = Clamp(cohorts.Where(c => c.FromStage is null).Sum(c => c.Documents)),
            Groups = groups,
            ParserPages = Clamp(groups.Sum(g => (long)g.ParserPages)),
            EmbeddingTokens = Clamp(groups.Sum(g => (long)g.EmbeddingTokens)),
            LlmTokens = Clamp(groups.Sum(g => (long)g.LlmTokens)),
            EstimatedMinutes = Clamp(groups.Sum(g => (long)g.EstimatedMinutes)),
            EstimatedCostUsd = Math.Clamp(Math.Round(cost, 6, MidpointRounding.AwayFromZero), 0m, MaxCostUsd),
            EstimatedCostUnknown = unpriced,
            Sources = [.. cohorts.GroupBy(c => c.SourceId).Select(s => new PublishPlanSource { SourceId = s.Key, Documents = Clamp(s.Sum(c => c.Documents)) })],
        };
    }

    /// <summary>The contract's upper bound of <see cref="PublishPlanResult.EstimatedCostUsd"/>.</summary>
    private const decimal MaxCostUsd = 1_000_000m;

    private static ResolvedPipeline? Resolve(string definition)
    {
        using var json = JsonDocument.Parse(definition);
        return Validator.Validate(json.RootElement).Pipeline;
    }

    private static bool Before(string stage, string limit) =>
        Index(stage) <= Index(limit);

    private static int Index(string stage) => StageNames.Order.ToList().IndexOf(stage);

    private static string? RouteName(ParseRoute route) => route switch
    {
        ParseRoute.Html => ParseRoutes.Html,
        ParseRoute.Text => ParseRoutes.Text,
        ParseRoute.Csv => ParseRoutes.Csv,
        ParseRoute.Parser => ParseRoutes.Parser,
        _ => null,
    };

    private static int Clamp(long value) => (int)Math.Clamp(value, 0, int.MaxValue);

    [LoggerMessage(LogLevel.Information, "Publish plan {JobId} for version {PipelineVersionId}: {Documents} documents, {Groups} groups, {RekeyedOnly} re-keyed only, about {Minutes} min")]
    private static partial void LogPlanned(ILogger logger, Guid jobId, Guid pipelineVersionId, int documents, int groups, int rekeyedOnly, int minutes);
}

/// <summary>
/// Live documents of one source and route with one first affected stage (null: re-keyed only), with their parser pages, live
/// chunk tokens and the source's embedding model's input price per million tokens (null: the model has none in the mirror).
/// </summary>
internal sealed record PlanCohort(Guid SourceId, string? Route, string? FromStage, long Documents, long Pages, long Tokens, decimal? EmbeddingUsdPerMillion = null);
