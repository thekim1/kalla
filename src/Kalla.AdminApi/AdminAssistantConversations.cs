using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;

namespace Kalla.AdminApi;

/// <summary>
/// The admin assistant's conversation rows (admin design §18.7, data-model §2.1): created by a conversation's first turn, bound to
/// the caller's sign-in session (the id the audit log carries) and subject, with a ceiling that only ever tightens to
/// <c>OnPrem</c>. At most <see cref="MaxPerSubject"/> per subject, the oldest removed first; sign-out removes the session's,
/// the retention step expired ones. No content is kept.
/// </summary>
public sealed class AdminAssistantConversations(RagDbContext db, TimeProvider time)
{
    public const int MaxPerSubject = 50;

    /// <summary>A new conversation at <paramref name="ceiling"/>, after removing the subject's oldest beyond the cap.</summary>
    public async Task<AdminAssistantConversation> CreateAsync(string sessionId, string actor, string ceiling, DateTimeOffset expiresAt, CancellationToken ct)
    {
        var older = db.AdminAssistantConversations.Where(c => c.Actor == actor).OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .Skip(MaxPerSubject - 1).Select(c => c.Id);
        await db.AdminAssistantConversations.Where(c => older.Contains(c.Id)).ExecuteDeleteAsync(ct);
        var row = new AdminAssistantConversation { SessionId = sessionId, Actor = actor, Ceiling = ceiling, CreatedAt = time.GetUtcNow(), ExpiresAt = expiresAt };
        db.AdminAssistantConversations.Add(row);
        await db.SaveChangesAsync(ct);
        db.Entry(row).State = EntityState.Detached;
        return row;
    }

    /// <summary>The conversation when it is of this session and subject and has not expired; null otherwise (the route's 404).</summary>
    public Task<AdminAssistantConversation?> FindAsync(Guid id, string sessionId, string actor, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        return db.AdminAssistantConversations.AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == id && c.SessionId == sessionId && c.Actor == actor && c.ExpiresAt > now, ct);
    }

    /// <summary>Sets the conversation to <c>OnPrem</c> (§18.7); written even when the turn is cancelled, as nothing loosens it.</summary>
    public Task TightenAsync(Guid id) =>
        db.AdminAssistantConversations.Where(c => c.Id == id).ExecuteUpdateAsync(u => u.SetProperty(c => c.Ceiling, AdminAssistantCeilings.OnPrem), CancellationToken.None);

    /// <summary>Removes every conversation of <paramref name="sessionId"/> (sign-out).</summary>
    public Task RemoveSessionAsync(string sessionId, CancellationToken ct) =>
        db.AdminAssistantConversations.Where(c => c.SessionId == sessionId).ExecuteDeleteAsync(ct);
}

/// <summary>
/// One turn at a time per conversation (admin design §18.2): a second turn while one runs is 409 <c>turn_in_progress</c>. Held
/// in this instance's memory, as kalla-admin runs one instance until its first multi-host deployment.
/// </summary>
public sealed class AdminAssistantTurns
{
    private readonly ConcurrentDictionary<Guid, byte> _running = new();

    /// <summary>The turn's hold on <paramref name="conversationId"/>, released when disposed; null when a turn already runs.</summary>
    public IDisposable? TryBegin(Guid conversationId) => _running.TryAdd(conversationId, 0) ? new Hold(this, conversationId) : null;

    private sealed class Hold(AdminAssistantTurns turns, Guid conversationId) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                turns._running.TryRemove(conversationId, out _);
            }
        }
    }
}

/// <summary>
/// The admin assistant's metrics (admin design §18.6, §18.8): turns by outcome, tool calls by tool and outcome, the duration of
/// each model step, tokens by kind and the cost. Tags hold registered names and fixed values only: never a message, an
/// argument, a result or a name the model wrote.
/// </summary>
public sealed class AdminAssistantMetrics
{
    private readonly Counter<long> _turns;
    private readonly Counter<long> _toolCalls;
    private readonly Histogram<double> _stepDuration;
    private readonly Counter<long> _tokens;
    private readonly Counter<double> _cost;

    public AdminAssistantMetrics(IMeterFactory meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        var meter = meters.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName);
        _turns = meter.CreateCounter<long>("rag.admin.assistant.turns", description: "Admin assistant turns by outcome");
        _toolCalls = meter.CreateCounter<long>("rag.admin.assistant.tool_calls", description: "Admin assistant tool calls by tool and outcome");
        _stepDuration = meter.CreateHistogram<double>("rag.admin.assistant.step.duration", unit: "s", description: "Admin assistant model steps");
        _tokens = meter.CreateCounter<long>("rag.admin.assistant.tokens", description: "Admin assistant tokens by kind");
        _cost = meter.CreateCounter<double>("rag.admin.assistant.cost_usd", unit: "USD", description: "Admin assistant model cost (the gateway's, or estimated)");
    }

    public void Turn(string outcome) => _turns.Add(1, new KeyValuePair<string, object?>("outcome", outcome));

    public void ToolCall(string tool, string outcome) =>
        _toolCalls.Add(1, new KeyValuePair<string, object?>("tool", tool), new KeyValuePair<string, object?>("outcome", outcome));

    public void Step(TimeSpan duration, bool final) =>
        _stepDuration.Record(duration.TotalSeconds, new KeyValuePair<string, object?>("kind", final ? "final" : "tool"));

    public void Tokens(long input, long output)
    {
        _tokens.Add(input, new KeyValuePair<string, object?>("kind", "input"));
        _tokens.Add(output, new KeyValuePair<string, object?>("kind", "output"));
    }

    public void Cost(decimal usd) => _cost.Add((double)usd);
}
