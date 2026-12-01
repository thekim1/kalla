using System.Collections.Concurrent;
using Kalla.Domain.Tools;

namespace Kalla.Tools;

/// <summary>Why this process holds a tool back in memory (tools design §4.4).</summary>
public enum ToolHoldReason
{
    /// <summary>Unexpected drift: changed or removed since it was pinned (event 5012, an observation row).</summary>
    Drift,

    /// <summary>A pre-registered definition seen on connect: usable again once the outbox delivers the leader's repin.</summary>
    AwaitingRepin,
}

/// <summary>
/// What this process has learnt that the config snapshot does not say yet (tools design §4.4, §4.6): tools held back
/// after verification on connect, and servers whose token could not be obtained, for the circuit's period. A hold
/// applies to the pinned definition it was made for, so it ends when the outbox delivers a new pin (a repin or a
/// re-approval) or a new state.
/// </summary>
public sealed class ToolDisableList
{
    /// <summary>How long a server stays disabled after a token failure: the circuit's open period (tools design §2.2).</summary>
    public static readonly TimeSpan ServerDisablePeriod = TimeSpan.FromSeconds(30);

    private readonly ConcurrentDictionary<Guid, (Guid? PinnedDefinitionId, ToolHoldReason Reason)> _tools = new();
    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _servers = new();

    /// <summary>Holds <paramref name="tool"/> back at its current pin; a drift hold is never weakened to awaiting-repin.</summary>
    public void Hold(ToolEntry tool, ToolHoldReason reason)
    {
        ArgumentNullException.ThrowIfNull(tool);
        _tools.AddOrUpdate(tool.Id, (tool.PinnedDefinitionId, reason), (_, current) =>
            current.PinnedDefinitionId == tool.PinnedDefinitionId && current.Reason == ToolHoldReason.Drift ? current : (tool.PinnedDefinitionId, reason));
    }

    /// <summary>Lifts an awaiting-repin hold (the server listed the pinned definition again); a drift hold stays.</summary>
    public void Release(ToolEntry tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        if (_tools.TryGetValue(tool.Id, out var current) && current.Reason == ToolHoldReason.AwaitingRepin)
        {
            _tools.TryRemove(new KeyValuePair<Guid, (Guid?, ToolHoldReason)>(tool.Id, current));
        }
    }

    public bool IsDisabled(ToolEntry tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return _tools.TryGetValue(tool.Id, out var hold) && hold.PinnedDefinitionId == tool.PinnedDefinitionId;
    }

    public ToolHoldReason? ReasonFor(ToolEntry tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return _tools.TryGetValue(tool.Id, out var hold) && hold.PinnedDefinitionId == tool.PinnedDefinitionId ? hold.Reason : null;
    }

    /// <summary>The held-back tools of <paramref name="catalog"/>, for <see cref="RunPolicyState.DisabledToolIds"/>.</summary>
    public IReadOnlySet<Guid> DisabledToolIds(ToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        return catalog.Tools.Values.Where(IsDisabled).Select(t => t.Id).ToHashSet();
    }

    public void DisableServer(Guid serverId, DateTimeOffset until) => _servers.AddOrUpdate(serverId, until, (_, current) => current > until ? current : until);

    public bool IsServerDisabled(Guid serverId, DateTimeOffset now) => _servers.TryGetValue(serverId, out var until) && until > now;

    public void EnableServer(Guid serverId) => _servers.TryRemove(serverId, out _);
}
