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

    /// <summary><c>C</c> when neither the assistant nor the model sets it (§6.9).</summary>
    public const int DefaultContextTokens = 32_768;
}

/// <summary>
/// The answer of an agent turn (tools design §6.1 steps 11–12), beside the RAG path's single call in
/// <see cref="ChatService.OpenAnswerAsync"/>: the plan's prompt with the prefetched sources (step 9) and the agent frame
/// (§6.2) goes into the <see cref="AgentLoop"/> with the built-ins <c>search_knowledge</c> and <c>current_date</c> (§6.3; the
/// tools of <see cref="ToolPolicy.Visible"/> that this process can run: server tools, <c>load_skill</c> and
/// <c>read_skill_file</c> come with B-94). The final text then takes the RAG answer's path (<see cref="ChatAnswer"/>: the
/// transducer, the citations renumbered by first use, §6.8) over the run-wide sources; a final step that wrote nothing gives
/// the fixed sentence with the contact links and outcome <c>error</c> (§6.10).
/// </summary>
public sealed class AgentAnswerStrategy(KnowledgeService knowledge, GatewayChatClient gateway, TimeProvider time, IMeterFactory? meters = null,
    Microsoft.Extensions.Logging.ILogger? logger = null)
{
    /// <summary>The fixed sentence of a run without an answer (§6.10).</summary>
    public const string NoAnswer = "Jag kunde inte ta fram ett svar just nu.";

    private readonly AgentLoop _loop = new(gateway, logger);

    private readonly Counter<long>? _costUnknown = meters?.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName)
        .CreateCounter<long>("rag.agent.cost_unknown", description: "Agent steps costed at the hard cap because the model's price is unknown");

    private readonly Counter<long>? _builtIn = meters?.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName)
        .CreateCounter<long>("rag.agent.builtin", description: "Agent calls of the built-in tools by tool and outcome");

    /// <summary>
    /// The fixed text of a run whose final answer has no visible text (§6.10): the sentence and the contact links (the assistant's,
    /// else the platform's); null when the answer has text.
    /// </summary>
    public static string? NoAnswerText(string text, string? assistantNotFound, string? platformNotFound) =>
        string.IsNullOrWhiteSpace(PromptBuilder.StripMarkers(text ?? "")) ? NoAnswer + FixedTexts.ContactLinks(assistantNotFound, platformNotFound) : null;

    /// <summary>The built-ins a turn offers (§6.3), in name order.</summary>
    internal IReadOnlyList<IAgentTool> Tools(ChatPlan plan, AgentTurn turn, RunSources sources, TurnUsage usage)
    {
        var visible = ToolPolicy.Visible(new RunPolicyState(turn.Who, plan.Assistant, new HashSet<Guid>(plan.Skills.Select(s => s.VersionId)),
            plan.Assistant.Classification, plan.Assistant.DepartmentId), turn.Snapshot);
        var tools = new List<IAgentTool>();
        foreach (var binding in visible.Where(b => b.BuiltIn is not null))
        {
            switch (binding.BuiltIn)
            {
                case BuiltInTool.SearchKnowledge:
                    tools.Add(new SearchKnowledgeTool((request, ct) => knowledge.RetrieveAsync(turn.Who, request, usage.Add, ct), sources, turn.Collections,
                        plan.Assistant.Id, plan.MessageId) { Topics = turn.Topics });
                    break;
                case BuiltInTool.CurrentDate:
                    tools.Add(new CurrentDateTool(time));
                    break;
            }
        }

        return tools;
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
        var request = new AgentLoopRequest(model, plan.Ceiling, plan.MessageId, [.. plan.Prompt.Messages.Select(ToolStepMessage.From)],
            Tools(plan, turn, sources, plan.Usage), turn.Limits, turn.ContextTokens, plan.MaxTokens, name => prices.GetValueOrDefault(name),
            () => plan.Timings.Elapsed)
        {
            Temperature = plan.Settings.Temperature,
            Usage = plan.Usage.Add,
        };
        plan.Timings.AnswerOpening();
        var result = await _loop.RunAsync(request, ct);
        plan.Timings.FirstEvent();
        if (result.CostUnknown)
        {
            _costUnknown?.Add(1);
        }

        // Tools design §10: each built-in call by tool and outcome (a failing one is outcome unavailable); a name the model made up
        // is never a tag.
        foreach (var call in result.Calls.Where(c => BuiltInToolNames.IsBuiltIn(c.Name)))
        {
            _builtIn?.Add(1, new KeyValuePair<string, object?>("tool", call.Name), new KeyValuePair<string, object?>("outcome", call.Outcome));
        }

        var ran = plan with
        {
            Prompt = plan.Prompt with { Sources = sources.Sources },
            Retrieval = sources.Merged(),
            AgentResult = result,
        };
        if (NoAnswerText(result.Text, plan.Assistant.Published.NotFound, plan.Platform.NotFound) is { } fixedText)
        {
            return new ChatAnswer(ran with { Fixed = fixedText, Outcome = ChatOutcome.Error }, service, gateway, null, null);
        }

        return new ChatAnswer(ran, service, gateway, null,
            new GatewayAnswer(result.Text, (int)Math.Min(result.PromptTokens, int.MaxValue), (int)Math.Min(result.CompletionTokens, int.MaxValue), result.FinishReason));
    }
}
