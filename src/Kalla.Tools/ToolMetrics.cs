using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace Kalla.Tools;

/// <summary>
/// The tool hub's metrics and its activity source (tools design §10), under the meter and source <c>Kalla</c>
/// (repo-and-deployment §9). Low-cardinality dimensions only: outcomes, the process, a scope or a kind, never a tool
/// name, argument or result.
/// </summary>
public sealed class ToolMetrics
{
    /// <summary>The meter and activity source name every service exports (<c>Extensions.TelemetryName</c>).</summary>
    public const string Name = Microsoft.Extensions.Hosting.Extensions.TelemetryName;

    public static readonly ActivitySource Source = new(Name);

    private readonly Counter<long> _calls;
    private readonly Histogram<double> _duration;
    private readonly Histogram<long> _resultBytes;
    private readonly Counter<long> _bulkheadRejected;
    private readonly Counter<long> _circuitOpen;
    private readonly Counter<long> _drift;
    private readonly Counter<long> _rateLimited;
    private readonly Counter<long> _auditDropped;
    private readonly Counter<long> _mcpRequests;

    public ToolMetrics(IMeterFactory meters, ToolHubProcess process)
    {
        ArgumentNullException.ThrowIfNull(meters);
        ArgumentNullException.ThrowIfNull(process);
        Process = process.Name;
        var meter = meters.Create(Name);
        _calls = meter.CreateCounter<long>("rag.tools.calls", description: "Tool hub calls by outcome and process");
        _duration = meter.CreateHistogram<double>("rag.tools.call.duration", unit: "ms", description: "Tool hub call duration by outcome");
        _resultBytes = meter.CreateHistogram<long>("rag.tools.result.bytes", unit: "By", description: "Size of tool responses");
        _bulkheadRejected = meter.CreateCounter<long>("rag.tools.bulkhead.rejected", description: "Tool calls refused by a full bulkhead");
        _circuitOpen = meter.CreateCounter<long>("rag.tools.circuit.open", description: "Tool server circuits opened");
        _drift = meter.CreateCounter<long>("rag.tools.drift", description: "Tool definition observations by kind");
        _rateLimited = meter.CreateCounter<long>("rag.tools.rate_limited", description: "Tool calls refused by a rate limit, by scope");
        _auditDropped = meter.CreateCounter<long>("rag.tools.audit.dropped", description: "Tool-call audit rows dropped");
        _mcpRequests = meter.CreateCounter<long>("rag.mcp.requests", description: "MCP requests sent to tool servers by method and outcome");
    }

    /// <summary><c>api</c> or <c>admin</c>.</summary>
    public string Process { get; }

    public void Call(string outcome, double durationMs, int resultBytes)
    {
        _calls.Add(1, new KeyValuePair<string, object?>("outcome", outcome), new KeyValuePair<string, object?>("process", Process));
        _duration.Record(durationMs, new KeyValuePair<string, object?>("outcome", outcome));
        if (resultBytes > 0)
        {
            _resultBytes.Record(resultBytes);
        }
    }

    public void BulkheadRejected() => _bulkheadRejected.Add(1);

    public void CircuitOpened() => _circuitOpen.Add(1);

    public void Drift(string kind) => _drift.Add(1, new KeyValuePair<string, object?>("kind", kind));

    public void RateLimited(string scope) => _rateLimited.Add(1, new KeyValuePair<string, object?>("scope", scope));

    public void AuditDropped(int rows) => _auditDropped.Add(rows);

    public void McpRequest(string method, string outcome) =>
        _mcpRequests.Add(1, new KeyValuePair<string, object?>("method", method), new KeyValuePair<string, object?>("outcome", outcome));
}

/// <summary>Which service runs this hub: the <c>process</c> dimension of <c>rag.tools.calls</c> (<c>api</c> or <c>admin</c>).</summary>
public sealed record ToolHubProcess(string Name)
{
    public static ToolHubProcess Api { get; } = new("api");

    public static ToolHubProcess Admin { get; } = new("admin");
}
