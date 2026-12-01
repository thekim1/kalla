using Kalla.Domain.Entities;
using Kalla.Domain.Tools;

namespace Kalla.Tools;

/// <summary>
/// The hub's immutable view of the tool part of one config version (tools design §4.1): servers, tools, pinned and
/// pre-registered definitions. Built once per catalog the config snapshot loaded, never changed; what this process
/// learnt since (drift, token failures) is in <see cref="ToolDisableList"/>. <see cref="Version"/> is the config version
/// the catalog was read at, so a config change elsewhere keeps the pooled clients (one per server and version, §4.3).
/// </summary>
public sealed class ToolRegistrySnapshot
{
    private readonly Dictionary<Guid, List<ToolEntry>> _toolsByServer;

    public ToolRegistrySnapshot(long version, ToolCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        Version = version;
        Catalog = catalog;
        _toolsByServer = catalog.Tools.Values.GroupBy(t => t.ServerId).ToDictionary(g => g.Key, g => g.OrderBy(t => t.Name, StringComparer.Ordinal).ToList());
    }

    public static ToolRegistrySnapshot Empty { get; } = new(-1, ToolCatalog.Empty);

    public long Version { get; }

    public ToolCatalog Catalog { get; }

    /// <summary>Active servers whose tokens the hub asks for by client credentials (§4.6): what readiness depends on.</summary>
    public IEnumerable<ToolServerEntry> ActiveClientCredentialServers => Catalog.Servers.Values
        .Where(s => s.State == ToolServerStates.Active && s.AuthMode == ToolServerAuthModes.ClientCredentials);

    public ToolServerEntry? Server(Guid id) => Catalog.Servers.GetValueOrDefault(id);

    /// <summary>Every registered tool of the server, by name (any state).</summary>
    public IReadOnlyList<ToolEntry> ToolsOf(Guid serverId) => _toolsByServer.TryGetValue(serverId, out var list) ? list : [];

    /// <summary>The tool's pinned definition, if it is in the catalog.</summary>
    public ToolDefinitionEntry? Pinned(ToolEntry tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return tool.PinnedDefinitionId is { } id ? Catalog.Definitions.GetValueOrDefault(id) : null;
    }

    /// <summary>
    /// The hashes of the tool's pre-registered definitions that have their approval (§4.5) and are not the pinned one:
    /// a planned change, which the leader repins instead of disabling the tool (§4.4).
    /// </summary>
    public IReadOnlyList<byte[]> PreRegisteredHashes(ToolEntry tool)
    {
        ArgumentNullException.ThrowIfNull(tool);
        return [.. Catalog.Definitions.Values
            .Where(d => d.ToolId == tool.Id && d.PreRegistered && d.IsApproved && d.Id != tool.PinnedDefinitionId && d.Hash.Length > 0)
            .Select(d => d.Hash)];
    }

    /// <summary>
    /// Usable (§4.1): the server and the tool active, the tool allowed, read-only (§5.5), its pinned definition in the
    /// catalog and approved (§4.5), and not disabled in memory by this process (§4.4, §4.6).
    /// </summary>
    public bool IsUsable(Guid toolId, ToolDisableList disabled, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(disabled);
        if (!Catalog.Tools.TryGetValue(toolId, out var tool) || !Catalog.Servers.TryGetValue(tool.ServerId, out var server))
        {
            return false;
        }

        return server.State == ToolServerStates.Active && tool.State == ToolStates.Active && tool.IsAllowed && tool.RiskLevel == ToolRiskLevels.Read
               && Pinned(tool) is { IsApproved: true } && !disabled.IsDisabled(tool) && !disabled.IsServerDisabled(server.Id, now);
    }
}

/// <summary>Where the hub reads the registry of the current config version.</summary>
public interface IToolRegistrySource
{
    ValueTask<ToolRegistrySnapshot> GetAsync(CancellationToken cancellationToken);
}
