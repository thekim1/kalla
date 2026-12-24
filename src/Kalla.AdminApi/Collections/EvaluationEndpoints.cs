using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.AdminApi.Auditing;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Handbook;
using Kalla.AdminApi.Home;
using Kalla.AdminApi.Sources;
using Kalla.Infrastructure.Persistence;

namespace Kalla.AdminApi.Collections;

/// <summary>
/// Evaluation of a collection (admin design §4.5 "Evaluation", §4.7; processing design §13.4–§13.6; P1a item 14d): the set's
/// state, its questions, the human layer through the <c>edit-eval-question</c> command (the worker owns
/// <c>content."EvaluationQuestions"</c>), on-demand runs (<c>eval</c> <c>on-demand</c> with variants) and their results.
/// Department-scoped through the collection.
/// </summary>
public static class EvaluationEndpoints
{
    /// <summary>The recall@k of the runs these runs were compared with, by id, in one query.</summary>
    private static async Task<Dictionary<Guid, decimal?>> ComparedRecallAsync(AdminContext admin, IReadOnlyCollection<EvaluationRun> runs, CancellationToken ct)
    {
        var ids = runs.Select(r => r.ComparedRunId).OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        return await admin.Db.EvaluationRuns.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.RecallAtK, ct);
    }

    /// <summary>The runs the trend shows (admin design §7.1).</summary>
    public const int TrendRuns = 30;

    public static RouteGroupBuilder MapEvaluation(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var evaluation = api.MapGroup("/collections/{id:guid}/evaluation").WithTags("Evaluation");

        evaluation.MapGet("", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                _ = await ReadableCollection(admin, id, ct);
                var sets = admin.Db.EvaluationSets.AsNoTracking().Where(s => s.CollectionId == id).Select(s => s.Id);
                var counts = await admin.Db.EvaluationQuestions.AsNoTracking().Where(q => sets.Contains(q.SetId)).GroupBy(q => new { q.Layer, q.State })
                    .Select(g => new QuestionCount(g.Key.Layer, g.Key.State, g.Count())).ToListAsync(ct);
                var runs = await admin.Db.EvaluationRuns.AsNoTracking().Where(r => r.SetId != null && sets.Contains(r.SetId.Value)).OrderByDescending(r => r.StartedAt).Take(10).ToListAsync(ct);
                var gone = await DocumentGoneAsync(admin, runs, ct);
                var before = await ComparedRecallAsync(admin, runs, ct);
                return new EvaluationOverview(await sets.AnyAsync(ct), counts,
                    [.. runs.Select(r => EvaluationRunDto.Of(r, gone.GetValueOrDefault(r.Id), r.ComparedRunId is { } c ? before.GetValueOrDefault(c) : null))]);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetEvaluation").WithSummary("A collection's evaluation set by layer and state, and its latest runs");

        // The trend (admin design §7.1; B-69): the latest finished runs under the saved settings (no candidate), oldest
        // first, with recall@10 and MRR per layer from their results as the worker scores them (answerable questions only:
        // `Hit` is set for those), the human layer first.
        evaluation.MapGet("/trend", async (Guid id, AdminContext admin, CancellationToken ct) =>
            {
                _ = await ReadableCollection(admin, id, ct);
                var sets = admin.Db.EvaluationSets.AsNoTracking().Where(s => s.CollectionId == id).Select(s => s.Id);
                var runs = await admin.Db.EvaluationRuns.AsNoTracking()
                    .Where(r => r.SetId != null && sets.Contains(r.SetId.Value) && r.FinishedAt != null && !r.Candidate)
                    .OrderByDescending(r => r.StartedAt).Take(TrendRuns)
                    .Select(r => new { r.Id, r.Kind, r.Variant, r.StartedAt, r.QuestionCount, r.RecallAtK, r.Mrr })
                    .ToListAsync(ct);
                Guid[] ids = [.. runs.Select(r => r.Id)];
                var layers = (await (from x in admin.Db.EvaluationResults.AsNoTracking()
                                     join q in admin.Db.EvaluationQuestions.AsNoTracking() on x.QuestionId equals q.Id
                                     where ids.Contains(x.RunId) && x.Hit != null
                                     group x by new { x.RunId, q.Layer } into g
                                     select new
                                     {
                                         g.Key.RunId, g.Key.Layer, Questions = g.Count(), Found = g.Count(x => x.Hit == true),
                                         Reciprocal = g.Sum(x => x.Hit == true && x.ExpectedRank != null ? 1m / x.ExpectedRank.Value : 0m),
                                     }).ToListAsync(ct))
                    .ToLookup(l => l.RunId);
                return new EvaluationTrendDto(
                [
                    .. runs.OrderBy(r => r.StartedAt).Select(r => new EvaluationTrendRunDto(r.Id, r.Kind, r.Variant, r.StartedAt, r.QuestionCount, r.RecallAtK, r.Mrr,
                    [
                        .. layers[r.Id].OrderBy(l => l.Layer == EvaluationLayers.Human ? 0 : 1).ThenBy(l => l.Layer, StringComparer.Ordinal)
                            .Select(l => new EvaluationTrendLayerDto(l.Layer, l.Questions, Math.Round((decimal)l.Found / l.Questions, 4), Math.Round(l.Reciprocal / l.Questions, 4))),
                    ])),
                ]);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetEvaluationTrend")
            .WithSummary("The latest finished runs, oldest first, with recall@10 and MRR per layer (the trend chart)");

        evaluation.MapGet("/questions", async (Guid id, string? layer, string? state, string? q, Guid? after, int? limit, AdminContext admin, CancellationToken ct) =>
            {
                _ = await ReadableCollection(admin, id, ct);
                var sets = admin.Db.EvaluationSets.AsNoTracking().Where(s => s.CollectionId == id).Select(s => s.Id);
                var query = admin.Db.EvaluationQuestions.AsNoTracking().Where(x => sets.Contains(x.SetId));
                if (!string.IsNullOrWhiteSpace(layer))
                {
                    query = query.Where(x => x.Layer == layer);
                }

                if (!string.IsNullOrWhiteSpace(state))
                {
                    query = query.Where(x => x.State == state);
                }

                var withheld = await SourceApprovals.WithheldAsync(admin.Db, [id], admin.Now, ct);
                if (!string.IsNullOrWhiteSpace(q))
                {
                    var pattern = Like.Contains(q.Trim());
                    Guid[] sources = [.. withheld.Keys];
                    var documents = admin.Db.Documents.AsNoTracking();
                    // Nothing is said of a text that isn't shown: a search doesn't find it either (QuestionTexts).
                    query = query.Where(x => EF.Functions.ILike(x.Question, pattern, Like.EscapeCharacter)
                        && (x.Layer != EvaluationLayers.Generated || x.ExpectedDocumentIds.Length == 0
                            || (documents.Any(d => x.ExpectedDocumentIds.Contains(d.Id)) && !documents.Any(d => x.ExpectedDocumentIds.Contains(d.Id) && sources.Contains(d.SourceId)))));
                }

                if (after is { } last)
                {
                    query = query.Where(x => x.Id.CompareTo(last) > 0);
                }

                var take = Keyset.Take(limit);
                var rows = await query.OrderBy(x => x.Id).Take(take + 1)
                    .Select(x => new EvaluationQuestionDto(x.Id, x.Layer, x.State, x.Question, x.ExpectedAnswer, x.ExpectedDocumentIds, x.Origin, x.CreatedBy, x.RetiredAt))
                    .ToListAsync(ct);
                var texts = await QuestionTexts.ReadAsync(admin.Db, withheld, rows.SelectMany(r => r.ExpectedDocumentIds), ct);
                return KeysetPage.From([.. rows.Select(texts.Shown)], take, x => x.Id);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListEvaluationQuestions").WithSummary("The set's questions (keyset; layer, state, q)");

        evaluation.MapPost("/questions", (Guid id, EvaluationQuestionRequest request, AdminContext admin, CancellationToken ct) =>
                EditAsync(id, Guid.CreateVersion7(), QuestionAction.Create, request, admin, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("CreateEvaluationQuestion").WithSummary("Add a human question (command edit-eval-question)");

        evaluation.MapPut("/questions/{questionId:guid}", (Guid id, Guid questionId, EvaluationQuestionRequest request, AdminContext admin, CancellationToken ct) =>
                EditAsync(id, questionId, QuestionAction.Update, request, admin, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("UpdateEvaluationQuestion").WithSummary("Change a human question (command edit-eval-question)");

        evaluation.MapDelete("/questions/{questionId:guid}", (Guid id, Guid questionId, AdminContext admin, CancellationToken ct) =>
                EditAsync(id, questionId, QuestionAction.Retire, null, admin, ct))
            .RequireAuthorization(AdminPolicies.Edit).WithName("RetireEvaluationQuestion").WithSummary("Retire a human question (command edit-eval-question)");

        evaluation.MapPost("/run", async (Guid id, EvaluationRunRequest request, AdminContext admin, CancellationToken ct) =>
            {
                // On-demand comparison (admin design §7.1, processing design §14.5): unsaved settings, checked as a save would check them.
                string? candidateSettings = null;
                if (request.CandidateSettings is { ValueKind: not JsonValueKind.Null and not JsonValueKind.Undefined } given)
                {
                    candidateSettings = RetrievalSettingsRules.Normalize(given);
                    RetrievalSettingsRules.CheckResolves(await admin.Db.Settings.AsNoTracking().Select(s => s.Retrieval).SingleOrDefaultAsync(ct), candidateSettings);
                }

                return Results.Accepted(value: await admin.WriteAsync(async attempt =>
                {
                    // A run reads the knowledge base and writes only run rows, so a platform admin also runs the handbook's (admin design §19.5).
                    var collection = await ReadableCollection(admin, id, attempt);
                    if (!await admin.Db.EvaluationSets.AsNoTracking().AnyAsync(s => s.CollectionId == id, attempt))
                    {
                        throw AdminFaults.Of(AdminErrorCodes.NoEvaluationSet);
                    }

                    var variants = request.Variants is { Count: > 0 } given ? given.Select(v => v.Value).Distinct().ToList() : [EvaluationVariant.Hybrid];
                    var candidate = candidateSettings is null ? (JsonElement?)null : JsonDocument.Parse(candidateSettings).RootElement.Clone();
                    var job = new JobRequest(JobClasses.Eval, collection.DepartmentId, collection.Classification,
                        ContractJson.Serialize(new EvalOnDemandPayload { CollectionId = id, Variants = variants, CandidateSettings = candidate }))
                    {
                        DedupKey = JobDedupKeys.Eval(id),
                        TeamId = collection.OwnerTeamId,
                    };
                    var queued = await admin.Db.Jobs.AsNoTracking().Where(j => j.DedupKey == job.DedupKey && (j.State == JobStates.Queued || j.State == JobStates.Running))
                        .Select(j => (Guid?)j.Id).FirstOrDefaultAsync(attempt);
                    return new AdminChange<EvaluationRunStarted>(new EvaluationRunStarted(queued ?? job.Id, queued is not null), "evaluation-run", AuditEntityTypes.Collection, id,
                        null, new { variants = variants.Select(v => new VariantName(v)), candidateSettings = candidate })
                    {
                        DepartmentId = collection.DepartmentId, Classification = collection.Classification, Jobs = queued is null ? [job] : [],
                    };
                }, ct));
            })
            // A run reads the knowledge base and writes only its run rows: the handbook is evaluated too (admin design §19.5; M-24).
            .RequireAuthorization(AdminPolicies.Edit).WithName("RunEvaluation").WithMetadata(new AllowsBuiltInHandbookAttribute())
            .WithSummary("Run the evaluation now (eval on-demand; variants hybrid, vector, hybrid-no-decompounder; optional candidateSettings compared with the saved ones)");

        evaluation.MapGet("/generate", async (Guid id, AdminContext admin, CancellationToken ct) =>
                await ForecastAsync(admin, await ReadableCollection(admin, id, ct), ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ForecastEvaluationGeneration")
            .WithSummary("What generating test questions would do now: generate-set or top-up-set, target size, model calls, tokens and cost");

        evaluation.MapPost("/generate", async (Guid id, AdminContext admin, CancellationToken ct) =>
                Results.Accepted(value: await admin.WriteAsync(async attempt =>
                {
                    var collection = await Collection(admin, id, attempt);
                    var forecast = await ForecastAsync(admin, collection, attempt);
                    if (forecast.Model is null)
                    {
                        throw AdminFaults.Of(AdminErrorCodes.EvaluationModelUnset);
                    }

                    var payload = forecast.Kind == EvalKinds.GenerateSet
                        ? ContractJson.Serialize(new EvalGenerateSetPayload { CollectionId = id })
                        : ContractJson.Serialize(new EvalTopUpSetPayload { CollectionId = id });
                    var job = new JobRequest(JobClasses.Eval, collection.DepartmentId, collection.Classification, payload)
                    {
                        DedupKey = JobDedupKeys.EvalGenerate(id),
                        TeamId = collection.OwnerTeamId,
                    };
                    var queued = await admin.Db.Jobs.AsNoTracking().Where(j => j.DedupKey == job.DedupKey && (j.State == JobStates.Queued || j.State == JobStates.Running))
                        .Select(j => (Guid?)j.Id).FirstOrDefaultAsync(attempt);
                    return new AdminChange<EvaluationGenerationStarted>(new EvaluationGenerationStarted(queued ?? job.Id, queued is not null, forecast), "evaluation-generate",
                        AuditEntityTypes.Collection, id, null, new { forecast.Kind, forecast.Target, forecast.Needed, forecast.EstimatedTokens, forecast.EstimatedCostUsd })
                    {
                        DepartmentId = collection.DepartmentId, Classification = collection.Classification, Jobs = queued is null ? [job] : [],
                    };
                }, ct)))
            .RequireAuthorization(AdminPolicies.Edit).WithName("GenerateEvaluationQuestions")
            .WithSummary("Generate test questions (eval generate-set, or top-up-set once the collection has generated questions)");

        var runs = api.MapGroup("/evaluation-runs").WithTags("Evaluation");

        runs.MapGet("/{runId:guid}", async (Guid runId, AdminContext admin, CancellationToken ct) =>
            {
                var run = await RunAsync(admin, runId, ct);
                var gone = await DocumentGoneAsync(admin, [run], ct);
                var before = await ComparedRecallAsync(admin, [run], ct);
                return EvaluationRunDto.Of(run, gone.GetValueOrDefault(run.Id), run.ComparedRunId is { } c ? before.GetValueOrDefault(c) : null);
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("GetEvaluationRun").WithSummary("A run: recall@k and MRR with counts, compared run");

        runs.MapGet("/{runId:guid}/results", async (Guid runId, AdminContext admin, CancellationToken ct) =>
            {
                var run = await RunAsync(admin, runId, ct);
                var previous = run.ComparedRunId is { } compared
                    ? await admin.Db.EvaluationResults.AsNoTracking().Where(r => r.RunId == compared).ToDictionaryAsync(r => r.QuestionId, r => r.ExpectedRank, ct)
                    : [];
                var results = await (from r in admin.Db.EvaluationResults.AsNoTracking()
                                     join q in admin.Db.EvaluationQuestions.AsNoTracking() on r.QuestionId equals q.Id
                                     where r.RunId == runId
                                     orderby q.Question
                                     select new { r.QuestionId, q.Question, q.Layer, q.ExpectedDocumentIds, r.ExpectedRank, r.Hit, r.Coverage, r.BestDistance, r.BestKeywordScore })
                    .ToListAsync(ct);
                var collections = await admin.Db.EvaluationSets.AsNoTracking().Where(s => s.Id == run.SetId).Select(s => s.CollectionId).ToListAsync(ct);
                var texts = await QuestionTexts.ReadAsync(admin.Db, await SourceApprovals.WithheldAsync(admin.Db, collections, admin.Now, ct),
                    results.SelectMany(r => r.ExpectedDocumentIds), ct);
                // Those without their text last, in no order that tells of it.
                return results.Select(r => (Result: r, Shown: texts.ShowsQuestion(r.Layer, r.ExpectedDocumentIds)))
                    .OrderBy(r => !r.Shown).ThenBy(r => r.Shown ? Guid.Empty : r.Result.QuestionId).Select(x => (r: x.Result, x.Shown))
                    .Select(x => new EvaluationResultDto(x.r.QuestionId, x.Shown ? x.r.Question : null, x.r.Layer, x.r.ExpectedRank, previous.GetValueOrDefault(x.r.QuestionId), x.r.Hit, x.r.Coverage,
                    x.r.BestDistance, x.r.BestKeywordScore)).ToList();
            })
            .RequireAuthorization(AdminPolicies.Read).WithName("ListEvaluationResults").WithSummary("A run's per-question ranks with the compared run's rank");

        return api;
    }

    /// <summary>A collection in the caller's scope of change (never the handbook), or 404: the set's edits.</summary>
    private static async Task<Collection> Collection(AdminContext admin, Guid id, CancellationToken ct) =>
        await CollectionEndpoints.Scoped(admin).AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);

    /// <summary>A collection the caller may read (for a platform admin also the handbook), or 404: the reads and a run.</summary>
    private static async Task<Collection> ReadableCollection(AdminContext admin, Guid id, CancellationToken ct) =>
        await CollectionEndpoints.Readable(admin).AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);

    private static async Task<EvaluationRun> RunAsync(AdminContext admin, Guid runId, CancellationToken ct)
    {
        var collections = CollectionEndpoints.Readable(admin).Select(c => c.Id);
        var sets = admin.Db.EvaluationSets.Where(s => collections.Contains(s.CollectionId)).Select(s => s.Id);
        return await admin.Db.EvaluationRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == runId && r.SetId != null && sets.Contains(r.SetId.Value), ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
    }

    /// <summary>
    /// The runs' <c>documentGone</c> counts (processing design §13.3; admin design §7.2): the questions a run left out because an
    /// expected document is gone. The count is only in the <c>eval</c> job's result (<c>eval.run.result</c> top-level,
    /// <c>eval.on-demand.result</c> <c>runs[]</c>), not on <c>EvaluationRuns</c>, so a run whose job is past retention (7 days)
    /// has none (null). Only jobs completed since the oldest run started are read.
    /// </summary>
    private static async Task<Dictionary<Guid, int?>> DocumentGoneAsync(AdminContext admin, List<EvaluationRun> runs, CancellationToken ct)
    {
        var gone = new Dictionary<Guid, int?>();
        if (runs.Count == 0)
        {
            return gone;
        }

        var ids = runs.Select(r => r.Id.ToString("D")).ToArray();
        var since = runs.Min(r => r.StartedAt);
        var results = await admin.Db.Database.SqlQuery<string>($"""
            SELECT j."Result"::text AS "Value" FROM content."Jobs" j
            WHERE j."Class" = 'eval' AND j."State" = 'succeeded' AND j."CompletedAt" >= {since} AND j."Result" IS NOT NULL
              AND (j."Result" ->> 'evaluationRunId' = ANY({ids})
                   OR EXISTS (SELECT 1 FROM jsonb_array_elements(CASE jsonb_typeof(j."Result" -> 'runs') WHEN 'array' THEN j."Result" -> 'runs' ELSE '[]'::jsonb END) r
                              WHERE r ->> 'evaluationRunId' = ANY({ids})))
            """).ToListAsync(ct);
        foreach (var result in results)
        {
            using var document = JsonDocument.Parse(result);
            var root = document.RootElement;
            Read(root);
            if (root.TryGetProperty("runs", out var each) && each.ValueKind == JsonValueKind.Array)
            {
                foreach (var run in each.EnumerateArray())
                {
                    Read(run);
                }
            }
        }

        return gone;

        void Read(JsonElement run)
        {
            if (run.ValueKind == JsonValueKind.Object && run.TryGetProperty("evaluationRunId", out var id) && id.TryGetGuid(out var runId))
            {
                // documentGone defaults to 0 in the contracts.
                gone[runId] = run.TryGetProperty("documentGone", out var count) && count.TryGetInt32(out var n) ? n : 0;
            }
        }
    }

    /// <summary>
    /// The generation forecast (admin design §7.1 "Skapa fler with the forecast"; processing design §13.1, §14.7): the worker's
    /// target <c>N = min(Settings.EvaluationMaxQuestions, 3 × D, eligible chunks)</c>, minus the active generated questions,
    /// over-generated 1.6 ×; each candidate costs a generation and a judge call over its chunk. A top-up also replaces the
    /// stale questions its re-check finds, so its forecast is a lower bound. Cost from the model's <c>GatewayModels</c> prices,
    /// null when they are unknown.
    /// </summary>
    private static async Task<GenerationForecast> ForecastAsync(AdminContext admin, Collection collection, CancellationToken ct)
    {
        var settings = await admin.Db.Settings.AsNoTracking().Select(s => new { s.EvaluationModel, s.EvaluationJudgeModel, s.EvaluationMaxQuestions }).SingleOrDefaultAsync(ct);
        var model = string.IsNullOrWhiteSpace(settings?.EvaluationModel) ? null : settings.EvaluationModel;
        var judge = string.IsNullOrWhiteSpace(settings?.EvaluationJudgeModel) ? model : settings.EvaluationJudgeModel;
        var liveSets = admin.Db.ChunkSets.AsNoTracking().Where(cs => cs.CollectionId == collection.Id && cs.State == ChunkSetStates.Live);
        var liveDocuments = await admin.Db.Documents.AsNoTracking()
            .CountAsync(d => d.DeletedAt == null && d.LiveChunkSetId != null && liveSets.Any(cs => cs.Id == d.LiveChunkSetId), ct);
        var eligible = await (from c in admin.Db.Chunks.AsNoTracking()
                              join d in admin.Db.Documents.AsNoTracking() on c.DocumentId equals d.Id
                              join cs in liveSets.Where(cs => !cs.PiiFlagged) on c.ChunkSetId equals cs.Id
                              where c.CollectionId == collection.Id && c.DeletedAt == null && c.Kind == ChunkKinds.Child && c.TokenCount >= MinBodyTokens && !c.LargeTable
                                    && d.DeletedAt == null && d.LiveChunkSetId == cs.Id
                              group c by 1 into g
                              select new { Count = g.Count(), Tokens = g.Average(c => (double)c.TokenCount) }).SingleOrDefaultAsync(ct);
        var sets = admin.Db.EvaluationSets.AsNoTracking().Where(s => s.CollectionId == collection.Id).Select(s => s.Id);
        var generated = admin.Db.EvaluationQuestions.AsNoTracking().Where(q => sets.Contains(q.SetId) && q.Layer == EvaluationLayers.Generated);
        var anyGenerated = await generated.AnyAsync(ct);
        var active = await generated.CountAsync(q => q.State == EvaluationQuestionStates.Active && q.RetiredAt == null, ct);

        var eligibleCount = eligible?.Count ?? 0;
        var target = Math.Max(0, Math.Min(settings?.EvaluationMaxQuestions ?? 100, Math.Min(3 * liveDocuments, eligibleCount)));
        var needed = Math.Max(0, target - active);
        var candidates = needed == 0 ? 0 : (int)Math.Ceiling(OverGeneration * needed);
        var chunkTokens = eligible?.Tokens ?? 0;
        var inputTokens = (long)Math.Round(candidates * ((2 * chunkTokens) + PromptTokensPerCandidate));
        var outputTokens = (long)candidates * OutputTokensPerCandidate;
        decimal? cost = null;
        var names = new[] { model, judge }.OfType<string>().Distinct().ToList();
        var prices = await admin.Db.GatewayModels.AsNoTracking().Where(m => names.Contains(m.Name))
            .Select(m => new { m.Name, m.InputPerMillionUsd, m.OutputPerMillionUsd }).ToListAsync(ct);
        if (names.Count > 0 && prices.Count == names.Count && prices.All(p => p.InputPerMillionUsd is not null && p.OutputPerMillionUsd is not null))
        {
            // Half the calls are the generator's, half the judge's.
            cost = Math.Round(prices.Sum(p => (p.InputPerMillionUsd!.Value * inputTokens + p.OutputPerMillionUsd!.Value * outputTokens) / 1_000_000m)
                * (names.Count == 1 ? 1m : 0.5m), 4);
        }

        return new GenerationForecast(anyGenerated ? EvalKinds.TopUpSet : EvalKinds.GenerateSet, model, judge, liveDocuments, eligibleCount, active, target, needed,
            2 * candidates, inputTokens + outputTokens, cost);
    }

    /// <summary>Eligible chunks have a body of at least this many tokens (processing design §13.1, as the worker's <c>EvalSetGenerator</c>).</summary>
    private const int MinBodyTokens = 50;

    /// <summary>Over-generation to survive filtering (processing design §13.1).</summary>
    private const double OverGeneration = 1.6;

    /// <summary>Prompt text of the generation and the judge call around the chunk, and the question in the judge call.</summary>
    private const int PromptTokensPerCandidate = 400;

    /// <summary>The generator's JSON answer and the judge's scores.</summary>
    private const int OutputTokensPerCandidate = 120;

    /// <summary>
    /// The human layer through <c>edit-eval-question</c> (admin design §4.7; no dedup): an update or a retire names a question
    /// of the collection's set in the <c>human</c> layer; expected documents are live documents of the collection.
    /// </summary>
    private static async Task<IResult> EditAsync(Guid id, Guid questionId, QuestionAction action, EvaluationQuestionRequest? request, AdminContext admin, CancellationToken ct) =>
        Results.Accepted(value: await admin.WriteAsync(async attempt =>
        {
            var collection = await Collection(admin, id, attempt);
            if (action != QuestionAction.Create)
            {
                var sets = admin.Db.EvaluationSets.AsNoTracking().Where(s => s.CollectionId == id).Select(s => s.Id);
                var layer = await admin.Db.EvaluationQuestions.AsNoTracking().Where(q => q.Id == questionId && sets.Contains(q.SetId)).Select(q => q.Layer).SingleOrDefaultAsync(attempt)
                    ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
                if (layer != EvaluationLayers.Human)
                {
                    throw AdminFaults.Of(AdminErrorCodes.QuestionNotHuman);
                }

                if (action == QuestionAction.Update)
                {
                    // Its expected answer isn't shown, so a change would write over what nobody saw.
                    var expected = await admin.Db.EvaluationQuestions.AsNoTracking().Where(q => q.Id == questionId).Select(q => q.ExpectedDocumentIds).SingleAsync(attempt);
                    var texts = await QuestionTexts.ReadAsync(admin.Db, await SourceApprovals.WithheldAsync(admin.Db, [id], admin.Now, attempt), expected, attempt);
                    if (texts.IsWithheld(expected))
                    {
                        throw AdminFaults.Of(AdminErrorCodes.ClosedWithheld);
                    }
                }
            }

            // Commands carry no order: a second edit while one for the same question waits could apply first (#189 review).
            var key = questionId.ToString("D");
            if (await admin.Db.Database.SqlQuery<int>($"""
                    SELECT 1 AS "Value" FROM content."Jobs"
                    WHERE "Class" = 'command' AND "State" IN ('queued', 'running')
                      AND "Payload"::jsonb ->> 'kind' = 'edit-eval-question' AND "Payload"::jsonb ->> 'questionId' = {key}
                    """).AnyAsync(attempt))
            {
                throw AdminFaults.Of(AdminErrorCodes.QuestionEditPending);
            }

            var documents = request?.ExpectedDocumentIds.Distinct().ToList() ?? [];
            if (documents.Count > 0)
            {
                var sources = admin.Db.Sources.AsNoTracking().Where(s => s.CollectionId == id).Select(s => s.Id);
                var live = await admin.Db.Documents.AsNoTracking().CountAsync(d => documents.Contains(d.Id) && d.DeletedAt == null && sources.Contains(d.SourceId), attempt);
                if (live != documents.Count)
                {
                    throw AdminFaults.Field("expectedDocumentIds", AdminErrorCodes.InvalidValue);
                }
            }

            var command = new EditEvalQuestionCommand
            {
                Action = action, CollectionId = id, QuestionId = questionId, Question = request?.Question.Trim(), ExpectedAnswer = request?.ExpectedAnswer?.Trim(),
                ExpectedDocumentIds = documents,
            };
            var job = new JobRequest(JobClasses.Command, collection.DepartmentId, collection.Classification, ContractJson.Serialize(command)) { TeamId = collection.OwnerTeamId };
            return new AdminChange<EvaluationQuestionJob>(new EvaluationQuestionJob(job.Id, questionId), "evaluation-question." + action.ToString().ToLowerInvariant(),
                AuditEntityTypes.EvaluationQuestion, questionId, null, new { collectionId = id, command.Question, command.ExpectedAnswer, documents })
            {
                DepartmentId = collection.DepartmentId, Classification = collection.Classification, Jobs = [job],
            };
        }, ct));
}

public sealed record QuestionCount(string Layer, string State, int Count);

/// <summary>The trend's runs, oldest first (admin design §7.1).</summary>
public sealed record EvaluationTrendDto(IReadOnlyList<EvaluationTrendRunDto> Runs);

/// <summary>A run with its overall figures and each layer's (<c>human</c> first); a layer without answerable questions is absent.</summary>
public sealed record EvaluationTrendRunDto(Guid Id, string Kind, string Variant, DateTimeOffset StartedAt, int? QuestionCount, decimal? RecallAtK, decimal? Mrr,
    IReadOnlyList<EvaluationTrendLayerDto> Layers);

public sealed record EvaluationTrendLayerDto(string Layer, int Questions, decimal RecallAtK, decimal Mrr);

public sealed record EvaluationOverview(bool HasSet, IReadOnlyList<QuestionCount> Questions, IReadOnlyList<EvaluationRunDto> LatestRuns);

/// <summary>
/// A question of the set. <see cref="Withheld"/>: its document is out of the answers, so the expected answer is left out, and the question too
/// (null) when it was generated from the document (<see cref="QuestionTexts"/>).
/// </summary>
public sealed record EvaluationQuestionDto(Guid Id, string Layer, string State, string? Question, string? ExpectedAnswer, IReadOnlyList<Guid> ExpectedDocumentIds,
    string? Origin, string? CreatedBy, DateTimeOffset? RetiredAt)
{
    public bool Withheld { get; init; }
}

/// <summary>
/// What is shown of test questions whose document is out of the answers (Decisions "Sources that need a sign-in"): the expected answer says
/// what the document says, and a generated question was made from it. A question that somebody wrote is that person's own. A generated question
/// whose document has been purged isn't shown either: whose document it was can't be told any more.
/// </summary>
internal sealed class QuestionTexts(IReadOnlySet<Guid> known, IReadOnlySet<Guid> withheld)
{
    public static async Task<QuestionTexts> ReadAsync(RagDbContext db, IReadOnlyDictionary<Guid, DateTimeOffset> sources, IEnumerable<Guid> documents, CancellationToken ct)
    {
        Guid[] ids = [.. documents.Distinct()];
        var rows = ids.Length == 0 ? [] : await db.Documents.AsNoTracking().Where(d => ids.Contains(d.Id)).Select(d => new { d.Id, d.SourceId }).ToListAsync(ct);
        return new(rows.Select(r => r.Id).ToHashSet(), rows.Where(r => sources.ContainsKey(r.SourceId)).Select(r => r.Id).ToHashSet());
    }

    public bool IsWithheld(IReadOnlyList<Guid> expected) => expected.Any(withheld.Contains);

    public bool ShowsQuestion(string layer, IReadOnlyList<Guid> expected) =>
        layer != EvaluationLayers.Generated || expected.Count == 0 || (expected.Any(known.Contains) && !IsWithheld(expected));

    public EvaluationQuestionDto Shown(EvaluationQuestionDto question)
    {
        var shown = ShowsQuestion(question.Layer, question.ExpectedDocumentIds);
        return shown && !IsWithheld(question.ExpectedDocumentIds) ? question
            : question with { Question = shown ? question.Question : null, ExpectedAnswer = null, Withheld = true };
    }
}

/// <summary>
/// A run. <see cref="Candidate"/> marks an on-demand run under unsaved settings; <see cref="ThresholdProposal"/> is the
/// worker's coverage-threshold proposal as stored (<c>CoverageProposal</c>: the proposed <c>coverageMaxDistance</c> and
/// <c>coverageMinKeywordScore</c> with the questions each misclassifies; admin design §7.1). <see cref="DocumentGone"/> is the
/// questions the run left out because an expected document is gone (processing design §13.3), read from the run's job result;
/// null once the job is past retention or while the run is unfinished.
/// </summary>
/// <summary>
/// A run as the admin shows it; <paramref name="ComparedRecallAtK"/> is the compared run's recall@k, so the knowledge base's
/// Quality dot judges "worse" by Home's rule (<see cref="AttentionList.Points"/>: 5 points or more below it).
/// </summary>
public sealed record EvaluationRunDto(
    Guid Id, string Kind, string Variant, int? QuestionCount, int K, int? Found, decimal? RecallAtK, decimal? Mrr, int? Wins, int? Losses, Guid? ComparedRunId,
    bool Candidate, JsonElement? ThresholdProposal, DateTimeOffset StartedAt, DateTimeOffset? FinishedAt, int? DocumentGone, decimal? ComparedRecallAtK = null)
{
    public static EvaluationRunDto Of(EvaluationRun r, int? documentGone, decimal? comparedRecallAtK = null) => new(r.Id, r.Kind, r.Variant, r.QuestionCount, r.K,
        r.Found, r.RecallAtK, r.Mrr, r.Wins, r.Losses, r.ComparedRunId, r.Candidate,
        r.ThresholdProposal is { } proposal ? JsonDocument.Parse(proposal).RootElement.Clone() : null, r.StartedAt, r.FinishedAt, documentGone, comparedRecallAtK);
}

/// <summary>
/// What generating would do now: the kind, the models, the worker's target and the questions still needed, the model calls,
/// and the tokens and cost (null without prices) as an estimate.
/// </summary>
public sealed record GenerationForecast(
    string Kind, string? Model, string? JudgeModel, int LiveDocuments, int EligibleChunks, int ActiveQuestions, int Target, int Needed, int ModelCalls,
    long EstimatedTokens, decimal? EstimatedCostUsd);

/// <summary>The generation job: enqueued now, or the one already queued or running; with the forecast it was started on.</summary>
public sealed record EvaluationGenerationStarted(Guid JobId, bool AlreadyQueued, GenerationForecast Forecast);

/// <summary>One question's figures; <see cref="Question"/> null: generated from a document that is out of the answers (<see cref="QuestionTexts"/>).</summary>
public sealed record EvaluationResultDto(Guid QuestionId, string? Question, string Layer, int? Rank, int? PreviousRank, bool? Hit, string? Coverage, float? BestDistance,
    float? BestKeywordScore);

/// <summary>The command enqueued; the worker writes the question (poll <c>GET /api/jobs/{jobId}</c> or the questions).</summary>
public sealed record EvaluationQuestionJob(Guid JobId, Guid QuestionId);

/// <summary>The <c>eval</c> job: enqueued now, or the one already queued or running (<see cref="AlreadyQueued"/>).</summary>
public sealed record EvaluationRunStarted(Guid JobId, bool AlreadyQueued);

public sealed record EvaluationQuestionRequest : AdminRequest
{
    [Required, StringLength(500, MinimumLength = 1)]
    public string Question { get; init; } = "";

    [StringLength(1000)]
    public string? ExpectedAnswer { get; init; }

    /// <summary>Live documents of the collection a correct retrieval returns; empty = the question expects not found.</summary>
    [MaxLength(10)]
    public IReadOnlyList<Guid> ExpectedDocumentIds { get; init; } = [];
}

public sealed record EvaluationRunRequest : AdminRequest
{
    /// <summary>
    /// Default: <c>hybrid</c>. The P1a three-way gold-set run lists all three (item 21). The contract's names
    /// (<c>hybrid</c>, <c>vector</c>, <c>hybrid-no-decompounder</c>, as the job payload and <c>EvaluationRuns.Variant</c>);
    /// the enum names (<c>Hybrid</c>, …) are read too.
    /// </summary>
    [MaxLength(3)]
    public IReadOnlyList<VariantName>? Variants { get; init; }

    /// <summary>
    /// Unsaved retrieval settings (V16) to compare with the saved ones: each variant runs twice, the second run marked
    /// <c>candidate</c> (processing design §14.5). Saving them is <c>PUT /api/collections/{id}/retrieval-settings</c>.
    /// </summary>
    public JsonElement? CandidateSettings { get; init; }
}

/// <summary>An evaluation variant by the contract's kebab-case name (<see cref="EvaluationVariant"/>).</summary>
[System.Text.Json.Serialization.JsonConverter(typeof(VariantNameConverter))]
public readonly record struct VariantName(EvaluationVariant Value);

/// <summary>Reads and writes <see cref="VariantName"/> as the contract's names, accepting the enum names on read.</summary>
public sealed class VariantNameConverter : System.Text.Json.Serialization.JsonConverter<VariantName>
{
    public override VariantName Read(ref System.Text.Json.Utf8JsonReader reader, Type typeToConvert, System.Text.Json.JsonSerializerOptions options)
    {
        var text = reader.TokenType == System.Text.Json.JsonTokenType.String ? reader.GetString() : null;
        var match = Enum.GetValues<EvaluationVariant>().Cast<EvaluationVariant?>().FirstOrDefault(v =>
            string.Equals(System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(v!.Value.ToString()), text, StringComparison.Ordinal) ||
            string.Equals(v!.Value.ToString(), text, StringComparison.OrdinalIgnoreCase));
        return match is { } value ? new VariantName(value) : throw new System.Text.Json.JsonException($"Unknown evaluation variant '{text}'.");
    }

    public override void Write(System.Text.Json.Utf8JsonWriter writer, VariantName value, System.Text.Json.JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(writer);
        writer.WriteStringValue(System.Text.Json.JsonNamingPolicy.KebabCaseLower.ConvertName(value.Value.ToString()));
    }
}
