using System.Diagnostics.Metrics;
using Kalla.Answering.Chat;
using Kalla.Domain.Access;
using Kalla.Domain.Tools;

namespace Kalla.Answering.Agent;

/// <summary>
/// What a turn of an assistant that uses tools (tools design §1 row 21) carries beyond the RAG path's plan: who asks (the
/// searches run as them), the run's limits (<c>QuerySteps.agent</c> within the caps, §6.5), the context <c>C</c> of §6.9 and
/// the assistant's live knowledge bases by slug (<c>search_knowledge</c>'s <c>collections</c>) and the config snapshot the turn
/// was planned at (the tool policy and the prices read it).
/// </summary>
public sealed record AgentTurn(RagPrincipal Who, AgentLimits Limits, int ContextTokens, IReadOnlyDictionary<string, Guid> Collections, PolicySnapshot Snapshot)
{
    /// <summary>
    /// The request's <c>kalla.topics</c> (chat design §3.8), or null: every search of the run is narrowed by them as the prefetch
    /// was (Decisions "Topics per request": a request narrows, never widens).
    /// </summary>
    public IReadOnlyList<string>? Topics { get; init; }

    /// <summary>How the run includes its skills (tools design §3.9): statically within the budget, else progressively.</summary>
    public SkillInclusion Inclusion { get; init; } = SkillInclusion.Static;

    /// <summary>The steps' <c>x-fors-step</c> when a caller sets one (the skill gate, tools §3.7); null: <c>agent-{n}</c>.</summary>
    public string? StepName { get; init; }

    /// <summary><c>C</c> when neither the assistant nor the model sets it (§6.9).</summary>
    public const int DefaultContextTokens = 32_768;
}

/// <summary>
/// The answer of an agent turn (tools design §6.1 steps 11–12), beside the RAG path's single call in
/// <see cref="ChatService.OpenAnswerAsync"/>: the plan's prompt with the prefetched sources (step 9) and the agent frame
/// (§6.2) goes into the <see cref="AgentLoop"/> with the run's tools step by step (<see cref="AgentRunTools"/>: the built-ins of
/// §6.3, <c>load_skill</c> and <c>read_skill_file</c> of §3.8, and the server tools through the hub when this process has one).
/// The final text then takes the RAG answer's path (<see cref="ChatAnswer"/>: the
/// transducer, the citations renumbered by first use, §6.8) over the run-wide sources; a final step that wrote nothing gives
/// the fixed sentence with the contact links and outcome <c>error</c> (§6.10).
/// </summary>
public sealed class AgentAnswerStrategy(KnowledgeService knowledge, GatewayChatClient gateway, TimeProvider time, IMeterFactory? meters = null,
    Microsoft.Extensions.Logging.ILogger? logger = null, AgentToolServices? services = null)
{
    /// <summary>The fixed sentence of a run without an answer (§6.10).</summary>
    public const string NoAnswer = "Jag kunde inte ta fram ett svar just nu.";

    private readonly AgentLoop _loop = new(gateway, logger);

    private readonly Counter<long>? _costUnknown = meters?.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName)
        .CreateCounter<long>("rag.agent.cost_unknown", description: "Agent steps costed at the hard cap because the model's price is unknown");

    private readonly AgentMetrics? _metrics = meters is null ? null : new AgentMetrics(meters);

    private readonly Counter<long>? _builtIn = meters?.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName)
        .CreateCounter<long>("rag.agent.builtin", description: "Agent calls of the built-in tools by tool and outcome");

    /// <summary>
    /// The fixed text of a run whose final answer has no visible text (§6.10): the sentence and the contact links (the assistant's,
    /// else the platform's); null when the answer has text.
    /// </summary>
    public static string? NoAnswerText(string text, string? assistantNotFound, string? platformNotFound) =>
        string.IsNullOrWhiteSpace(PromptBuilder.StripMarkers(text ?? "")) ? NoAnswer + FixedTexts.ContactLinks(assistantNotFound, platformNotFound) : null;

    /// <summary>
    /// The run's tools (§5.2, §6.3, §3.8): the policy state of the turn (the effective level of chat §8.2, the assistant's
    /// department, the skill inclusion), the built-ins <c>search_knowledge</c> and <c>current_date</c>, and the hub and skill files
    /// when this process has them. The run's deadline is the turn's receipt plus <c>maxSeconds</c> (§4.7 step 4).
    /// </summary>
    internal AgentRunTools Tools(ChatPlan plan, AgentTurn turn, RunSources sources, TurnUsage usage)
    {
        var state = new RunPolicyState(turn.Who, plan.Assistant, new HashSet<Guid>(), ChatService.EffectiveLevel(turn.Who, plan.Assistant, turn.Snapshot),
            plan.Assistant.DepartmentId, turn.Inclusion);
        var started = time.GetUtcNow() - plan.Timings.Elapsed;
        return new AgentRunTools(state, turn.Snapshot, plan.Skills, builtIn => builtIn switch
        {
            BuiltInTool.SearchKnowledge => new SearchKnowledgeTool((request, ct) => knowledge.RetrieveAsync(turn.Who, request, usage.Add, ct), sources, turn.Collections,
                plan.Assistant.Id, plan.MessageId) { Topics = turn.Topics },
            BuiltInTool.CurrentDate => new CurrentDateTool(time),
            _ => null,
        }, services, plan.MessageId, plan.ConversationId, () => started + TimeSpan.FromSeconds(turn.Limits.MaxSeconds));
    }

    /// <summary>Runs the loop for <paramref name="plan"/> and opens its answer (§6.1 steps 11–12).</summary>
    internal async Task<ChatAnswer> OpenAsync(ChatPlan plan, ChatService service, CancellationToken ct)
    {
        var turn = plan.Agent!;
        var texts = plan.Platform.Prompts ?? PromptTexts.Default;
        var sources = new RunSources(plan.Prompt!.Sources, plan.Retrieval, texts[PromptTexts.SourcesLabel] + " " + PromptTexts.Locked.SourcesNote,
            texts[PromptTexts.Degraded]);
        var model = plan.Assistant.Published!.GatewayModel;
        var prices = turn.Snapshot.ModelPrices;
        var tools = Tools(plan, turn, sources, plan.Usage);
        var request = new AgentLoopRequest(model, plan.Ceiling, plan.MessageId, [.. plan.Prompt.Messages.Select(ToolStepMessage.From)],
            [], turn.Limits, turn.ContextTokens, plan.MaxTokens, name => prices.GetValueOrDefault(name),
            () => plan.Timings.Elapsed)
        {
            ToolSet = tools,
            SessionId = plan.ConversationId,
            StepName = turn.StepName,
            Temperature = plan.Settings.Temperature,
            Usage = plan.Usage.Add,
        };
        plan.Timings.AnswerOpening();

        // §6.1, §6.7: the run goes on while its answer streams. The answer opens once the first step's checks passed, so a
        // refusal before that is still a JSON error; later failures end the stream (chat §9.6).
        var level = plan.Assistant.Classification;
        var clientKind = turn.Who.Client.Kind;
        var stream = new AgentStream
        {
            Cancel = CancellationTokenSource.CreateLinkedTokenSource(ct),
            Sources = sources,
            Complete = Complete,
            KeepAlive = KeepAlive,
        };
        stream.Result = RunAsync(request with { Sink = stream }, stream, level, clientKind);
        await Task.WhenAny(stream.Opened, stream.Result);
        if (!stream.Opened.IsCompleted)
        {
            try
            {
                await stream.Result; // refused before the first byte: the exception goes to the caller
            }
            catch
            {
                stream.Cancel.Dispose();
                throw;
            }
        }

        return new ChatAnswer(plan, service, gateway, stream);

        ChatPlan Complete(ChatPlan current, AgentLoopResult result)
        {
            if (result.CostUnknown)
            {
                _costUnknown?.Add(1);
            }

            // Tools design §10: each built-in call by tool and outcome (a failing one is outcome unavailable); a name the model made
            // up is never a tag.
            foreach (var call in result.Calls.Where(c => BuiltInToolNames.IsBuiltIn(c.Name)))
            {
                _builtIn?.Add(1, new KeyValuePair<string, object?>("tool", call.Name), new KeyValuePair<string, object?>("outcome", call.Outcome));
            }

            if (!result.Broken)
            {
                // A broken run's outcome (error, cancelled) is counted where it broke (RunAsync).
                _metrics?.Ran(result, AgentMetrics.OutcomeOf(result), level, clientKind, plan.Timings.Elapsed);
                if (plan.Skills.Count > 0)
                {
                    _metrics?.SkillMode(turn.Inclusion == SkillInclusion.Progressive ? "progressive" : "static");
                }
            }
            return current with
            {
                Prompt = current.Prompt! with { Sources = sources.Sources },
                Retrieval = sources.Merged(),
                AgentResult = result with { LoadedSkillVersionIds = [.. tools.Loaded] },
            };
        }
    }

    /// <summary>The longest silence in a streamed run before a keep-alive (§6.7; <c>Chat:AgentKeepAlive</c>).</summary>
    public TimeSpan KeepAlive { get; init; } = TimeSpan.FromSeconds(10);

    private async Task<AgentLoopResult> RunAsync(AgentLoopRequest request, AgentStream stream, string level, string clientKind)
    {
        try
        {
            return await _loop.RunAsync(request, stream.Cancel.Token);
        }
        catch (OperationCanceledException) when (stream.Cancel.IsCancellationRequested)
        {
            _metrics?.Ended(AgentMetrics.Cancelled, level, clientKind);
            throw;
        }
        catch
        {
            _metrics?.Ended(AgentMetrics.Error, level, clientKind);
            throw;
        }
        finally
        {
            stream.End();
        }
    }
}
