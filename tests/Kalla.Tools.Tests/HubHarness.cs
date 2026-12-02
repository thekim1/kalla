using System.Collections.Concurrent;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.TestKit;
using Kalla.Tools.Auth;
using Kalla.Tools.Connections;
using Kalla.Tools.Verification;
using Tool = ModelContextProtocol.Protocol.Tool;

namespace Kalla.Tools.Tests;

/// <summary>The hub's connection layer wired as <c>AddKallaToolHub</c> does, with a chosen resolver and captured logs.</summary>
internal sealed class HubHarness : IAsyncDisposable
{
    private readonly ILoggerFactory _loggers;

    public HubHarness(IToolCredentialResolver resolver, string[]? hostedNetworks = null, IToolDnsResolver? dns = null, int maxPooledClients = 50)
    {
        Options = new ToolsOptions { HostedNetworks = hostedNetworks ?? ["127.0.0.0/8"], AllowHttp = true, MaxPooledClients = maxPooledClients };
        _loggers = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(new FakeLoggerProvider(Logs)));
        Guard = new HostedEndpointGuard(Microsoft.Extensions.Options.Options.Create(Options), dns ?? new SystemToolDnsResolver());
        Refusals = new ToolRefusals(_loggers, Time);
        Verifier = new DefinitionVerifier(Disabled, Observations, _loggers, Time);
        Pool = new McpClientPool(Microsoft.Extensions.Options.Options.Create(Options), Guard, resolver, Refusals, Disabled, Verifier, _loggers, Time);
    }

    public ToolsOptions Options { get; }

    public FakeLogCollector Logs { get; } = new();

    public FakeTimeProvider Time { get; } = new(DateTimeOffset.UtcNow);

    public ToolDisableList Disabled { get; } = new();

    public ListObservations Observations { get; } = new();

    public HostedEndpointGuard Guard { get; }

    public ToolRefusals Refusals { get; }

    public DefinitionVerifier Verifier { get; }

    public McpClientPool Pool { get; }

    /// <summary>The security events (category <c>Kalla.Security</c>) with id <paramref name="id"/>.</summary>
    public IReadOnlyList<FakeLogRecord> Events(int id) =>
        [.. Logs.GetSnapshot().Where(r => r.Category == "Kalla.Security" && r.Id.Id == id)];

    /// <summary>Lists the server's tools through the pool (the connection verifies first).</summary>
    public Task<IList<ModelContextProtocol.Client.McpClientTool>> ListAsync(ToolServerEntry server, ToolRegistrySnapshot registry) =>
        Pool.UseAsync(server, registry, (client, ct) => client.ListToolsAsync(cancellationToken: ct).AsTask(), retryOnStaleClient: false,
            TestContext.Current.CancellationToken);

    public async ValueTask DisposeAsync()
    {
        await Pool.DisposeAsync();
        _loggers.Dispose();
    }
}

/// <summary>Observation rows kept in memory.</summary>
internal sealed class ListObservations : IToolObservationWriter
{
    public ConcurrentQueue<ToolObservation> Rows { get; } = new();

    public Task WriteAsync(ToolObservation observation, CancellationToken cancellationToken)
    {
        Rows.Enqueue(observation);
        return Task.CompletedTask;
    }
}

/// <summary>A resolver with a fixed token, or one that fails as a token endpoint would.</summary>
internal sealed class StaticResolver(string? token, string failure = ToolAuthException.TokenFailed) : IToolCredentialResolver
{
    public int Resolved { get; private set; }

    public int RefusedCount { get; private set; }

    public ValueTask<ToolAuth> ResolveAsync(ToolServerEntry server, CancellationToken cancellationToken)
    {
        Resolved++;
        return token is null
            ? throw new ToolAuthException(failure, "No token in this test.")
            : ValueTask.FromResult(new ToolAuth(new Dictionary<string, string> { ["Authorization"] = "Bearer " + token }, null));
    }

    public void Refused(ToolServerEntry server) => RefusedCount++;
}

/// <summary>A DNS answer chosen by the test.</summary>
internal sealed class FixedDns(params string[] addresses) : IToolDnsResolver
{
    public Task<System.Net.IPAddress[]> ResolveAsync(string host, CancellationToken cancellationToken) =>
        Task.FromResult(addresses.Select(System.Net.IPAddress.Parse).ToArray());
}

/// <summary>Registries over a <see cref="FakeMcpServer"/>: one active server whose two tools are pinned at their listed definitions.</summary>
internal static class Registries
{
    public static readonly Guid ServerId = Guid.Parse("0193a000-0000-7000-8000-000000000001");
    public static readonly Guid FeeToolId = Guid.Parse("0193a000-0000-7000-8000-000000000011");
    public static readonly Guid TypesToolId = Guid.Parse("0193a000-0000-7000-8000-000000000012");

    public static ToolServerEntry Server(Uri endpoint, byte[]? instructionsHash = null, string? scope = "kalla-mcp-kommun") =>
        new(ServerId, "kommun", "Kommunens verktyg", ToolServerStates.Active, Classification.Internal, Classification.Internal, Residency.OnPrem)
        {
            Url = endpoint.AbsoluteUri,
            AuthScope = scope,
            InstructionsHash = instructionsHash,
        };

    /// <summary>
    /// The registry at <paramref name="version"/>: both tools active and pinned at the normal definitions;
    /// <paramref name="preRegistered"/> adds an approved pre-registered definition of <c>calculate_fee</c>.
    /// </summary>
    public static ToolRegistrySnapshot For(ToolServerEntry server, long version = 1, Tool? preRegistered = null)
    {
        var tools = new Dictionary<Guid, ToolEntry>();
        var definitions = new Dictionary<Guid, ToolDefinitionEntry>();
        foreach (var (id, tool) in new[] { (FeeToolId, FakeMcpServer.NormalTools[0]), (TypesToolId, FakeMcpServer.NormalTools[1]) })
        {
            var definition = Definition(id, tool, preRegistered: false);
            definitions[definition.Id] = definition;
            tools[id] = new ToolEntry(id, server.Id, tool.Name, tool.Title ?? tool.Name, ToolStates.Active, ToolRiskLevels.Read, true, true, new HashSet<Guid>(),
                definition.Id);
        }

        if (preRegistered is not null)
        {
            var definition = Definition(FeeToolId, preRegistered, preRegistered: true);
            definitions[definition.Id] = definition;
        }

        return new ToolRegistrySnapshot(version, new ToolCatalog(new Dictionary<Guid, ToolServerEntry> { [server.Id] = server }, tools, definitions,
            new Dictionary<Guid, SkillEntry>(), new Dictionary<Guid, SkillVersionEntry>()));
    }

    private static ToolDefinitionEntry Definition(Guid toolId, Tool tool, bool preRegistered)
    {
        var json = FakeMcpServer.Json(tool);
        IReadOnlyList<ToolApprovalEntry> approvals = preRegistered
            ? [new(ToolApproverKinds.PlatformAdmin, "admin")]
            : [new(ToolApproverKinds.PlatformAdmin, "admin"), new(ToolApproverKinds.SystemOwner, "owner")];
        var annotations = tool.Annotations is { } a
            ? new ToolAnnotationsEntry(a.ReadOnlyHint, a.DestructiveHint, a.IdempotentHint, a.OpenWorldHint)
            : ToolAnnotationsEntry.None;
        return new ToolDefinitionEntry(Guid.CreateVersion7(), toolId, tool.Description ?? "", json.GetProperty("inputSchema"), annotations,
            preRegistered, approvals)
        {
            Hash = ToolDefinitionHash.Compute(json),
        };
    }

    /// <summary>A tool as JSON, for the tests that read a listed definition back.</summary>
    public static JsonElement Json(Tool tool) => FakeMcpServer.Json(tool);
}
