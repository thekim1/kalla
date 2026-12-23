using Kalla.Mcp.Evenemang.Events;
using Kalla.Mcp.Evenemang.Tools;
using Kalla.Mcp.Hosting;
using Microsoft.Extensions.Options;

// kalla-mcp-evenemang (tools design §8.1, §8.6): the hosted MCP server over the municipality's holiday calendar, reached
// only by the platform's in-process tool hub. Kalla.Mcp.Hosting gives /mcp (stateless Streamable HTTP, the app-only JWT
// with Tools.Invoke for this server only, the tools/call guard); Kalla.ServiceDefaults the platform's telemetry, health,
// version and body limit. The tool searches a copy in memory, renewed from the calendar's page every hour (EventRefresh):
// no argument reaches a request and no call starts one.
if (await WebDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddKallaWebDefaults(maxRequestBodySize: KallaMcpServer.MaxRequestBodySize);

builder.Services.AddOptions<EventOptions>().BindConfiguration(EventOptions.SectionName)
    .PostConfigure(o => o.IsDevelopment = builder.Environment.IsDevelopment())
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddSingleton(sp => EventClock.From(sp.GetRequiredService<IOptions<EventOptions>>().Value, TimeProvider.System));
builder.Services.AddSingleton(new EventFetchTiming(TimeProvider.System, Random.Shared.NextDouble));
builder.Services.AddSingleton<EventPageClient>();
builder.Services.AddSingleton<IEventSource>(sp => sp.GetRequiredService<IOptions<EventOptions>>().Value.SourceFile is { Length: > 0 }
    ? ActivatorUtilities.CreateInstance<FileEventSource>(sp)
    : ActivatorUtilities.CreateInstance<PageEventSource>(sp));
builder.Services.AddHostedService<EventSourceStartup>();
builder.Services.AddHostedService<EventRefresh>();
builder.Services.AddHealthChecks().AddCheck<EventSourceHealth>("calendar");

builder.AddKallaMcpServer("kalla-mcp-evenemang", "Umeå kommuns lovkalender")
    .WithTools<EventTools>();

var app = builder.Build();
app.UseKallaWebDefaults();
app.UseKallaSecurityHeaders(o => o.NoStorePrefixes.Add("/mcp"));
app.MapDefaultEndpoints();
app.MapKallaMcp();
await app.RunAsync();

/// <summary>The entry point, public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
