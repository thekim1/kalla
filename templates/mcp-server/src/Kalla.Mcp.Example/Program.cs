using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using Kalla.Mcp.Example;
using Kalla.Mcp.Example.Tools;

// kalla-mcp-example (tools design §8.1): a hosted MCP server reached only by Källa's in-process tool hub. Stateless
// Streamable HTTP on /mcp, an app-only JWT with Tools.Invoke for this server only, read-only tools.
if (await ServerDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
// A tools/call carries a few hundred bytes of arguments; the hub caps them at 8 KiB.
builder.AddServerDefaults(maxRequestBodySize: 64 * 1024);

builder.Services.AddOptions<McpAuthOptions>().BindConfiguration(McpAuthOptions.SectionName)
    .PostConfigure(o => o.AllowHttpAuthority = builder.Environment.IsDevelopment())
    .ValidateDataAnnotations().ValidateOnStart();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
builder.Services.AddSingleton<IConfigureOptions<JwtBearerOptions>, McpJwtBearerSetup>();
builder.Services.AddSingleton<IAuthorizationHandler, ToolsInvokeHandler>();
builder.Services.AddAuthorizationBuilder().AddPolicy(ToolsInvokeRequirement.PolicyName, p => p
    .AddAuthenticationSchemes(JwtBearerDefaults.AuthenticationScheme)
    .RequireAuthenticatedUser()
    .AddRequirements(new ToolsInvokeRequirement()));

var guard = new ToolCallGuard();
builder.Services.AddMcpServer(o => o.ServerInfo = new()
    {
        Name = "kalla-mcp-example",
        Title = "Exempelverktyg",
        // serverInfo.version is the release's SemVer (tools design §8.4), without the commit suffix.
        Version = ServerDefaults.InformationalVersion.Split('+')[0],
    })
    .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
    .WithRequestFilters(f => f.AddCallToolFilter(guard.Filter))
    .WithTools<ExampleTools>();

var app = builder.Build();
app.UseServerDefaults();
app.UseAuthentication();
app.UseAuthorization();
app.MapServerEndpoints();
app.MapMcp("/mcp").RequireAuthorization(ToolsInvokeRequirement.PolicyName);
await app.RunAsync();

/// <summary>The entry point, public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
