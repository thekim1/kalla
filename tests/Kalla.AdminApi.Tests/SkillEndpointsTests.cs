using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Skills;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// Skills in the admin API (B-87; admin design §4.5, tools design §3.1–§3.6, §9.2, V4, V12, V14, V18, V19): each route and
/// role, the spec cases of tools §11.1 refused on save, a manifest with <c>collections</c> refused, serve refused with the
/// assistants it would break, the share list's removal refused while linked, and the <c>evals.json</c> round trip.
/// </summary>
[Collection(AdminDatabaseGroup6.Name)]
public sealed partial class SkillEndpointsTests(AdminDatabaseFixture database, SkillEndpointsTests.Host host) : IClassFixture<SkillEndpointsTests.Host>
{
    /// <summary>The class's admin host, with the skill gate's runner: a published version's gate run finishes on the host's loop.</summary>
    public sealed class Host(AdminDatabaseFixture database) : AdminHost(database)
    {
        protected override IReadOnlyCollection<Type> Background => [typeof(SkillGateRunner)];
    }

    private const string ToolModel = "fors/skills-tools";
    private const string PlainModel = "fors/skills-plain";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed record Seed(Guid Owner, string OwnerCode, Guid Other, string OtherCode, Guid Third, string ThirdCode, Guid Granted, Guid Ungranted, Guid Internal, int N);

    /// <summary>
    /// Three departments; a tool server <c>kommun-N</c> (public clearance and results) with <c>calculate_fee</c> granted to the
    /// owner and <c>list_fee_types</c> granted to nobody, and a server returning <c>internal</c> data with a tool granted to
    /// the owner; a chat model with tools and prices and one without.
    /// </summary>
    private async Task<Seed> SeedAsync()
    {
        var n = Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        Department NewDepartment(string prefix) =>
            new() { Id = Guid.CreateVersion7(), Name = $"{prefix} {n}", CostCenterCode = $"{prefix[0]}{prefix[1]}{n}", SyncedAt = DateTimeOffset.UtcNow };
        var owner = NewDepartment("Samhällsbyggnad");
        var other = NewDepartment("Bygg");
        var third = NewDepartment("Teknik");
        var server = new ToolServer
        {
            Name = $"Kommunens tjänster {n}", Slug = $"k{n}", Url = "https://kalla-mcp-kommun:8080/mcp", Clearance = Classification.Public,
            ResultClassification = Classification.Public, Residency = "OnPrem", OwnerDepartmentId = owner.Id, State = ToolServerStates.Active,
            ContainsThirdPartyText = false, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var internalServer = new ToolServer
        {
            Name = $"Ärenden {n}", Slug = $"a{n}", Url = "https://kalla-mcp-arenden:8080/mcp", Clearance = Classification.Internal,
            ResultClassification = Classification.Internal, Residency = "OnPrem", OwnerDepartmentId = owner.Id, State = ToolServerStates.Active,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var granted = new Tool { ToolServerId = server.Id, Name = "calculate_fee", IsAllowed = true };
        var ungranted = new Tool { ToolServerId = server.Id, Name = "list_fee_types", IsAllowed = true };
        var internalTool = new Tool { ToolServerId = internalServer.Id, Name = "case_status", IsAllowed = true };
        db.AddRange(owner, other, third, server, internalServer, granted, ungranted, internalTool);
        await db.SaveChangesAsync(Ct);
        // Active tools are called at a pinned definition: read-only, closed world, no free-text argument.
        foreach (var tool in new[] { granted, ungranted, internalTool })
        {
            var definition = new ToolDefinition
            {
                ToolId = tool.Id, DefinitionHash = System.Security.Cryptography.SHA256.HashData(tool.Id.ToByteArray()), Description = "Beräknar en avgift.",
                InputSchema = """{"type":"object","properties":{"fee_type":{"enum":["bygglov","marklov"]}}}""",
                Annotations = """{"readOnlyHint":true,"openWorldHint":false}""", CapturedAt = DateTimeOffset.UtcNow,
            };
            db.Add(definition);
            await db.SaveChangesAsync(Ct);
            tool.PinnedDefinitionId = definition.Id;
            tool.State = ToolStates.Active;
        }

        await db.SaveChangesAsync(Ct);
        db.ToolDepartmentGrants.AddRange(
            new ToolDepartmentGrant { ToolId = granted.Id, DepartmentId = owner.Id, GrantedBy = "test", GrantedAt = DateTimeOffset.UtcNow },
            new ToolDepartmentGrant { ToolId = internalTool.Id, DepartmentId = owner.Id, GrantedBy = "test", GrantedAt = DateTimeOffset.UtcNow });
        if (!await db.GatewayModels.AnyAsync(m => m.Name == ToolModel, Ct))
        {
            db.GatewayModels.Add(new GatewayModel { Name = ToolModel, Residencies = ["OnPrem"], SupportsTools = true, InputPerMillionUsd = 1m, OutputPerMillionUsd = 2m });
            db.GatewayModels.Add(new GatewayModel { Name = PlainModel, Residencies = ["OnPrem"] });
        }

        await db.SaveChangesAsync(Ct);
        return new Seed(owner.Id, owner.CostCenterCode, other.Id, other.CostCenterCode, third.Id, third.CostCenterCode, granted.Id, ungranted.Id, internalTool.Id, n);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>(Ct);

    private static async Task<JsonElement> OkJson(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.IsSuccessStatusCode.ShouldBeTrue(body);
        return JsonDocument.Parse(body).RootElement.Clone();
    }

    private static async Task<string> FieldCodeAsync(HttpResponseMessage response, string field)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest, body);
        return JsonDocument.Parse(body).RootElement.GetProperty("errorCodes").GetProperty(field)[0].GetProperty("code").GetString()!;
    }

    private static async Task<JsonElement> RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string code)
    {
        var body = await response.Content.ReadAsStringAsync(Ct);
        response.StatusCode.ShouldBe(status, body);
        var json = JsonDocument.Parse(body).RootElement.Clone();
        json.GetProperty("code").GetString().ShouldBe(code, body);
        return json;
    }

    private static async Task<JsonElement> CreateAsync(HttpClient client, string slug, Guid? department, string classification = Classification.Public) =>
        await OkJson(await client.PostAsJsonAsync("/api/skills", new { slug, name = "Bygglov " + slug, departmentId = department, classification }, Ct));

    /// <summary>The design's evals.json with five questions, one negative (tools design §3.2).</summary>
    private static JsonObject Evals(string slug, int questions = 5, bool negative = true) => new()
    {
        ["skill_name"] = slug,
        ["evals"] = new JsonArray([.. Enumerable.Range(1, questions).Select(i => (JsonNode?)new JsonObject
        {
            ["id"] = i, ["prompt"] = $"Behöver jag bygglov för en altan på {20 + i} kvadratmeter?", ["expected_output"] = "Nej om altanen är lägre än 1,8 m.",
            ["assertions"] = new JsonArray("Nämner höjdgränsen"),
            ["kalla"] = new JsonObject
            {
                ["expected_documents"] = new JsonArray(new JsonObject { ["document_id"] = "0199a1b2-0000-7000-8000-000000000001" }),
                ["expect_skill"] = !(negative && i == questions), ["expected_tools"] = new JsonArray(),
            },
        })]),
    };

    private static object Draft(string? version, string classification = Classification.Public, string instructions = "# Bygglov\nSvara utifrån plan- och bygglagen.",
        object? files = null, Guid[]? toolIds = null, JsonObject? testQuestions = null, JsonObject? manifest = null, string description = "Besvarar frågor om bygglov.") => new
    {
        version, description, instructions, license = "Proprietary. Umeå kommun.", classification,
        files = files ?? new[] { new { path = "references/avgifter.md", content = "# Avgifter\nTimavgift 1 400 kr." } },
        toolIds = toolIds ?? [], testQuestions, manifest,
    };

    private static async Task<JsonElement> SaveDraftAsync(HttpClient client, Guid skill, object draft) =>
        await OkJson(await client.PutAsJsonAsync($"/api/skills/{skill}/draft", draft, Ct));

    private static async Task<string?> DraftVersionAsync(HttpClient client, Guid skill) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/skills/{skill}/draft", Ct)).GetProperty("version").GetString();

    private static async Task<string> SkillVersionAsync(HttpClient client, Guid skill) =>
        (await client.GetFromJsonAsync<JsonElement>($"/api/skills/{skill}", Ct)).GetProperty("version").GetString()!;

    private static async Task<HttpResponseMessage> PublishAsync(HttpClient client, Guid skill, string label) =>
        await client.PostAsJsonAsync($"/api/skills/{skill}/draft/publish", new { versionLabel = label, version = await DraftVersionAsync(client, skill) }, Ct);

    /// <summary>Serves (or rolls back to) <paramref name="label"/>; a serve first finishes the version's gate run (V18, B-96).</summary>
    private async Task<HttpResponseMessage> ServeAsync(HttpClient client, Guid skill, string label, string route = "serve")
    {
        if (route == "serve")
        {
            await FinishGateAsync(client, skill, label);
        }

        return await client.PostAsJsonAsync($"/api/skills/{skill}/{route}", new { versionLabel = label, version = await SkillVersionAsync(client, skill) }, Ct);
    }

    /// <summary>Runs the version's gate run to its end, as the background runner would (none when the version is not found).</summary>
    private async Task FinishGateAsync(HttpClient client, Guid skill, string label)
    {
        using var response = await client.GetAsync($"/api/skills/{skill}/versions/{label}", Ct);
        if (response.IsSuccessStatusCode && (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("gateRunId") is { ValueKind: JsonValueKind.String } run)
        {
            await host.Factory.Services.GetRequiredService<SkillGateRunner>().RunAsync(run.GetGuid(), Ct);
        }
    }

    /// <summary>Saves a draft from the latest version with <paramref name="draft"/> and publishes it as <paramref name="label"/>.</summary>
    private static async Task PublishDraftAsync(HttpClient client, Guid skill, string label, Func<string?, object> draft)
    {
        await SaveDraftAsync(client, skill, draft(await DraftVersionAsync(client, skill)));
        await OkJson(await PublishAsync(client, skill, label));
    }

    /// <summary>An assistant of <paramref name="department"/> whose published version (or only draft) links the skill.</summary>
    private async Task<(Guid Id, string Name)> AssistantAsync(Guid department, Guid skill, string level = Classification.Public, string model = PlainModel, bool published = true)
    {
        await using var db = TestPostgres.Context(database.Connection(null));
        var assistant = new Assistant
        {
            Slug = "skill-" + Guid.NewGuid().ToString("N")[..12], Name = "Bygglovsassistenten " + Random.Shared.Next(1000, 9999), DepartmentId = department,
            Classification = level, ContactName = "A. Andersson", ContactEmail = "bygg@umea.se", UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.Add(assistant);
        await db.SaveChangesAsync(Ct);
        var version = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, State = published ? AssistantVersionStates.Published : AssistantVersionStates.Draft, GatewayModel = model,
            SystemPrompt = "Svara kort.", Skills = [new SkillLink(skill, [])], CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            PublishedAt = published ? DateTimeOffset.UtcNow : null, PublishedBy = published ? "test" : null,
        };
        db.Add(version);
        await db.SaveChangesAsync(Ct);
        var linked = db.Assistants.Where(a => a.Id == assistant.Id);
        _ = published
            ? await linked.ExecuteUpdateAsync(u => u.SetProperty(a => a.PublishedVersionId, version.Id), Ct)
            : await linked.ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, version.Id), Ct);
        return (assistant.Id, assistant.Name);
    }

    [Fact]
    public async Task A_skill_editor_drafts_validates_publishes_and_serves_and_every_step_is_audited()
    {
        var seed = await SeedAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.SkillEditor, seed.OwnerCode);
        var slug = $"bygglov-{seed.N}";
        var created = await CreateAsync(editor, slug, seed.Owner);
        var id = created.GetProperty("id").GetGuid();
        created.GetProperty("slug").GetString().ShouldBe(slug);
        created.GetProperty("canEdit").GetBoolean().ShouldBeTrue();
        created.GetProperty("servedVersion").ValueKind.ShouldBe(JsonValueKind.Null);

        // The draft exists from the start; the evals.json round trip keeps the editor's file (skill_name is the skill's name).
        var evals = Evals(slug);
        var saved = await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), toolIds: [seed.Granted], testQuestions: evals,
            manifest: new JsonObject { ["schema"] = "kalla-skill/1", ["language"] = "sv" }));
        saved.GetProperty("warnings").GetArrayLength().ShouldBe(0, saved.ToString());
        var draft = await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/draft", Ct);
        JsonNode.DeepEquals(JsonNode.Parse(draft.GetProperty("testQuestions").GetRawText()), evals).ShouldBeTrue(draft.GetProperty("testQuestions").GetRawText());
        var manifest = JsonNode.Parse(draft.GetProperty("manifest").GetRawText())!;
        manifest["schema"]!.GetValue<string>().ShouldBe("kalla-skill/1");
        manifest["language"]!.GetValue<string>().ShouldBe("sv");
        manifest["classification"]!.GetValue<string>().ShouldBe(Classification.Public);
        manifest["owner"]!["department"]!.GetValue<string>().ShouldBe(seed.OwnerCode);
        manifest["tools"]![0]!["server"]!.GetValue<string>().ShouldBe($"k{seed.N}");
        manifest["tools"]![0]!["tool"]!.GetValue<string>().ShouldBe("calculate_fee");
        draft.GetProperty("files")[0].GetProperty("path").GetString().ShouldBe("references/avgifter.md");
        draft.GetProperty("files")[0].GetProperty("mediaType").GetString().ShouldBe("text/markdown");
        draft.GetProperty("toolIds")[0].GetGuid().ShouldBe(seed.Granted);
        draft.GetProperty("nextLabel").GetString().ShouldBe("1.0.0");
        draft.GetProperty("tokens").GetInt32().ShouldBeGreaterThan(0);

        var validation = await OkJson(await editor.PostAsync($"/api/skills/{id}/draft/validate", null, Ct));
        validation.GetProperty("valid").GetBoolean().ShouldBeTrue(validation.ToString());

        var published = await OkJson(await PublishAsync(editor, id, "1.0.0"));
        published.GetProperty("state").GetString().ShouldBe(SkillVersionStates.Published);
        published.GetProperty("contentHash").GetString()!.Length.ShouldBe(64);
        JsonNode.Parse(published.GetProperty("manifest").GetRawText())!["version"]!.GetValue<string>().ShouldBe("1.0.0");
        JsonNode.DeepEquals(JsonNode.Parse(published.GetProperty("testQuestions").GetRawText()), evals).ShouldBeTrue();
        // Published is immutable: no draft until the next edit, which starts from it.
        (await editor.PostAsJsonAsync($"/api/skills/{id}/draft/publish", new { versionLabel = "1.0.1", version = "1" }, Ct)).StatusCode.ShouldBe(HttpStatusCode.Conflict);
        (await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/draft", Ct)).GetProperty("version").ValueKind.ShouldBe(JsonValueKind.Null);

        // V18: a new label is greater than every existing one.
        await SaveDraftAsync(editor, id, Draft(null, toolIds: [seed.Granted], testQuestions: evals));
        await RefusedAsync(await PublishAsync(editor, id, "1.0.0"), HttpStatusCode.Conflict, AdminErrorCodes.VersionNotIncreasing.Code);
        await RefusedAsync(await PublishAsync(editor, id, "0.9.0"), HttpStatusCode.Conflict, AdminErrorCodes.VersionNotIncreasing.Code);
        (await FieldCodeAsync(await PublishAsync(editor, id, "1.1"), "versionLabel")).ShouldBe(AdminErrorCodes.InvalidValue.Code);

        var served = await OkJson(await ServeAsync(editor, id, "1.0.0"));
        served.GetProperty("servedVersion").GetString().ShouldBe("1.0.0");
        served.GetProperty("versions")[0].GetProperty("served").GetBoolean().ShouldBeTrue();
        // #1317: the publisher by name from the skill's audit entries.
        served.GetProperty("versions")[0].GetProperty("publishedByName").GetString().ShouldBe("Test user");
        (await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.0.0", Ct)).GetProperty("publishedByName").GetString().ShouldBe("Test user");
        (await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.0.0", Ct)).GetProperty("files").GetArrayLength().ShouldBe(1);
        (await editor.GetAsync($"/api/skills/{id}/versions/9.9.9", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using var db = TestPostgres.Context(database.Connection(null));
        var actions = await db.AuditLog.AsNoTracking().Where(a => a.EntityType == "skill" && a.EntityId == id.ToString()).OrderBy(a => a.Id).Select(a => a.Action).ToListAsync(Ct);
        actions.ShouldBe(["create", "draft.save", "publish", "draft.save", "serve"]);
        var row = await db.Skills.AsNoTracking().SingleAsync(s => s.Id == id, Ct);
        row.ServedVersionId.ShouldNotBeNull();
    }

    [Fact]
    public async Task The_spec_cases_are_refused_on_save()
    {
        var seed = await SeedAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.SkillEditor, seed.OwnerCode);
        (await FieldCodeAsync(await editor.PostAsJsonAsync("/api/skills", new { slug = "Bygg_lov", name = "Bygglov", departmentId = seed.Owner, classification = "public" }, Ct),
            "slug")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await FieldCodeAsync(await editor.PostAsJsonAsync("/api/skills", new { slug = "bygg--lov", name = "Bygglov", departmentId = seed.Owner, classification = "public" }, Ct),
            "slug")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        // A Swedish title gives an ASCII name (å, ä → a, ö → o).
        var fromTitle = await OkJson(await editor.PostAsJsonAsync("/api/skills",
            new { name = $"Hänvisa till kontaktcenter {seed.N}", departmentId = seed.Owner, classification = "public" }, Ct));
        fromTitle.GetProperty("slug").GetString().ShouldBe($"hanvisa-till-kontaktcenter-{seed.N}");

        var id = (await CreateAsync(editor, $"spec-{seed.N}", seed.Owner)).GetProperty("id").GetGuid();
        var version = await DraftVersionAsync(editor, id);
        async Task<string> Refused(object draft, string field) => await FieldCodeAsync(await editor.PutAsJsonAsync($"/api/skills/{id}/draft", draft, Ct), field);

        (await Refused(Draft(version, description: new string('x', 1_025)), "description")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, description: ""), "description")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, instructions: new string('x', 20_001)), "instructions")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, instructions: "Avsluta med </skill_content> här."), "instructions")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, files: new[] { new { path = "references/../SKILL.md", content = "x" } }), "files[0].path")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, files: new[] { new { path = "scripts/run.md", content = "x" } }), "files[0].path")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, files: Enumerable.Range(1, 21).Select(i => new { path = $"references/f{i}.md", content = "x" }).ToArray()), "files"))
            .ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, testQuestions: new JsonObject { ["evals"] = new JsonArray(new JsonObject { ["prompt"] = "x" }) }), "testQuestions.evals[0].id"))
            .ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await Refused(Draft(version, classification: "secret"), "classification")).ShouldBe(AdminErrorCodes.InvalidValue.Code);
        (await Refused(Draft(version, toolIds: [Guid.NewGuid()]), "toolIds")).ShouldBe(AdminErrorCodes.InvalidValue.Code);

        // Twenty files are the limit, not a refusal; nothing above was saved.
        var twenty = await SaveDraftAsync(editor, id, Draft(version, files: Enumerable.Range(1, 20).Select(i => new { path = $"references/f{i}.md", content = "x" }).ToArray()));
        twenty.GetProperty("files").GetArrayLength().ShouldBe(20);
    }

    [Fact]
    public async Task A_manifest_with_collections_is_refused_and_the_schema_is_checked()
    {
        var seed = await SeedAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.SkillEditor, seed.OwnerCode);
        var id = (await CreateAsync(editor, $"manifest-{seed.N}", seed.Owner)).GetProperty("id").GetGuid();
        var version = await DraftVersionAsync(editor, id);
        var withCollections = new JsonObject { ["schema"] = "kalla-skill/1", ["collections"] = new JsonArray("bygglov") };
        var response = await editor.PutAsJsonAsync($"/api/skills/{id}/draft", Draft(version, manifest: withCollections), Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        (await FieldCodeAsync(response, "manifest")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
        body.ShouldContain("collections");
        (await FieldCodeAsync(await editor.PutAsJsonAsync($"/api/skills/{id}/draft", Draft(version, manifest: new JsonObject { ["schema"] = "kalla-skill/2" }), Ct), "manifest"))
            .ShouldBe(AdminErrorCodes.SkillFormat.Code);
        (await FieldCodeAsync(await editor.PutAsJsonAsync($"/api/skills/{id}/draft",
            Draft(version, manifest: new JsonObject { ["schema"] = "kalla-skill/1", ["language"] = "svenska" }), Ct), "manifest")).ShouldBe(AdminErrorCodes.SkillFormat.Code);
    }

    [Fact]
    public async Task Validate_and_publish_check_links_levels_and_test_questions()
    {
        var seed = await SeedAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        var slug = $"links-{seed.N}";
        var id = (await CreateAsync(editor, slug, seed.Owner)).GetProperty("id").GetGuid();
        // A tool not granted to the department, one returning internal data for a public skill, and only four test questions.
        var saved = await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), toolIds: [seed.Ungranted, seed.Internal], testQuestions: Evals(slug, 4)));
        saved.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString())
            .ShouldBe([AdminErrorCodes.ToolGrantMissing.Code, AdminErrorCodes.SkillBelowLink.Code], ignoreOrder: true);

        var validation = await OkJson(await editor.PostAsync($"/api/skills/{id}/draft/validate", null, Ct));
        validation.GetProperty("valid").GetBoolean().ShouldBeFalse();
        var problems = validation.GetProperty("problems").EnumerateArray().ToList();
        problems.Select(p => p.GetProperty("code").GetString())
            .ShouldBe([AdminErrorCodes.ToolGrantMissing.Code, AdminErrorCodes.SkillBelowLink.Code, AdminErrorCodes.SkillTestsTooFew.Code]);
        problems[0].GetProperty("affected")[0].GetString().ShouldBe($"k{seed.N}/list_fee_types");
        problems[1].GetProperty("params").GetProperty("level").GetString().ShouldBe(Classification.Internal);
        var refused = await RefusedAsync(await PublishAsync(editor, id, "1.0.0"), HttpStatusCode.Conflict, AdminErrorCodes.ToolGrantMissing.Code);
        refused.GetProperty("problems").GetArrayLength().ShouldBe(3);

        // Five questions without a negative one are still too few.
        await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), testQuestions: Evals(slug, 5, negative: false)));
        await RefusedAsync(await PublishAsync(editor, id, "1.0.0"), HttpStatusCode.Conflict, AdminErrorCodes.SkillTestsTooFew.Code);

        // An internal skill may link the internal tool; with a negative question it publishes.
        await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), classification: Classification.Internal, toolIds: [seed.Internal], testQuestions: Evals(slug)));
        (await OkJson(await PublishAsync(editor, id, "1.0.0"))).GetProperty("classification").GetString().ShouldBe(Classification.Internal);
    }

    [Fact]
    public async Task Serve_and_rollback_are_refused_with_the_assistants_that_would_break()
    {
        var seed = await SeedAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.SkillEditor, seed.OwnerCode);
        var slug = $"serve-{seed.N}";
        var id = (await CreateAsync(editor, slug, seed.Owner)).GetProperty("id").GetGuid();
        await PublishDraftAsync(editor, id, "1.0.0", v => Draft(v, testQuestions: Evals(slug)));
        await OkJson(await ServeAsync(editor, id, "1.0.0"));
        var (_, name) = await AssistantAsync(seed.Owner, id);

        // V4: an internal version for a public assistant.
        await PublishDraftAsync(editor, id, "1.1.0", v => Draft(v, classification: Classification.Internal, testQuestions: Evals(slug)));
        var refused = await RefusedAsync(await ServeAsync(editor, id, "1.1.0"), HttpStatusCode.Conflict, AdminErrorCodes.ServeBreaksAssistants.Code);
        refused.GetProperty("affected").EnumerateArray().Select(a => a.GetString()).ShouldBe([name]);
        refused.GetProperty("assistants")[0].GetProperty("problems")[0].GetProperty("code").GetString().ShouldBe(AdminErrorCodes.AssistantBelowSkill.Code);

        // V12: an assistant without tools takes at most 6,000 estimated tokens of skill bodies (19,000 characters ≈ 6,334).
        await PublishDraftAsync(editor, id, "1.2.0", v => Draft(v, instructions: new string('x', 19_000), testQuestions: Evals(slug)));
        refused = await RefusedAsync(await ServeAsync(editor, id, "1.2.0"), HttpStatusCode.Conflict, AdminErrorCodes.ServeBreaksAssistants.Code);
        var problem = refused.GetProperty("assistants")[0].GetProperty("problems")[0];
        problem.GetProperty("code").GetString().ShouldBe(AdminErrorCodes.SkillBodiesTooLong.Code);
        problem.GetProperty("params").GetProperty("tokens").GetString().ShouldBe("6334");

        // V14: a version that adds the first tool switches the assistant to tools, and its model has no tool support or price.
        await PublishDraftAsync(editor, id, "1.3.0", v => Draft(v, toolIds: [seed.Granted], testQuestions: Evals(slug)));
        refused = await RefusedAsync(await ServeAsync(editor, id, "1.3.0"), HttpStatusCode.Conflict, AdminErrorCodes.ServeBreaksAssistants.Code);
        refused.GetProperty("assistants")[0].GetProperty("problems").EnumerateArray().Select(p => p.GetProperty("code").GetString())
            .ShouldBe([AdminErrorCodes.ModelNoTools.Code, AdminErrorCodes.PriceUnknown.Code]);

        // Retire: never the served version; a retired one cannot be served.
        await RefusedAsync(await editor.PostAsJsonAsync($"/api/skills/{id}/versions/1.0.0/retire", new { version = await SkillVersionAsync(editor, id) }, Ct),
            HttpStatusCode.Conflict, AdminErrorCodes.SkillVersionServed.Code);
        await OkJson(await editor.PostAsJsonAsync($"/api/skills/{id}/versions/1.1.0/retire", new { version = await SkillVersionAsync(editor, id) }, Ct));
        await RefusedAsync(await ServeAsync(editor, id, "1.1.0"), HttpStatusCode.Conflict, AdminErrorCodes.SkillVersionNotServable.Code);

        // A good version serves; rolling back goes to an older one, never forward.
        await PublishDraftAsync(editor, id, "2.0.0", v => Draft(v, instructions: "# Bygglov\nKortare.", testQuestions: Evals(slug)));
        (await OkJson(await ServeAsync(editor, id, "2.0.0"))).GetProperty("servedVersion").GetString().ShouldBe("2.0.0");
        (await FieldCodeAsync(await ServeAsync(editor, id, "1.0.0"), "versionLabel")).ShouldBe(AdminErrorCodes.InvalidValue.Code);
        (await OkJson(await ServeAsync(editor, id, "1.0.0", "rollback"))).GetProperty("servedVersion").GetString().ShouldBe("1.0.0");
        (await FieldCodeAsync(await ServeAsync(editor, id, "2.0.0", "rollback"), "versionLabel")).ShouldBe(AdminErrorCodes.InvalidValue.Code);
        // A rollback is checked as a serve.
        await OkJson(await ServeAsync(editor, id, "2.0.0"));
        await RefusedAsync(await ServeAsync(editor, id, "1.2.0", "rollback"), HttpStatusCode.Conflict, AdminErrorCodes.ServeBreaksAssistants.Code);

        await using var db = TestPostgres.Context(database.Connection(null));
        var actions = await db.AuditLog.AsNoTracking().Where(a => a.EntityType == "skill" && a.EntityId == id.ToString()).Select(a => a.Action).ToListAsync(Ct);
        actions.ShouldContain("retire");
        actions.ShouldContain("rollback");
        // A stale token is a concurrent change.
        await RefusedAsync(await editor.PostAsJsonAsync($"/api/skills/{id}/rollback", new { versionLabel = "1.0.0", version = "1" }, Ct),
            HttpStatusCode.Conflict, AdminErrorCodes.ConcurrentChange.Code);
    }

    [Fact]
    public async Task Removing_a_department_from_the_share_list_is_refused_while_its_assistant_links_the_skill()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var owner = await AdminDatabaseFixture.UserAsync(factory, RagRoles.SkillEditor, seed.OwnerCode);
        using var other = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.OtherCode);
        using var third = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.ThirdCode);
        var slug = $"share-{seed.N}";
        var id = (await CreateAsync(owner, slug, seed.Owner)).GetProperty("id").GetGuid();
        (await other.GetAsync($"/api/skills/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        async Task<HttpResponseMessage> Share(params Guid[] departmentIds) =>
            await owner.PutAsJsonAsync($"/api/skills/{id}/shares", new { departmentIds, version = await SkillVersionAsync(owner, id) }, Ct);
        (await OkJson(await Share(seed.Other, seed.Third))).GetArrayLength().ShouldBe(2);
        (await FieldCodeAsync(await Share(seed.Owner), "departmentIds")).ShouldBe(AdminErrorCodes.InvalidValue.Code);

        // A department on the list reads the skill (no draft, no list) and writes nothing.
        var seen = await other.GetFromJsonAsync<JsonElement>($"/api/skills/{id}", Ct);
        seen.GetProperty("shared").GetBoolean().ShouldBeTrue();
        seen.GetProperty("canEdit").GetBoolean().ShouldBeFalse();
        seen.GetProperty("draft").ValueKind.ShouldBe(JsonValueKind.Null);
        seen.GetProperty("sharedWith").GetArrayLength().ShouldBe(0);
        (await other.GetFromJsonAsync<JsonElement>($"/api/skills?q={slug}", Ct)).GetProperty("items")[0].GetProperty("shared").GetBoolean().ShouldBeTrue();
        (await other.GetAsync($"/api/skills/{id}/draft", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await other.GetAsync($"/api/skills/{id}/shares", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Bygg's assistant links the skill in a draft: Bygg cannot be removed; Teknik can.
        var (_, name) = await AssistantAsync(seed.Other, id, published: false);
        var refused = await RefusedAsync(await Share(seed.Third), HttpStatusCode.Conflict, AdminErrorCodes.SkillSharedInUse.Code);
        refused.GetProperty("affected")[0].GetString().ShouldBe($"{name} (Bygg {seed.N})");
        (await Share(seed.Other)).StatusCode.ShouldBe(HttpStatusCode.OK);
        (await third.GetAsync($"/api/skills/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        await using var db = TestPostgres.Context(database.Connection(null));
        (await db.AuditLog.AsNoTracking().CountAsync(a => a.EntityType == "skill" && a.EntityId == id.ToString() && a.Action == "share", Ct)).ShouldBe(2);
    }

    [Fact]
    public async Task Each_role_gets_what_the_matrix_and_the_department_scope_say()
    {
        var seed = await SeedAsync();
        var factory = host.Factory;
        using var platform = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PlatformAdmin);
        using var departmentAdmin = await AdminDatabaseFixture.UserAsync(factory, RagRoles.DepartmentAdmin, seed.OwnerCode);
        using var skillEditor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.SkillEditor, seed.OwnerCode);
        using var otherEditor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.SkillEditor, seed.OtherCode);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, seed.OwnerCode);
        using var viewer = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Viewer, seed.OwnerCode);
        using var pipelineEditor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.PipelineEditor, seed.OwnerCode);

        // Create: EditSkills only; a platform skill (no department) by a platform admin only.
        var body = new { slug = $"roles-{seed.N}", name = "Roller", departmentId = seed.Owner, classification = "public" };
        (await editor.PostAsJsonAsync("/api/skills", body, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await viewer.PostAsJsonAsync("/api/skills", body, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await pipelineEditor.PostAsJsonAsync("/api/skills", body, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await FieldCodeAsync(await otherEditor.PostAsJsonAsync("/api/skills", body, Ct), "departmentId")).ShouldBe(AdminErrorCodes.NotInScope.Code);
        var id = (await OkJson(await departmentAdmin.PostAsJsonAsync("/api/skills", body, Ct))).GetProperty("id").GetGuid();
        await RefusedAsync(await skillEditor.PostAsJsonAsync("/api/skills", new { slug = $"platform-{seed.N}", name = "Klarspråk", classification = "public" }, Ct),
            HttpStatusCode.Forbidden, AdminErrorCodes.AdminOnly.Code);
        var platformSkill = (await CreateAsync(platform, $"platform-{seed.N}", null)).GetProperty("id").GetGuid();

        // Read: every role of the department; another department's skill is 404.
        foreach (var reader in new[] { viewer, editor, pipelineEditor, skillEditor })
        {
            (await reader.GetAsync($"/api/skills/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
            (await reader.GetAsync($"/api/skills/{id}/versions", Ct)).StatusCode.ShouldBe(HttpStatusCode.OK);
        }

        (await otherEditor.GetAsync($"/api/skills/{id}", Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);
        (await otherEditor.PutAsJsonAsync($"/api/skills/{id}/draft", Draft(null), Ct)).StatusCode.ShouldBe(HttpStatusCode.NotFound);

        // Write: EditSkills of the department; an editor links skills but edits none.
        var version = await DraftVersionAsync(skillEditor, id);
        (await editor.PutAsJsonAsync($"/api/skills/{id}/draft", Draft(version), Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        (await viewer.PostAsync($"/api/skills/{id}/draft/validate", null, Ct)).StatusCode.ShouldBe(HttpStatusCode.Forbidden);
        await SaveDraftAsync(skillEditor, id, Draft(version));
        var renamed = await OkJson(await skillEditor.PutAsJsonAsync($"/api/skills/{id}", new { name = "Roller och rättigheter", version = await SkillVersionAsync(skillEditor, id) }, Ct));
        renamed.GetProperty("name").GetString().ShouldBe("Roller och rättigheter");

        // A platform skill: everyone reads it, only a platform admin writes it.
        var listed = await viewer.GetFromJsonAsync<JsonElement>($"/api/skills?q=platform-{seed.N}", Ct);
        listed.GetProperty("total").GetInt32().ShouldBe(1);
        listed.GetProperty("items")[0].GetProperty("shared").GetBoolean().ShouldBeFalse();
        var platformView = await departmentAdmin.GetFromJsonAsync<JsonElement>($"/api/skills/{platformSkill}", Ct);
        platformView.GetProperty("canEdit").GetBoolean().ShouldBeFalse();
        platformView.GetProperty("draft").ValueKind.ShouldBe(JsonValueKind.Null);
        await RefusedAsync(await departmentAdmin.PutAsJsonAsync($"/api/skills/{platformSkill}/draft", Draft(null), Ct), HttpStatusCode.Forbidden, AdminErrorCodes.AdminOnly.Code);
        await SaveDraftAsync(platform, platformSkill, Draft(await DraftVersionAsync(platform, platformSkill)));
        // A platform skill has no share list: it is for every department.
        (await FieldCodeAsync(await platform.PutAsJsonAsync($"/api/skills/{platformSkill}/shares",
            new { departmentIds = new[] { seed.Other }, version = await SkillVersionAsync(platform, platformSkill) }, Ct), "departmentIds")).ShouldBe(AdminErrorCodes.InvalidValue.Code);
    }

    [Fact]
    public async Task A_platform_skill_links_only_tools_for_all_departments()
    {
        var seed = await SeedAsync();
        using var platform = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        var slug = $"platform-tools-{seed.N}";
        var id = (await CreateAsync(platform, slug, null)).GetProperty("id").GetGuid();
        var saved = await SaveDraftAsync(platform, id, Draft(await DraftVersionAsync(platform, id), toolIds: [seed.Granted], testQuestions: Evals(slug)));
        // Granted to one department is not enough for a platform skill (V19).
        saved.GetProperty("warnings")[0].GetProperty("code").GetString().ShouldBe(AdminErrorCodes.ToolGrantMissing.Code);
        JsonNode.Parse(saved.GetProperty("manifest").GetRawText())!.AsObject().ContainsKey("owner").ShouldBeFalse();
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            await db.Tools.Where(t => t.Id == seed.Granted).ExecuteUpdateAsync(u => u.SetProperty(t => t.AllDepartments, true), Ct);
        }

        (await OkJson(await platform.PostAsync($"/api/skills/{id}/draft/validate", null, Ct))).GetProperty("valid").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task The_identity_settings_carry_the_skill_editor_role_groups()
    {
        using var platform = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        var current = await platform.GetFromJsonAsync<JsonElement>("/api/settings/identity", Ct);
        current.TryGetProperty("skillEditor", out _).ShouldBeTrue(current.ToString());
    }
}
