using System.Runtime.CompilerServices;
using Kalla.Infrastructure.Gateway;

namespace Kalla.Answering.Chat;

/// <summary>What one answer is made of, in order (chat design §9.1–§9.4, §10.2, §10.4); the SSE writer and the JSON body both read it.</summary>
public abstract record AnswerEvent
{
    private AnswerEvent()
    {
    }

    /// <summary>Text from us, not the model: a fixed text, the caveat line or the contact links.</summary>
    public sealed record Own(string Text) : AnswerEvent;

    /// <summary>The model's text through the <see cref="AnswerTransducer"/>; its annotation offsets move by <paramref name="Shift"/> (the caveat).</summary>
    public sealed record Pieces(IReadOnlyList<AnswerPiece> Items, int Shift) : AnswerEvent;

    /// <summary>The end of the answer: finish reason and token usage (0 and 0 without a model call).</summary>
    public sealed record End(string FinishReason, int PromptTokens, int CompletionTokens) : AnswerEvent;

    /// <summary>
    /// An agent run's progress (tools design §6.7): a fixed description per built-in or the tool's approved title, never
    /// arguments, queries or results. Written as an Open WebUI <c>status</c> event, for <c>open-webui</c> clients only.
    /// </summary>
    public sealed record Status(string Description, bool Done, bool Hidden = false) : AnswerEvent;

    /// <summary>A keep-alive during a long tool step (§6.7): an SSE comment line, nothing in a JSON answer.</summary>
    public sealed record Ping : AnswerEvent;

    /// <summary>Text an agent run's hold-back released, on its way to the transducer; never yielded by an answer.</summary>
    internal sealed record AgentText(string Text) : AnswerEvent;

    /// <summary>The addresses of a tool's result the run's later text may show, on their way to the transducer; never yielded by an answer.</summary>
    internal sealed record AgentLinks(IReadOnlyList<string> Addresses) : AnswerEvent;
}

/// <summary>
/// One answer of a <see cref="ChatPlan"/>, opened by <see cref="ChatService.OpenAnswerAsync"/>: the gateway call has answered
/// (status and residency checked, chat design §8.2) before this exists, so a refusal is still a JSON error. Then
/// <see cref="ReadAsync"/> gives the events: the fixed text alone, or the caveat, the model's text through the transducer,
/// the contact links and the end. <see cref="Finish"/> records the cited ranks and logs the answer (§9.5). A streamed answer
/// adds its usage record to the plan's <see cref="ChatPlan.Usage"/> when the stream ends or breaks off (§8.3); a JSON answer's
/// was added when the call answered.
/// </summary>
/// <remarks>
/// An answer with no text (§6.3, #1106): the caveat and the model's first pieces are held until the model writes visible text.
/// A call that ends with <c>finish_reason: "length"</c> and none is made once more (<see cref="ChatService.RetryAnswerAsync"/>),
/// unseen by the client; still empty, or the retry refused, the answer is the unavailable text (§10.2) and <see cref="Plan"/>
/// becomes <see cref="ChatOutcome.Unavailable"/>. An answer that wrote text and then stopped at the limit stays answered.
/// </remarks>
public sealed class ChatAnswer : IDisposable
{
    private readonly ChatService _service;
    private readonly GatewayChatClient _gateway;
    private readonly bool _streamed;
    private HttpResponseMessage? _stream;
    private GatewayAnswer? _complete;
    private AnswerTransducer? _transducer;
    private bool _streamRecorded;
    private bool _visible;
    private readonly List<AnswerEvent> _held = [];
    private readonly int _shift; // the caveat's length: the model text's annotation offsets move by it
    private readonly Agent.AgentStream? _agent;

    internal ChatAnswer(ChatPlan plan, ChatService service, GatewayChatClient gateway, HttpResponseMessage? stream, GatewayAnswer? complete)
    {
        Plan = plan;
        _service = service;
        _gateway = gateway;
        _stream = stream;
        _streamed = stream is not null;
        _complete = complete;
        _transducer = plan.Fixed is null ? NewTransducer(plan) : null;
        _shift = plan.Caveat?.Length ?? 0;
    }

    /// <summary>
    /// An agent turn's answer (tools design §6.7): read from the run while it runs, its statuses passed on, a keep-alive while
    /// nothing comes, and the plan completed with the run's result at its end.
    /// </summary>
    internal ChatAnswer(ChatPlan plan, ChatService service, GatewayChatClient gateway, Agent.AgentStream agent)
        : this(plan, service, gateway, null, null)
    {
        _agent = agent;
        _streamRecorded = true; // the loop records each step's usage itself
    }

    /// <summary>The turn's plan; its outcome is <see cref="ChatOutcome.Unavailable"/> once an answer stayed empty after its retry.</summary>
    public ChatPlan Plan { get; private set; }

    /// <summary>What the output filter changed, by kind (the test panel's <c>filtered</c>, admin design §4.9).</summary>
    public IReadOnlyDictionary<string, int> Filtered => _transducer?.Filtered ?? new Dictionary<string, int>();

    /// <summary>The documents the answer cited, in citation order (complete once <see cref="ReadAsync"/> has ended).</summary>
    public IReadOnlyList<PromptSource> Cited => _transducer?.Cited ?? [];

    public async IAsyncEnumerable<AnswerEvent> ReadAsync([EnumeratorCancellation] CancellationToken ct)
    {
        if (_agent is { } agent)
        {
            await foreach (var item in ReadAgentAsync(agent, ct))
            {
                yield return item;
            }

            yield break;
        }

        if (Plan.Fixed is { } text)
        {
            yield return new AnswerEvent.Own(text);
            Plan.Timings.TextEnded();
            yield return new AnswerEvent.End("stop", 0, 0);
            yield break;
        }

        var finish = "stop";
        var (promptTokens, completionTokens) = (0, 0);
        int? firstOutput = null;
        for (var attempt = 0; ; attempt++)
        {
            var transducer = _transducer!;
            (finish, promptTokens, completionTokens) = ("stop", 0, 0);
            if (_complete is { } answer)
            {
                foreach (var item in Show(transducer.Feed(answer.Text)))
                {
                    yield return item;
                }

                (finish, promptTokens, completionTokens) = (answer.FinishReason, answer.PromptTokens, answer.CompletionTokens);
            }
            else
            {
                GatewayTokens? tokens = null;
                try
                {
                    await foreach (var item in _gateway.ReadAsync(_stream!, ct))
                    {
                        Plan.Timings.FirstEvent(); // §9.10 first_token: from opening the call to the model's first event
                        switch (item)
                        {
                            case GatewayStreamEvent.Delta delta when _visible:
                                // The hot path once text is shown: no iterator per token (#333).
                                yield return new AnswerEvent.Pieces(transducer.Feed(delta.Text), _shift);
                                break;
                            case GatewayStreamEvent.Delta delta:
                                foreach (var shown in Show(transducer.Feed(delta.Text)))
                                {
                                    yield return shown;
                                }

                                break;
                            case GatewayStreamEvent.Finish f:
                                finish = f.Reason;
                                break;
                            case GatewayStreamEvent.Usage u:
                                tokens = u.Tokens;
                                (promptTokens, completionTokens) = ((int)u.Tokens.InputTokens, (int)u.Tokens.OutputTokens);
                                break;
                            case GatewayStreamEvent.End e:
                                RecordStream(tokens, e.CostUsd);
                                break;
                        }
                    }
                }
                finally
                {
                    RecordStream(null, null); // nothing when the end was recorded; else the stream broke off
                }
            }

            foreach (var item in Show(transducer.Flush()))
            {
                yield return item;
            }

            if (_visible || finish != "length" || attempt > 0)
            {
                break;
            }

            // §6.3 (#1106): no visible text at the limit, and nothing but the role chunk and the progress reached the client.
            firstOutput = completionTokens;
            _held.Clear();
            try
            {
                var (stream, complete) = await _service.RetryAnswerAsync(Plan, _streamed, ct);
                _stream?.Dispose();
                (_stream, _complete, _streamRecorded) = (stream, complete, false);
                _transducer = NewTransducer(Plan);
            }
            catch (ChatException)
            {
                completionTokens = -1; // refused: logged as -1 output tokens
                break;
            }
        }

        var spent = (firstOutput ?? 0) + Math.Max(0, completionTokens);
        if (!_visible && firstOutput is { } first)
        {
            // Empty twice, or the retry refused: the unavailable text (§10.2), outcome unavailable, the cause in the log.
            _service.LogAnswerEmpty(Plan, Plan.MaxTokens, first, Plan.FullMaxTokens, completionTokens);
            Plan = Plan with { Outcome = ChatOutcome.Unavailable };
            _transducer = NewTransducer(Plan);
            yield return new AnswerEvent.Own(FixedTexts.Unavailable(Plan.Assistant.Published?.NotFound, Plan.Platform.NotFound, Plan.Language));
            Plan.Timings.TextEnded();
            yield return new AnswerEvent.End("stop", promptTokens, spent);
            yield break;
        }

        // An answer with no visible text that did not stop at the limit: what was held, as before #1106.
        if (!_visible && Plan.Caveat is { Length: > 0 } caveat)
        {
            yield return new AnswerEvent.Own(caveat);
        }

        foreach (var item in _held)
        {
            yield return item;
        }

        _held.Clear();
        if (Plan.Trailer.Length > 0)
        {
            // §10.4: the contact links after a general-knowledge answer, from us, not through the model.
            yield return new AnswerEvent.Own(Plan.Trailer);
        }

        Plan.Timings.TextEnded();
        _service.RecordPromptEstimate(Plan, promptTokens);
        yield return new AnswerEvent.End(finish, promptTokens, spent);
    }

    /// <summary>
    /// An agent run's events (tools design §6.7, §6.8, §6.10): each status as it comes, the released text through the transducer
    /// (extended with the documents later searches numbered), a keep-alive after a silence, then at the run's end the closing
    /// status, the fixed sentence when no visible text came (outcome <c>error</c>) or the trailer, and the end. A run that fails
    /// after the first byte throws here, as a broken stream does.
    /// </summary>
    private async IAsyncEnumerable<AnswerEvent> ReadAgentAsync(Agent.AgentStream agent, [EnumeratorCancellation] CancellationToken ct)
    {
        var transducer = _transducer!;
        var known = agent.Sources.Count;
        var statuses = false;
        var first = true;
        Task<bool>? waiting = null;
        while (true)
        {
            waiting ??= agent.Items.WaitToReadAsync(ct).AsTask();
            var (ready, more) = await agent.WaitAsync(waiting, ct);
            if (!ready)
            {
                yield return new AnswerEvent.Ping();
                continue;
            }

            waiting = null;
            if (!more)
            {
                break;
            }

            while (agent.Items.TryRead(out var item))
            {
                if (first)
                {
                    Plan.Timings.FirstEvent(); // §9.10 first_token: the run's first event
                    first = false;
                }

                if (item is AnswerEvent.Status status)
                {
                    statuses = true;
                    yield return status;
                    continue;
                }

                if (item is AnswerEvent.AgentLinks links)
                {
                    transducer.AllowToolLinks(links.Addresses);
                    continue;
                }

                if (item is AnswerEvent.AgentText delta)
                {
                    if (agent.Sources.Count != known)
                    {
                        known = agent.Sources.Count;
                        transducer.Extend(agent.Sources.Sources);
                    }

                    foreach (var shown in Show(transducer.Feed(delta.Text)))
                    {
                        yield return shown;
                    }
                }
            }
        }

        Agent.AgentLoopResult result;
        try
        {
            result = await agent.Result;
        }
        catch
        {
            CompleteBroken(agent);
            throw;
        }

        Plan = agent.Complete(Plan, result);
        _agentCompleted = true;
        transducer.Extend(agent.Sources.Sources);
        foreach (var item in Show(transducer.Flush()))
        {
            yield return item;
        }

        if (statuses)
        {
            yield return new AnswerEvent.Status("Klar", true, true);
        }

        if (!_visible)
        {
            // §6.10: a final step that wrote no visible text gives the fixed sentence with the contact links, outcome error.
            _held.Clear();
            Plan = Plan with { Outcome = ChatOutcome.Error };
            yield return new AnswerEvent.Own(Agent.AgentAnswerStrategy.NoAnswerText("", Plan.Assistant.Published?.NotFound, Plan.Platform.NotFound)!);
        }
        else if (Plan.Trailer.Length > 0)
        {
            yield return new AnswerEvent.Own(Plan.Trailer);
        }

        Plan.Timings.TextEnded();
        var (prompt, completion) = ((int)Math.Min(result.PromptTokens, int.MaxValue), (int)Math.Min(result.CompletionTokens, int.MaxValue));
        _service.RecordPromptEstimate(Plan, prompt);
        yield return new AnswerEvent.End(result.FinishReason, prompt, completion);
    }

    /// <summary>
    /// The events for the model's <paramref name="items"/>: held while the answer has no visible text; at its first visible text
    /// the caveat (§10.2, §10.4) and what was held go first.
    /// </summary>
    private IEnumerable<AnswerEvent> Show(IReadOnlyList<AnswerPiece> items)
    {
        if (!_visible && !HasText(items))
        {
            _held.Add(new AnswerEvent.Pieces(items, _shift));
            yield break;
        }

        if (!_visible)
        {
            _visible = true;
            if (Plan.Caveat is { Length: > 0 } caveat)
            {
                yield return new AnswerEvent.Own(caveat);
            }

            foreach (var earlier in _held)
            {
                yield return earlier;
            }

            _held.Clear();
        }

        yield return new AnswerEvent.Pieces(items, _shift);
    }

    /// <summary>After the answer (§9.5): the counters with only the cited ranks, and a log line; nothing for a fixed text.</summary>
    public void Finish()
    {
        if (_transducer is not null)
        {
            _service.Finish(Plan, _transducer);
        }
    }

    /// <summary>
    /// Disposes the stream (which cancels the gateway's); a stream that was opened and never read to its end is recorded as
    /// broken off first (<see cref="RecordStream"/>).
    /// </summary>
    /// <summary>
    /// An agent answer that did not reach its end (a failure, a client that left): waits briefly for the cancelled run to stop and
    /// puts what it did into <see cref="Plan"/> (§6.10, §6.11: its calls, tokens and sources are still the turn's). Called after
    /// <see cref="Dispose"/>, before the aborted turn is written; a no-op for any other answer.
    /// </summary>
    public async Task SettleAsync()
    {
        if (_agent is not { } agent || _agentCompleted)
        {
            return;
        }

        try
        {
            await agent.Result.WaitAsync(SettleWait);
        }
        catch (Exception)
        {
            // Its failure is the reason the turn was aborted; it is observed here.
        }

        CompleteBroken(agent);
    }

    /// <summary>How long <see cref="SettleAsync"/> waits for a cancelled run to stop.</summary>
    private static readonly TimeSpan SettleWait = TimeSpan.FromSeconds(5);

    private bool _agentCompleted;

    private void CompleteBroken(Agent.AgentStream agent)
    {
        if (!_agentCompleted && agent.Partial is { } partial)
        {
            Plan = agent.Complete(Plan, partial);
            _agentCompleted = true;
        }
    }

    public void Dispose()
    {
        RecordStream(null, null);
        _stream?.Dispose();
        if (_agent is { } agent)
        {
            // A run still going (a client that left) is cancelled; its failure is observed here, not left unobserved.
            agent.Cancel.Cancel();
            _ = agent.Result.ContinueWith(t =>
            {
                _ = t.Exception;
                agent.Cancel.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
    }

    private static AnswerTransducer NewTransducer(ChatPlan plan) => new(plan.Prompt!.Sources, plan.Platform.AllowedLinkHosts, plan.Language);

    /// <summary>Whether the pieces hold visible text: anything but white space (a citation alone is not an answer).</summary>
    private static bool HasText(IReadOnlyList<AnswerPiece> items) =>
        items.OfType<AnswerPiece.Text>().Any(t => !string.IsNullOrWhiteSpace(t.Content));

    /// <summary>
    /// The streamed answer's usage record, once per call (§8.3): at the stream's end the usage chunk's <paramref name="tokens"/>
    /// (the prompt estimate when it sent none) and the comment's <paramref name="costUsd"/>; a stream that breaks off (a
    /// disconnect, the idle or total timeout, an error event, a reader that stops) has neither and is recorded with the prompt
    /// estimate of §6.3 as input, no output, at an estimated cost. Nothing for a JSON answer or a fixed text.
    /// </summary>
    private void RecordStream(GatewayTokens? tokens, decimal? costUsd)
    {
        if (_stream is null || _streamRecorded)
        {
            return;
        }

        _streamRecorded = true;
        Plan.Usage.Add(new GatewayCallUsage(GatewayChatClient.AnswerStep, Plan.Assistant.Published!.GatewayModel,
            tokens ?? new GatewayTokens(Plan.Prompt!.EstimatedTokens, 0, 0), costUsd));
    }
}
