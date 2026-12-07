using Kalla.Domain.Admin;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.ToolServers;

/// <summary>
/// The tool server routes (admin design §4.5 "Skills and tool servers"; tools design §4.4, §4.5, §5.3–§5.5, §9.2):
/// <c>/api/tool-servers</c>, <c>/api/tool-definitions</c>, <c>/api/tools</c> and <c>/api/tool-observations</c>. What each does is
/// <see cref="ToolServerService"/>'s.
/// </summary>
public static class ToolServerEndpoints
{
    public static RouteGroupBuilder MapToolServers(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        MapServers(api.MapGroup("/tool-servers").WithTags("Tool servers"));
        MapDefinitions(api.MapGroup("/tool-definitions").WithTags("Tool servers"));
        MapTools(api.MapGroup("/tools").WithTags("Tool servers"));

        api.MapGet("/tool-observations", async ([AsParameters] ObservationQuery query, ToolServerService service, CancellationToken ct) =>
                await service.ListObservationsAsync(query, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithTags("Tool servers").WithName("ListToolObservations")
            .WithSummary("Definitions the tool hub saw differing from the pinned ones, newest first");
        return api;
    }

    private static void MapServers(RouteGroupBuilder servers)
    {
        servers.MapGet("", async ([AsParameters] PageQuery page, ToolServerService service, CancellationToken ct) => await service.ListServersAsync(page, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListToolServers")
            .WithSummary("Registered tool servers with the counts of the tools the caller reads: a server shows when one of its tools is granted to the caller's departments");

        servers.MapGet("/{id:guid}", async (Guid id, ToolServerService service, CancellationToken ct) => await service.GetServerAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetToolServer")
            .WithSummary("One tool server with the tools the caller reads; its URL, owners and instructions only for platform admins and its system owners");

        servers.MapPost("", async (ToolServerRequest request, ToolServerService service, CancellationToken ct) =>
            {
                var created = await service.CreateServerAsync(request, ct);
                return Results.Created($"/api/tool-servers/{created.Id}", created);
            })
            .RequireAuthorization(AdminPolicies.Admin).WithName("CreateToolServer")
            .WithSummary("Register a hosted tool server (V22); its tools come with discover");

        servers.MapPut("/{id:guid}", async (Guid id, ToolServerRequest request, ToolServerService service, CancellationToken ct) => await service.UpdateServerAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("UpdateToolServer")
            .WithSummary("Update a tool server (V22; V5, V6, V13 re-checked for the assistants that reach it)");

        servers.MapPost("/{id:guid}/test", async (Guid id, ToolServerService service, CancellationToken ct) => await service.TestServerAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("TestToolServer")
            .WithSummary("Connection test: connect, list the tools and compare them with the registered ones; nothing is stored");

        servers.MapPost("/{id:guid}/discover", async (Guid id, ToolServerService service, CancellationToken ct) => await service.DiscoverServerAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("DiscoverToolServer")
            .WithSummary("List the server's tools and register what is new: each new tool pending approval with its definition");

        servers.MapPost("/{id:guid}/check", async (Guid id, ToolServerService service, CancellationToken ct) => await service.CheckServerAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("CheckToolServer")
            .WithSummary("Check now: re-list the server at once (a platform admin or a listed system owner); repins and disables as the drift leader");

        servers.MapGet("/{id:guid}/pre-registrations", async (Guid id, ToolServerService service, CancellationToken ct) => await service.ListPreRegistrationsAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListToolPreRegistrations")
            .WithSummary("Pre-registered definitions not pinned yet, with their approval");

        servers.MapPost("/{id:guid}/pre-registrations", async (Guid id, PreRegistrationRequest request, ToolServerService service, CancellationToken ct) =>
                await service.PreRegisterAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("PreRegisterTools")
            .WithSummary("A listed system owner uploads the golden tools/list of a coming release; each changed definition waits for one platform admin approval");
    }

    private static void MapDefinitions(RouteGroupBuilder definitions)
    {
        definitions.MapGet("/{id:guid}", async (Guid id, ToolServerService service, CancellationToken ct) => await service.GetDefinitionAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetToolDefinition")
            .WithSummary("A definition with its approvals, the heuristic warnings and the pinned definition to compare with; "
                + "for a caller who is neither a platform admin nor the server's system owner only the pinned definition of a tool granted to its departments, without the approvals");

        definitions.MapPost("/{id:guid}/approvals", async (Guid id, ToolApprovalRequest request, ToolServerService service, CancellationToken ct) =>
                await service.ApproveDefinitionAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ApproveToolDefinition")
            .WithSummary("Approve a definition: platform-admin (Admin, with the read-only confirmation) or system-owner (a listed oid); two different people");

        definitions.MapDelete("/{id:guid}/approvals/{kind}", async (Guid id, string kind, ToolServerService service, CancellationToken ct) =>
                await service.WithdrawApprovalAsync(id, kind, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("WithdrawToolApproval")
            .WithSummary("Withdraw an approval; a pinned definition's tool is disabled at once, and the answer lists the assistants that lose it");
    }

    private static void MapTools(RouteGroupBuilder tools)
    {
        tools.MapGet("", async ([AsParameters] ToolQuery query, ToolServerService service, CancellationToken ct) => await service.ListToolsAsync(query, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("ListTools")
            .WithSummary("The tools the caller reads (granted to one of its departments; every tool for platform admins and a server's system owners)");

        tools.MapPut("/{id:guid}", async (Guid id, ToolUpdateRequest request, ToolServerService service, CancellationToken ct) => await service.UpdateToolAsync(id, request, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("UpdateTool")
            .WithSummary("Allow a tool (approved and read-only only), all departments, and its rate limits");

        tools.MapGet("/{id:guid}/grants", async (Guid id, ToolServerService service, CancellationToken ct) => await service.GetGrantsAsync(id, ct))
            .RequireAuthorization(AdminPolicies.Read).WithName("GetToolGrants")
            .WithSummary("The departments a tool the caller reads is granted to; who granted it only for platform admins and the server's system owners");

        tools.MapPut("/{id:guid}/grants/{departmentId:guid}", async (Guid id, Guid departmentId, ToolServerService service, CancellationToken ct) =>
                await service.GrantAsync(id, departmentId, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("GrantTool").WithSummary("Grant the tool to a department");

        tools.MapDelete("/{id:guid}/grants/{departmentId:guid}", async (Guid id, Guid departmentId, ToolServerService service, CancellationToken ct) =>
                await service.RevokeAsync(id, departmentId, ct))
            .RequireAuthorization(AdminPolicies.Admin).WithName("RevokeTool")
            .WithSummary("Revoke a department's grant (V12, V19: refused while its assistants or skills link the tool)");
    }
}
