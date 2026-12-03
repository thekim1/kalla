using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Access over MCP (admin design §3.2, knowledge design §4.2): <c>PUT /api/collections/{id}/audiences</c> writes the
/// collection's <c>CollectionAudiences</c> rows, and the owning department's detail lists them.
/// </summary>
[Collection(AdminDatabaseGroup5.Name)]
public sealed class CollectionAudienceTests(AdminDatabaseFixture database, AdminHost host) : IClassFixture<AdminHost>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Seed(Guid Owner, string OwnerCode, string OtherCode, Guid Collection, Guid Mcp, string McpName, Guid PublicMcp, string PublicMcpName, Guid Widget);

    /// <summary>
    /// An internal collection of <c>Owner</c>, a department <c>Other</c>, and three clients: an internal <c>mcp-client</c>, a
    /// public <c>mcp-client</c> and an internal <c>integration</c>.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        var n = Random.Shared.Next(100_000, 999_999);
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin));
        var profile = await writer.AddEmbeddingProfileAsync(8, Ct);
        await using var db = TestPostgres.Context(database.Connection(null));
        Department NewDepartment(string prefix) =>
            new() { Id = Guid.CreateVersion7(), Name = $"{prefix} {n}", CostCenterCode = $"{prefix[0]}{n}", SyncedAt = DateTimeOffset.UtcNow };
        var owner = NewDepartment("Kommunikation");
        var other = NewDepartment("Bygg");
        var collection = new Collection
        {
            Slug = $"mcp-{n}", Name = $"MCP {n}", DepartmentId = owner.Id, Classification = Classification.Internal, EmbeddingProfileId = profile,
            PublishedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var mcp = new Client { Name = $"Copilot {n}", Kind = ClientKinds.McpClient, ClassificationCeiling = Classification.Internal, UpdatedAt = DateTimeOffset.UtcNow };
        var publicMcp = new Client { Name = $"Publik MCP {n}", Kind = ClientKinds.McpClient, ClassificationCeiling = Classification.Public, UpdatedAt = DateTimeOffset.UtcNow };
        var widget = new Client { Name = $"Webb {n}", Kind = ClientKinds.Integration, ClassificationCeiling = Classification.Internal, UpdatedAt = DateTimeOffset.UtcNow };
        db.AddRange(owner, other, collection, mcp, publicMcp, widget);
        await db.SaveChangesAsync(Ct);
        return new Seed(owner.Id, owner.CostCenterCode, other.CostCenterCode, collection.Id, mcp.Id, mcp.Name, publicMcp.Id, publicMcp.Name, widget.Id);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<string> VersionAsync(HttpClient owner, Guid collection) =>
        (await owner.GetFromJsonAsync<JsonElement>($"/api/collections/{collection}", Ct)).GetProperty("version").GetString()!;

    private static async Task<HttpResponseMessage> PutAsync(HttpClient caller, Guid collection, object[] audiences, string? version = null) =>
        await caller.PutAsJsonAsync($"/api/collections/{collection}/audiences", new { audiences, version = version ?? await VersionAsync(caller, collection) }, Ct);

    private static async Task InvalidAsync(HttpResponseMessage response)
    {
        using (response)
        {
            response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
            (await Json(response)).GetProperty("errorCodes").GetProperty("audiences")[0].GetProperty("code").GetString().ShouldBe(AdminErrorCodes.InvalidValue.Code);
        }
    }

    [Fact]
    public async Task Clients_and_groups_are_added_and_removed_and_each_save_is_audited()
    {
        var seed = await SeedAsync();
        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);

        using (var added = await PutAsync(owner, seed.Collection,
                   [new { kind = "client", clientId = seed.Mcp }, new { kind = "group", group = " ks-bygg " }, new { kind = "client", clientId = seed.Mcp }]))
        {
            added.StatusCode.ShouldBe(HttpStatusCode.OK, await added.Content.ReadAsStringAsync(Ct));
            var audiences = (await Json(added)).GetProperty("audiences").EnumerateArray().ToList();
            audiences.Count.ShouldBe(2);
            (audiences[0].GetProperty("kind").GetString(), audiences[0].GetProperty("clientId").GetGuid(), audiences[0].GetProperty("clientName").GetString())
                .ShouldBe(("client", seed.Mcp, seed.McpName));
            (audiences[1].GetProperty("kind").GetString(), audiences[1].GetProperty("group").GetString()).ShouldBe(("group", "ks-bygg"));
        }

        var detail = await owner.GetFromJsonAsync<JsonElement>($"/api/collections/{seed.Collection}", Ct);
        detail.GetProperty("audiences").GetArrayLength().ShouldBe(2);

        using (var removed = await PutAsync(owner, seed.Collection, [new { kind = "group", group = "ks-bygg" }]))
        {
            removed.StatusCode.ShouldBe(HttpStatusCode.OK, await removed.Content.ReadAsStringAsync(Ct));
            (await Json(removed)).GetProperty("audiences").EnumerateArray().Select(a => a.GetProperty("kind").GetString()).ShouldBe(["group"]);
        }

        await using var db = TestPostgres.Context(database.Connection(null));
        var rows = await db.CollectionAudiences.AsNoTracking().Where(a => a.CollectionId == seed.Collection).ToListAsync(Ct);
        rows.Select(r => (r.Kind, r.SubjectId, r.GroupValue)).ShouldBe([(CollectionAudienceKinds.Group, (Guid?)null, "ks-bygg")]);

        await using var admin = TestPostgres.Context(database.Connection(RagDatabase.Admin));
        var audit = await admin.AuditLog.AsNoTracking().Where(a => a.EntityType == "collection" && a.EntityId == seed.Collection.ToString() && a.Action == "audience")
            .OrderBy(a => a.Id).ToListAsync(Ct);
        audit.Count.ShouldBe(2);
        audit[0].DepartmentId.ShouldBe(seed.Owner);
        audit[0].Details!.ShouldContain(seed.Mcp.ToString());
        audit[0].Details!.ShouldContain("ks-bygg");
        audit[1].Details!.ShouldContain(seed.Mcp.ToString());
    }

    [Fact]
    public async Task A_save_replaces_a_department_row_written_outside_the_admin_and_the_audit_names_it()
    {
        var seed = await SeedAsync();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            db.CollectionAudiences.Add(new CollectionAudience { CollectionId = seed.Collection, Kind = CollectionAudienceKinds.Department, SubjectId = seed.Owner });
            await db.SaveChangesAsync(Ct);
        }

        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        using (var saved = await PutAsync(owner, seed.Collection, [new { kind = "group", group = "ks-bygg" }]))
        {
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
            (await Json(saved)).GetProperty("audiences").EnumerateArray().Select(a => a.GetProperty("kind").GetString()).ShouldBe(["group"]);
        }

        await using var admin = TestPostgres.Context(database.Connection(RagDatabase.Admin));
        var audit = await admin.AuditLog.AsNoTracking().Where(a => a.EntityType == "collection" && a.EntityId == seed.Collection.ToString() && a.Action == "audience")
            .SingleAsync(Ct);
        audit.Details!.ShouldContain(seed.Owner.ToString());
    }

    [Fact]
    public async Task A_client_that_is_not_an_mcp_client_or_does_not_exist_is_refused()
    {
        var seed = await SeedAsync();
        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "client", clientId = seed.Widget }]));
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "client", clientId = Guid.NewGuid() }]));
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "client" }]));
    }

    [Fact]
    public async Task A_client_whose_ceiling_is_below_the_collections_level_is_refused_with_its_name()
    {
        var seed = await SeedAsync();
        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        using var refused = await PutAsync(owner, seed.Collection, [new { kind = "client", clientId = seed.Mcp }, new { kind = "client", clientId = seed.PublicMcp }]);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        var body = await Json(refused);
        body.GetProperty("code").GetString().ShouldBe(AdminErrorCodes.AudienceAboveCeiling.Code);
        body.GetProperty("params").GetProperty("level").GetString().ShouldBe(Classification.Internal);
        body.GetProperty("affected").EnumerateArray().Select(a => a.GetString()).ShouldBe([seed.PublicMcpName]);
    }

    [Fact]
    public async Task A_group_must_have_1_to_256_characters_a_department_is_refused_and_the_list_has_at_most_50_entries()
    {
        var seed = await SeedAsync();
        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "group", group = "   " }]));
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "group", group = new string('g', 257) }]));
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "group" }]));
        await InvalidAsync(await PutAsync(owner, seed.Collection, [new { kind = "department", clientId = seed.Owner }]));
        await InvalidAsync(await PutAsync(owner, seed.Collection, [.. Enumerable.Range(0, 51).Select(i => (object)new { kind = "group", group = $"g{i}" })]));

        using var fifty = await PutAsync(owner, seed.Collection, [.. Enumerable.Range(0, 50).Select(i => (object)new { kind = "group", group = $"g{i}" })]);
        fifty.StatusCode.ShouldBe(HttpStatusCode.OK, await fifty.Content.ReadAsStringAsync(Ct));
        using var longest = await PutAsync(owner, seed.Collection, [new { kind = "group", group = new string('g', 256) }]);
        longest.StatusCode.ShouldBe(HttpStatusCode.OK, await longest.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task Another_departments_admin_gets_404_and_a_shared_with_department_does_not_see_the_audiences()
    {
        var seed = await SeedAsync();
        using var owner = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        using var other = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OtherCode);
        var version = await VersionAsync(owner, seed.Collection);
        using (var foreign = await PutAsync(other, seed.Collection, [new { kind = "client", clientId = seed.Mcp }], version))
        {
            foreign.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        }

        using (var added = await PutAsync(owner, seed.Collection, [new { kind = "client", clientId = seed.Mcp }]))
        {
            added.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        using (var shared = await owner.PutAsJsonAsync($"/api/collections/{seed.Collection}/sharing",
                   new { sharedWith = CollectionSharingLevels.Municipality, departmentIds = Array.Empty<Guid>(), version = await VersionAsync(owner, seed.Collection) }, Ct))
        {
            shared.StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        var seen = await other.GetFromJsonAsync<JsonElement>($"/api/collections/{seed.Collection}", Ct);
        seen.GetProperty("shared").GetBoolean().ShouldBeTrue();
        seen.TryGetProperty("audiences", out _).ShouldBeFalse();
    }

    [Fact]
    public async Task The_built_in_handbook_is_refused()
    {
        using var platform = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        using var refused = await platform.PutAsJsonAsync($"/api/collections/{HandbookKnowledgeBase.Id}/audiences",
            new { audiences = Array.Empty<object>(), version = "1" }, Ct);
        refused.StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await Json(refused)).GetProperty("code").GetString().ShouldBe(AdminErrorCodes.CollectionBuiltIn.Code);
    }
}
