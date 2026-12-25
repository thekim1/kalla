using System.ComponentModel.DataAnnotations;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Answering;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Admin;
using Kalla.Domain.Retrieval;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Access;
using Kalla.Infrastructure.Gateway;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Collections;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Skills;
using Levels = Kalla.AdminApi.Collections.Levels;

namespace Kalla.AdminApi.Assistants;

/// <summary>
/// The test panel (admin design §4.9): <c>Kalla.Answering</c>'s own <see cref="ChatService"/> and
/// <see cref="KnowledgeService"/> run in <c>kalla-admin</c> over a per-call view of the policy snapshot, so the panel never
/// answers with different code than chat. The view: the assistant's draft (or published version) as its published
/// version, its linked collections live even when not yet published, the principal <c>admin-console</c> with the admin's
/// <c>oid</c>, and a policy that allows the assistant (the admin's department scope was checked; audiences are ignored).
/// Nothing is stored but the usage: no audit entry, no 6007, no conversation, no <c>AssistantDailyTotals</c>; the retrieval
/// counter of the panel is never flushed. Every model call of the turn is upserted into <c>AssistantDailyUsage</c> under the
/// assistant and the <c>admin-console</c> client row (§4.9; cost-attribution §5 C2).
/// </summary>
public static class AssistantTestEndpoints
{
    /// <summary>The panel's rate limiter policy: 20 test questions per minute per user (§4.9).</summary>
    public const string RatePolicy = "test-panel";

    public const int QuestionsPerMinute = 20;

    public static RouteGroupBuilder MapAssistantTest(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapPost("/assistants/{id:guid}/test", async (Guid id, AssistantTestRequest request, AdminContext admin, AdminTestPanel panel, CancellationToken ct) =>
                await panel.RunAsync(admin, id, request, ct))
            .WithTags("Assistants").RequireAuthorization(AdminPolicies.EditOrEditSkills).RequireRateLimiting(RatePolicy).WithName("TestAssistant")
            .WithSummary("Answer one question with the draft (or the published version); nothing is stored");
        return api;
    }
}

/// <summary>Runs the panel: builds the snapshot view per call and the chat pipeline over it.</summary>
public sealed partial class AdminTestPanel(
    PolicySnapshotStore snapshots, AdminRetrieval retrieval, GatewayChatClient gateway, IOptions<ChatOptions> chatOptions, GatewayCeiling serviceCeiling,
    NpgsqlDataSource dataSource, TimeProvider time, ILoggerFactory loggers, IMeterFactory meters, Kalla.Answering.Agent.AgentToolServices? agentTools = null) : IDisposable
{
    /// <summary>The candidate text shown per hit (§4.9).</summary>
    public const int TextLength = 600;

    /// <summary>The client row the panel's usage is written under (identity §4.1: name <c>admin-console</c>, kind <c>internal</c>).</summary>
    public const string ClientName = Domain.Entities.Client.AdminConsoleName;

    private readonly ILogger _logger = loggers.CreateLogger<AdminTestPanel>();

    // Never started as a hosted service, so nothing it counts is written (§4.9: nothing is stored).
    private readonly RetrievalCounter _counter = new(dataSource, time, loggers.CreateLogger<RetrievalCounter>());
    private readonly Counter<long> _runs = meters.Create("Kalla.AdminApi").CreateCounter<long>("rag.admin.test_panel");

    public async Task<AssistantTestResult> RunAsync(AdminContext admin, Guid id, AssistantTestRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(admin);
        ArgumentNullException.ThrowIfNull(request);
        var departments = admin.Departments().Select(d => d.Id);
        var assistant = await admin.Db.Assistants.AsNoTracking().SingleOrDefaultAsync(a => a.Id == id && departments.Contains(a.DepartmentId), ct)
            ?? throw AdminFaults.Of(AdminErrorCodes.NotFound);
        var versionId = request.Target == AssistantTestTarget.Published ? assistant.PublishedVersionId : assistant.DraftVersionId ?? assistant.PublishedVersionId;
        var version = versionId is { } v ? await admin.Db.AssistantVersions.AsNoTracking().SingleAsync(x => x.Id == v, ct) : throw AdminFaults.Of(AdminErrorCodes.NoDraft);
        if (string.IsNullOrWhiteSpace(version.GatewayModel))
        {
            throw AdminFaults.Field("gatewayModel", AdminErrorCodes.InvalidValue);
        }

        return await AnswerAsync(admin.Db, admin.Actor ?? "admin", assistant, version, request, "chat-answer", ct);
    }

    /// <summary>
    /// One question answered by <paramref name="version"/> as the panel does (§4.9): the snapshot view with the version as the
    /// assistant's published one, the <c>admin-console</c> client, the assistant's gateway key, the usage written under
    /// <c>admin-console</c>. <paramref name="answerStep"/> is the answer call's <c>x-fors-step</c> (<c>chat-answer</c> in the panel,
    /// <c>assistant-test</c> for a test-question run, §7.4). Used outside a request by <see cref="AssistantTestRunner"/> and
    /// <see cref="AnswerEvaluationService"/>; <paramref name="textLength"/> is how much of each candidate's text is returned
    /// (<see cref="TextLength"/> in the panel, more for the answer judge, which reads the cited text).
    /// </summary>
    public async Task<AssistantTestResult> AnswerAsync(RagDbContext db, string actor, Domain.Entities.Assistant assistant, Domain.Entities.AssistantVersion version,
        AssistantTestRequest request, string answerStep, CancellationToken ct, int textLength = TextLength, PanelOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(request);
        var id = assistant.Id;
        if (string.IsNullOrWhiteSpace(version.GatewayModel))
        {
            throw AdminFaults.Field("gatewayModel", AdminErrorCodes.InvalidValue);
        }

        var configVersion = await db.ConfigVersion.AsNoTracking().Select(x => x.Version).SingleAsync(ct);
        var current = await snapshots.LoadAsync(configVersion, ct);
        var audience = await db.AssistantAudiences.AsNoTracking().Where(a => a.AssistantId == id && a.Kind == Domain.Entities.AssistantAudienceKinds.Client)
            .Select(a => a.SubjectId).ToListAsync(ct);
        // only what the assistant's department may link (V11: its own collections and those shared with it). A draft can
        // hold another department's link (a copy, or a share withdrawn since); the panel, the test runs and the nightly answer
        // run must not search it.
        var linkable = await CollectionSharing.LinkableAsync(db, assistant.DepartmentId, version.LinkedCollectionIds(), ct);
        // The same for skills (V12): only those the department may use reach the panel's prompt, at their served versions.
        var usableSkills = await SkillRules.UsableAsync(db, assistant.DepartmentId, [.. version.Skills.Select(l => l.SkillId)], ct);
        var (view, client, notPublished) = View(current, assistant, version, linkable, usableSkills, audience, request.History.Count > 0);
        if (options?.SkillVersion is { } tested && view.ToolCatalog.Skills.TryGetValue(tested.SkillId, out var testedSkill))
        {
            // The skill gate (tools §3.7): the version under test stands in for the skill's served one.
            var skills = view.ToolCatalog.Skills.ToDictionary();
            skills[tested.SkillId] = testedSkill with { ServedVersionId = tested.Id };
            var versions = view.ToolCatalog.SkillVersions.ToDictionary();
            versions[tested.Id] = tested;
            view = view with { ToolCatalog = view.ToolCatalog with { Skills = skills, SkillVersions = versions } };
        }

        // A service run (the skill gate) calls as kalla-admin's own subject, so its tool calls are audited as the service's.
        var who = new RagPrincipal(options?.ServiceSubject is null ? SubjectKind.EntraUser : SubjectKind.Application, options?.ServiceSubject ?? actor, null, null,
            client, CredentialKind.AccessToken, null,
            new HashSet<string>(StringComparer.Ordinal), new MembershipFacts(new HashSet<Guid>(), new HashSet<string>(StringComparer.Ordinal), true), view.Version);

        var source = new FixedSnapshot(view);
        var policy = new PanelPolicy(id);
        var knowledge = new KnowledgeService(source, policy, retrieval.Engine, retrieval.Hydrator, retrieval.Embedder, _counter, dataSource, new NoDownloadLinks(),
            time, loggers.CreateLogger<KnowledgeService>());
        // §4.9 (P2): a version that uses tools answers through the agent loop, its server tools through the admin's own hub as admin-console.
        var chat = new ChatService(source, policy, knowledge, gateway, chatOptions, serviceCeiling, time, loggers.CreateLogger<ChatService>(), agentTools: agentTools);
        // §4.9 (#726): an asked level tightens the version's as a chat request's kalla.general_knowledge does (chat §3.8).
        var parsed = new ParsedChat(assistant.Slug, request.Question.Trim(), [.. request.History.Select(m => new ChatMessageIn(m.Role, m.Text))], false, true, null)
        {
            Kalla = request.GeneralKnowledge is { } level ? new KallaRequest(0, 0, GeneralKnowledgeLevels.Parse(level)) : null,
        };

        var started = Stopwatch.GetTimestamp();
        // B-39 (§4.9, chat §8.3): the turn's usage records as chat collects them, written under admin-console whatever the outcome.
        var usage = chat.Usage();
        var row = AdminConsoleRow(current);
        // Decisions "Cost per outcome" (chat §12.2): a turn that fails after a model call counts under error, or unavailable.
        var failed = Domain.Entities.MessageOutcomes.Error;
        // B-42 (cost-attribution §4.1): every call of the panel's turn, the answer included, runs as the assistant's gateway key.
        using var acting = GatewayCallScope.Begin(new GatewayCall(assistant.GatewayKeyId, AssistantId: assistant.Id));
        try
        {
            var plan = await chat.PlanAsync(who, parsed, usage, ct);
            if (options?.AgentStep is { } step && plan.Agent is { } turn)
            {
                plan = plan with { Agent = turn with { StepName = step } };
            }

            GatewayAnswer? answer = null;
            string delivered;
            var filtered = new Dictionary<string, int>(StringComparer.Ordinal);
            IReadOnlyList<PromptSource> cited = [];
            double? latencyMs = null;
            if (plan.Fixed is { } text)
            {
                delivered = text;
            }
            else if (plan.Agent is not null)
            {
                // Tools design §6, admin design §4.9: the agent run, read whole (the panel is not streamed); what it delivered is
                // what chat would have streamed.
                var call = Stopwatch.GetTimestamp();
                using var opened = await chat.OpenAnswerAsync(plan, stream: false, ct);
                var shown = new System.Text.StringBuilder();
                AnswerEvent.End end = new("stop", 0, 0);
                await foreach (var item in opened.ReadAsync(ct))
                {
                    switch (item)
                    {
                        case AnswerEvent.Own own:
                            shown.Append(own.Text);
                            break;
                        case AnswerEvent.Pieces pieces:
                            foreach (var piece in pieces.Items.OfType<AnswerPiece.Text>())
                            {
                                shown.Append(piece.Content);
                            }

                            break;
                        case AnswerEvent.End e:
                            end = e;
                            break;
                    }
                }

                latencyMs = Stopwatch.GetElapsedTime(call).TotalMilliseconds;
                plan = opened.Plan;
                delivered = shown.ToString();
                filtered = new Dictionary<string, int>(opened.Filtered, StringComparer.Ordinal);
                cited = opened.Cited;
                answer = new GatewayAnswer(plan.AgentResult?.Text ?? "", end.PromptTokens, end.CompletionTokens, end.FinishReason);
            }
            else
            {
                var call = Stopwatch.GetTimestamp();
                answer = await gateway.CompleteAsync(version.GatewayModel, plan.Ceiling, plan.Prompt!.Messages, plan.MaxTokens, plan.Settings.Temperature, plan.MessageId,
                    answerStep, ct, usage: usage.Add);
                latencyMs = Stopwatch.GetElapsedTime(call).TotalMilliseconds;
                var transducer = new AnswerTransducer(plan.Prompt.Sources, plan.Platform.AllowedLinkHosts, plan.Language);
                var pieces = transducer.Feed(answer.Text).Concat(transducer.Flush()).OfType<AnswerPiece.Text>();
                delivered = (plan.Caveat ?? "") + string.Concat(pieces.Select(p => p.Content)) + plan.Trailer;
                filtered = transducer.Filtered;
                cited = transducer.Cited;
            }

            _runs.Add(1, new KeyValuePair<string, object?>("outcome", ChatOutcomes.Name(plan.Outcome)));
            var citedChunks = cited.SelectMany(s => s.Chunks.Select(c => c.ChunkId)).ToHashSet();
            var linked = version.LinkedCollectionIds().Where(linkable.Contains).Where(view.Collections.ContainsKey).Select(c => view.Collections[c])
                .Select(c => new TestedCollectionRef(c.Id, c.Name, !notPublished.Contains(c.Id) && c.PublishedAt is not null)).ToList();
            var result = plan.Retrieval;
            var records = usage.Take();
            await WriteUsageAsync(row, assistant, client.Ceiling, usage.Started, records, ChatOutcomes.Name(plan.Outcome));
            return new AssistantTestResult(
                request.Target, version.Number,
                new TestRetrieval(linked, result?.Coverage, result?.Degraded,
                    [.. (result?.Results ?? []).Select(r => new TestCandidate(r.Rank, r.DocumentId, r.Citation.Title, r.Citation.Url ?? r.Citation.DisplayName, r.HeadingPath,
                        r.Text.Length <= textLength ? r.Text : r.Text[..textLength], r.Text.Length > textLength, r.Scores.VectorDistance, r.Scores.KeywordRank,
                        r.Scores.VectorRank, r.Scores.Fused, citedChunks.Contains(r.ChunkId)))],
                    result?.Timings),
                new TestCondense(plan.Condense is CondenseOutcome.Rewritten, plan.Condense?.ToString()),
                new TestAnswer(answer?.Text, delivered, filtered, [.. cited.Select(s => new TestCitation(s.Number, s.Citation.Id, s.Citation.Title))],
                    ChatOutcomes.Name(plan.Outcome), plan.Language),
                new TestGateway(version.GatewayModel, ResidencyCeiling.ToHeader(plan.Ceiling), latencyMs, answer?.PromptTokens, answer?.CompletionTokens,
                    plan.Fixed is null ? plan.MaxTokens : null, plan.Fixed is null ? plan.MaxTokensSource : null, answer?.FinishReason,
                    records.Sum(r => r.CostUsd + r.EstimatedCostUsd), records.Any(r => r.Estimated)),
                Stopwatch.GetElapsedTime(started).TotalMilliseconds, GeneralKnowledgeLevels.ToValue(plan.Settings.GeneralKnowledge))
            {
                // Tools design §3.9, admin design §4.9: the skills the prompt included and whether the version uses tools.
                Skills = [.. plan.Skills.Select(k => new TestSkill(k.SkillId, k.Name, k.Version, k.EstimatedTokens))],
                UsesTools = AssistantSkills.UsesTools(view.Assistants[id].Published, view.ToolCatalog),
                SkillInclusion = plan.Agent is { } agent ? (agent.Inclusion == SkillInclusion.Progressive ? "progressive" : "static") : "rag",
                LoadedSkills = [.. (plan.AgentResult?.LoadedSkillVersionIds ?? []).Select(v => plan.Skills.FirstOrDefault(s => s.VersionId == v)).OfType<IncludedSkill>()
                    .Select(s => s.SkillId)],
                ToolCalls = [.. (plan.AgentResult?.Calls ?? []).Select(c => new TestToolCall(c.Name, c.Outcome, c.DurationMs, c.Arguments,
                    c.Result.Length <= textLength ? c.Result : c.Result[..(textLength - (char.IsHighSurrogate(c.Result[textLength - 1]) ? 1 : 0))]))],
            };
        }
        catch (ChatException ex) when (ex.Unavailable)
        {
            // B-44 (chat §3.6): the same reason chat gives, the key's state or the gateway's budget message; never the key's name.
            _runs.Add(1, new KeyValuePair<string, object?>("outcome", "unavailable"));
            failed = Domain.Entities.MessageOutcomes.Unavailable;
            throw AdminFaults.Of(ex.Status == 402 ? AdminErrorCodes.TestBudgetExceeded : AdminErrorCodes.TestAssistantUnavailable,
                new Dictionary<string, string> { ["reason"] = ex.Message });
        }
        catch (ChatException ex)
        {
            _runs.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
            throw AdminFaults.Of(AdminErrorCodes.TestAnswerFailed, new Dictionary<string, string> { ["reason"] = ex.Code });
        }
        catch (GatewayKeyMissingException missing)
        {
            _runs.Add(1, new KeyValuePair<string, object?>("outcome", "error"));
            throw AdminFaults.Of(AdminErrorCodes.GatewayKeyMissing,
                new Dictionary<string, string> { ["model"] = version.GatewayModel, ["ceiling"] = ResidencyCeiling.ToHeader(missing.Ceiling) });
        }
        finally
        {
            // A turn that failed after a model call still paid for it (chat §12.1); after an answer nothing is left to take.
            if (usage.Take() is { Count: > 0 } paid)
            {
                await WriteUsageAsync(row, assistant, client.Ceiling, usage.Started, paid, failed);
            }
        }
    }

    /// <summary>
    /// One call of an answer judge for <paramref name="assistant"/>: <paramref name="model"/> at the assistant's level, as its
    /// gateway key, <paramref name="step"/> as <c>x-fors-step</c> (<c>assistant-test-judge</c> for a test question, §7.4;
    /// <c>eval-answer</c> for the nightly answer run, processing §14.8); its usage written under <c>admin-console</c> like the
    /// panel's. Returns the model's answer.
    /// </summary>
    public async Task<GatewayAnswer> JudgeAsync(Domain.Entities.Assistant assistant, string model, IReadOnlyList<ChatMessageIn> messages, CancellationToken ct,
        string step = AssistantTestJudge.Step, int maxTokens = AssistantTestJudge.MaxTokens)
    {
        ArgumentNullException.ThrowIfNull(assistant);
        ArgumentNullException.ThrowIfNull(messages);
        var current = snapshots.Current;
        var usage = new TurnUsage(current.ModelPrices, time.GetUtcNow());
        using var acting = GatewayCallScope.Begin(new GatewayCall(assistant.GatewayKeyId, AssistantId: assistant.Id));
        try
        {
            return await gateway.CompleteAsync(model, ResidencyCeiling.ForLevel(assistant.Classification), messages, maxTokens, 0, Guid.CreateVersion7(),
                step, ct, usage: usage.Add);
        }
        finally
        {
            await WriteUsageAsync(AdminConsoleRow(current), assistant, assistant.Classification, usage.Started, usage.Take());
        }
    }

    /// <summary>
    /// The registry's <c>admin-console</c> row (identity §4.1): the <c>internal</c> client of that name that kalla-migrate keeps as
    /// managed by the deployment (#712; one per kind and name, its name not editable); null before kalla-migrate has run.
    /// </summary>
    private static ClientEntry? AdminConsoleRow(PolicySnapshot snapshot) =>
        snapshot.Clients.Values.SingleOrDefault(c => c.Kind == Domain.Entities.ClientKinds.Internal && c.Name == ClientName && c.IsManagedByDeployment);

    /// <summary>
    /// Upserts <paramref name="records"/> into <c>chat."AssistantDailyUsage"</c> under the assistant and the <c>admin-console</c>
    /// row <paramref name="row"/> at <paramref name="level"/> (§4.9): one delta per step, in step order as the chat writer's key
    /// order (chat §12.2), then, for a test turn (<paramref name="outcome"/>; a judge call is none), one turn and the records' cost
    /// into <c>chat."AssistantDailyOutcomes"</c> (Decisions "Cost per outcome"), in one transaction. Without the row nothing is
    /// written and a warning is logged; a failed write is logged and dropped, so the test answer is unaffected. Never
    /// <c>AssistantDailyTotals</c>: test turns are not chat statistics.
    /// </summary>
    private async Task WriteUsageAsync(ClientEntry? row, Domain.Entities.Assistant assistant, string level, DateTimeOffset at, IReadOnlyList<UsageRecord> records,
        string? outcome = null)
    {
        if (records.Count == 0 && outcome is null)
        {
            return;
        }

        if (row is null)
        {
            LogNoClientRow(_logger, assistant.Id, records.Count);
            return;
        }

        try
        {
            var day = StockholmTime.DayOf(at);
            // Not cancelled with the request: the calls were paid for even when the admin left; the write is short.
            await using var connection = await dataSource.OpenConnectionAsync(CancellationToken.None);
            await using var transaction = await connection.BeginTransactionAsync(CancellationToken.None);
            foreach (var step in records.GroupBy(r => r.Step, StringComparer.Ordinal).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                await using var command = new NpgsqlCommand("""
                    INSERT INTO chat."AssistantDailyUsage" AS u ("Day", "AssistantId", "ClientId", "Classification", "Step", "DepartmentId", "Calls", "InputTokens",
                        "CachedInputTokens", "OutputTokens", "CostUsd", "EstimatedCalls", "EstimatedCostUsd")
                    VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)
                    ON CONFLICT ("Day", "AssistantId", "ClientId", "Classification", "Step") DO UPDATE SET
                        "Calls" = u."Calls" + excluded."Calls", "InputTokens" = u."InputTokens" + excluded."InputTokens",
                        "CachedInputTokens" = u."CachedInputTokens" + excluded."CachedInputTokens", "OutputTokens" = u."OutputTokens" + excluded."OutputTokens",
                        "CostUsd" = u."CostUsd" + excluded."CostUsd", "EstimatedCalls" = u."EstimatedCalls" + excluded."EstimatedCalls",
                        "EstimatedCostUsd" = u."EstimatedCostUsd" + excluded."EstimatedCostUsd"
                    """, connection, transaction)
                {
                    Parameters =
                    {
                        new() { Value = day }, new() { Value = assistant.Id }, new() { Value = row.Id }, new() { Value = level }, new() { Value = step.Key },
                        new() { Value = assistant.DepartmentId }, new() { Value = step.Count() }, new() { Value = step.Sum(r => r.InputTokens) },
                        new() { Value = step.Sum(r => r.CachedInputTokens) }, new() { Value = step.Sum(r => r.OutputTokens) },
                        new() { Value = step.Sum(r => r.CostUsd) }, new() { Value = step.Count(r => r.Estimated) }, new() { Value = step.Sum(r => r.EstimatedCostUsd) },
                    },
                };
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }

            if (outcome is not null)
            {
                await using var command = new NpgsqlCommand("""
                    INSERT INTO chat."AssistantDailyOutcomes" AS o ("Day", "AssistantId", "ClientId", "Classification", "Outcome", "DepartmentId", "Turns", "CostUsd",
                        "EstimatedCostUsd")
                    VALUES ($1, $2, $3, $4, $5, $6, 1, $7, $8)
                    ON CONFLICT ("Day", "AssistantId", "ClientId", "Classification", "Outcome") DO UPDATE SET
                        "Turns" = o."Turns" + excluded."Turns", "CostUsd" = o."CostUsd" + excluded."CostUsd",
                        "EstimatedCostUsd" = o."EstimatedCostUsd" + excluded."EstimatedCostUsd"
                    """, connection, transaction)
                {
                    Parameters =
                    {
                        new() { Value = day }, new() { Value = assistant.Id }, new() { Value = row.Id }, new() { Value = level }, new() { Value = outcome },
                        new() { Value = assistant.DepartmentId }, new() { Value = records.Sum(r => r.CostUsd) }, new() { Value = records.Sum(r => r.EstimatedCostUsd) },
                    },
                };
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }

            await transaction.CommitAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            LogUsageWriteFailed(_logger, ex, assistant.Id, records.Count);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Test panel usage of assistant {AssistantId} not written ({Calls} calls): no admin-console client row of kind internal")]
    private static partial void LogNoClientRow(ILogger logger, Guid assistantId, int calls);

    [LoggerMessage(Level = LogLevel.Error, Message = "Test panel usage of assistant {AssistantId} not written ({Calls} calls)")]
    private static partial void LogUsageWriteFailed(ILogger logger, Exception exception, Guid assistantId, int calls);

    /// <summary>
    /// The snapshot as the panel sees it: the tested version as the assistant's published one (active), its collections
    /// live, and the <c>admin-console</c> client at the assistant's level, or with test history at the level of the audience's
    /// history-storing clients (chat design §8.2). A distinct negative version keeps the per-instance caches apart. Only the
    /// links in <paramref name="linkable"/> are kept (V11's own and shared collections of the assistant's department).
    /// </summary>
    private static (PolicySnapshot View, ClientEntry Client, HashSet<Guid> NotPublished) View(PolicySnapshot current, Domain.Entities.Assistant assistant,
        Domain.Entities.AssistantVersion version, HashSet<Guid> linkable, HashSet<Guid> usableSkills, IReadOnlyList<Guid?> audience, bool withHistory)
    {
        var links = version.CollectionLinks.Where(l => linkable.Contains(l.CollectionId)).ToList();
        var entry = current.Assistants.TryGetValue(assistant.Id, out var known)
            ? known
            : new AssistantEntry(assistant.Id, assistant.Slug, assistant.Name, assistant.Classification, assistant.HistoryMode, assistant.State, assistant.DepartmentId,
                assistant.OwnerTeamId, null, []);
        entry = entry with
        {
            State = Domain.Entities.AssistantStates.Active,
            GatewayKeyId = assistant.GatewayKeyId, // the key as saved now, as the test runs (B-42)
            Published = new PublishedVersionEntry(version.Id, version.Number, version.GatewayModel!, links, version.SystemPrompt, version.QuerySteps,
                version.NotFound, version.PublishedAt)
            {
                Skills = [.. version.Skills.Where(l => usableSkills.Contains(l.SkillId)).Select(l => new AssistantSkillLink(l.SkillId, l.ExcludedToolIds))],
                ToolIds = Domain.Entities.ToolLink.Ids(version.Tools),
            },
        };
        var collections = current.Collections.ToDictionary();
        var notPublished = new HashSet<Guid>();
        foreach (var id in Domain.Entities.CollectionLink.Ids(links))
        {
            // Only the assistant's own department's unpublished collections: a shared one stays invisible until its owner publishes it.
            if (collections.TryGetValue(id, out var c) && !c.Deleted && c.PublishedAt is null && c.DepartmentId == assistant.DepartmentId)
            {
                notPublished.Add(id);
                collections[id] = c with { PublishedAt = DateTimeOffset.UnixEpoch };
            }
        }

        var level = assistant.Classification;
        var storesHistory = false;
        if (withHistory)
        {
            foreach (var c in audience.OfType<Guid>().Where(current.Clients.ContainsKey).Select(c => current.Clients[c]).Where(c => c.StoresHistory))
            {
                storesHistory = true;
                level = Levels.Rank(c.Ceiling) > Levels.Rank(level) ? c.Ceiling : level;
            }
        }

        // The admin-console row's id when the registry has it (§4.9: test traffic apart from real users' clients), at the turn's level,
        // with its tool policy (read lets a draft's server tools run as they would for a client at read; none without the row).
        var console = AdminConsoleRow(current);
        var client = new ClientEntry(console?.Id ?? Guid.CreateVersion7(), ClientName, Domain.Entities.ClientKinds.Internal, level, storesHistory, true)
        {
            ToolPolicy = console?.ToolPolicy ?? Kalla.Domain.Tools.ClientToolPolicies.None,
        };
        var clients = current.Clients.ToDictionary();
        clients[client.Id] = client;
        var assistants = current.Assistants.ToDictionary();
        assistants[assistant.Id] = entry;
        var view = current with { Version = -1 - Interlocked.Increment(ref _views), Clients = clients, Assistants = assistants, Collections = collections };
        return (view, client, notPublished);
    }

    private static long _views;

    public void Dispose() => _counter.Dispose();

    private sealed class FixedSnapshot(PolicySnapshot snapshot) : IPolicySnapshotSource
    {
        public PolicySnapshot Current => snapshot;

        public bool IsConfirmed => true;
    }

    /// <summary>Allows the tested assistant at its level; anything else is not the panel's (404, as the data plane says it).</summary>
    private sealed class PanelPolicy(Guid assistantId) : IAccessPolicy
    {
        public AccessDecision Decide(RagPrincipal who, ResourceRef what, RagAction action, PolicySnapshot config, bool confirmed)
        {
            ArgumentNullException.ThrowIfNull(who);
            ArgumentNullException.ThrowIfNull(what);
            ArgumentNullException.ThrowIfNull(config);
            if (what.Id != assistantId || !config.Assistants.TryGetValue(assistantId, out var assistant))
            {
                return AccessDecision.Deny("5", DenyReasons.SubjectNotAllowed, 404, config.Version);
            }

            var level = Levels.Rank(who.Client.Ceiling) > Levels.Rank(assistant.Classification) ? who.Client.Ceiling : assistant.Classification;
            return new AccessDecision(true, DenyReasons.None, 200, "", level, ResidencyCeiling.ForLevel(level), config.Version);
        }

        public IReadOnlyList<ResourceRef> Filter(RagPrincipal who, IEnumerable<ResourceRef> candidates, RagAction action, PolicySnapshot config, bool confirmed) =>
            [.. candidates.Where(c => Decide(who, c, action, config, confirmed).Allowed)];
    }
}

public enum AssistantTestTarget
{
    Draft,
    Published,
}

public sealed record TestHistoryMessage : AdminRequest
{
    [Required, RegularExpression("^(user|assistant)$")]
    public string Role { get; init; } = "user";

    [Required, StringLength(4000, MinimumLength = 1)]
    public string Text { get; init; } = "";
}

public sealed record AssistantTestRequest : AdminRequest
{
    [Required, StringLength(2000, MinimumLength = 1)]
    public string Question { get; init; } = "";

    /// <summary>Up to 10 earlier messages, to test condense (§4.9).</summary>
    [MaxLength(10)]
    public IReadOnlyList<TestHistoryMessage> History { get; init; } = [];

    /// <summary><c>Draft</c> (default; the published version when there is no draft) or <c>Published</c>.</summary>
    public AssistantTestTarget Target { get; init; } = AssistantTestTarget.Draft;

    /// <summary>
    /// A general-knowledge level for the test (#726); the turn runs at the stricter of it and the target version's level, as a
    /// chat request's <c>kalla.general_knowledge</c> (chat §3.8). Omitted or null: the version's level.
    /// </summary>
    [AllowedValues(null, GeneralKnowledgeLevels.Off, GeneralKnowledgeLevels.Supplement, GeneralKnowledgeLevels.Fallback, GeneralKnowledgeLevels.Open)]
    public string? GeneralKnowledge { get; init; }
}

public sealed record TestedCollectionRef(Guid Id, string Name, bool Published);

public sealed record TestCandidate(
    int Rank, Guid DocumentId, string Title, string? UrlOrFileName, string HeadingPath, string Text, bool Truncated, double? Distance, int? KeywordRank, int? VectorRank,
    double? Fused, bool Cited);

public sealed record TestRetrieval(IReadOnlyList<TestedCollectionRef> Collections, Coverage? Coverage, string? Degraded, IReadOnlyList<TestCandidate> Candidates,
    RetrievalTimings? Timings);

public sealed record TestCondense(bool Used, string? Outcome);

public sealed record TestCitation(int Number, Guid DocumentId, string Title);

/// <summary>The model's raw text and the delivered text (after the transducer's filters, with the caveat line), and what was filtered.</summary>
public sealed record TestAnswer(string? Raw, string Delivered, IReadOnlyDictionary<string, int> Filtered, IReadOnlyList<TestCitation> Citations, string Outcome,
    string Language);

/// <summary>
/// The answer call (admin design §4.9): <see cref="MaxTokens"/> the <c>max_tokens</c> sent (null when left out),
/// <see cref="MaxTokensSource"/> <c>override</c>/<c>model</c>/<c>provider</c>, <see cref="FinishReason"/> the gateway's
/// (<c>length</c>: the answer stopped at the limit). Decisions "Answer length from the model". <see cref="CostUsd"/> is the
/// sum over every call of the turn (the gateway's cost and the estimate), <see cref="CostEstimated"/> true when any part is an
/// estimate (§4.9).
/// </summary>
public sealed record TestGateway(string Model, string Residency, double? LatencyMs, int? InputTokens, int? OutputTokens, int? MaxTokens = null,
    string? MaxTokensSource = null, string? FinishReason = null, decimal CostUsd = 0m, bool CostEstimated = false);

/// <summary>The panel's answer (admin design §4.9); <see cref="GeneralKnowledge"/> is the level the turn ran at (the stricter of the asked and the version's).</summary>
public sealed record AssistantTestResult(
    AssistantTestTarget Target, int VersionNumber, TestRetrieval Retrieval, TestCondense Condense, TestAnswer Answer, TestGateway Gateway, double DurationMs,
    string GeneralKnowledge)
{
    /// <summary>The skills the prompt included in link order, at their served versions (tools design §3.9); empty: none.</summary>
    public IReadOnlyList<TestSkill> Skills { get; init; } = [];

    /// <summary>Whether the tested version uses tools (admin design §4.5, §4.9); then the agent loop answered.</summary>
    public bool UsesTools { get; init; }

    /// <summary>How the skills were included (tools design §3.9): <c>rag</c>, <c>static</c> or <c>progressive</c>.</summary>
    public string SkillInclusion { get; init; } = "rag";

    /// <summary>The skills <c>load_skill</c> loaded in the run, in load order (progressive inclusion).</summary>
    public IReadOnlyList<Guid> LoadedSkills { get; init; } = [];

    /// <summary>The agent run's calls in run order (admin design §4.9 <c>toolCalls[]</c>); empty on the RAG path.</summary>
    public IReadOnlyList<TestToolCall> ToolCalls { get; init; } = [];
}

/// <summary>
/// One call of the panel's agent run (admin design §4.9): the model's tool name, how it ended, its duration (server tools), the
/// arguments as the model sent them (the admin's own question) and the start of what the model got back.
/// </summary>
public sealed record TestToolCall(string Tool, string State, int? DurationMs, string Arguments, string ResultExcerpt);

/// <summary>A skill the panel's prompt included: the skill, its name, the served version's label and the body's estimated tokens.</summary>
public sealed record TestSkill(Guid Id, string Name, string? Version, int EstimatedTokens);

/// <summary>
/// How a service run answers through the panel (the skill gate, tools §3.7): a skill version that stands in for the skill's
/// served one, the agent steps' <c>x-fors-step</c>, and the service subject its calls are made and audited as.
/// </summary>
public sealed record PanelOptions(SkillVersionEntry? SkillVersion = null, string? AgentStep = null, string? ServiceSubject = null);
