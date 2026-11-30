using System.Reflection;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using Kalla.Mcp.Kommun;
using Kalla.Mcp.Kommun.Tariffs;
using Kalla.Mcp.Kommun.Tools;

// kalla-mcp-kommun (tools design §8.1, §8.5): the hosted MCP server with the mock fee calculator, reached only by the
// platform's in-process tool hub. Stateless Streamable HTTP on /mcp, app-only JWT with Tools.Invoke for this server
// only, tariffs as data validated at start.
if (await WebDefaults.ExitIfHealthProbeAsync(args))
{
    return;
}

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
// A tools/call carries a few hundred bytes of arguments; the hub caps them at Tools:MaxArgumentBytes (8 KiB).
builder.AddKallaWebDefaults(maxRequestBodySize: 64 * 1024);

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

// Tariffs:Directory (default Data/tariffs beside the binary). Loaded and checked when the host starts: an invalid file
// stops the server (§8.5).
builder.Services.AddOptions<TariffOptions>().BindConfiguration(TariffOptions.SectionName);
builder.Services.AddSingleton(sp => TariffCatalog.Load(sp.GetRequiredService<IOptions<TariffOptions>>().Value.ResolvedDirectory));
builder.Services.AddHostedService<TariffCatalogStartup>();

var guard = new ToolCallGuard();
builder.Services.AddMcpServer(o => o.ServerInfo = new()
    {
        Name = "kalla-mcp-kommun",
        Title = "Umeå kommuns verktyg",
        // serverInfo.version is the release's SemVer (tools design §8.4), without the commit suffix.
        Version = (typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0").Split('+')[0],
    })
    .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
    .WithRequestFilters(f => f.AddCallToolFilter(guard.Filter))
    .WithTools<FeeTools>();

var app = builder.Build();
app.UseKallaWebDefaults();
app.UseKallaSecurityHeaders(o => o.NoStorePrefixes.Add("/mcp"));
app.UseAuthentication();
app.UseAuthorization();
app.MapDefaultEndpoints();
app.MapMcp("/mcp").RequireAuthorization(ToolsInvokeRequirement.PolicyName);
await app.RunAsync();

/// <summary>The entry point, public for <c>WebApplicationFactory</c>.</summary>
public partial class Program;
