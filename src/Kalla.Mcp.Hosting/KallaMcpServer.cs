using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using ModelContextProtocol.AspNetCore;
using ModelContextProtocol.Server;

namespace Kalla.Mcp.Hosting;

/// <summary>
/// A hosted MCP server as tools design §8.1 has it: stateless Streamable HTTP on <c>/mcp</c>, the JWT check of the
/// *Auth* row (<see cref="ToolsInvokeHandler"/>), every <c>tools/call</c> through <see cref="ToolCallGuard"/> and every
/// input schema closed by <see cref="InputSchemas"/>. The process's defaults (health, version, telemetry, the body limit)
/// come first, from <see cref="ServerDefaults.AddServerDefaults"/> or, in Källa itself, from <c>Kalla.ServiceDefaults</c>.
/// </summary>
public static class KallaMcpServer
{
    /// <summary>The request body limit of a hosted server: a <c>tools/call</c> carries a few hundred bytes, the hub caps them at 8 KiB.</summary>
    public const long MaxRequestBodySize = 64 * 1024;

    /// <summary>
    /// The MCP server named <paramref name="name"/> (<c>kalla-mcp-&lt;name&gt;</c>), its <c>Mcp:*</c> options and its
    /// authorisation policy. <c>serverInfo.version</c> is the build's SemVer without the commit suffix (§8.4). Add the
    /// tools to the builder it returns (<c>.WithTools&lt;T&gt;()</c>) and map the endpoint with <see cref="MapKallaMcp"/>.
    /// </summary>
    public static IMcpServerBuilder AddKallaMcpServer(this WebApplicationBuilder builder, string name, string title)
    {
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

        // The tools are in the collection once the SDK's own setup has run; a post-configure step comes after it.
        builder.Services.AddOptions<McpServerOptions>().PostConfigure(o =>
        {
            foreach (var tool in o.ToolCollection ?? [])
            {
                tool.ProtocolTool.InputSchema = InputSchemas.Close(tool.ProtocolTool.InputSchema);
            }
        });

        var guard = new ToolCallGuard();
        return builder.Services.AddMcpServer(o => o.ServerInfo = new()
            {
                Name = name,
                Title = title,
                Version = ServerDefaults.InformationalVersion.Split('+')[0],
            })
            .WithHttpTransport(o => o.SessionMode = HttpServerSessionMode.Stateless)
            .WithRequestFilters(f => f.AddCallToolFilter(guard.Filter));
    }

    /// <summary>Authentication, authorisation and <c>/mcp</c> behind the <c>Tools.Invoke</c> policy.</summary>
    public static WebApplication MapKallaMcp(this WebApplication app)
    {
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapMcp("/mcp").RequireAuthorization(ToolsInvokeRequirement.PolicyName);
        return app;
    }
}
