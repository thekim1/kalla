using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Security;

namespace Kalla.Tools.Verification;

/// <summary>One listed tool: its name, its definition as listed (JSON) and the definition hash (tools design §4.4).</summary>
public sealed record ListedTool(string Name, JsonElement Definition, byte[] Hash);

/// <summary>What a verification found, for the caller and the tests.</summary>
public sealed record VerificationResult(
    IReadOnlyList<ListedTool> Listed, IReadOnlyList<Guid> Drifted, IReadOnlyList<Guid> AwaitingRepin, IReadOnlyList<string> Added, bool InstructionsChanged);

/// <summary>
/// Verify on connect (tools design §4.4): every (re)connection of a pooled client re-lists the server's tools and compares
/// each with its pinned and pre-registered hashes before the first call on it.
/// <list type="bullet">
/// <item>The pinned hash: usable (an earlier awaiting-repin hold ends).</item>
/// <item>An approved pre-registered hash: held back without an event until the outbox delivers the leader's repin.</item>
/// <item>Anything else, or an active tool no longer listed: <b>unexpected drift</b>. The tool is disabled in memory at
/// once, an observation row is written and event 5012 raised, once per (tool, observed hash) in this process.</item>
/// <item>A listed tool that is not registered (<c>added</c>), or changed instructions (<c>instructions-changed</c>): an
/// observation and 5012, nothing disabled and nothing callable.</item>
/// </list>
/// Pages of <c>tools/list</c> are followed up to 500 tools, then <c>too_many_tools</c>.
/// </summary>
public sealed partial class DefinitionVerifier(
    ToolDisableList disabled, IToolObservationWriter observations, ILoggerFactory loggers, TimeProvider time, ToolMetrics? metrics = null)
{
    /// <summary>The most tools a server may list (tools design §4.2).</summary>
    public const int MaxTools = 500;

    private readonly ILogger _security = SecurityEvents.CreateLogger(loggers);
    private readonly ILogger _logger = loggers.CreateLogger<DefinitionVerifier>();
    private readonly ConcurrentDictionary<string, bool> _seen = new(StringComparer.Ordinal);

    public async Task<VerificationResult> VerifyAsync(McpClient client, ToolServerEntry server, ToolRegistrySnapshot registry, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(registry);
        IReadOnlyList<ListedTool> listed;
        try
        {
            listed = await ListAsync(client, cancellationToken);
            metrics?.McpRequest("tools/list", "ok");
        }
        catch
        {
            metrics?.McpRequest("tools/list", "error");
            throw;
        }

        var byName = new Dictionary<string, ListedTool>(StringComparer.Ordinal);
        foreach (var tool in listed)
        {
            byName.TryAdd(tool.Name, tool);
        }

        var drifted = new List<Guid>();
        var awaiting = new List<Guid>();
        var registered = registry.ToolsOf(server.Id);
        foreach (var tool in registered)
        {
            var pinned = registry.Pinned(tool);
            if (tool.State != ToolStates.Active || pinned is null)
            {
                continue;
            }

            if (!byName.TryGetValue(tool.Name, out var seen))
            {
                disabled.Hold(tool, ToolHoldReason.Drift);
                drifted.Add(tool.Id);
                await ObserveAsync(server, tool.Id, tool.Name, ToolObservationKinds.Removed, pinned.Hash, null, null, cancellationToken);
                continue;
            }

            switch (ToolDefinitionHash.Compare(seen.Hash, pinned.Hash, registry.PreRegisteredHashes(tool)))
            {
                case DefinitionMatch.Pinned:
                    disabled.Release(tool);
                    break;
                case DefinitionMatch.PreRegistered:
                    disabled.Hold(tool, ToolHoldReason.AwaitingRepin);
                    awaiting.Add(tool.Id);
                    break;
                default:
                    disabled.Hold(tool, ToolHoldReason.Drift);
                    drifted.Add(tool.Id);
                    await ObserveAsync(server, tool.Id, tool.Name, ToolObservationKinds.Changed, pinned.Hash, seen.Hash, seen.Definition.GetRawText(),
                        cancellationToken);
                    break;
            }
        }

        var known = registered.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var added = new List<string>();
        foreach (var tool in byName.Values.Where(t => !known.Contains(t.Name)))
        {
            added.Add(tool.Name);
            await ObserveAsync(server, null, tool.Name, ToolObservationKinds.Added, null, tool.Hash, tool.Definition.GetRawText(), cancellationToken);
        }

        var instructionsChanged = false;
        if (server.InstructionsHash is { Length: > 0 } pinnedInstructions)
        {
            var observed = InstructionsHash(client.ServerInstructions);
            if (!observed.AsSpan().SequenceEqual(pinnedInstructions))
            {
                instructionsChanged = true;
                await ObserveAsync(server, null, null, ToolObservationKinds.InstructionsChanged, pinnedInstructions, observed,
                    JsonSerializer.Serialize(new Dictionary<string, string?> { ["instructions"] = client.ServerInstructions }), cancellationToken);
            }
        }

        return new VerificationResult(listed, drifted, awaiting, added, instructionsChanged);
    }

    /// <summary>The hash of a server's instructions (<c>ToolServers.InstructionsHash</c>): SHA-256 of their UTF-8, empty when absent.</summary>
    public static byte[] InstructionsHash(string? instructions) => SHA256.HashData(Encoding.UTF8.GetBytes(instructions ?? ""));

    /// <summary>Every page of <c>tools/list</c>, each entry hashed as listed.</summary>
    public static async Task<IReadOnlyList<ListedTool>> ListAsync(McpClient client, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(client);
        var tools = new List<ListedTool>();
        string? cursor = null;
        do
        {
            var page = await client.ListToolsAsync(new ListToolsRequestParams { Cursor = cursor }, cancellationToken);
            foreach (var tool in page.Tools)
            {
                if (tools.Count == MaxTools)
                {
                    throw new ToolConnectionException(ToolConnectionException.TooManyTools, $"The server lists more than {MaxTools} tools.");
                }

                var definition = JsonSerializer.SerializeToElement(tool, McpJsonUtilities.DefaultOptions);
                tools.Add(new ListedTool(tool.Name, definition, ToolDefinitionHash.Compute(definition)));
            }

            // An empty page with a cursor would loop forever; the 500-tool cap bounds the rest.
            cursor = page.Tools.Count == 0 ? null : page.NextCursor;
        }
        while (cursor is not null);

        return tools;
    }

    private async Task ObserveAsync(ToolServerEntry server, Guid? toolId, string? toolName, string kind, byte[]? pinnedHash, byte[]? observedHash, string? definition,
        CancellationToken cancellationToken)
    {
        var key = $"{server.Id:N}/{toolId?.ToString("N") ?? toolName}/{kind}/{(observedHash is null ? "-" : Convert.ToHexStringLower(observedHash))}";
        if (!_seen.TryAdd(key, true))
        {
            return;
        }

        metrics?.Drift(kind);
        SecurityEvents.ToolDefinitionChanged(_security, server.Id, toolId, toolName is null ? null : SecurityEvents.Printable(toolName), kind,
            pinnedHash is null ? null : Convert.ToHexStringLower(pinnedHash), observedHash is null ? null : Convert.ToHexStringLower(observedHash));
        try
        {
            await observations.WriteAsync(new ToolObservation(server.Id, toolId, toolName, kind, observedHash, definition, time.GetUtcNow()), cancellationToken);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // The tool stays disabled in memory either way (fail closed); the next connection tries the row again.
            _seen.TryRemove(key, out _);
            LogObservationFailed(_logger, kind, server.Id, e.GetType().Name);
        }
    }

    [LoggerMessage(LogLevel.Error, "The {Kind} observation for tool server {ToolServerId} could not be written ({Error}); the tool stays disabled in memory")]
    private static partial void LogObservationFailed(ILogger logger, string kind, Guid toolServerId, string error);
}
