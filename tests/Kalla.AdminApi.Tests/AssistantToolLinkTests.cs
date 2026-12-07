using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Assistants;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// B-105 (tools design §5.1 layer 2, §5.4, §6.1; data-model §2.1; admin design §4.5, V12–V14): an assistant draft's tools
/// linked directly, without a skill: V12's <c>tool_not_granted</c> and <c>too_many_tools</c>, V13's trifecta naming a directly
/// linked tool and V14's model rules, as warnings on save and refusals on publish; a direct link alone makes the assistant use
/// tools; the links come along on the next draft and on restore, and the diff names them.
/// </summary>
[Collection(AdminDatabaseGroup6.Name)]
public sealed class AssistantToolLinkTests(AdminDatabaseFixture database, AssistantEndpointsTests.Host host) : IClassFixture<AssistantEndpointsTests.Host>
{
    private const string Model = "fors/chat-eu";
    private const string PlainModel = "fors/direct-plain";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static IEnumerable<string> Codes(JsonElement warnings) => warnings.EnumerateArray().Select(w => w.GetProperty("code").GetString()!);

    private static JsonElement Warning(JsonElement warnings, AdminErrorCode code) => warnings.EnumerateArray().Single(w => w.GetProperty("code").GetString() == code.Code);

    private sealed record Seed(string Code, Guid Department, Guid Collection, string Server, Guid Calculate, Guid Ungranted, Guid Search);

    /// <summary>
    /// A department with a live internal collection; a tool server (internal clearance, public results, on-prem) with
    /// <c>calculate_fee</c> (closed world, closed arguments) and <c>search</c> (open world, a free-text argument) granted to the
    /// department and <c>list_fee_types</c> granted to nobody; <see cref="Model"/> with tool support and prices, and
    /// <see cref="PlainModel"/> without.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        var code = "T" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Verktyg " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct);
        if (profile is null)
        {
            var created = new EmbeddingProfile
            {
                Name = "tl-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.EmbeddingProfiles.Add(created);
            profile = created.Id;
        }

        // The gateway lists Model with the tools feature; the sync would record that and its price.
        if (!await db.GatewayModels.AnyAsync(m => m.Name == Model, Ct))
        {
            db.GatewayModels.Add(new GatewayModel { Name = Model, Residencies = ["Eu"], Source = GatewayModelSources.Catalog });
        }

        if (!await db.GatewayModels.AnyAsync(m => m.Name == PlainModel, Ct))
        {
            db.GatewayModels.Add(new GatewayModel { Name = PlainModel, Residencies = ["Eu"], Source = GatewayModelSources.Catalog });
        }

        await db.SaveChangesAsync(Ct);
        await db.GatewayModels.Where(m => m.Name == Model).ExecuteUpdateAsync(u => u.SetProperty(m => m.SupportsTools, true)
            .SetProperty(m => m.InputPerMillionUsd, m => m.InputPerMillionUsd ?? 1m).SetProperty(m => m.OutputPerMillionUsd, m => m.OutputPerMillionUsd ?? 2m), Ct);

        var collection = new Collection
        {
            Slug = "tl-" + code.ToLowerInvariant(), Name = "Avgifter " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, PublishedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var server = new ToolServer
        {
            Name = "Kommunen " + code, Slug = "d" + code.ToLowerInvariant(), Url = "https://kalla-mcp-kommun:8080/mcp", Clearance = Classification.Internal,
            ResultClassification = Classification.Public, Residency = "OnPrem", OwnerDepartmentId = department.Id, State = ToolServerStates.Active,
            ContainsThirdPartyText = false, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var calculate = new Tool { ToolServerId = server.Id, Name = "calculate_fee", IsAllowed = true };
        var ungranted = new Tool { ToolServerId = server.Id, Name = "list_fee_types", IsAllowed = true };
        var search = new Tool { ToolServerId = server.Id, Name = "search", IsAllowed = true };
        db.AddRange(department, collection, server, calculate, ungranted, search);
        await db.SaveChangesAsync(Ct);
        foreach (var (tool, schema, annotations) in new[]
                 {
                     (calculate, """{"type":"object","properties":{"fee_type":{"enum":["bygglov","marklov"]}},"additionalProperties":false}""",
                         """{"readOnlyHint":true,"openWorldHint":false}"""),
                     (ungranted, """{"type":"object","properties":{},"additionalProperties":false}""", """{"readOnlyHint":true,"openWorldHint":false}"""),
                     // Open world (the hint absent) with a free-text argument: third-party text and an outbound channel (tools §5.4).
                     (search, """{"type":"object","properties":{"query":{"type":"string"}}}""", """{"readOnlyHint":true}"""),
                 })
        {
            var definition = new ToolDefinition
            {
                ToolId = tool.Id, DefinitionHash = System.Security.Cryptography.SHA256.HashData(tool.Id.ToByteArray()), Description = "Ett verktyg.",
                InputSchema = schema, Annotations = annotations, CapturedAt = DateTimeOffset.UtcNow,
            };
            db.Add(definition);
            await db.SaveChangesAsync(Ct);
            tool.PinnedDefinitionId = definition.Id;
            tool.State = ToolStates.Active;
        }

        db.ToolDepartmentGrants.AddRange(
            new ToolDepartmentGrant { ToolId = calculate.Id, DepartmentId = department.Id, GrantedBy = "test", GrantedAt = DateTimeOffset.UtcNow },
            new ToolDepartmentGrant { ToolId = search.Id, DepartmentId = department.Id, GrantedBy = "test", GrantedAt = DateTimeOffset.UtcNow });
        await db.SaveChangesAsync(Ct);
        return new Seed(code, department.Id, collection.Id, server.Slug, calculate.Id, ungranted.Id, search.Id);
    }

    [Fact]
    public void A_draft_save_takes_one_link_per_tool_and_keeps_the_links_when_tools_are_absent()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var draft = new AssistantVersion { Tools = [new ToolLink(first)] };

        new DraftRequest().ApplyTo(draft); // a client that does not send tools leaves them as they are
        draft.Tools.ShouldBe([new ToolLink(first)]);

        new DraftRequest { Tools = [new ToolLinkRequest { ToolId = second }, new ToolLinkRequest { ToolId = first }, new ToolLinkRequest { ToolId = second }] }.ApplyTo(draft);
        draft.Tools.ShouldBe([new ToolLink(second), new ToolLink(first)]);
    }

    [Fact]
    public async Task Direct_tools_are_checked_on_save_and_publish_and_a_direct_link_alone_uses_tools()
    {
        var seed = await SeedAsync();
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        using var created = await admin.PostAsJsonAsync("/api/assistants", new
        {
            name = "Avgiftshjälpen " + seed.Code, departmentId = seed.Department, classification = "internal", description = "Räknar ut avgifter.",
            contactName = "Bygglov", contactEmail = "bygglov@umea.se",
        }, Ct);
        created.StatusCode.ShouldBe(HttpStatusCode.Created, await created.Content.ReadAsStringAsync(Ct));
        var assistant = await Json(created);
        var id = assistant.GetProperty("id").GetGuid();
        var version = assistant.GetProperty("version").GetString();
        var draftVersion = assistant.GetProperty("draft").GetProperty("version").GetString();

        async Task<HttpResponseMessage> PutAsync(IEnumerable<Guid>? tools, string model) => await admin.PutAsJsonAsync($"/api/assistants/{id}/draft", new
        {
            gatewayModel = model, systemPrompt = "Svara kort.", collectionLinks = new[] { new { collectionId = seed.Collection, tags = Array.Empty<string>() } },
            tools = tools?.Select(t => new { toolId = t }).ToArray(), version = draftVersion,
        }, Ct);

        async Task<JsonElement> SaveAsync(IEnumerable<Guid>? tools, string model = Model)
        {
            using var saved = await PutAsync(tools, model);
            saved.StatusCode.ShouldBe(HttpStatusCode.OK, await saved.Content.ReadAsStringAsync(Ct));
            var body = await Json(saved);
            draftVersion = body.GetProperty("version").GetString();
            return body;
        }

        async Task<JsonElement> RefusedAsync()
        {
            using var refused = await admin.PostAsJsonAsync($"/api/assistants/{id}/publish", new { version, draftVersion }, Ct);
            refused.StatusCode.ShouldBe(HttpStatusCode.Conflict, await refused.Content.ReadAsStringAsync(Ct));
            return await Json(refused);
        }

        // V12: a tool granted to nobody and one that does not exist, named in the warning; publish refuses them.
        var unknown = Guid.NewGuid();
        var warned = await SaveAsync([seed.Calculate, seed.Ungranted, unknown]);
        Warning(warned.GetProperty("warnings"), AdminErrorCodes.ToolNotGranted).GetProperty("affected").EnumerateArray().Select(a => a.GetString())
            .ShouldBe([$"{seed.Server}/list_fee_types", unknown.ToString()]);
        Codes(warned.GetProperty("warnings")).ShouldNotContain(AdminErrorCodes.TooManyTools.Code);
        warned.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("toolId").GetGuid()).ShouldBe([seed.Calculate, seed.Ungranted, unknown]);
        (await RefusedAsync()).GetProperty("code").GetString().ShouldBe(AdminErrorCodes.ToolNotGranted.Code);

        // V12: a 21st direct tool is refused on save, and the draft keeps its links.
        using (var tooMany = await PutAsync([.. Enumerable.Range(0, 21).Select(_ => Guid.NewGuid())], Model))
        {
            tooMany.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
            (await Json(tooMany)).GetProperty("errorCodes").GetProperty("tools")[0].GetProperty("code").GetString().ShouldBe(AdminErrorCodes.TooManyTools.Code);
        }

        (await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/draft", Ct)).GetProperty("tools").GetArrayLength().ShouldBe(3);

        // V13: an internal assistant with an open-world tool that takes free text; the refusal names the directly linked tool.
        warned = await SaveAsync([seed.Calculate, seed.Search]);
        Warning(warned.GetProperty("warnings"), AdminErrorCodes.LethalTrifecta).GetProperty("affected").EnumerateArray().Select(a => a.GetString())
            .ShouldBe([$"Avgifter {seed.Code}", $"{seed.Server}/search"]); // the internal collection (leg a) and the tool (legs b, c)
        var trifecta = await RefusedAsync();
        trifecta.GetProperty("code").GetString().ShouldBe(AdminErrorCodes.LethalTrifecta.Code);

        // V14: a direct tool alone makes the assistant use tools, so its model needs tool support and a price.
        warned = await SaveAsync([seed.Calculate], PlainModel);
        Codes(warned.GetProperty("warnings")).ShouldContain(AdminErrorCodes.ModelNoTools.Code);
        Codes(warned.GetProperty("warnings")).ShouldContain(AdminErrorCodes.PriceUnknown.Code);

        // One granted, closed tool on a model with tools: publishes, with no skill, and uses tools.
        warned = await SaveAsync([seed.Calculate]);
        Codes(warned.GetProperty("warnings")).ShouldBe([AdminErrorCodes.GatewayKeyRequired.Code]);
        using (var published = await admin.PostAsJsonAsync($"/api/assistants/{id}/publish", new { version, draftVersion }, Ct))
        {
            published.StatusCode.ShouldBe(HttpStatusCode.OK, await published.Content.ReadAsStringAsync(Ct));
            var body = await Json(published);
            body.GetProperty("usesTools").GetBoolean().ShouldBeTrue();
            version = body.GetProperty("version").GetString();
        }

        var first = await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/versions/1", Ct);
        first.GetProperty("tools").EnumerateArray().Select(t => t.GetProperty("toolId").GetGuid()).ShouldBe([seed.Calculate]);
        first.GetProperty("skills").GetArrayLength().ShouldBe(0);

        // The first edit after a publish copies the links; a save without tools keeps them; removing it shows in the diff.
        draftVersion = null;
        (await SaveAsync(null)).GetProperty("tools").GetArrayLength().ShouldBe(1);
        await SaveAsync([]);
        var diff = await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/versions/1/diff?against=draft", Ct);
        var removed = diff.GetProperty("toolsRemoved").EnumerateArray().ShouldHaveSingleItem();
        removed.GetProperty("toolId").GetGuid().ShouldBe(seed.Calculate);
        removed.GetProperty("name").GetString().ShouldBe($"{seed.Server}/calculate_fee");
        diff.GetProperty("changed").GetBoolean().ShouldBeTrue();
        using (var published = await admin.PostAsJsonAsync($"/api/assistants/{id}/publish", new { version, draftVersion }, Ct))
        {
            published.StatusCode.ShouldBe(HttpStatusCode.OK, await published.Content.ReadAsStringAsync(Ct));
            var body = await Json(published);
            body.GetProperty("usesTools").GetBoolean().ShouldBeFalse();
            version = body.GetProperty("version").GetString();
        }

        // Restoring version 1 brings the direct link back.
        using (var restored = await admin.PostAsJsonAsync($"/api/assistants/{id}/versions/1/restore", new { version }, Ct))
        {
            restored.StatusCode.ShouldBe(HttpStatusCode.OK, await restored.Content.ReadAsStringAsync(Ct));
            (await Json(restored)).GetProperty("usesTools").GetBoolean().ShouldBeTrue();
        }

        (await admin.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}/versions/3", Ct)).GetProperty("tools").GetArrayLength().ShouldBe(1);
    }
}
