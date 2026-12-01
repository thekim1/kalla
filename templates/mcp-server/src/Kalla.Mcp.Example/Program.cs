using Kalla.Mcp.Example.Tools;
using Kalla.Mcp.Hosting;

// kalla-mcp-example (tools design §8.1): a hosted MCP server reached only by Källa's in-process tool hub. Kalla.Mcp.Hosting
// (a copy of Källa's, see KALLA_VERSION) gives the service defaults and /mcp: stateless Streamable HTTP, an app-only JWT
// with Tools.Invoke for this server only, the tools/call guard and closed input schemas.
if (await ServerDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddServerDefaults(KallaMcpServer.MaxRequestBodySize);
builder.AddKallaMcpServer("kalla-mcp-example", "Exempelverktyg")
    .WithTools<ExampleTools>();

var app = builder.Build();
app.UseServerDefaults();
app.MapServerEndpoints();
app.MapKallaMcp();
await app.RunAsync();

/// <summary>The entry point, public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
