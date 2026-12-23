using System.Threading.Channels;
using Kalla.Answering.Chat;

namespace Kalla.Answering.Agent;

/// <summary>
/// An agent run as its answer reads it (tools design §6.7): the loop writes its progress into a channel while it runs (the
/// sink), and <see cref="ChatAnswer"/> reads the channel, turns released text into the answer's pieces, passes the statuses on
/// and sends a keep-alive while nothing comes. <see cref="Result"/> ends with the run; a failure after the first byte surfaces
/// there.
/// </summary>
internal sealed class AgentStream : IAgentStreamSink
{
    private readonly Channel<AnswerEvent> _channel = Channel.CreateUnbounded<AnswerEvent>(new UnboundedChannelOptions { SingleReader = true });
    private readonly TaskCompletionSource _opened = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done once the first step's checks passed.</summary>
    public Task Opened => _opened.Task;

    public ChannelReader<AnswerEvent> Items => _channel.Reader;

    /// <summary>The run's end (set by the strategy once the loop started).</summary>
    public Task<AgentLoopResult> Result { get; set; } = null!;

    /// <summary>Cancels the run when the answer is disposed before its end (a client that left, §6.10).</summary>
    public CancellationTokenSource Cancel { get; init; } = new();

    /// <summary>The run's numbered sources, which later searches extend while the answer streams (§6.8).</summary>
    public required RunSources Sources { get; init; }

    /// <summary>The plan with the run's result, sources and retrieval, made once the run ended (and its metrics recorded).</summary>
    public required Func<ChatPlan, AgentLoopResult, ChatPlan> Complete { get; init; }

    /// <summary>The longest silence before a keep-alive (<c>Chat:AgentKeepAlive</c>, 10 s, §6.7).</summary>
    public TimeSpan KeepAlive { get; init; } = TimeSpan.FromSeconds(10);

    void IAgentStreamSink.Opened() => _opened.TrySetResult();

    void IAgentStreamSink.Status(string description, bool done) => _channel.Writer.TryWrite(new AnswerEvent.Status(description, done));

    void IAgentStreamSink.Text(string text) => _channel.Writer.TryWrite(new AnswerEvent.AgentText(text));

    void IAgentStreamSink.Links(IReadOnlyList<string> addresses) => _channel.Writer.TryWrite(new AnswerEvent.AgentLinks(addresses));

    void IAgentStreamSink.Broken(AgentLoopResult partial) => Partial = partial;

    /// <summary>What a run that failed or was cancelled did until then (null: it has not broken off).</summary>
    public AgentLoopResult? Partial { get; private set; }

    /// <summary>No more items: the run ended, or failed.</summary>
    public void End() => _channel.Writer.TryComplete();

    /// <summary>
    /// Waits up to <see cref="KeepAlive"/> for the next item: <c>Ready</c> when one can be read or the channel ended (then
    /// <c>More</c> says which), not ready when the time ran out.
    /// </summary>
    public async Task<(bool Ready, bool More)> WaitAsync(Task<bool> waiting, CancellationToken ct)
    {
        try
        {
            return (true, await waiting.WaitAsync(KeepAlive, ct));
        }
        catch (TimeoutException)
        {
            return (false, true);
        }
    }
}
