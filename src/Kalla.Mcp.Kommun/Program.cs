using Kalla.Mcp.Hosting;
using Kalla.Mcp.Kommun.Tariffs;
using Kalla.Mcp.Kommun.Tools;
using Microsoft.Extensions.Options;

// kalla-mcp-kommun (tools design §8.1, §8.5): the hosted MCP server with the mock fee calculator, reached only by the
// platform's in-process tool hub. Kalla.Mcp.Hosting gives /mcp (stateless Streamable HTTP, the app-only JWT with
// Tools.Invoke for this server only, the tools/call guard); Kalla.ServiceDefaults the platform's telemetry, health,
// version and body limit; the tariffs are data validated at start.
if (await WebDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddKallaWebDefaults(maxRequestBodySize: KallaMcpServer.MaxRequestBodySize);

// Tariffs:Directory (default Data/tariffs beside the binary). Loaded and checked when the host starts: an invalid file
// stops the server (§8.5).
builder.Services.AddOptions<TariffOptions>().BindConfiguration(TariffOptions.SectionName);
builder.Services.AddSingleton(sp => TariffCatalog.Load(sp.GetRequiredService<IOptions<TariffOptions>>().Value.ResolvedDirectory));
builder.Services.AddHostedService<TariffCatalogStartup>();

builder.AddKallaMcpServer("kalla-mcp-kommun", "Umeå kommuns verktyg")
    .WithTools<FeeTools>();

var app = builder.Build();
app.UseKallaWebDefaults();
app.UseKallaSecurityHeaders(o => o.NoStorePrefixes.Add("/mcp"));
app.MapDefaultEndpoints();
app.MapKallaMcp();
await app.RunAsync();

/// <summary>The entry point, public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
