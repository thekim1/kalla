using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Channels;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Kalla.AdminApi.Assistants;

namespace Kalla.AdminApi.Skills;

/// <summary>
/// The skill gate's fixed parts (tools design §3.7): its step and service subject, the questions of a version's
/// <c>evals/evals.json</c>, and each result's id (one per question and model).
/// </summary>
public static class SkillGate
{
    /// <summary>The gate's <c>x-fors-step</c> (§3.7).</summary>
    public const string Step = "skill-gate";

    /// <summary>The subject the gate's turns run as, so its tool calls are audited as the service's (§3.7).</summary>
    public const string ServiceSubject = "kalla-admin:skill-gate";

    /// <summary>Fewer retrieval questions than this give "too few questions" in place of the measure (§3.7).</summary>
    public const int MinRetrievalQuestions = 5;

    /// <summary>The ranks the retrieval measure reads (recall@10, §3.7).</summary>
    public const int K = 10;

    /// <summary>A gate run older than this without a finish no longer blocks a new one (Run again).</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromHours(2);

    /// <summary>
    /// A question of the version's test file: its prompt, whether the skill should answer it (<c>kalla.expect_skill</c>,
    /// default true), the expected tools (<c>server/tool</c>) and the expected documents (ids).
    /// </summary>
    public sealed record Question(int Id, string Prompt, bool ExpectSkill, IReadOnlyList<string> ExpectedTools, IReadOnlyList<Guid> ExpectedDocuments);

    /// <summary>The questions of <paramref name="testQuestions"/> (the version's <c>evals.json</c>); none when it has none.</summary>
    public static IReadOnlyList<Question> Questions(string? testQuestions)
    {
        if (string.IsNullOrWhiteSpace(testQuestions) || JsonNode.Parse(testQuestions) is not JsonObject root || root["evals"] is not JsonArray evals)
        {
            return [];
        }

        var questions = new List<Question>();
        foreach (var item in evals.OfType<JsonObject>())
        {
            if (item["id"] is not JsonValue id || !id.TryGetValue<int>(out var number) || item["prompt"] is not JsonValue p || !p.TryGetValue<string>(out var prompt))
            {
                continue;
            }

            var kalla = item["kalla"] as JsonObject;
            var expect = kalla?["expect_skill"] is JsonValue e && e.TryGetValue<bool>(out var expected) ? expected : true;
            var tools = kalla?["expected_tools"] is JsonArray t ? t.OfType<JsonValue>().Select(v => v.GetValue<string>()).ToList() : [];
            // Stored as document ids (picked in the admin UI, §3.7); an entry without one counts for nothing here.
            var documents = kalla?["expected_documents"] is JsonArray d
                ? d.OfType<JsonObject>().Select(o => (o["document_id"] ?? o["id"]) is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g) ? g : Guid.Empty)
                    .Where(g => g != Guid.Empty).ToList()
                : [];
            questions.Add(new Question(number, prompt, expect, tools, documents));
        }

        return questions;
    }

    /// <summary>A result's id: the version, the question and the model, so a run started again skips what it has.</summary>
    public static Guid ResultId(Guid versionId, int questionId, string model)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{versionId:N}/{questionId}/{model}"));
        return new Guid(hash.AsSpan(0, 16));
    }

    /// <summary>The model's name for a <c>server/tool</c> reference (§6.4).</summary>
    public static string? ModelName(string reference)
    {
        var slash = reference.IndexOf('/', StringComparison.Ordinal);
        return slash <= 0 ? null : ToolModelNames.For(reference[..slash], reference[(slash + 1)..]);
    }
}

/// <summary>
/// The skill gate (tools design §3.7, processing §13.4): publishing a version, or Run again, starts one run per version in
/// kalla-admin (under an advisory lock on the version; a run a restart left unfinished is started again at start-up). Each
/// question of the version's test file runs on every model of the active assistants that link the skill, through the test
/// panel as that assistant would answer (the agent loop with the version under test, its read-only tools through the admin's
/// hub, or the RAG path), at temperature 0 as <c>skill-gate</c>; one <c>EvaluationResults</c> row per question and model. The
/// report compares with the served version's last finished run. It blocks nothing but serve before it finishes (V18).
/// </summary>
public sealed partial class SkillGateRunner(IServiceScopeFactory scopes, AdminTestPanel panel, TimeProvider time, ILogger<SkillGateRunner> logger)
    : BackgroundService
{
    private readonly Channel<Guid> _queue = Channel.CreateUnbounded<Guid>();

    /// <summary>
    /// Starts the gate run of <paramref name="version"/> (a published version): the run row now, the questions in the
    /// background. The version's run that is still going is returned as it is (one per version).
    /// </summary>
    public async Task<EvaluationRun> StartAsync(RagDbContext db, Skill skill, SkillVersion version, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(version);
        var strategy = db.Database.CreateExecutionStrategy();
        var (run, created) = await strategy.ExecuteAsync(async token =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(token);
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({version.Id.ToString()}, 4712))", token);
            var now = time.GetUtcNow();
            var going = await db.EvaluationRuns.SingleOrDefaultAsync(r => r.Kind == EvaluationRunKinds.SkillGate && r.SubjectId == version.Id && r.FinishedAt == null
                && r.StartedAt > now - SkillGate.Stale, token);
            if (going is not null)
            {
                return (going, false);
            }

            var questions = SkillGate.Questions(version.TestQuestions).Count;
            var started = new EvaluationRun
            {
                SetId = null, Classification = skill.Classification, Kind = EvaluationRunKinds.SkillGate, SubjectId = version.Id, K = SkillGate.K,
                ComparedRunId = await ComparedRunAsync(db, skill, version, token), QuestionCount = questions, StartedAt = now, LinkedCollectionIds = [],
                FinishedAt = questions == 0 ? now : null,
            };
            db.EvaluationRuns.Add(started);
            await db.SkillVersions.Where(v => v.Id == version.Id).ExecuteUpdateAsync(s => s.SetProperty(v => v.GateRunId, started.Id), token);
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return (started, true);
        }, ct);

        if (created && run.FinishedAt is null)
        {
            _queue.Writer.TryWrite(run.Id);
        }

        return run;
    }

    /// <summary>The served version's last finished gate run, to compare with; null when none is served or it has none.</summary>
    private static async Task<Guid?> ComparedRunAsync(RagDbContext db, Skill skill, SkillVersion version, CancellationToken ct)
    {
        var served = await db.Skills.AsNoTracking().Where(s => s.Id == skill.Id).Select(s => s.ServedVersionId).SingleAsync(ct);
        return served is not { } id || id == version.Id
            ? null
            : await db.EvaluationRuns.AsNoTracking()
                .Where(r => r.Kind == EvaluationRunKinds.SkillGate && r.SubjectId == id && r.FinishedAt != null)
                .OrderByDescending(r => r.StartedAt).Select(r => (Guid?)r.Id).FirstOrDefaultAsync(ct);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // §3.7: a run a restart left unfinished is started again; the results it has are kept and its questions skipped.
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
            foreach (var id in await db.EvaluationRuns.AsNoTracking().Where(r => r.Kind == EvaluationRunKinds.SkillGate && r.FinishedAt == null)
                         .OrderBy(r => r.StartedAt).Select(r => r.Id).ToListAsync(stoppingToken))
            {
                _queue.Writer.TryWrite(id);
            }
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException or TimeoutException)
        {
            LogResumeFailed(logger, ex);
        }

        await foreach (var runId in _queue.Reader.ReadAllAsync(stoppingToken))
        {
            try
            {
                await RunAsync(runId, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogRunFailed(logger, ex, runId);
                await FinishAsync(runId, CancellationToken.None);
            }
        }
    }

    /// <summary>
    /// Runs the questions of a gate run that it has no result for yet, on every model, and finishes it; exposed for tests,
    /// which await it.
    /// </summary>
    public async Task RunAsync(Guid runId, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
        var run = await db.EvaluationRuns.AsNoTracking().SingleAsync(r => r.Id == runId, ct);
        if (run.FinishedAt is not null)
        {
            return;
        }

        var version = await db.SkillVersions.AsNoTracking().SingleAsync(v => v.Id == run.SubjectId, ct);
        var skill = await db.Skills.AsNoTracking().SingleAsync(s => s.Id == version.SkillId, ct);
        var questions = SkillGate.Questions(version.TestQuestions);
        var tested = await EntryAsync(db, version, ct);
        var skillTools = await SkillToolNamesAsync(db, version.Id, ct);
        var done = await db.EvaluationResults.AsNoTracking().Where(r => r.RunId == runId).Select(r => r.QuestionId).ToHashSetAsync(ct);
        var assistants = await AssistantsAsync(db, skill.Id, ct);
        // Saved before the first answer, with those of a run that goes on after a restart.
        var linked = run.LinkedCollectionIds?.Union(assistants.SelectMany(a => a.Published.LinkedCollectionIds())).ToArray();
        await db.EvaluationRuns.Where(r => r.Id == runId).ExecuteUpdateAsync(s => s.SetProperty(r => r.LinkedCollectionIds, linked), ct);
        foreach (var (assistant, published) in assistants)
        {
            // §3.7: as the assistant would answer, at temperature 0.
            var answering = AtTemperatureZero(published);
            foreach (var question in questions)
            {
                var id = SkillGate.ResultId(version.Id, question.Id, published.GatewayModel!);
                if (done.Contains(id))
                {
                    continue;
                }

                var result = await AnswerAsync(db, assistant, answering, tested, question, skill.Id, skillTools, id, run, ct);
                db.EvaluationResults.Add(result);
                try
                {
                    await db.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation })
                {
                    // Another run of the same gate (the background one, or a second instance) wrote this result first.
                }

                db.ChangeTracker.Clear();
            }
        }

        await FinishAsync(runId, ct);
    }

    private async Task<EvaluationResult> AnswerAsync(RagDbContext db, Assistant assistant, AssistantVersion answering, SkillVersionEntry tested,
        SkillGate.Question question, Guid skillId, IReadOnlySet<string> skillTools, Guid resultId, EvaluationRun run, CancellationToken ct)
    {
        var result = new EvaluationResult
        {
            RunId = run.Id, QuestionId = resultId, Classification = run.Classification, Question = question.Prompt, Model = answering.GatewayModel,
        };
        try
        {
            var answer = await panel.AnswerAsync(db, SkillGate.ServiceSubject, assistant, answering, new AssistantTestRequest { Question = question.Prompt },
                SkillGate.Step, ct, options: new PanelOptions(tested, SkillGate.Step, SkillGate.ServiceSubject));
            result.Answer = AssistantTestJudge.Cut(answer.Answer.Delivered);
            if (question.ExpectedDocuments.Count > 0)
            {
                var rank = answer.Retrieval.Candidates.Where(c => c.Rank <= SkillGate.K).FirstOrDefault(c => question.ExpectedDocuments.Contains(c.DocumentId))?.Rank;
                (result.ExpectedRank, result.Hit) = (rank, rank is not null);
            }

            if (question.ExpectedTools.Count > 0)
            {
                // §3.7: an expected tool called with schema-valid arguments and answered ok.
                var expected = question.ExpectedTools.Select(SkillGate.ModelName).OfType<string>().ToHashSet(StringComparer.Ordinal);
                result.ToolUse = answer.ToolCalls.Any(c => expected.Contains(c.Tool) && c.State == ToolCallOutcomes.Ok);
            }

            if (!question.ExpectSkill)
            {
                // §3.7: no tool of the skill called (progressive: and the skill not loaded).
                result.Restrained = !answer.ToolCalls.Any(c => skillTools.Contains(c.Tool)) && !answer.LoadedSkills.Contains(skillId);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A question that could not be answered counts as missed for every measure it has, with the reason kept.
            result.JudgeNote = AssistantTestJudge.Cut(AssistantTestJudge.FailureText(ex));
            result.Hit = question.ExpectedDocuments.Count > 0 ? false : null;
            result.ToolUse = question.ExpectedTools.Count > 0 ? false : null;
            result.Restrained = question.ExpectSkill ? null : false;
        }

        return result;
    }

    /// <summary>
    /// The assistants the gate answers as (§3.7): one active assistant per distinct model among those whose published version
    /// links the skill, the first by name.
    /// </summary>
    public static async Task<IReadOnlyList<(Assistant Assistant, AssistantVersion Published)>> AssistantsAsync(RagDbContext db, Guid skillId, CancellationToken ct)
    {
        var rows = await (from a in db.Assistants.AsNoTracking()
                          join v in db.AssistantVersions.AsNoTracking() on a.PublishedVersionId equals v.Id
                          where a.State == AssistantStates.Active
                          orderby a.Name
                          select new { Assistant = a, Version = v }).ToListAsync(ct);
        return [.. rows.Where(r => r.Version.Skills.Any(l => l.SkillId == skillId) && !string.IsNullOrWhiteSpace(r.Version.GatewayModel))
            .GroupBy(r => r.Version.GatewayModel, StringComparer.Ordinal).Select(g => (g.First().Assistant, g.First().Version))];
    }

    /// <summary>
    /// The published version as the gate answers with it: <c>answer.temperature</c> 0 (§3.7), nothing else changed. The
    /// version was read without tracking and is never saved, so it is changed in place.
    /// </summary>
    private static AssistantVersion AtTemperatureZero(AssistantVersion published)
    {
        var steps = (JsonNode.Parse(string.IsNullOrWhiteSpace(published.QuerySteps) ? "{}" : published.QuerySteps) as JsonObject) ?? [];
        var answer = steps["answer"] as JsonObject ?? [];
        answer["temperature"] = 0;
        steps["answer"] = answer;
        published.QuerySteps = steps.ToJsonString();
        return published;
    }

    /// <summary>The version under test as the catalog holds a served one: its tools, files (paths and hashes) and texts.</summary>
    private static async Task<SkillVersionEntry> EntryAsync(RagDbContext db, SkillVersion version, CancellationToken ct)
    {
        var tools = await db.SkillVersionLinks.AsNoTracking().Where(l => l.SkillVersionId == version.Id).Select(l => l.ToolId).ToListAsync(ct);
        var files = await db.SkillVersionFiles.AsNoTracking().Where(f => f.SkillVersionId == version.Id).OrderBy(f => f.Path)
            .Select(f => new { f.Path, f.Sha256 }).ToListAsync(ct);
        return new SkillVersionEntry(version.Id, version.SkillId, tools, files.Count > 0, version.VersionLabel, version.Instructions)
        {
            Description = version.Description,
            Files = [.. files.Select(f => new SkillFileEntry(f.Path, Convert.ToHexStringLower(f.Sha256)))],
        };
    }

    /// <summary>The model names of the version's tools, for the restraint measure.</summary>
    private static async Task<IReadOnlySet<string>> SkillToolNamesAsync(RagDbContext db, Guid versionId, CancellationToken ct)
    {
        var rows = await (from l in db.SkillVersionLinks.AsNoTracking()
                          join t in db.Tools.AsNoTracking() on l.ToolId equals t.Id
                          join s in db.ToolServers.AsNoTracking() on t.ToolServerId equals s.Id
                          where l.SkillVersionId == versionId
                          select new { s.Slug, t.Name }).ToListAsync(ct);
        return rows.Select(r => ToolModelNames.For(r.Slug, r.Name)).OfType<string>().ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Finishes the run with its retrieval measures and the changes against the compared run.</summary>
    private async Task FinishAsync(Guid runId, CancellationToken ct)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
            var run = await db.EvaluationRuns.SingleAsync(r => r.Id == runId, ct);
            var results = await db.EvaluationResults.AsNoTracking().Where(r => r.RunId == runId).ToListAsync(ct);
            var compared = run.ComparedRunId is { } c ? await db.EvaluationResults.AsNoTracking().Where(r => r.RunId == c).ToListAsync(ct) : [];
            var retrieval = SkillGateReport.Retrieval(results);
            var changes = SkillGateReport.Changes(results, compared);
            run.Found = results.Count(r => r.Hit == true);
            run.RecallAtK = retrieval.Recall;
            run.Mrr = retrieval.Mrr;
            run.Wins = changes.Count(x => x.Better);
            run.Losses = changes.Count(x => !x.Better);
            run.FinishedAt = time.GetUtcNow();
            await db.SaveChangesAsync(ct);
            LogRunFinished(logger, runId, results.Count);
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException or TimeoutException or DbUpdateException)
        {
            LogRunFailed(logger, ex, runId);
        }
    }

    [LoggerMessage(LogLevel.Information, "Skill gate run {RunId} finished with {Results} results")]
    private static partial void LogRunFinished(ILogger logger, Guid runId, int results);

    [LoggerMessage(LogLevel.Error, "Skill gate run {RunId} failed")]
    private static partial void LogRunFailed(ILogger logger, Exception exception, Guid runId);

    [LoggerMessage(LogLevel.Error, "The unfinished skill gate runs could not be read at start-up")]
    private static partial void LogResumeFailed(ILogger logger, Exception exception);
}

/// <summary>The gate's measures and comparison (tools design §3.7), from its results; per model on read.</summary>
public static class SkillGateReport
{
    /// <summary>Recall@10 and MRR over the results with expected documents; null without any.</summary>
    public static (decimal? Recall, decimal? Mrr, int Questions) Retrieval(IReadOnlyCollection<EvaluationResult> results)
    {
        var asked = results.Where(r => r.Hit is not null).ToList();
        if (asked.Count == 0)
        {
            return (null, null, 0);
        }

        var recall = (decimal)asked.Count(r => r.Hit == true) / asked.Count;
        var mrr = asked.Sum(r => r.ExpectedRank is { } rank ? 1m / rank : 0m) / asked.Count;
        return (Math.Round(recall, 4), Math.Round(mrr, 4), asked.Count);
    }

    /// <summary>The share of true among the results that have the measure; null without any.</summary>
    public static (decimal? Share, int Questions) Share(IEnumerable<bool?> values)
    {
        var asked = values.Where(v => v is not null).ToList();
        return asked.Count == 0 ? (null, 0) : (Math.Round((decimal)asked.Count(v => v == true) / asked.Count, 4), asked.Count);
    }

    /// <summary>A question that got better or worse on a model against the compared run, and in which measure.</summary>
    public sealed record Change(string Question, string Model, string Measure, bool Better);

    /// <summary>The changes of <paramref name="results"/> against <paramref name="compared"/>, matched by question text and model.</summary>
    public static IReadOnlyList<Change> Changes(IReadOnlyCollection<EvaluationResult> results, IReadOnlyCollection<EvaluationResult> compared)
    {
        var before = compared.Where(r => r.Question is not null && r.Model is not null)
            .GroupBy(r => (r.Question!, r.Model!)).ToDictionary(g => g.Key, g => g.First());
        var changes = new List<Change>();
        foreach (var now in results.Where(r => r.Question is not null && r.Model is not null))
        {
            if (!before.TryGetValue((now.Question!, now.Model!), out var then))
            {
                continue;
            }

            Compare("retrieval", then.Hit, now.Hit);
            Compare("tool-use", then.ToolUse, now.ToolUse);
            Compare("restraint", then.Restrained, now.Restrained);

            void Compare(string measure, bool? was, bool? is_)
            {
                if (was is { } w && is_ is { } i && w != i)
                {
                    changes.Add(new Change(now.Question!, now.Model!, measure, i));
                }
            }
        }

        return changes;
    }
}
