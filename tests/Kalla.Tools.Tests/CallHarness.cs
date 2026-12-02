using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.TestKit;
using Kalla.Tools.Audit;
using Kalla.Tools.Connections;
using Kalla.Tools.Execution;
using Kalla.Tools.RateLimits;

namespace Kalla.Tools.Tests;

/// <summary>
/// The whole hub over a <see cref="FakeMcpServer"/>: <see cref="HubHarness"/>'s connection layer plus the execution
/// layer as <c>AddKallaToolHub</c> wires it, the audit kept in memory, and a run whose assistant links a served skill with
/// both of the server's tools.
/// </summary>
internal sealed class CallHarness : IAsyncDisposable
{
    public static readonly Guid Department = Guid.Parse("0193a000-0000-7000-8000-0000000000d1");
    public static readonly Guid SkillId = Guid.Parse("0193a000-0000-7000-8000-0000000000a1");
    public static readonly Guid SkillVersionId = Guid.Parse("0193a000-0000-7000-8000-0000000000a2");

    private readonly ServiceProvider _services;
    private readonly ILoggerFactory _loggers;

    public CallHarness(ToolServerEntry server, Func<ToolCatalog, ToolCatalog>? edit = null, IRateLimitStore? limits = null, long version = 1,
        IToolDnsResolver? dns = null)
    {
        Hub = new HubHarness(new StaticResolver("t"), dns: dns);
        _loggers = LoggerFactory.Create(b => b.SetMinimumLevel(LogLevel.Trace).AddProvider(new FakeLoggerProvider(Hub.Logs)));
        _services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        Metrics = new ToolMetrics(_services.GetRequiredService<IMeterFactory>(), ToolHubProcess.Api);
        Registry = WithSkill(Registries.For(server, version), edit);
        Hmac = new ToolAuditHmac(new byte[32]);
        Audit = new ToolCallAuditWriter(AuditRows, Metrics, TimeProvider.System, _loggers.CreateLogger<ToolCallAuditWriter>(), Hmac);
        Sut = new InProcessToolHub(new FixedRegistrySource(this), Hub.Pool, Hub.Disabled, new ToolArgumentValidator(),
            new ToolRateLimiter(limits ?? new InMemoryRateLimitStore(), Hmac, Hub.Time), new ServerBulkheads(Hub.Time), Audit, Hmac,
            new ToolSecurityEvents(_loggers, Hub.Time), Metrics, Microsoft.Extensions.Options.Options.Create(Hub.Options), Hub.Time,
            _loggers.CreateLogger<InProcessToolHub>());
    }

    public HubHarness Hub { get; }

    public ToolMetrics Metrics { get; }

    public ToolAuditHmac Hmac { get; }

    public ListAuditStore AuditRows { get; } = new();

    public ToolCallAuditWriter Audit { get; }

    public InProcessToolHub Sut { get; }

    /// <summary>What the hub's registry source returns now (the process's view; a test may move it on).</summary>
    public ToolRegistrySnapshot Registry { get; set; }

    /// <summary>The catalog with a served skill that links both tools.</summary>
    public static ToolRegistrySnapshot WithSkill(ToolRegistrySnapshot registry, Func<ToolCatalog, ToolCatalog>? edit = null)
    {
        var catalog = registry.Catalog with
        {
            Skills = new Dictionary<Guid, SkillEntry> { [SkillId] = new(SkillId, "avgifter", Classification.Public, SkillVersionId) },
            SkillVersions = new Dictionary<Guid, SkillVersionEntry>
            {
                [SkillVersionId] = new(SkillVersionId, SkillId, [Registries.FeeToolId, Registries.TypesToolId]),
            },
        };
        return new ToolRegistrySnapshot(registry.Version, edit?.Invoke(catalog) ?? catalog);
    }

    /// <summary>A run of an assistant at <paramref name="level"/> over <paramref name="catalog"/> (default: the current registry's).</summary>
    public (RunPolicyState Run, PolicySnapshot Config) Run(string level = Classification.Internal, ToolCatalog? catalog = null,
        string clientToolPolicy = ClientToolPolicies.Read, string subject = "subject-1")
    {
        var client = new ClientEntry(Guid.Parse("0193a000-0000-7000-8000-0000000000c1"), "Open WebUI", ClientKinds.OpenWebUi, Classification.Sensitive, false, true)
        {
            ToolPolicy = clientToolPolicy,
        };
        var published = new PublishedVersionEntry(Guid.Parse("0193a000-0000-7000-8000-0000000000b2"), 1, "fors/chat", [])
        {
            Skills = [new AssistantSkillLink(SkillId, [])],
        };
        var assistant = new AssistantEntry(Guid.Parse("0193a000-0000-7000-8000-0000000000b1"), "bygg", "Bygg", level, HistoryModes.None,
            AssistantStates.Active, Department, null, published, [new AudienceEntry(AssistantAudienceKinds.Client, client.Id, null)]);
        var config = PolicySnapshot.Empty with
        {
            Version = 3,
            Clients = new Dictionary<Guid, ClientEntry> { [client.Id] = client },
            Assistants = new Dictionary<Guid, AssistantEntry> { [assistant.Id] = assistant },
        };
        config = config with { ToolCatalog = catalog ?? Registry.Catalog };
        var who = new RagPrincipal(SubjectKind.OwuiUser, subject, null, null, client, CredentialKind.SecretKey, null, new HashSet<string>(), MembershipFacts.None, 3);
        return (new RunPolicyState(who, assistant, new HashSet<Guid> { SkillVersionId }, level, Department), config);
    }

    /// <summary>A call of <paramref name="toolId"/> (default <c>calculate_fee</c>) at its pinned definition, in a fresh run.</summary>
    public ToolCallRequest Request(string arguments = """{"fee_type":"bygglov","quantity":20}""", Guid? toolId = null, Guid? definitionId = null,
        (RunPolicyState Run, PolicySnapshot Config)? run = null, int callIndex = 0)
    {
        var id = toolId ?? Registries.FeeToolId;
        var (state, config) = run ?? Run();
        return new ToolCallRequest("call_" + callIndex, id, definitionId ?? config.ToolCatalog.Tools[id].PinnedDefinitionId!.Value,
            JsonDocument.Parse(arguments).RootElement.Clone(),
            new ToolCallContext(state, config, SkillVersionId, null, Guid.Parse("0193a000-0000-7000-8000-0000000000e1"), callIndex,
                Hub.Time.GetUtcNow() + TimeSpan.FromMinutes(1)));
    }

    /// <summary>One call, bounded at 60 s so a call that never ends fails the test instead of hanging it.</summary>
    public async Task<ToolCallOutcome> CallAsync(ToolCallRequest request)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        return await Sut.CallAsync(request, timeout.Token);
    }

    /// <summary>Runs the audit writer until every queued row is written, and returns the rows.</summary>
    public async Task<IReadOnlyList<ToolCallEvent>> AuditedAsync()
    {
        // Bounded: a writer that never drains fails the test instead of hanging it.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        await Audit.StartAsync(timeout.Token);
        await Audit.FlushAsync(timeout.Token);
        return [.. AuditRows.Rows];
    }

    public async ValueTask DisposeAsync()
    {
        using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
        {
            await Audit.StopAsync(timeout.Token);
        }

        Audit.Dispose();
        await Hub.DisposeAsync();
        await _services.DisposeAsync();
        _loggers.Dispose();
    }

    private sealed class FixedRegistrySource(CallHarness harness) : IToolRegistrySource
    {
        public ValueTask<ToolRegistrySnapshot> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(harness.Registry);
    }
}

/// <summary>Audit rows kept in memory, in the order written.</summary>
internal sealed class ListAuditStore : IToolCallAuditStore
{
    public ConcurrentQueue<ToolCallEvent> Rows { get; } = new();

    public Task WriteAsync(IReadOnlyList<ToolCallEvent> rows, CancellationToken cancellationToken)
    {
        foreach (var row in rows)
        {
            Rows.Enqueue(row);
        }

        return Task.CompletedTask;
    }
}
