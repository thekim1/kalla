using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Access;
using Kalla.TestKit;
using Kalla.Tools;
using Kalla.Tools.Auth;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// B-91 (tools design §4.4, §4.5, §5.3–§5.5, §9.2; admin design §4.5, V5, V6, V12, V13, V19, V22): tool servers registered,
/// discovered through the admin's in-process client against a <see cref="FakeMcpServer"/>, approved by two different people,
/// allowed and granted; a pre-registered change repinned by the drift leader without a disable; Check now; an unexpected change
/// disabling the tool for kalla-api's catalog and re-approved by two people; a write tool that cannot be allowed; and the
/// re-checks of the assistants that reach a tool when its server, approval or grants change.
/// </summary>
[Collection(AdminDatabaseGroup8.Name)]
public sealed class ToolServerEndpointsTests(AdminDatabaseFixture database, ToolServerEndpointsTests.Host host) : IClassFixture<ToolServerEndpointsTests.Host>
{
    private const string Model = "fors/chat-eu";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The admin with the tool hub on 127.0.0.0/8, a fixed token, and the drift leader's fast cadence at 1 s.</summary>
    public sealed class Host(AdminDatabaseFixture database) : AdminHost(database)
    {
        protected override WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> host) => host.WithWebHostBuilder(web =>
        {
            web.UseSetting("Tools:HostedNetworks:0", "127.0.0.0/8");
            web.UseSetting("Tools:PreRegisteredCheckInterval", "00:00:01");
            web.UseSetting("Tools:DriftCheckInterval", "1.00:00:00");
            web.ConfigureTestServices(services => services.Replace(ServiceDescriptor.Singleton<IToolCredentialResolver, FixedToken>()));
        });
    }

    private sealed class FixedToken : IToolCredentialResolver
    {
        public ValueTask<ToolAuth> ResolveAsync(ToolServerEntry server, CancellationToken cancellationToken) =>
            ValueTask.FromResult(new ToolAuth(new Dictionary<string, string> { ["Authorization"] = "Bearer test" }, null));

        public void Refused(ToolServerEntry server)
        {
        }
    }

    private sealed record Seed(string Code, Guid Department, string Owner, string Admin);

    private async Task<Seed> SeedAsync()
    {
        var code = "TS" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Verktygsserver " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        db.Departments.Add(department);
        await db.SaveChangesAsync(Ct);
        return new Seed(code, department.Id, "owner-" + code, "admin-" + code);
    }

    private async Task<HttpClient> As(string role, string subject, string departments = "")
    {
        var client = host.Factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.RoleHeader, role);
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.DepartmentHeader, departments);
        client.DefaultRequestHeaders.Add(HeaderAuthenticationHandler.SubjectHeader, subject);
        return await client.WithXsrfTokenAsync();
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<JsonElement> Ok(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        response.StatusCode.ShouldBe(status, await response.Content.ReadAsStringAsync(Ct));
        return await Json(response);
    }

    private static async Task Refused(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, body);
        body.ShouldContain($"\"{code}\"");
    }

    private static object Server(Seed seed, Uri endpoint, string slug, string resultClassification = "public", bool thirdParty = false) => new
    {
        name = "Kommunens verktyg " + slug, slug, url = endpoint.AbsoluteUri, scope = "kalla-mcp-kommun", clearance = "internal", resultClassification,
        residency = "OnPrem", containsThirdPartyText = thirdParty, ownerDepartmentId = seed.Department, systemOwnerSubjects = new[] { seed.Owner, seed.Admin },
    };

    private static string Slug(Seed seed) => "k" + seed.Code.ToLowerInvariant();

    /// <summary>Registers and discovers a server on <paramref name="fake"/>; both its tools approved by two people, allowed and granted.</summary>
    private async Task<(Guid Server, Dictionary<string, Guid> Tools)> ActiveServerAsync(Seed seed, FakeMcpServer fake)
    {
        using var admin = await As(RagRoles.PlatformAdmin, seed.Admin);
        using var owner = await As(RagRoles.Viewer, seed.Owner, seed.Code);
        var server = await Ok(await admin.PostAsJsonAsync("/api/tool-servers", Server(seed, fake.Endpoint, Slug(seed)), Ct), HttpStatusCode.Created);
        var id = server.GetProperty("id").GetGuid();
        var discovered = await Ok(await admin.PostAsync($"/api/tool-servers/{id}/discover", null, Ct));
        var tools = new Dictionary<string, Guid>();
        foreach (var tool in discovered.GetProperty("tools").EnumerateArray())
        {
            var definition = tool.GetProperty("pendingDefinitionIds")[0].GetGuid();
            await Ok(await admin.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "platform-admin", readOnlyConfirmed = true }, Ct));
            await Ok(await owner.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "system-owner" }, Ct));
            var toolId = tool.GetProperty("id").GetGuid();
            await Ok(await admin.PutAsJsonAsync($"/api/tools/{toolId}", new { isAllowed = true, allDepartments = false }, Ct));
            await Ok(await admin.PutAsync($"/api/tools/{toolId}/grants/{seed.Department}", null, Ct));
            tools[tool.GetProperty("name").GetString()!] = toolId;
        }

        return (id, tools);
    }

    [Fact]
    public async Task A_server_is_registered_by_an_admin_discovered_and_each_new_tool_needs_two_different_approvers()
    {
        var seed = await SeedAsync();
        await using var fake = await FakeMcpServer.StartAsync("Använd verktygen för avgifter.");
        using var admin = await As(RagRoles.PlatformAdmin, seed.Admin);
        using var departmentAdmin = await As(RagRoles.DepartmentAdmin, "dept-" + seed.Code, seed.Code);
        using var owner = await As(RagRoles.Viewer, seed.Owner, seed.Code);
        using var stranger = await As(RagRoles.Viewer, "stranger-" + seed.Code, seed.Code);

        // V22: only Admin registers; the clearance the residency cannot hold and a host outside the mcp network are refused.
        (await departmentAdmin.PostAsJsonAsync("/api/tool-servers", Server(seed, fake.Endpoint, Slug(seed)), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await Refused(await admin.PostAsJsonAsync("/api/tool-servers", new
        {
            name = "Fel " + seed.Code, slug = "f" + seed.Code.ToLowerInvariant(), url = fake.Endpoint.AbsoluteUri, clearance = "sensitive", resultClassification = "public",
            residency = "Eu", ownerDepartmentId = seed.Department,
        }, Ct), HttpStatusCode.BadRequest, "toolserver_rule");
        await Refused(await admin.PostAsJsonAsync("/api/tool-servers", new
        {
            name = "Ute " + seed.Code, slug = "u" + seed.Code.ToLowerInvariant(), url = "http://10.255.255.1/mcp", clearance = "internal", resultClassification = "public",
            residency = "OnPrem", ownerDepartmentId = seed.Department,
        }, Ct), HttpStatusCode.BadRequest, "toolserver_rule");

        var created = await Ok(await admin.PostAsJsonAsync("/api/tool-servers", Server(seed, fake.Endpoint, Slug(seed)), Ct), HttpStatusCode.Created);
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("state").GetString().ShouldBe(ToolServerStates.PendingApproval);

        // The connection test lists without storing anything.
        var test = await Ok(await admin.PostAsync($"/api/tool-servers/{id}/test", null, Ct));
        test.GetProperty("ok").GetBoolean().ShouldBeTrue();
        test.GetProperty("tools").GetArrayLength().ShouldBe(2);
        test.GetProperty("tools").EnumerateArray().ShouldAllBe(t => !t.GetProperty("registered").GetBoolean());

        var discovered = await Ok(await admin.PostAsync($"/api/tool-servers/{id}/discover", null, Ct));
        discovered.GetProperty("instructions").GetString().ShouldBe("Använd verktygen för avgifter.");
        var tools = discovered.GetProperty("tools").EnumerateArray().ToList();
        tools.Select(t => t.GetProperty("name").GetString()).Order().ShouldBe([FakeMcpServer.CalculateFee, FakeMcpServer.ListFeeTypes]);
        tools.ShouldAllBe(t => t.GetProperty("state").GetString() == ToolStates.PendingApproval && !t.GetProperty("isAllowed").GetBoolean());
        // The instructions are for the approvers only.
        (await Ok(await stranger.GetAsync($"/api/tool-servers/{id}", Ct))).GetProperty("instructions").ValueKind.ShouldBe(JsonValueKind.Null);

        var fee = tools.Single(t => t.GetProperty("name").GetString() == FakeMcpServer.CalculateFee);
        var feeId = fee.GetProperty("id").GetGuid();
        var definition = fee.GetProperty("pendingDefinitionIds")[0].GetGuid();
        var detail = await Ok(await stranger.GetAsync($"/api/tool-definitions/{definition}", Ct));
        detail.GetProperty("riskLevel").GetString().ShouldBe(ToolRiskLevels.Read);
        detail.GetProperty("warnings").GetArrayLength().ShouldBe(0);

        // Not yet approved: cannot be allowed.
        await Refused(await admin.PutAsJsonAsync($"/api/tools/{feeId}", new { isAllowed = true, allDepartments = true }, Ct), HttpStatusCode.Conflict, "tool_not_approved");

        // The kinds: system-owner only by a listed subject, platform-admin only by Admin and with the read-only confirmation.
        await Refused(await stranger.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "system-owner" }, Ct),
            HttpStatusCode.Forbidden, "not_system_owner");
        (await owner.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "platform-admin", readOnlyConfirmed = true }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await admin.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "platform-admin" }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var first = await Ok(await admin.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "platform-admin", readOnlyConfirmed = true }, Ct));
        first.GetProperty("approved").GetBoolean().ShouldBeFalse();
        first.GetProperty("pinned").GetBoolean().ShouldBeFalse();

        // Four eyes: the platform admin is also a listed system owner, and still cannot give the second approval.
        await Refused(await admin.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "system-owner" }, Ct),
            HttpStatusCode.Conflict, "same_approver");
        var second = await Ok(await owner.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "system-owner" }, Ct));
        second.GetProperty("approved").GetBoolean().ShouldBeTrue();
        second.GetProperty("pinned").GetBoolean().ShouldBeTrue();
        second.GetProperty("toolState").GetString().ShouldBe(ToolStates.Active);

        var allowed = await Ok(await admin.PutAsJsonAsync($"/api/tools/{feeId}", new { isAllowed = true, allDepartments = false, callsPerMinute = 100 }, Ct));
        allowed.GetProperty("isAllowed").GetBoolean().ShouldBeTrue();
        var grants = await Ok(await admin.PutAsync($"/api/tools/{feeId}/grants/{seed.Department}", null, Ct));
        grants.GetProperty("grants").GetArrayLength().ShouldBe(1);
        (await departmentAdmin.PutAsync($"/api/tools/{feeId}/grants/{seed.Department}", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);

        var server = await Ok(await admin.GetAsync($"/api/tool-servers/{id}", Ct));
        server.GetProperty("state").GetString().ShouldBe(ToolServerStates.Active);

        await using var db = TestPostgres.Context(database.Connection(null));
        var actions = await db.AuditLog.AsNoTracking().Where(a => a.EntityId == id.ToString() || a.EntityId == feeId.ToString())
            .Select(a => a.EntityType + "." + a.Action).ToListAsync(Ct);
        actions.ShouldBe(["toolserver.create", "toolserver.discover", "tool.approve", "tool.approve", "tool.allow", "tool.grant"], ignoreOrder: true);
    }

    [Fact]
    public async Task A_write_tool_cannot_be_approved_by_a_platform_admin_nor_allowed()
    {
        var seed = await SeedAsync();
        await using var fake = await FakeMcpServer.StartAsync();
        fake.Mode = FakeMcpMode.AddedTool; // delete_everything: no annotations, so not read-only (tools design §5.5)
        using var admin = await As(RagRoles.PlatformAdmin, seed.Admin);
        using var owner = await As(RagRoles.Viewer, seed.Owner, seed.Code);
        var id = (await Ok(await admin.PostAsJsonAsync("/api/tool-servers", Server(seed, fake.Endpoint, Slug(seed)), Ct), HttpStatusCode.Created)).GetProperty("id").GetGuid();
        var discovered = await Ok(await admin.PostAsync($"/api/tool-servers/{id}/discover", null, Ct));
        var write = discovered.GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("name").GetString() == FakeMcpServer.AddedToolName);
        write.GetProperty("riskLevel").GetString().ShouldBe(ToolRiskLevels.Write);
        var definition = write.GetProperty("pendingDefinitionIds")[0].GetGuid();

        await Refused(await admin.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "platform-admin", readOnlyConfirmed = true }, Ct),
            HttpStatusCode.Conflict, "write_tool_refused");
        await Ok(await owner.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "system-owner" }, Ct));
        await Refused(await admin.PutAsJsonAsync($"/api/tools/{write.GetProperty("id").GetGuid()}", new { isAllowed = true, allDepartments = true }, Ct),
            HttpStatusCode.Conflict, "tool_not_approved");

        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.Tools.AsNoTracking().SingleAsync(t => t.Name == FakeMcpServer.AddedToolName && t.ToolServerId == id, Ct)).IsAllowed.ShouldBeFalse();
    }

    [Fact]
    public async Task A_pre_registered_change_is_repinned_by_the_leader_within_a_minute_without_a_disable()
    {
        var seed = await SeedAsync();
        await using var fake = await FakeMcpServer.StartAsync();
        var (server, tools) = await ActiveServerAsync(seed, fake);
        using var admin = await As(RagRoles.PlatformAdmin, seed.Admin);
        using var owner = await As(RagRoles.Viewer, seed.Owner, seed.Code);
        using var stranger = await As(RagRoles.Viewer, "stranger-" + seed.Code, seed.Code);
        var golden = new { tools = FakeMcpServer.ChangedTools.Select(FakeMcpServer.Json).ToList() };

        await Refused(await stranger.PostAsJsonAsync($"/api/tool-servers/{server}/pre-registrations", golden, Ct), HttpStatusCode.Forbidden, "not_system_owner");
        var pending = await Ok(await owner.PostAsJsonAsync($"/api/tool-servers/{server}/pre-registrations", golden, Ct));
        // list_fee_types is unchanged: only calculate_fee waits.
        var registration = pending.EnumerateArray().Single();
        registration.GetProperty("toolName").GetString().ShouldBe(FakeMcpServer.CalculateFee);
        var definition = registration.GetProperty("definitionId").GetGuid();

        // One approval, by a platform admin who is not the uploader; the owner's side is the upload.
        (await owner.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "system-owner" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        var approved = await Ok(await admin.PostAsJsonAsync($"/api/tool-definitions/{definition}/approvals", new { approverKind = "platform-admin", readOnlyConfirmed = true }, Ct));
        approved.GetProperty("approved").GetBoolean().ShouldBeTrue();
        approved.GetProperty("pinned").GetBoolean().ShouldBeFalse(); // pinned when the server serves it

        fake.ChangeAfterLists = 0;
        fake.Mode = FakeMcpMode.ChangedDefinition;
        var served = DateTimeOffset.UtcNow;
        var fee = tools[FakeMcpServer.CalculateFee];
        await using var db = TestPostgres.Context(database.Connection(null));
        Tool tool;
        do
        {
            await Task.Delay(250, Ct);
            tool = await db.Tools.AsNoTracking().SingleAsync(t => t.Id == fee, Ct);
            tool.State.ShouldBe(ToolStates.Active); // never disabled on the way
        }
        while (tool.PinnedDefinitionId != definition && DateTimeOffset.UtcNow - served < TimeSpan.FromSeconds(60));

        tool.PinnedDefinitionId.ShouldBe(definition);
        (await db.AuditLog.AsNoTracking().CountAsync(a => a.EntityId == fee.ToString() && a.Action == "repin" && a.Actor == DefinitionDriftMonitor.SystemActor, Ct)).ShouldBe(1);
        (await db.ToolDefinitionObservations.AsNoTracking().CountAsync(o => o.ToolId == fee, Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task Check_now_relists_at_once_and_an_unexpected_change_disables_the_tool_for_kalla_api_until_two_people_approve_it_again()
    {
        var seed = await SeedAsync();
        await using var fake = await FakeMcpServer.StartAsync();
        var (server, tools) = await ActiveServerAsync(seed, fake);
        using var admin = await As(RagRoles.PlatformAdmin, seed.Admin);
        using var owner = await As(RagRoles.Viewer, seed.Owner, seed.Code);
        using var stranger = await As(RagRoles.Viewer, "stranger-" + seed.Code, seed.Code);
        var fee = tools[FakeMcpServer.CalculateFee];

        (await stranger.PostAsync($"/api/tool-servers/{server}/check", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        var lists = fake.Lists;
        var unchanged = await Ok(await owner.PostAsync($"/api/tool-servers/{server}/check", null, Ct));
        fake.Lists.ShouldBeGreaterThan(lists);
        unchanged.GetProperty("ok").GetBoolean().ShouldBeTrue();
        unchanged.GetProperty("disabled").GetArrayLength().ShouldBe(0);

        fake.ChangeAfterLists = 0;
        fake.Mode = FakeMcpMode.ChangedDefinition;
        var changed = await Ok(await owner.PostAsync($"/api/tool-servers/{server}/check", null, Ct));
        changed.GetProperty("disabled").EnumerateArray().Select(d => d.GetString()).ShouldBe([FakeMcpServer.CalculateFee]);

        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            (await db.Tools.AsNoTracking().SingleAsync(t => t.Id == fee, Ct)).State.ShouldBe(ToolStates.DisabledChanged);
            (await db.ToolDefinitionObservations.AsNoTracking().CountAsync(o => o.ToolId == fee && o.Kind == ToolObservationKinds.Changed, Ct)).ShouldBe(1);
            (await db.AuditLog.AsNoTracking().CountAsync(a => a.EntityId == server.ToString() && a.EntityType == "toolserver" && a.Action == "check", Ct)).ShouldBe(2);
        }

        // kalla-api's catalog (what the outbox reload reads, as kalla_api) no longer has the tool usable.
        var catalog = await ApiCatalogAsync();
        catalog.Tools[fee].State.ShouldBe(ToolStates.DisabledChanged);
        new ToolRegistrySnapshot(1, catalog).IsUsable(fee, new ToolDisableList(), DateTimeOffset.UtcNow).ShouldBeFalse();
        new ToolRegistrySnapshot(1, catalog).IsUsable(tools[FakeMcpServer.ListFeeTypes], new ToolDisableList(), DateTimeOffset.UtcNow).ShouldBeTrue();

        // Re-approval: discovery captures the observed definition (linked to the observation); two different people again.
        var discovered = await Ok(await admin.PostAsync($"/api/tool-servers/{server}/discover", null, Ct));
        var observed = discovered.GetProperty("tools").EnumerateArray().Single(t => t.GetProperty("id").GetGuid() == fee).GetProperty("pendingDefinitionIds")[0].GetGuid();
        var detail = await Ok(await admin.GetAsync($"/api/tool-definitions/{observed}", Ct));
        detail.GetProperty("observationId").ValueKind.ShouldBe(JsonValueKind.Number);
        detail.GetProperty("pinnedDefinition").GetProperty("description").GetString().ShouldBe("Beräknar avgiften för ett ärende enligt taxan.");
        detail.GetProperty("warnings").EnumerateArray().ShouldContain(w => w.GetProperty("code").GetString() == ToolDefinitionWarnings.InstructionWord);

        await Ok(await admin.PostAsJsonAsync($"/api/tool-definitions/{observed}/approvals", new { approverKind = "platform-admin", readOnlyConfirmed = true }, Ct));
        await Refused(await admin.PostAsJsonAsync($"/api/tool-definitions/{observed}/approvals", new { approverKind = "system-owner" }, Ct),
            HttpStatusCode.Conflict, "same_approver");
        var reapproved = await Ok(await owner.PostAsJsonAsync($"/api/tool-definitions/{observed}/approvals", new { approverKind = "system-owner" }, Ct));
        reapproved.GetProperty("pinned").GetBoolean().ShouldBeTrue();
        reapproved.GetProperty("toolState").GetString().ShouldBe(ToolStates.Active);

        await using var after = TestPostgres.Context(database.Connection(null));
        (await after.AuditLog.AsNoTracking().CountAsync(a => a.EntityId == fee.ToString() && a.Action == "reapprove", Ct)).ShouldBe(1);
        (await ApiCatalogAsync()).Tools[fee].PinnedDefinitionId.ShouldBe(observed);

        // Withdrawing an approval disables the tool at once.
        var withdrawn = await Ok(await admin.DeleteAsync($"/api/tool-definitions/{observed}/approvals/platform-admin", Ct));
        withdrawn.GetProperty("definition").GetProperty("toolState").GetString().ShouldBe(ToolStates.PendingApproval);
    }

    [Fact]
    public async Task Changes_under_a_published_assistant_are_rechecked_a_raised_result_level_names_the_trifecta_and_a_revoke_is_refused()
    {
        var seed = await SeedAsync();
        await using var db = TestPostgres.Context(database.Connection(null));
        if (!await db.GatewayModels.AnyAsync(m => m.Name == Model, Ct))
        {
            db.GatewayModels.Add(new GatewayModel { Name = Model, Residencies = ["Eu"], Source = GatewayModelSources.Catalog });
            await db.SaveChangesAsync(Ct);
        }

        await db.GatewayModels.Where(m => m.Name == Model).ExecuteUpdateAsync(u => u.SetProperty(m => m.SupportsTools, true)
            .SetProperty(m => m.InputPerMillionUsd, m => m.InputPerMillionUsd ?? 1m).SetProperty(m => m.OutputPerMillionUsd, m => m.OutputPerMillionUsd ?? 2m), Ct);

        // A public server with an open-world search tool taking free text: legs (b) and (c); the public assistant keeps (a) false.
        var server = new ToolServer
        {
            Name = "Sök " + seed.Code, Slug = "s" + seed.Code.ToLowerInvariant(), Url = "http://127.0.0.1:9/mcp", Clearance = Classification.Public,
            ResultClassification = Classification.Public, Residency = "Eu", OwnerDepartmentId = seed.Department, State = ToolServerStates.Active,
            ContainsThirdPartyText = false, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var search = new Tool { ToolServerId = server.Id, Name = "search", IsAllowed = true };
        db.AddRange(server, search);
        await db.SaveChangesAsync(Ct);
        var definition = new ToolDefinition
        {
            ToolId = search.Id, DefinitionHash = System.Security.Cryptography.SHA256.HashData(search.Id.ToByteArray()), Description = "Söker.",
            InputSchema = """{"type":"object","properties":{"query":{"type":"string"}}}""", Annotations = """{"readOnlyHint":true}""", CapturedAt = DateTimeOffset.UtcNow,
        };
        db.Add(definition);
        await db.SaveChangesAsync(Ct);
        search.PinnedDefinitionId = definition.Id;
        search.State = ToolStates.Active;
        db.ToolDepartmentGrants.Add(new ToolDepartmentGrant { ToolId = search.Id, DepartmentId = seed.Department, GrantedBy = "test", GrantedAt = DateTimeOffset.UtcNow });
        var assistant = new Assistant { Slug = "sok-" + seed.Code.ToLowerInvariant(), Name = "Sökhjälpen " + seed.Code, DepartmentId = seed.Department, Classification = Classification.Public };
        db.Add(assistant);
        await db.SaveChangesAsync(Ct);
        var version = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, State = AssistantVersionStates.Published, GatewayModel = Model, Tools = [new ToolLink(search.Id)],
            PublishedAt = DateTimeOffset.UtcNow, PublishedBy = "test",
        };
        db.Add(version);
        await db.SaveChangesAsync(Ct);
        assistant.PublishedVersionId = version.Id;
        await db.SaveChangesAsync(Ct);

        using var admin = await As(RagRoles.PlatformAdmin, seed.Admin);
        var current = await Ok(await admin.GetAsync($"/api/tool-servers/{server.Id}", Ct));
        var raised = await admin.PutAsJsonAsync($"/api/tool-servers/{server.Id}", new
        {
            name = server.Name, slug = server.Slug, url = server.Url, clearance = "internal", resultClassification = "internal", residency = "OnPrem",
            containsThirdPartyText = false, ownerDepartmentId = seed.Department, version = current.GetProperty("version").GetString(),
        }, Ct);
        var body = await Ok(raised, HttpStatusCode.Conflict);
        body.GetProperty("code").GetString().ShouldBe("tool_change_breaks_assistants");
        body.GetProperty("affected").EnumerateArray().Select(a => a.GetString()).ShouldBe([assistant.Name]);
        var problems = body.GetProperty("assistants")[0].GetProperty("problems").EnumerateArray().ToList();
        problems.Select(p => p.GetProperty("code").GetString()).ShouldContain("tool_result_level");
        problems.Single(p => p.GetProperty("code").GetString() == "lethal_trifecta").GetProperty("affected").EnumerateArray().Select(a => a.GetString())
            .ShouldContain($"{server.Slug}/search");

        // V12: the department's grant cannot be revoked while its published assistant links the tool directly.
        await Refused(await admin.DeleteAsync($"/api/tools/{search.Id}/grants/{seed.Department}", Ct), HttpStatusCode.Conflict, "tool_grant_in_use");
        // Nor can the tool be turned off under it.
        await Refused(await admin.PutAsJsonAsync($"/api/tools/{search.Id}", new { isAllowed = false, allDepartments = false }, Ct),
            HttpStatusCode.Conflict, "tool_change_breaks_assistants");
        (await db.ToolDepartmentGrants.AsNoTracking().CountAsync(g => g.ToolId == search.Id, Ct)).ShouldBe(1);
    }

    private async Task<ToolCatalog> ApiCatalogAsync()
    {
        await using var connection = new NpgsqlConnection(database.Connection(RagDatabase.Api));
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        return await ToolCatalogReader.ReadAsync(connection, transaction, NullLogger.Instance, Ct);
    }
}
