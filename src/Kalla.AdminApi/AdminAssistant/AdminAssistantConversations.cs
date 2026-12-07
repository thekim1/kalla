using System.Diagnostics.Metrics;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;

namespace Kalla.AdminApi.AdminAssistant;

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

    /// <summary>Removes every conversation of <paramref name="sessionId"/> (sign-out); their pending actions go with them (cascade).</summary>
    public Task RemoveSessionAsync(string sessionId, CancellationToken ct) =>
        db.AdminAssistantConversations.Where(c => c.SessionId == sessionId).ExecuteDeleteAsync(ct);

    /// <summary>
    /// Takes the conversation's one-turn lock (admin design §18.11) in its row, so every kalla-admin instance on the database holds
    /// it together: set when no turn holds it or the holder started more than <see cref="TurnLockLifetime"/> ago (a turn whose
    /// instance stopped). The hold clears it when disposed, if it is still this turn's. Null: a turn runs (<c>turn_in_progress</c>).
    /// </summary>
    public async Task<IAsyncDisposable?> TryBeginTurnAsync(Guid id, CancellationToken ct)
    {
        // Postgres keeps microseconds: the value is cut to them, so the release finds the row by the value it wrote.
        var now = time.GetUtcNow().UtcDateTime;
        DateTimeOffset started = new(now.Ticks - now.Ticks % 10, TimeSpan.Zero);
        var stale = started - TurnLockLifetime;
        var taken = await db.AdminAssistantConversations.Where(c => c.Id == id && (c.TurnStartedAt == null || c.TurnStartedAt <= stale))
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.TurnStartedAt, started), ct);
        return taken == 1 ? new TurnHold(db, id, started) : null;
    }

    /// <summary>How long a turn's lock holds before another turn may take it: the turn's hard limit (§18.5, 120 seconds).</summary>
    public static TimeSpan TurnLockLifetime { get; } = TimeSpan.FromSeconds(AdminAssistantLimits.MaxSecondsCap);

    private sealed class TurnHold(RagDbContext db, Guid id, DateTimeOffset started) : IAsyncDisposable
    {
        private int _released;

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                // Cleared even when the turn was cancelled; a lock another turn took over since is left as it is.
                DateTimeOffset? mine = started;
                await db.AdminAssistantConversations.Where(c => c.Id == id && c.TurnStartedAt == mine)
                    .ExecuteUpdateAsync(u => u.SetProperty(c => c.TurnStartedAt, (DateTimeOffset?)null), CancellationToken.None);
            }
        }
    }
}

/// <summary>
/// The admin assistant's metrics (admin design §18.6, §18.8, §18.14, §19.3): turns by outcome, tool calls by tool and outcome, the
/// duration of each model step, tokens by kind, the cost, proposed changes by tool and outcome, and handbook searches by outcome. Tags
/// hold registered names and fixed values only: never a message, an argument, a result or a name the model wrote.
/// </summary>
public sealed class AdminAssistantMetrics
{
    private readonly Counter<long> _turns;
    private readonly Counter<long> _toolCalls;
    private readonly Histogram<double> _stepDuration;
    private readonly Counter<long> _tokens;
    private readonly Counter<double> _cost;
    private readonly Counter<long> _actions;
    private readonly Counter<long> _handbookSearches;

    public AdminAssistantMetrics(IMeterFactory meters)
    {
        ArgumentNullException.ThrowIfNull(meters);
        var meter = meters.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName);
        _turns = meter.CreateCounter<long>("rag.admin.assistant.turns", description: "Admin assistant turns by outcome");
        _toolCalls = meter.CreateCounter<long>("rag.admin.assistant.tool_calls", description: "Admin assistant tool calls by tool and outcome");
        _stepDuration = meter.CreateHistogram<double>("rag.admin.assistant.step.duration", unit: "s", description: "Admin assistant model steps");
        _tokens = meter.CreateCounter<long>("rag.admin.assistant.tokens", description: "Admin assistant tokens by kind");
        _cost = meter.CreateCounter<double>("rag.admin.assistant.cost_usd", unit: "USD", description: "Admin assistant model cost (the gateway's, or estimated)");
        _actions = meter.CreateCounter<long>("rag.admin.assistant.actions", description: "Admin assistant proposed changes by tool and outcome");
        _handbookSearches = meter.CreateCounter<long>("rag.admin.assistant.handbook_searches", description: "Admin assistant handbook searches by outcome (found or missed)");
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

    /// <summary>A proposed change's step (<see cref="AdminAssistantActionOutcomes"/>) for a registered write tool.</summary>
    public void Action(string tool, string outcome) =>
        _actions.Add(1, new KeyValuePair<string, object?>("tool", tool), new KeyValuePair<string, object?>("outcome", outcome));

    /// <summary>A handbook search (§19.3): <c>found</c>, or <c>missed</c> when nothing came back or the best was under the not-found threshold.</summary>
    public void HandbookSearch(bool found) => _handbookSearches.Add(1, new KeyValuePair<string, object?>("outcome", found ? "found" : "missed"));
}
