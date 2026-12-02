using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Text.Json;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.Tools.Tests;

/// <summary>
/// The telemetry scan (tools design §10; chat §17): a marker argument and a marker result go through the hub, at every log
/// level, and appear in no log record, span, metric or audit row.
/// </summary>
public sealed class TelemetryScanTests
{
    private const string ArgumentMarker = "MARKER-ARG-7f3c91";
    private const string ResultMarker = "MARKER-RES-9b2e44";

    [Fact]
    public async Task No_marker_argument_or_result_appears_in_logs_traces_metrics_or_the_audit()
    {
        var spans = new ConcurrentQueue<string>();
        var measurements = new ConcurrentQueue<string>();
        using var activities = new ActivityListener
        {
            // The sources the services export (ServiceDefaults: "Kalla", the application's own, and the HttpClient
            // instrumentation). The SDK's experimental sources and the fake server's own spans are not exported.
            ShouldListenTo = source => source.Name is "Kalla" or "System.Net.Http" || source.Name.StartsWith("Kalla.", StringComparison.Ordinal),
            Sample = (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => spans.Enqueue(string.Join('|', [a.Source.Name, a.DisplayName, a.StatusDescription ?? "",
                .. a.TagObjects.Select(t => $"{t.Key}={t.Value}"), .. a.Events.Select(e => e.Name), .. a.Baggage.Select(b => $"{b.Key}={b.Value}")])),
        };
        ActivitySource.AddActivityListener(activities);
        using var meters = new MeterListener
        {
            InstrumentPublished = (instrument, listener) => listener.EnableMeasurementEvents(instrument),
        };
        meters.SetMeasurementEventCallback<long>((i, v, tags, _) => measurements.Enqueue(Describe(i, v, tags)));
        meters.SetMeasurementEventCallback<double>((i, v, tags, _) => measurements.Enqueue(Describe(i, v, tags)));
        meters.SetMeasurementEventCallback<int>((i, v, tags, _) => measurements.Enqueue(Describe(i, v, tags)));
        meters.Start();

        await using var server = await FakeMcpServer.StartAsync();
        server.CallResultText = ResultMarker;
        await using var harness = new CallHarness(Registries.Server(server.Endpoint));

        var ok = await harness.CallAsync(harness.Request($$"""{"fee_type":"{{ArgumentMarker}}"}"""));
        var invalid = await harness.CallAsync(harness.Request($$"""{"fee_type":7,"{{ArgumentMarker}}":1}"""));
        server.Mode = FakeMcpMode.IsError;
        var error = await harness.CallAsync(harness.Request($$"""{"fee_type":"{{ArgumentMarker}}"}"""));

        // A server that echoes the arguments in a JSON-RPC error: the SDK logs error.message, which must stay out of the log.
        server.Mode = FakeMcpMode.RpcError;
        server.CallResultText = $"Felaktigt värde {ArgumentMarker} och {ResultMarker}";
        var rpcError = await harness.CallAsync(harness.Request($$"""{"fee_type":"{{ArgumentMarker}}"}"""));
        var rows = await harness.AuditedAsync();
        meters.RecordObservableInstruments();

        // The markers did go through: the model saw the result, and the server got the argument.
        ok.Outcome.ShouldBe(ToolCallOutcomes.Ok);
        ok.ModelText.ShouldContain(ResultMarker);
        invalid.Outcome.ShouldBe(ToolCallOutcomes.InvalidArguments);
        error.Outcome.ShouldBe(ToolCallOutcomes.ToolError);
        rpcError.Outcome.ShouldBe(ToolCallOutcomes.ProtocolError);
        rpcError.ModelText.ShouldNotContain(ArgumentMarker);
        rows.Count.ShouldBe(4);
        spans.ShouldContain(s => s.Contains("rag.tools.call", StringComparison.Ordinal));
        measurements.ShouldContain(m => m.StartsWith("rag.tools.calls", StringComparison.Ordinal));

        var logs = harness.Hub.Logs.GetSnapshot()
            .Select(r => string.Join('|', [r.Category ?? "", r.Message, r.Exception?.ToString() ?? "",
                .. r.StructuredState?.Select(p => $"{p.Key}={p.Value}") ?? []]))
            .ToList();
        logs.ShouldNotBeEmpty();
        var audit = rows.Select(r => JsonSerializer.Serialize(r)).ToList();
        foreach (var marker in new[] { ArgumentMarker, ResultMarker })
        {
            logs.ShouldNotContain(l => l.Contains(marker, StringComparison.Ordinal), $"log: {logs.FirstOrDefault(l => l.Contains(marker, StringComparison.Ordinal))}");
            spans.ShouldNotContain(s => s.Contains(marker, StringComparison.Ordinal));
            measurements.ShouldNotContain(m => m.Contains(marker, StringComparison.Ordinal));
            audit.ShouldNotContain(a => a.Contains(marker, StringComparison.Ordinal));
        }
    }

    private static string Describe<T>(Instrument instrument, T value, ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var parts = new List<string> { instrument.Name, value?.ToString() ?? "" };
        foreach (var tag in tags)
        {
            parts.Add($"{tag.Key}={tag.Value}");
        }

        return string.Join('|', parts);
    }
}
