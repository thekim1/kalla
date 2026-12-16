using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Routing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Security;
using Kalla.TestKit;
using Kalla.AdminApi.AdminAssistant;
using Kalla.AdminApi.Home;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The admin assistant's tool registry (admin design §18.3, §18.4, §18.10, §18.12): the policy table (every role and no role × every
/// tool, the write tools with writes on; <c>denied</c> with 6006 outside the visible tools; another department's id <c>not_found</c>),
/// every tool with its <see cref="AdminToolAttribute"/>, its route's policy and a row in §18.4 or §18.12, the same objects and figures
/// as its route on a seed shaped as the demo seed, the cuts, and the fixed result for invalid arguments.
/// </summary>
[Collection(AdminDatabaseGroup7.Name)]
public sealed class AdminToolRegistryTests(AdminDatabaseFixture database, AdminToolRegistryTests.Host host) : IClassFixture<AdminToolRegistryTests.Host>
{
    /// <summary>The tool names of admin design §18.4's table, and §19.3's <c>search_handbook</c>.</summary>
    private static readonly string[] DesignedTools =
    [
        "get_overview", "list_assistants", "get_assistant", "list_collections", "get_collection", "list_sources", "list_runs", "get_run", "get_content_gaps",
        "get_object_costs", "get_cost_report", "explain_access", "search_handbook",
    ];

    /// <summary>
    /// The tools whose policy is not their mirrored route's, by name, with the tool's policy and the route's (admin design §18.3, §19.3):
    /// <c>search_handbook</c> reads one <c>public</c> knowledge base of documentation at <c>Read</c>, where the retrieval test it mirrors
    /// searches any knowledge base at <c>EditOrEditPipelines</c>. This is the one exception; a second fails the policy test.
    /// </summary>
    private static readonly Dictionary<string, (string Tool, string Route)> PolicyExceptions = new(StringComparer.Ordinal)
    {
        ["search_handbook"] = (AdminPolicies.Read, AdminPolicies.EditOrEditPipelines),
    };

    /// <summary>The write tool names of admin design §18.12's table.</summary>
    private static readonly string[] DesignedWriteTools = ["pause_source", "resume_source", "sync_source", "cancel_run", "save_assistant_draft"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The class's admin host, its logs collected (6006, and that no argument is logged).</summary>
    public sealed class Host(AdminDatabaseFixture database) : AdminHost(database)
    {
        public FakeLogCollector Logs { get; } = new();

        protected override WebApplicationFactory<Program> Configure(WebApplicationFactory<Program> host) => host.WithWebHostBuilder(web =>
            web.ConfigureTestServices(services => services.AddLogging(b => b.AddProvider(new FakeLoggerProvider(Logs)).SetMinimumLevel(LogLevel.Trace))));
    }

    /// <summary>
    /// As the demo seed (<c>DemoSeeder</c>, repo-and-deployment §4.4), in a department of its own on the shared database: a
    /// published <c>public</c> knowledge base with a source whose latest run had remarks, the published <c>public</c> assistant on
    /// it offered to an Open WebUI client with a day of questions and cost; beside it an unpublished knowledge base, an
    /// <c>internal</c> assistant with only a draft whose instructions are longer than a tool returns, and another department's
    /// assistant. The published knowledge base has a second source without a run; the other department owns a knowledge base
    /// shared with this one only. The source's latest run has a crawl report longer than a tool returns and an older run before
    /// it; the published assistant has content gaps yesterday on a document of its knowledge base, on no hit and on the shared
    /// knowledge base. Cost: the published assistant on two days with its outcomes, the published knowledge base on one, and the
    /// shared knowledge base in the other department.
    /// </summary>
    private sealed record Seed(string Code, Guid Collection, Guid NewCollection, Guid Source, Guid Run, Guid Client, Guid Demo, Guid Draft, Guid Foreign, string LongPrompt,
        Guid Shared, Guid Archive, Guid OlderRun, Guid Document, Guid Department, Guid Elsewhere);

    private async Task<Seed> SeedAsync()
    {
        var code = "T" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var now = DateTimeOffset.UtcNow;
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Kommunledningskontoret " + code, CostCenterCode = code, SyncedAt = now };
        var elsewhere = new Department { Id = Guid.CreateVersion7(), Name = "Annan " + code, CostCenterCode = "O" + code, SyncedAt = now };
        var profile = await db.EmbeddingProfiles.Select(p => (Guid?)p.Id).FirstOrDefaultAsync(Ct);
        if (profile is null)
        {
            var created = new EmbeddingProfile
            {
                Name = "tools-" + code, GatewayModel = "bge-m3", Dimensions = 1024, MaxInputTokens = 8192, MaxResidency = Residency.Eu,
                CanaryText = EmbeddingCanaryText.Default, IsDefault = true, UpdatedAt = now,
            };
            db.EmbeddingProfiles.Add(created);
            profile = created.Id;
        }

        var collection = new Collection
        {
            Slug = "exempel-" + code.ToLowerInvariant(), Name = "Umeå kommun – exempel " + code, DepartmentId = department.Id, Classification = Classification.Public,
            EmbeddingProfileId = profile.Value, PublishedAt = now, UpdatedAt = now,
        };
        var fresh = new Collection
        {
            Slug = "ny-" + code.ToLowerInvariant(), Name = "Ny " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, UpdatedAt = now.AddMinutes(-1),
        };
        var pipeline = new Pipeline { Name = "tools-" + code, TemplateId = "url-list", UpdatedAt = now };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor " + code, Classification = Classification.Public, PipelineId = pipeline.Id, UpdatedAt = now,
        };
        var archive = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Arkiv " + code, Classification = Classification.Public, PipelineId = pipeline.Id, UpdatedAt = now,
        };
        var shared = new Collection
        {
            Slug = "delad-" + code.ToLowerInvariant(), Name = "Delad " + code, DepartmentId = elsewhere.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile.Value, SharedWith = CollectionSharingLevels.Selected, ContactName = "Kontakt " + code, PublishedAt = now, UpdatedAt = now,
        };
        var client = new Client { Name = "Open WebUI " + code, Kind = ClientKinds.OpenWebUi, ClassificationCeiling = Classification.Public, UpdatedAt = now };
        var demo = new Assistant { Slug = "demo-" + code.ToLowerInvariant(), Name = "Demo-assistent " + code, DepartmentId = department.Id, Classification = Classification.Public, UpdatedAt = now };
        var draftOnly = new Assistant { Slug = "utkast-" + code.ToLowerInvariant(), Name = "Utkast " + code, DepartmentId = department.Id, Classification = Classification.Internal, UpdatedAt = now };
        var foreign = new Assistant { Slug = "annan-" + code.ToLowerInvariant(), Name = "Annans " + code, DepartmentId = elsewhere.Id, Classification = Classification.Internal, UpdatedAt = now };
        var demote = string.Join(", ", Enumerable.Range(1, 300).Select(i => $$"""{ "pattern": "https://www.umea.se/arkiv/{{i}}/*", "factor": 0.5, "documents": 0 }"""));
        var run = new Run
        {
            SourceId = source.Id, Classification = Classification.Public, Kind = "sync", Trigger = "manual", State = RunStates.Degraded, StartedAt = now.AddHours(-1),
            Report = $$"""{ "verdict": { "runFailure": null, "runDegradation": "render.mostly_empty" }, "demote": [{{demote}}] }""",
        };
        var older = new Run
        {
            SourceId = source.Id, Classification = Classification.Public, Kind = "sync", Trigger = "manual", State = RunStates.Succeeded, StartedAt = now.AddHours(-26),
            FinishedAt = now.AddHours(-25), Added = 3,
        };
        var url = $"https://www.umea.se/{code}/bygglov";
        var document = new Document
        {
            SourceId = source.Id, Classification = Classification.Public, IdentityKind = "url", CanonicalIdentity = url, Url = url, Title = "Bygglov för altan " + code,
            IdentityHash = SHA256.HashData(Encoding.UTF8.GetBytes(url)),
        };
        db.AddRange(department, elsewhere, collection, fresh, pipeline, source, archive, shared, client, demo, draftOnly, foreign, run, older, document);
        db.CollectionShares.Add(new CollectionShare { CollectionId = shared.Id, DepartmentId = department.Id, SharedBy = "seed", SharedAt = now });
        var yesterday = StockholmTime.DayOf(now).AddDays(-1);
        db.AssistantDailyTotals.Add(new AssistantDailyTotal
        {
            Day = yesterday, AssistantId = demo.Id, ClientId = client.Id, DepartmentId = department.Id, Classification = Classification.Public, Conversations = 2, Messages = 5,
            NotFound = 1, ThumbsUp = 1,
        });
        AssistantDailyGap Gap(string outcome, Guid collectionId, Guid documentId, int turns) => new()
        {
            Day = yesterday, AssistantId = demo.Id, ClientId = client.Id, Classification = Classification.Public, Outcome = outcome, CollectionId = collectionId,
            DocumentId = documentId, DepartmentId = department.Id, Turns = turns,
        };
        db.AssistantDailyGaps.AddRange(
            Gap(MessageOutcomes.NotFound, collection.Id, document.Id, 3),
            Gap(MessageOutcomes.AnsweredGeneral, collection.Id, document.Id, 1),
            Gap(MessageOutcomes.NotFound, Guid.Empty, Guid.Empty, 2), // no hit
            Gap(MessageOutcomes.NotFound, shared.Id, Guid.CreateVersion7(), 1)); // a document no longer there, in the shared knowledge base
        db.AssistantDailyUsage.Add(new AssistantDailyUsage
        {
            Day = yesterday, AssistantId = demo.Id, ClientId = client.Id, DepartmentId = department.Id, Classification = Classification.Public, Step = "chat-answer", Calls = 5,
            InputTokens = 100, OutputTokens = 50, CostUsd = 0.25m,
        });
        db.AssistantDailyUsage.Add(new AssistantDailyUsage
        {
            Day = yesterday.AddDays(-1), AssistantId = demo.Id, ClientId = client.Id, DepartmentId = department.Id, Classification = Classification.Public, Step = "chat-answer",
            Calls = 2, InputTokens = 40, OutputTokens = 20, CostUsd = 0.05m,
        });
        db.AssistantDailyOutcomes.Add(new AssistantDailyOutcome
        {
            Day = yesterday, AssistantId = demo.Id, ClientId = client.Id, Classification = Classification.Public, Outcome = MessageOutcomes.Answered, DepartmentId = department.Id,
            Turns = 4, CostUsd = 0.2m,
        });
        db.CollectionDailyUsage.AddRange(
            new CollectionDailyUsage
            {
                Day = yesterday, CollectionId = collection.Id, Classification = Classification.Public, Step = "embed", DepartmentId = department.Id, Calls = 5, InputTokens = 500,
                CostUsd = 0.10m,
            },
            new CollectionDailyUsage
            {
                Day = yesterday, CollectionId = shared.Id, Classification = Classification.Internal, Step = "embed", DepartmentId = elsewhere.Id, Calls = 9, InputTokens = 900,
                CostUsd = 0.90m,
            });
        await db.SaveChangesAsync(Ct);

        var longPrompt = "Du svarar på frågor om Umeå kommun. " + new string('x', 9_000);
        var published = new AssistantVersion
        {
            AssistantId = demo.Id, Number = 1, State = AssistantVersionStates.Published, GatewayModel = "fors/chat-standard", SystemPrompt = "Svara kort.",
            CollectionLinks = [CollectionLink.Whole(collection.Id)], PublishedAt = now, PublishedBy = "seed", CreatedAt = now, UpdatedAt = now,
        };
        var draft = new AssistantVersion
        {
            AssistantId = draftOnly.Id, Number = 1, GatewayModel = "fors/chat-standard", SystemPrompt = longPrompt, CollectionLinks = [CollectionLink.Whole(fresh.Id)],
            CreatedAt = now, UpdatedAt = now,
        };
        db.AddRange(published, draft, new AssistantAudience { AssistantId = demo.Id, Kind = AssistantAudienceKinds.Client, SubjectId = client.Id });
        await db.SaveChangesAsync(Ct);
        demo.PublishedVersionId = published.Id;
        draftOnly.DraftVersionId = draft.Id;
        await db.SaveChangesAsync(Ct);
        return new Seed(code, collection.Id, fresh.Id, source.Id, run.Id, client.Id, demo.Id, draftOnly.Id, foreign.Id, longPrompt, shared.Id, archive.Id, older.Id,
            document.Id, department.Id, elsewhere.Id);
    }

    /// <summary>A signed-in user as the OIDC mapping makes one, with a subject of its own so each refusal raises its own 6006.</summary>
    private static ClaimsPrincipal User(string roles, string departments = "")
    {
        var subject = "tools-" + Guid.NewGuid().ToString("N");
        List<Claim> claims = [new("sub", subject), new("oid", subject), new("name", "Tool user")];
        claims.AddRange(roles.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(r => new Claim("roles", r)));
        claims.AddRange(departments.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(c => new Claim("departmentCodes", c)));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "Test", "name", "roles"));
    }

    private static string SubjectOf(ClaimsPrincipal user) => user.FindFirst("oid")!.Value;

    /// <summary>Runs <paramref name="run"/> in a request scope of the host for <paramref name="user"/>, as a turn's request.</summary>
    private async Task<T> InRequestAsync<T>(ClaimsPrincipal user, Func<HttpContext, AdminToolRegistry, Task<T>> run)
    {
        await using var scope = host.Factory.Services.CreateAsyncScope();
        var http = new DefaultHttpContext { User = user, RequestServices = scope.ServiceProvider };
        var accessor = scope.ServiceProvider.GetRequiredService<IHttpContextAccessor>();
        accessor.HttpContext = http;
        try
        {
            return await run(http, scope.ServiceProvider.GetRequiredService<AdminToolRegistry>());
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }

    private Task<AdminToolOutcome> CallAsync(ClaimsPrincipal user, string name, string arguments = "{}") => InRequestAsync(user, (http, registry) =>
    {
        using var document = JsonDocument.Parse(arguments);
        return registry.CallAsync(http, name, document.RootElement.Clone(), Ct);
    });

    private Task<IReadOnlyList<AdminTool>> VisibleAsync(ClaimsPrincipal user, bool writes = false) => InRequestAsync(user, (_, registry) => registry.VisibleAsync(user, writes));

    private Task<AdminToolPreviewOutcome> PreviewAsync(ClaimsPrincipal user, string name, string arguments) => InRequestAsync(user, (http, registry) =>
    {
        using var document = JsonDocument.Parse(arguments);
        return registry.PreviewAsync(http, name, document.RootElement.Clone(), Ct);
    });

    private List<FakeLogRecord> Refusals(ClaimsPrincipal user) =>
        [.. host.Logs.GetSnapshot().Where(r => r.Category == SecurityEvents.Category && r.Id.Id == 6006 && r.Message.Contains(SubjectOf(user), StringComparison.Ordinal))];

    // search_handbook is listed only while the handbook has live content (admin design §19.3), which this class's database never has;
    // HandbookSearchTests holds its policy table with content.
    private static IEnumerable<string> ExpectedTools(string role, bool writes = false) =>
        AdminToolRegistry.Tools.Where(t => (writes || t.Tier == AdminToolTier.Read) && role.Length > 0 && PermissionMatrix.Allows([role], AdminPolicies.Read) &&
                PermissionMatrix.Allows([role], t.Policy) && t.Name != AdminToolRegistry.SearchHandbook)
            .Select(t => t.Name).Order(StringComparer.Ordinal);

    [Fact]
    public async Task Visible_holds_exactly_the_tools_of_each_roles_policies_sorted_by_name()
    {
        foreach (var role in RagRoles.All.Append("").Append("not-a-rag-role"))
        {
            var visible = await VisibleAsync(User(role, "1000"));
            visible.Select(t => t.Name).ShouldBe(ExpectedTools(role == "not-a-rag-role" ? "" : role), $"role '{role}'");
        }

        (await VisibleAsync(User(RagRoles.Viewer))).Select(t => t.Name)
            .ShouldBe(
            [
                "get_assistant", "get_collection", "get_content_gaps", "get_object_costs", "get_overview", "get_run", "list_assistants", "list_collections", "list_runs",
                "list_sources",
            ]);
        (await VisibleAsync(User(RagRoles.DepartmentAdmin))).Select(t => t.Name).Order(StringComparer.Ordinal)
            .ShouldBe(DesignedTools.Where(t => t != AdminToolRegistry.SearchHandbook).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_rag_editor_gets_get_object_costs_and_not_get_cost_report_or_explain_access()
    {
        var seed = await SeedAsync();
        var visible = (await VisibleAsync(User(RagRoles.Editor, seed.Code))).Select(t => t.Name).ToList();
        visible.ShouldContain("get_object_costs");
        visible.ShouldNotContain("get_cost_report");
        visible.ShouldNotContain("explain_access");

        (await CallAsync(User(RagRoles.Editor, seed.Code), "get_object_costs", $$"""{ "kind": "assistant", "id": "{{seed.Demo}}" }""")).Succeeded.ShouldBeTrue();
        foreach (var (tool, arguments) in new[]
                 {
                     ("get_cost_report", "{}"),
                     ("explain_access", $$"""{ "clientId": "{{seed.Client}}", "assistantId": "{{seed.Demo}}", "subject": { "kind": "owui-user", "id": "u" } }"""),
                 })
        {
            var editor = User(RagRoles.Editor, seed.Code);
            (await CallAsync(editor, tool, arguments)).ShouldBe(AdminToolOutcome.Denied, tool);
            Refusals(editor).ShouldHaveSingleItem().Message.ShouldContain(AdminToolRegistry.RefusedPathPrefix + tool);
        }
    }

    [Fact]
    public async Task A_call_outside_the_visible_tools_is_denied_with_6006_and_inside_them_it_runs()
    {
        foreach (var role in RagRoles.All.Append(""))
        {
            foreach (var tool in AdminToolRegistry.Tools.Where(t => t.Tier == AdminToolTier.Read))
            {
                var user = User(role, "1000");
                var requiresId = tool.Parameters.TryGetProperty("required", out var required) && required.EnumerateArray().Any(r => r.ValueEquals("id"));
                var arguments = requiresId ? $$"""{ "id": "{{Guid.NewGuid()}}" }""" : "{}";
                var outcome = await CallAsync(user, tool.Name, arguments);
                if (ExpectedTools(role).Contains(tool.Name))
                {
                    outcome.Error.ShouldNotBe(AdminToolErrors.Denied, $"{role} {tool.Name}");
                    Refusals(user).ShouldBeEmpty();
                }
                else
                {
                    outcome.ShouldBe(AdminToolOutcome.Denied, $"{role} {tool.Name}");
                    var refusal = Refusals(user).ShouldHaveSingleItem();
                    refusal.Level.ShouldBe(LogLevel.Warning);
                    refusal.Message.ShouldContain(AdminToolRegistry.RefusedPathPrefix + tool.Name);
                }
            }
        }

        // An unknown name is refused for every role, and 6006 does not echo it.
        var admin = User(RagRoles.PlatformAdmin);
        (await CallAsync(admin, "delete_everything_marker")).ShouldBe(AdminToolOutcome.Denied);
        var unknown = Refusals(admin).ShouldHaveSingleItem();
        unknown.Message.ShouldContain(AdminToolRegistry.RefusedPathPrefix + AdminToolRegistry.UnknownToolName);
        unknown.Message.ShouldNotContain("delete_everything_marker");
        AdminToolOutcome.Denied.Result.Content.GetProperty("error").GetString().ShouldBe("denied");
        AdminToolOutcome.Denied.Result.Level.ShouldBe(Classification.Internal);
    }

    [Fact]
    public async Task Another_departments_id_is_not_found_as_the_route_answers_404()
    {
        var seed = await SeedAsync();
        var user = User(RagRoles.DepartmentAdmin, seed.Code);

        (await CallAsync(user, "get_assistant", $$"""{ "id": "{{seed.Foreign}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_assistant", $$"""{ "id": "{{Guid.NewGuid()}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_assistant", $$"""{ "id": "{{seed.Demo}}" }""")).Succeeded.ShouldBeTrue();
        (await CallAsync(User(RagRoles.DepartmentAdmin, "O" + seed.Code), "get_assistant", $$"""{ "id": "{{seed.Foreign}}" }""")).Succeeded.ShouldBeTrue();

        // The list holds the caller's departments only.
        var list = await CallAsync(user, "list_assistants", $$"""{ "q": "{{seed.Code}}" }""");
        list.Result.Content.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([seed.Demo, seed.Draft], ignoreOrder: true);
        Refusals(user).ShouldBeEmpty();

        // Knowledge bases: another department's own one and its sources are not found; one shared with the caller is read as
        // the shared summary (Get_collection_gives_a_department_it_is_shared_with_the_shared_summary_only), its sources not.
        var other = User(RagRoles.DepartmentAdmin, "O" + seed.Code);
        (await CallAsync(other, "get_collection", $$"""{ "id": "{{seed.Collection}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(other, "list_sources", $$"""{ "id": "{{seed.Collection}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_collection", $$"""{ "id": "{{Guid.NewGuid()}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "list_sources", $$"""{ "id": "{{seed.Shared}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "list_sources", $$"""{ "id": "{{seed.Collection}}" }""")).Succeeded.ShouldBeTrue();
        (await CallAsync(other, "get_collection", $$"""{ "id": "{{seed.Shared}}" }""")).Succeeded.ShouldBeTrue();
        var collections = await CallAsync(other, "list_collections", $$"""{ "view": "all", "q": "{{seed.Code}}" }""");
        collections.Result.Content.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("id").GetGuid()).ShouldBe([seed.Shared]);

        // Runs and content gaps: another department's source, run and assistant are not found, as an id that does not exist.
        (await CallAsync(other, "list_runs", $$"""{ "id": "{{seed.Source}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(other, "get_run", $$"""{ "id": "{{seed.Run}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(other, "get_content_gaps", $$"""{ "id": "{{seed.Demo}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_run", $$"""{ "id": "{{Guid.NewGuid()}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "list_runs", $$"""{ "id": "{{Guid.NewGuid()}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_content_gaps", $$"""{ "id": "{{seed.Foreign}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_run", $$"""{ "id": "{{seed.Run}}" }""")).Succeeded.ShouldBeTrue();
        (await CallAsync(user, "list_runs", $$"""{ "id": "{{seed.Source}}" }""")).Succeeded.ShouldBeTrue();
        (await CallAsync(user, "get_content_gaps", $$"""{ "id": "{{seed.Demo}}" }""")).Succeeded.ShouldBeTrue();

        // Costs and access: another department's assistant and knowledge base, and a department outside the caller's, are not
        // found; a knowledge base shared with the caller shows no cost (its owning department only, admin §8.6).
        (await CallAsync(other, "get_object_costs", $$"""{ "kind": "assistant", "id": "{{seed.Demo}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(other, "get_object_costs", $$"""{ "kind": "collection", "id": "{{seed.Collection}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_object_costs", $$"""{ "kind": "collection", "id": "{{seed.Shared}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_object_costs", $$"""{ "kind": "assistant", "id": "{{Guid.NewGuid()}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "get_cost_report", $$"""{ "departmentId": "{{seed.Elsewhere}}" }""")).ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(user, "explain_access", $$"""{ "clientId": "{{seed.Client}}", "assistantId": "{{seed.Foreign}}", "subject": { "kind": "owui-user", "id": "u" } }"""))
            .ShouldBe(AdminToolOutcome.NotFound);
        (await CallAsync(other, "get_object_costs", $$"""{ "kind": "collection", "id": "{{seed.Shared}}" }""")).Succeeded.ShouldBeTrue();
        (await CallAsync(user, "get_cost_report", $$"""{ "departmentId": "{{seed.Department}}" }""")).Succeeded.ShouldBeTrue();
        Refusals(user).ShouldBeEmpty();
        Refusals(other).ShouldBeEmpty();
    }

    [Fact]
    public void Every_tool_has_its_attribute_the_policy_of_the_routes_it_mirrors_and_a_row_in_the_design()
    {
        var endpoints = host.Factory.Services.GetRequiredService<EndpointDataSource>().Endpoints.OfType<RouteEndpoint>()
            .Where(e => e.Metadata.GetMetadata<IEndpointNameMetadata>() is not null)
            .ToLookup(e => e.Metadata.GetMetadata<IEndpointNameMetadata>()!.EndpointName, StringComparer.Ordinal);
        AdminToolRegistry.Tools.ShouldNotBeEmpty();
        AdminToolRegistry.Tools.Select(t => t.Name).ShouldBeUnique();
        foreach (var tool in AdminToolRegistry.Tools)
        {
            var attribute = tool.Method.GetCustomAttributes(typeof(AdminToolAttribute), inherit: false).OfType<AdminToolAttribute>().ShouldHaveSingleItem(tool.Name);
            attribute.Policy.ShouldBe(tool.Policy);
            (tool.Tier == AdminToolTier.Read ? DesignedTools : DesignedWriteTools).ShouldContain(tool.Name);
            tool.Mirrors.ShouldNotBeEmpty(tool.Name);
            foreach (var mirror in tool.Mirrors)
            {
                var endpoint = endpoints[mirror].ShouldHaveSingleItem($"{tool.Name} mirrors {mirror}");
                // The route's policies: the /api group's Read and its own, which is the tool's but for the one named exception.
                string[] policies = [.. endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>().Select(a => a.Policy).OfType<string>().Distinct()];
                var routePolicy = tool.Policy;
                if (PolicyExceptions.TryGetValue(tool.Name, out var exception))
                {
                    tool.Policy.ShouldBe(exception.Tool, tool.Name);
                    routePolicy = exception.Route;
                }

                policies.ShouldBe(new[] { AdminPolicies.Read, routePolicy }.Distinct(), ignoreOrder: true, $"{tool.Name} mirrors {mirror}");
            }

            tool.Parameters.GetProperty("additionalProperties").ValueKind.ShouldBe(JsonValueKind.False, tool.Name);
            tool.Description.ShouldNotBeNullOrWhiteSpace();
        }

        PolicyExceptions.Keys.ShouldBe([AdminToolRegistry.SearchHandbook]);
    }

    [Fact]
    public async Task With_writes_each_role_sees_the_write_tools_of_its_policies_and_a_preview_outside_them_is_denied_with_6006()
    {
        // §18.12's tools are all shipped, each at Edit as the route it mirrors (the route's policy is read from its metadata in
        // Every_tool_has_its_attribute_the_policy_of_the_routes_it_mirrors_and_a_row_in_the_design).
        AdminToolRegistry.Tools.Where(t => t.Tier == AdminToolTier.Write).Select(t => t.Name).ShouldBe(DesignedWriteTools, ignoreOrder: true);
        foreach (var role in RagRoles.All.Append("").Append("not-a-rag-role"))
        {
            var expected = ExpectedTools(role == "not-a-rag-role" ? "" : role, writes: true).ToList();
            (await VisibleAsync(User(role, "1000"), writes: true)).Select(t => t.Name).ShouldBe(expected, $"role '{role}'");
            foreach (var tool in DesignedWriteTools)
            {
                var user = User(role, "1000");
                var outcome = await PreviewAsync(user, tool, $$"""{ "id": "{{Guid.NewGuid()}}" }""");
                if (expected.Contains(tool))
                {
                    // Visible: the preview runs and the id is not found; no refusal.
                    outcome.Refusal.ShouldBe(AdminToolOutcome.NotFound, $"{role} {tool}");
                    Refusals(user).ShouldBeEmpty();
                }
                else
                {
                    outcome.Refusal.ShouldBe(AdminToolOutcome.Denied, $"{role} {tool}");
                    Refusals(user).ShouldHaveSingleItem().Message.ShouldContain(AdminToolRegistry.RefusedPathPrefix + tool);
                }

                outcome.Proposal.ShouldBeNull();
            }
        }

        // A viewer has none; an editor, a department admin and a platform admin have all five.
        (await VisibleAsync(User(RagRoles.Viewer, "1000"), writes: true)).Where(t => t.Tier == AdminToolTier.Write).ShouldBeEmpty();
        foreach (var role in new[] { RagRoles.Editor, RagRoles.DepartmentAdmin, RagRoles.PlatformAdmin })
        {
            (await VisibleAsync(User(role, "1000"), writes: true)).Where(t => t.Tier == AdminToolTier.Write).Select(t => t.Name).ShouldBe(DesignedWriteTools, ignoreOrder: true);
        }
    }

    [Fact]
    public async Task Invalid_arguments_give_the_fixed_result_and_are_not_logged()
    {
        // A department admin holds every tool, so each case reaches the schema.
        var user = User(RagRoles.DepartmentAdmin, "1000");
        string[][] cases =
        [
            ["get_overview", """{ "extra": "argument-marker-1" }"""],
            ["get_overview", """{ "limit": 51 }"""],
            ["get_overview", """{ "limit": 0 }"""],
            ["list_assistants", """{ "limit": "20" }"""],
            ["list_assistants", """{ "q": 7 }"""],
            ["list_assistants", """{ "q": "argument-marker-2", "page": 0 }"""],
            ["get_assistant", "{}"],
            ["get_assistant", """{ "id": "argument-marker-3" }"""],
            ["get_assistant", """{ "id": "019a0000-0000-7000-8000-000000001000", "q": "x" }"""],
            ["list_collections", """{ "view": "everything" }"""],
            ["list_collections", """{ "view": "mine", "department": "argument-marker-4" }"""],
            ["list_collections", """{ "page": 0 }"""],
            ["get_collection", """{ "id": "argument-marker-5" }"""],
            ["get_collection", """{ "id": "019a0000-0000-7000-8000-000000001000", "limit": 51 }"""],
            ["list_sources", "{}"],
            ["list_sources", """{ "id": "019a0000-0000-7000-8000-000000001000", "view": "all" }"""],
            ["list_runs", """{ "id": "019a0000-0000-7000-8000-000000001000", "after": "argument-marker-6" }"""],
            ["list_runs", """{ "id": "019a0000-0000-7000-8000-000000001000", "page": 2 }"""],
            ["get_run", """{ "id": "019a0000-0000-7000-8000-000000001000", "limit": 5 }"""],
            ["get_content_gaps", """{ "id": "019a0000-0000-7000-8000-000000001000", "from": "2025-13-01" }"""],
            ["get_content_gaps", """{ "id": "019a0000-0000-7000-8000-000000001000", "to": "01/03/2025" }"""],
            ["get_content_gaps", """{ "id": "019a0000-0000-7000-8000-000000001000", "from": "2025-03-01T00:00:00Z" }"""],
            // The route's own 400s, before it looks for the assistant: from after to, and a period longer than 400 days.
            ["get_content_gaps", """{ "id": "019a0000-0000-7000-8000-000000001000", "from": "2025-04-01", "to": "2025-03-01" }"""],
            ["get_content_gaps", """{ "id": "019a0000-0000-7000-8000-000000001000", "from": "2023-01-01", "to": "2025-03-01" }"""],
            ["get_object_costs", """{ "id": "019a0000-0000-7000-8000-000000001000" }"""],
            ["get_object_costs", """{ "kind": "source", "id": "019a0000-0000-7000-8000-000000001000" }"""],
            ["get_object_costs", """{ "kind": "assistant", "id": "019a0000-0000-7000-8000-000000001000", "granularity": "week" }"""],
            ["get_object_costs", """{ "kind": "collection", "id": "019a0000-0000-7000-8000-000000001000", "from": "2025-04-01", "to": "2025-03-01" }"""],
            ["get_object_costs", """{ "kind": "assistant", "id": "019a0000-0000-7000-8000-000000001000", "granularity": "month", "from": "2020-01-01", "to": "2025-03-01" }"""],
            ["get_cost_report", """{ "kind": "argument-marker-7" }"""],
            ["get_cost_report", """{ "departmentId": "argument-marker-8" }"""],
            ["get_cost_report", """{ "format": "csv" }"""],
            ["get_cost_report", """{ "from": "2025-04-01", "to": "2025-03-01" }"""],
            ["explain_access", """{ "clientId": "019a0000-0000-7000-8000-000000001000", "assistantId": "019a0000-0000-7000-8000-000000001000" }"""],
            ["explain_access", """{ "clientId": "019a0000-0000-7000-8000-000000001000", "assistantId": "019a0000-0000-7000-8000-000000001000", "subject": { "kind": "robot", "id": "u" } }"""],
            ["explain_access", """{ "clientId": "019a0000-0000-7000-8000-000000001000", "assistantId": "019a0000-0000-7000-8000-000000001000", "subject": { "kind": "key", "id": "" } }"""],
            ["explain_access", """{ "clientId": "019a0000-0000-7000-8000-000000001000", "assistantId": "019a0000-0000-7000-8000-000000001000", "subject": { "kind": "owui-user", "id": "u", "token": "argument-marker-9" } }"""],
            ["explain_access", """{ "clientId": "019a0000-0000-7000-8000-000000001000", "assistantId": "019a0000-0000-7000-8000-000000001000", "subject": { "kind": "owui-user", "id": "u" }, "action": "Delete" }"""],
            ["get_overview", "[]"],
            ["get_overview", "null"],
        ];
        foreach (var c in cases)
        {
            (await CallAsync(user, c[0], c[1])).ShouldBe(AdminToolOutcome.InvalidArguments, $"{c[0]} {c[1]}");
        }

        Refusals(user).ShouldBeEmpty();
        host.Logs.Text.ShouldNotContain("argument-marker");
        AdminToolOutcome.InvalidArguments.Result.Content.GetProperty("error").GetString().ShouldBe("invalid_arguments");
    }

    [Fact]
    public async Task Get_overview_holds_the_same_objects_and_figures_as_home()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>("/api/overview", Ct);
        var outcome = await CallAsync(User(RagRoles.DepartmentAdmin, seed.Code), "get_overview", """{ "limit": 50 }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;

        tool.GetProperty("hasCollections").GetBoolean().ShouldBe(route.GetProperty("hasCollections").GetBoolean());
        tool.GetProperty("needsEmbeddingProfile").GetBoolean().ShouldBe(route.GetProperty("needsEmbeddingProfile").GetBoolean());
        Items(tool, "setup").Select(s => $"{s.GetProperty("id")} {s.GetProperty("name")} {s.GetProperty("sources")} {s.GetProperty("published")} {s.GetProperty("available")}")
            .ShouldBe(route.GetProperty("setup").EnumerateArray()
                .Select(s => $"{s.GetProperty("collectionId")} {s.GetProperty("name")} {s.GetProperty("sources")} {s.GetProperty("published")} {s.GetProperty("available")}"));
        Items(tool, "setup").Select(s => s.GetProperty("id").GetGuid()).ShouldBe([seed.NewCollection]);
        Items(tool, "live").Select(l => $"{l.GetProperty("id")} {l.GetProperty("questions")} {l.GetProperty("notFound")} {l.GetProperty("thumbsUp")} {l.GetProperty("costUsd")}")
            .ShouldBe(route.GetProperty("live").EnumerateArray()
                .Select(l => $"{l.GetProperty("assistantId")} {l.GetProperty("questions")} {l.GetProperty("notFound")} {l.GetProperty("thumbsUp")} {l.GetProperty("costUsd")}"));
        Items(tool, "live").ShouldHaveSingleItem().GetProperty("questions").GetInt32().ShouldBe(5);
        Items(tool, "attention").Select(a => $"{a.GetProperty("kind")} {a.GetProperty("id")} {a.GetProperty("name")}")
            .ShouldBe(route.GetProperty("attention").EnumerateArray().Select(a => $"{a.GetProperty("kind")} {a.GetProperty("objectId")} {a.GetProperty("objectName")}"));
        var degraded = Items(tool, "attention").ShouldHaveSingleItem();
        degraded.GetProperty("kind").GetString().ShouldBe(AttentionKinds.RunDegraded);
        degraded.GetProperty("route").GetString().ShouldBe($"/runs/{seed.Run:D}");
        // The routes of a result, for the panel's link guard: route and objectRoute at any depth, each once; text is never read.
        AdminToolRegistry.Routes(tool).ShouldContain($"/runs/{seed.Run:D}");
        AdminToolRegistry.Routes(tool).ShouldContain($"/collections/{seed.NewCollection:D}");
        AdminToolRegistry.Routes(JsonSerializer.SerializeToElement(new { route = "/a", items = new object[] { new { objectRoute = "/b", route = "/a" }, new { route = "https://x.example/" } },
            report = "{\"route\":\"/c\"}", name = "/d" })).ShouldBe(["/a", "/b"]);
        // For the model: what the kind is about, and the source's own page beside the run's (a route is copied, never built).
        degraded.GetProperty("meaning").GetString()!.ShouldContain("finished with remarks");
        degraded.GetProperty("objectRoute").GetString().ShouldBe($"/sources/{degraded.GetProperty("id").GetGuid():D}");
        var health = tool.GetProperty("health");
        Items(health, "departments").Select(d => $"{d.GetProperty("id")} {d.GetProperty("runs")}")
            .ShouldBe(route.GetProperty("health").GetProperty("departments").EnumerateArray().Select(d => $"{d.GetProperty("departmentId")} {d.GetProperty("runs")}"));
        health.GetProperty("queue").ToString().ShouldBe(route.GetProperty("health").GetProperty("queue").ToString());

        // The public objects and the internal knowledge base of the checklist: internal; a link per object.
        outcome.Result.Level.ShouldBe(Classification.Internal);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/runs/{seed.Run:D}", $"/collections/{seed.NewCollection:D}", $"/assistants/{seed.Demo:D}"]);
    }

    [Fact]
    public async Task List_assistants_holds_the_same_objects_and_figures_as_the_list_and_cuts_to_the_limit()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Editor, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/assistants?q={seed.Code}&pageSize=50", Ct);
        var user = User(RagRoles.Editor, seed.Code);
        var outcome = await CallAsync(user, "list_assistants", $$"""{ "q": "{{seed.Code}}", "limit": 50 }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;

        static string Row(JsonElement a) => string.Join(' ', a.GetProperty("id"), a.GetProperty("name"), a.GetProperty("classification"), a.GetProperty("state"),
            a.GetProperty("publishedVersion"), a.GetProperty("model"), a.GetProperty("questions7d"),
            string.Join(',', a.GetProperty("collections").EnumerateArray().Select(c => $"{c.GetProperty("id")}={c.GetProperty("name")}")));
        tool.GetProperty("total").GetInt32().ShouldBe(route.GetProperty("total").GetInt32());
        tool.GetProperty("items").EnumerateArray().Select(Row).ShouldBe(route.GetProperty("items").EnumerateArray().Select(Row));
        tool.GetProperty("items").EnumerateArray().Select(a => a.GetProperty("route").GetString())
            .ShouldBe([$"/assistants/{seed.Demo:D}", $"/assistants/{seed.Draft:D}"]);
        outcome.Result.Level.ShouldBe(Classification.Internal);
        outcome.Result.Links.Select(l => l.Name).ShouldBe([$"Demo-assistent {seed.Code}", $"Utkast {seed.Code}"]);

        var cut = (await CallAsync(user, "list_assistants", $$"""{ "q": "{{seed.Code}}", "limit": 1, "page": 2 }""")).Result.Content;
        cut.GetProperty("total").GetInt32().ShouldBe(2);
        cut.GetProperty("page").GetInt32().ShouldBe(2);
        cut.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(seed.Draft);
    }

    [Fact]
    public async Task Get_assistant_holds_the_same_fields_as_the_assistant_with_its_instructions_cut()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var user = User(RagRoles.Viewer, seed.Code);
        foreach (var id in new[] { seed.Demo, seed.Draft })
        {
            var route = await client.GetFromJsonAsync<JsonElement>($"/api/assistants/{id}", Ct);
            var outcome = await CallAsync(user, "get_assistant", $$"""{ "id": "{{id}}" }""");
            outcome.Succeeded.ShouldBeTrue();
            var tool = outcome.Result.Content;
            foreach (var field in new[]
                     {
                         "id", "name", "slug", "description", "contactName", "contactEmail", "departmentId", "ownerTeamId", "classification", "historyMode",
                         "retentionDays", "state", "publishedVersion", "draft", "generalKnowledge", "usesTools", "gatewayKeyId", "rerankers", "maxAnswerTokens",
                         "updatedAt", "updatedBy",
                     })
            {
                tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
            }

            tool.GetProperty("audiences").EnumerateArray().Select(a => a.GetProperty("id").GetGuid())
                .ShouldBe(route.GetProperty("audienceClientIds").EnumerateArray().Select(a => a.GetGuid()));
            tool.GetProperty("route").GetString().ShouldBe($"/assistants/{id:D}");
            tool.TryGetProperty("version", out _).ShouldBeFalse();
        }

        var demo = await CallAsync(user, "get_assistant", $$"""{ "id": "{{seed.Demo}}" }""");
        var audience = demo.Result.Content.GetProperty("audiences").EnumerateArray().ShouldHaveSingleItem();
        (audience.GetProperty("id").GetGuid(), audience.GetProperty("name").GetString()).ShouldBe((seed.Client, $"Open WebUI {seed.Code}"));
        var published = demo.Result.Content.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem();
        (published.GetProperty("state").GetString(), published.GetProperty("instructions").GetString()).ShouldBe((AssistantVersionStates.Published, "Svara kort."));
        published.GetProperty("collections").EnumerateArray().ShouldHaveSingleItem().GetProperty("route").GetString().ShouldBe($"/collections/{seed.Collection:D}");
        demo.Result.Level.ShouldBe(Classification.Public);
        demo.Result.Links.Select(l => l.Route).ShouldBe([$"/assistants/{seed.Demo:D}", $"/collections/{seed.Collection:D}"]);

        var draft = await CallAsync(user, "get_assistant", $$"""{ "id": "{{seed.Draft}}" }""");
        var instructions = draft.Result.Content.GetProperty("versions").EnumerateArray().ShouldHaveSingleItem().GetProperty("instructions").GetString()!;
        instructions.ShouldStartWith(seed.LongPrompt[..AdminToolRegistry.MaxText]);
        instructions.ShouldEndWith($"\n[cut: {seed.LongPrompt.Length - AdminToolRegistry.MaxText} more characters]");
        draft.Result.Level.ShouldBe(Classification.Internal);
    }

    [Fact]
    public async Task List_collections_holds_the_same_objects_and_figures_as_the_list_in_each_view_and_cuts_to_the_limit()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var user = User(RagRoles.Viewer, seed.Code);

        static string Row(JsonElement c) => string.Join(' ', c.GetProperty("id"), c.GetProperty("name"), c.GetProperty("slug"), c.GetProperty("shared"),
            c.GetProperty("departmentName"), c.GetProperty("classification"), c.GetProperty("sharedWith"), c.GetProperty("contactName"), c.GetProperty("documentCount"),
            c.GetProperty("topics"), c.GetProperty("latestEvaluation"),
            c.GetProperty("lastRun").ValueKind == JsonValueKind.Null ? "-" : $"{c.GetProperty("lastRun").GetProperty("id")} {c.GetProperty("lastRun").GetProperty("state")}");
        foreach (var (view, expected) in new[]
                 {
                     ("mine", new[] { seed.NewCollection, seed.Collection }), ("shared", new[] { seed.Shared }), ("all", new[] { seed.Shared, seed.NewCollection, seed.Collection }),
                 })
        {
            var route = await client.GetFromJsonAsync<JsonElement>($"/api/collections?view={view}&q={seed.Code}&pageSize=50", Ct);
            var outcome = await CallAsync(user, "list_collections", $$"""{ "view": "{{view}}", "q": "{{seed.Code}}", "limit": 50 }""");
            outcome.Succeeded.ShouldBeTrue(view);
            var tool = outcome.Result.Content;
            tool.GetProperty("total").GetInt32().ShouldBe(route.GetProperty("total").GetInt32(), view);
            tool.GetProperty("view").GetString().ShouldBe(view);
            tool.GetProperty("items").EnumerateArray().Select(Row).ShouldBe(route.GetProperty("items").EnumerateArray().Select(Row), view);
            tool.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("id").GetGuid()).ShouldBe(expected, view);
            tool.GetProperty("items").EnumerateArray().Select(c => c.GetProperty("route").GetString()).ShouldBe(expected.Select(id => $"/collections/{id:D}"), view);
            outcome.Result.Links.Select(l => l.Route).ShouldBe(expected.Select(id => $"/collections/{id:D}"), view);
        }

        // Without view it lists the caller's own; the published one's latest run links to its page; a shared row has no run.
        var mine = await CallAsync(user, "list_collections", $$"""{ "q": "{{seed.Code}}" }""");
        mine.Result.Content.GetProperty("view").GetString().ShouldBe("mine");
        var published = mine.Result.Content.GetProperty("items").EnumerateArray().Single(c => c.GetProperty("id").GetGuid() == seed.Collection);
        (published.GetProperty("lastRun").GetProperty("id").GetGuid(), published.GetProperty("lastRun").GetProperty("route").GetString())
            .ShouldBe((seed.Run, $"/runs/{seed.Run:D}"));
        mine.Result.Level.ShouldBe(Classification.Internal);
        var shared = (await CallAsync(user, "list_collections", """{ "view": "shared" }""")).Result.Content.GetProperty("items").EnumerateArray()
            .Single(c => c.GetProperty("id").GetGuid() == seed.Shared);
        (shared.GetProperty("shared").GetBoolean(), shared.GetProperty("lastRun").ValueKind).ShouldBe((true, JsonValueKind.Null));

        // The level is the highest of the rows returned: the last page holds only the public one.
        var cut = await CallAsync(user, "list_collections", $$"""{ "view": "all", "q": "{{seed.Code}}", "limit": 1, "page": 3 }""");
        cut.Result.Content.GetProperty("total").GetInt32().ShouldBe(3);
        cut.Result.Content.GetProperty("page").GetInt32().ShouldBe(3);
        cut.Result.Content.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(seed.Collection);
        cut.Result.Level.ShouldBe(Classification.Public);
    }

    [Fact]
    public async Task Get_collection_holds_the_same_fields_as_the_collection_with_the_assistants_that_link_it()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Editor, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{seed.Collection}", Ct);
        var outcome = await CallAsync(User(RagRoles.Editor, seed.Code), "get_collection", $$"""{ "id": "{{seed.Collection}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        foreach (var field in new[]
                 {
                     "id", "name", "slug", "shared", "departmentId", "ownerTeamId", "classification", "embeddingProfileId", "retrievalSettings", "publishedAt", "sharedWith",
                     "sharedWithDepartmentIds", "contactName", "contactEmail", "documentCount", "updatedAt", "updatedBy", "gatewayKeyId",
                 })
        {
            tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
        }

        tool.GetProperty("route").GetString().ShouldBe($"/collections/{seed.Collection:D}");
        tool.TryGetProperty("version", out _).ShouldBeFalse();
        var usedBy = tool.GetProperty("usedBy");
        usedBy.GetProperty("total").GetInt32().ShouldBe(route.GetProperty("usedBy").GetArrayLength());
        usedBy.GetProperty("items").EnumerateArray().Select(u => $"{u.GetProperty("id")} {u.GetProperty("name")} {u.GetProperty("published")} {u.GetProperty("draft")}")
            .ShouldBe(route.GetProperty("usedBy").EnumerateArray().Select(u => $"{u.GetProperty("id")} {u.GetProperty("name")} {u.GetProperty("published")} {u.GetProperty("draft")}"));
        usedBy.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("route").GetString().ShouldBe($"/assistants/{seed.Demo:D}");
        outcome.Result.Level.ShouldBe(Classification.Public);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/collections/{seed.Collection:D}", $"/assistants/{seed.Demo:D}"]);
    }

    [Fact]
    public async Task Get_collection_gives_a_department_it_is_shared_with_the_shared_summary_only()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{seed.Shared}", Ct);
        var outcome = await CallAsync(User(RagRoles.DepartmentAdmin, seed.Code), "get_collection", $$"""{ "id": "{{seed.Shared}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        foreach (var field in new[]
                 {
                     "id", "name", "slug", "shared", "departmentId", "departmentName", "classification", "publishedAt", "sharedWith", "contactName", "contactEmail",
                     "documentCount", "topics", "lastRun", "latestEvaluation",
                 })
        {
            tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
        }

        tool.GetProperty("shared").GetBoolean().ShouldBeTrue();
        tool.GetProperty("contactName").GetString().ShouldBe($"Kontakt {seed.Code}");
        // Nothing the owner sees beyond the summary: neither the route nor the tool holds the settings, the share list, the key or the users.
        foreach (var field in new[] { "retrievalSettings", "sharedWithDepartmentIds", "embeddingProfileId", "gatewayKeyId", "usedBy", "ownerTeamId", "updatedBy" })
        {
            route.TryGetProperty(field, out _).ShouldBeFalse(field);
            tool.TryGetProperty(field, out _).ShouldBeFalse(field);
        }

        outcome.Result.Level.ShouldBe(Classification.Internal);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/collections/{seed.Shared:D}"]);

        // The owning department reads the same knowledge base in full.
        var owner = (await CallAsync(User(RagRoles.DepartmentAdmin, "O" + seed.Code), "get_collection", $$"""{ "id": "{{seed.Shared}}" }""")).Result.Content;
        owner.GetProperty("shared").GetBoolean().ShouldBeFalse();
        owner.TryGetProperty("retrievalSettings", out _).ShouldBeTrue();
        owner.GetProperty("sharedWithDepartmentIds").GetArrayLength().ShouldBe(1);
    }

    [Fact]
    public async Task List_sources_holds_the_same_objects_and_figures_as_the_sources_and_cuts_to_the_limit()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{seed.Collection}/sources", Ct);
        var user = User(RagRoles.Viewer, seed.Code);
        var outcome = await CallAsync(user, "list_sources", $$"""{ "id": "{{seed.Collection}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;

        static string Row(JsonElement s) => string.Join(' ', s.GetProperty("id"), s.GetProperty("name"), s.GetProperty("type"), s.GetProperty("classification"),
            s.GetProperty("state"), s.GetProperty("documents"),
            s.GetProperty("lastRun").ValueKind == JsonValueKind.Null ? "-" : $"{s.GetProperty("lastRun").GetProperty("id")} {s.GetProperty("lastRun").GetProperty("state")}");
        tool.GetProperty("total").GetInt32().ShouldBe(route.GetArrayLength());
        tool.GetProperty("items").EnumerateArray().Select(Row).ShouldBe(route.EnumerateArray().Select(Row));
        tool.GetProperty("items").EnumerateArray().Select(s => s.GetProperty("route").GetString()).ShouldBe([$"/sources/{seed.Archive:D}", $"/sources/{seed.Source:D}"]);
        var synced = tool.GetProperty("items").EnumerateArray().Single(s => s.GetProperty("id").GetGuid() == seed.Source).GetProperty("lastRun");
        (synced.GetProperty("id").GetGuid(), synced.GetProperty("route").GetString(), synced.GetProperty("state").GetString())
            .ShouldBe((seed.Run, $"/runs/{seed.Run:D}", RunStates.Degraded));
        outcome.Result.Level.ShouldBe(Classification.Public);
        outcome.Result.Links.Select(l => l.Name).ShouldBe([$"Arkiv {seed.Code}", $"Sidor {seed.Code}"]);

        var cut = (await CallAsync(user, "list_sources", $$"""{ "id": "{{seed.Collection}}", "limit": 1 }""")).Result.Content;
        cut.GetProperty("total").GetInt32().ShouldBe(2);
        cut.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(seed.Archive);
    }

    private static string RunFields(JsonElement r) => string.Join(' ', r.GetProperty("id"), r.GetProperty("kind"), r.GetProperty("trigger"), r.GetProperty("state"),
        r.GetProperty("phase"), r.GetProperty("added"), r.GetProperty("updated"), r.GetProperty("unchanged"), r.GetProperty("deleted"), r.GetProperty("failed"),
        r.GetProperty("proposedDeletions"), r.GetProperty("costUsd"), r.GetProperty("startedAt"), r.GetProperty("finishedAt"), r.GetProperty("progress"));

    [Fact]
    public async Task List_runs_holds_the_same_runs_as_the_source_s_runs_and_pages_by_the_route_s_cursor()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var user = User(RagRoles.Viewer, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.Source}/runs", Ct);
        var outcome = await CallAsync(user, "list_runs", $$"""{ "id": "{{seed.Source}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        tool.GetProperty("items").EnumerateArray().Select(RunFields).ShouldBe(route.GetProperty("items").EnumerateArray().Select(RunFields));
        tool.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("route").GetString()).ShouldBe([$"/runs/{seed.Run:D}", $"/runs/{seed.OlderRun:D}"]);
        (tool.GetProperty("next").ValueKind, route.GetProperty("next").ValueKind).ShouldBe((JsonValueKind.Null, JsonValueKind.Null));
        (tool.GetProperty("source").GetProperty("route").GetString(), tool.GetProperty("source").GetProperty("name").GetString())
            .ShouldBe(($"/sources/{seed.Source:D}", $"Sidor {seed.Code}"));
        tool.GetProperty("collection").GetProperty("id").GetGuid().ShouldBe(seed.Collection);
        outcome.Result.Level.ShouldBe(Classification.Public);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/sources/{seed.Source:D}", $"/collections/{seed.Collection:D}"]);

        // limit is the route's page size and next its cursor.
        var first = (await CallAsync(user, "list_runs", $$"""{ "id": "{{seed.Source}}", "limit": 1 }""")).Result.Content;
        var routeFirst = await client.GetFromJsonAsync<JsonElement>($"/api/sources/{seed.Source}/runs?limit=1", Ct);
        first.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(seed.Run);
        first.GetProperty("next").GetGuid().ShouldBe(routeFirst.GetProperty("next").GetGuid());
        var second = (await CallAsync(user, "list_runs", $$"""{ "id": "{{seed.Source}}", "limit": 1, "after": "{{first.GetProperty("next").GetGuid()}}" }""")).Result.Content;
        second.GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("id").GetGuid().ShouldBe(seed.OlderRun);
        second.GetProperty("next").ValueKind.ShouldBe(JsonValueKind.Null);

        // A cursor that is not one of the source's runs is the route's 400.
        (await CallAsync(user, "list_runs", $$"""{ "id": "{{seed.Source}}", "after": "{{Guid.NewGuid()}}" }""")).ShouldBe(AdminToolOutcome.InvalidArguments);
    }

    [Fact]
    public async Task Get_run_holds_the_same_fields_as_the_run_with_its_report_cut()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var user = User(RagRoles.Viewer, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/runs/{seed.Run}", Ct);
        var outcome = await CallAsync(user, "get_run", $$"""{ "id": "{{seed.Run}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        RunFields(tool.GetProperty("run")).ShouldBe(RunFields(route.GetProperty("run")));
        tool.GetProperty("run").GetProperty("route").GetString().ShouldBe($"/runs/{seed.Run:D}");
        foreach (var field in new[] { "pipelineVersionId", "scheduledFor", "canContinue" })
        {
            tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
        }

        (tool.GetProperty("continuesRun").ValueKind, route.GetProperty("continuesRunId").ValueKind).ShouldBe((JsonValueKind.Null, JsonValueKind.Null));
        tool.GetProperty("source").GetProperty("id").GetGuid().ShouldBe(route.GetProperty("sourceId").GetGuid());
        (tool.GetProperty("collection").GetProperty("id").GetGuid(), tool.GetProperty("collection").GetProperty("route").GetString())
            .ShouldBe((seed.Collection, $"/collections/{seed.Collection:D}"));

        // The report is the stored JSON text cut at 8,000 characters; the route returns it whole.
        await using var db = TestPostgres.Context(database.Connection(null));
        var stored = await db.Runs.Where(r => r.Id == seed.Run).Select(r => r.Report).SingleAsync(Ct);
        stored!.Length.ShouldBeGreaterThan(AdminToolRegistry.MaxText);
        tool.GetProperty("report").GetString().ShouldBe(AdminToolRegistry.Cut(stored));
        tool.GetProperty("report").GetString()!.ShouldEndWith($"\n[cut: {stored.Length - AdminToolRegistry.MaxText} more characters]");
        route.GetProperty("report").GetProperty("demote").GetArrayLength().ShouldBe(300);

        outcome.Result.Level.ShouldBe(Classification.Public);
        outcome.Result.Links.Select(l => (l.Name, l.Route)).ShouldBe(
        [
            ($"Sidor {seed.Code}", $"/runs/{seed.Run:D}"), ($"Sidor {seed.Code}", $"/sources/{seed.Source:D}"),
            ($"Umeå kommun – exempel {seed.Code}", $"/collections/{seed.Collection:D}"),
        ]);

        // A run without a report has none.
        (await CallAsync(user, "get_run", $$"""{ "id": "{{seed.OlderRun}}" }""")).Result.Content.GetProperty("report").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task Get_run_leaves_the_failures_example_urls_out_and_keeps_their_counts_and_the_other_sections()
    {
        var seed = await SeedAsync();
        var user = User(RagRoles.Viewer, seed.Code);
        var examples = string.Join(", ", Enumerable.Range(1, 10).Select(i => $"\"https://www.umea.se/fel/{i}\""));
        var run = new Run
        {
            SourceId = seed.Source, Classification = Classification.Public, Kind = "sync", Trigger = "manual", State = RunStates.AwaitingDeletionConfirmation,
            StartedAt = DateTimeOffset.UtcNow.AddMinutes(-30), FinishedAt = DateTimeOffset.UtcNow.AddMinutes(-1),
            Report = $$"""
                {
                  "failures": {
                    "byReason": [
                      { "outcome": "failed", "reason": "http.403", "count": 14, "examples": [{{examples}}] },
                      { "outcome": "blocked", "reason": "egress.blocked", "count": 1, "examples": ["https://www.umea.se/fel/intern"] }
                    ],
                    "brokenLinks": { "count": 12, "examples": [{{examples}}] }
                  },
                  "traps": { "calendar": { "count": 7, "example": "https://www.umea.se/kalender?d=1" } },
                  "summary": { "lastmodSkipped": 4 },
                  "deletions": { "http.404": { "pending": 3, "applied": 0, "confirmed": 0, "rejected": 0, "dropped": 0, "superseded": 0 } }
                }
                """,
        };
        await using (var db = TestPostgres.Context(database.Connection(null)))
        {
            db.Runs.Add(run);
            await db.SaveChangesAsync(Ct);
        }

        var outcome = await CallAsync(user, "get_run", $$"""{ "id": "{{run.Id}}" }""");

        outcome.Succeeded.ShouldBeTrue();
        var text = outcome.Result.Content.GetProperty("report").GetString()!;
        text.ShouldNotContain("/fel/");
        var report = JsonNode.Parse(text)!;
        var stored = JsonNode.Parse(run.Report)!;
        var failures = report["failures"]!;
        failures["byReason"]!.AsArray().Select(e => (e!["outcome"]!.GetValue<string>(), e["reason"]!.GetValue<string>(), e["count"]!.GetValue<int>(),
            e.AsObject().ContainsKey("examples"))).ShouldBe([("failed", "http.403", 14, false), ("blocked", "egress.blocked", 1, false)]);
        failures["brokenLinks"]!["count"]!.GetValue<int>().ShouldBe(12);
        failures["brokenLinks"]!.AsObject().ContainsKey("examples").ShouldBeFalse();
        foreach (var section in new[] { "traps", "summary", "deletions" })
        {
            JsonNode.DeepEquals(report[section], stored[section]).ShouldBeTrue(section);
        }
    }

    [Fact]
    public async Task Get_content_gaps_holds_the_same_report_as_the_gap_route_and_cuts_to_the_limit()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var user = User(RagRoles.Viewer, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>($"/api/assistants/{seed.Demo}/gaps", Ct);
        var outcome = await CallAsync(user, "get_content_gaps", $$"""{ "id": "{{seed.Demo}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        foreach (var field in new[] { "from", "to", "turns", "notFound", "answeredGeneral" })
        {
            tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
        }

        (tool.GetProperty("turns").GetInt64(), tool.GetProperty("notFound").GetInt64(), tool.GetProperty("answeredGeneral").GetInt64()).ShouldBe((5L, 6L, 1L));
        static string Row(JsonElement r) => string.Join(' ', r.GetProperty("collectionId"), r.GetProperty("collectionName"), r.GetProperty("documentId"),
            r.GetProperty("documentTitle"), r.GetProperty("noHit"), r.GetProperty("deleted"), r.GetProperty("notShared"), r.GetProperty("canOpen"), r.GetProperty("notFound"),
            r.GetProperty("answeredGeneral"));
        var documents = tool.GetProperty("documents");
        documents.GetProperty("total").GetInt32().ShouldBe(route.GetProperty("documents").GetArrayLength());
        documents.GetProperty("items").EnumerateArray().Select(Row).ShouldBe(route.GetProperty("documents").EnumerateArray().Select(Row));
        // Most first: the document (4), no hit (2), the shared knowledge base's document that is gone (1); only the own knowledge base opens.
        documents.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("documentId").GetGuid()).Take(2).ShouldBe([seed.Document, Guid.Empty]);
        documents.GetProperty("items").EnumerateArray().Select(r => r.GetProperty("collectionRoute").GetString())
            .ShouldBe([$"/collections/{seed.Collection:D}", null, null]);
        documents.GetProperty("items")[2].GetProperty("collectionName").GetString().ShouldBe($"Delad {seed.Code}");
        tool.GetProperty("assistant").GetProperty("route").GetString().ShouldBe($"/assistants/{seed.Demo:D}?tab=quality");

        // The public assistant and its knowledge base, and the internal shared one named in a row.
        outcome.Result.Level.ShouldBe(Classification.Internal);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/assistants/{seed.Demo:D}?tab=quality", $"/collections/{seed.Collection:D}"]);

        var cut = await CallAsync(user, "get_content_gaps", $$"""{ "id": "{{seed.Demo}}", "limit": 1 }""");
        cut.Result.Content.GetProperty("documents").GetProperty("total").GetInt32().ShouldBe(3);
        cut.Result.Content.GetProperty("documents").GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("documentId").GetGuid().ShouldBe(seed.Document);
        cut.Result.Level.ShouldBe(Classification.Public);

        // An explicit period as the route takes it: one that ends before yesterday holds nothing.
        var day = StockholmTime.DayOf(DateTimeOffset.UtcNow).AddDays(-3).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
        var routeEarlier = await client.GetFromJsonAsync<JsonElement>($"/api/assistants/{seed.Demo}/gaps?from={day}&to={day}", Ct);
        var earlier = (await CallAsync(user, "get_content_gaps", $$"""{ "id": "{{seed.Demo}}", "from": "{{day}}", "to": "{{day}}" }""")).Result.Content;
        (earlier.GetProperty("from").GetString(), earlier.GetProperty("turns").GetInt64(), earlier.GetProperty("documents").GetProperty("total").GetInt32())
            .ShouldBe((day, routeEarlier.GetProperty("turns").GetInt64(), 0));
    }

    private static string CostFields(JsonElement r) => string.Join(' ', r.GetProperty("period"), r.GetProperty("step"), r.GetProperty("clientId"), r.GetProperty("clientName"),
        r.GetProperty("calls"), r.GetProperty("inputTokens"), r.GetProperty("cachedInputTokens"), r.GetProperty("outputTokens"), r.GetProperty("costUsd"),
        r.GetProperty("estimatedCostUsd"), r.GetProperty("estimatedCalls"));

    [Fact]
    public async Task Get_object_costs_holds_the_same_cost_as_the_assistant_and_knowledge_base_cost_routes_and_cuts_to_the_limit()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.Viewer, seed.Code);
        var user = User(RagRoles.Viewer, seed.Code);

        var route = await client.GetFromJsonAsync<JsonElement>($"/api/assistants/{seed.Demo}/costs", Ct);
        var outcome = await CallAsync(user, "get_object_costs", $$"""{ "kind": "assistant", "id": "{{seed.Demo}}" }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        foreach (var field in new[] { "from", "to", "granularity", "totals" })
        {
            tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
        }

        tool.GetProperty("rows").GetProperty("total").GetInt32().ShouldBe(2);
        tool.GetProperty("rows").GetProperty("items").EnumerateArray().Select(CostFields).ShouldBe(route.GetProperty("rows").EnumerateArray().Select(CostFields));
        static string Outcome(JsonElement o) => string.Join(' ', o.GetProperty("period"), o.GetProperty("outcome"), o.GetProperty("clientName"), o.GetProperty("turns"),
            o.GetProperty("costUsd"));
        tool.GetProperty("outcomes").GetProperty("items").EnumerateArray().Select(Outcome).ShouldBe(route.GetProperty("outcomes").EnumerateArray().Select(Outcome));
        tool.GetProperty("outcomes").GetProperty("total").GetInt32().ShouldBe(1);
        tool.GetProperty("totals").GetProperty("costUsd").GetDecimal().ShouldBe(0.30m);
        (tool.GetProperty("kind").GetString(), tool.GetProperty("target").GetProperty("route").GetString()).ShouldBe(("assistant", $"/assistants/{seed.Demo:D}?tab=usage"));
        // Cost figures are internal; the public assistant does not lower them.
        outcome.Result.Level.ShouldBe(Classification.Internal);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/assistants/{seed.Demo:D}?tab=usage"]);

        var cut = (await CallAsync(user, "get_object_costs", $$"""{ "kind": "assistant", "id": "{{seed.Demo}}", "limit": 1 }""")).Result.Content;
        cut.GetProperty("rows").GetProperty("total").GetInt32().ShouldBe(2);
        cut.GetProperty("rows").GetProperty("items").GetArrayLength().ShouldBe(1);
        cut.GetProperty("totals").GetProperty("costUsd").GetDecimal().ShouldBe(0.30m);

        // By month, as the route takes it.
        var month = await client.GetFromJsonAsync<JsonElement>($"/api/assistants/{seed.Demo}/costs?granularity=month", Ct);
        var byMonth = (await CallAsync(user, "get_object_costs", $$"""{ "kind": "assistant", "id": "{{seed.Demo}}", "granularity": "month" }""")).Result.Content;
        byMonth.GetProperty("rows").GetProperty("items").EnumerateArray().Select(CostFields).ShouldBe(month.GetProperty("rows").EnumerateArray().Select(CostFields));

        var kbRoute = await client.GetFromJsonAsync<JsonElement>($"/api/collections/{seed.Collection}/costs", Ct);
        var kb = await CallAsync(user, "get_object_costs", $$"""{ "kind": "collection", "id": "{{seed.Collection}}" }""");
        kb.Succeeded.ShouldBeTrue();
        kb.Result.Content.GetProperty("totals").ToString().ShouldBe(kbRoute.GetProperty("totals").ToString());
        kb.Result.Content.GetProperty("rows").GetProperty("items").EnumerateArray().Select(CostFields).ShouldBe(kbRoute.GetProperty("rows").EnumerateArray().Select(CostFields));
        kb.Result.Content.GetProperty("outcomes").ValueKind.ShouldBe(JsonValueKind.Null);
        kb.Result.Content.GetProperty("target").GetProperty("route").GetString().ShouldBe($"/collections/{seed.Collection:D}?tab=overview");
        kb.Result.Level.ShouldBe(Classification.Internal);

        // The department a knowledge base is shared with gets no cost from the route either.
        (await client.GetAsync($"/api/collections/{seed.Shared}/costs", Ct)).StatusCode.ShouldBe(System.Net.HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Get_cost_report_holds_the_same_rows_and_totals_as_the_cost_report_and_cuts_to_the_limit()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        var user = User(RagRoles.DepartmentAdmin, seed.Code);
        var route = await client.GetFromJsonAsync<JsonElement>("/api/costs", Ct);
        var outcome = await CallAsync(user, "get_cost_report", """{ "limit": 50 }""");
        outcome.Succeeded.ShouldBeTrue();
        var tool = outcome.Result.Content;
        foreach (var field in new[] { "from", "to", "granularity", "totals" })
        {
            tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), field);
        }

        static string Row(JsonElement r) => string.Join(' ', r.GetProperty("period"), r.GetProperty("departmentId"), r.GetProperty("departmentName"), r.GetProperty("kind"),
            r.GetProperty("objectId"), r.GetProperty("objectName"), r.GetProperty("deleted"), CostFields(r));
        tool.GetProperty("rows").GetProperty("items").EnumerateArray().Select(Row).ShouldBe(route.GetProperty("rows").EnumerateArray().Select(Row));
        tool.GetProperty("rows").GetProperty("total").GetInt32().ShouldBe(3);
        tool.GetProperty("route").GetString().ShouldBe("/costs");
        // Only the caller's department: the shared knowledge base's cost is the other department's.
        tool.GetProperty("rows").GetProperty("items").EnumerateArray().Select(r => r.GetProperty("objectId").GetGuid()).Distinct()
            .ShouldBe([seed.Demo, seed.Collection], ignoreOrder: true);
        tool.GetProperty("rows").GetProperty("items").EnumerateArray().Select(r => r.GetProperty("objectRoute").GetString()).Distinct()
            .ShouldBe([$"/assistants/{seed.Demo:D}?tab=usage", $"/collections/{seed.Collection:D}?tab=overview"], ignoreOrder: true);
        outcome.Result.Level.ShouldBe(Classification.Internal);
        outcome.Result.Links.Select(l => l.Route).ShouldBe([$"/assistants/{seed.Demo:D}?tab=usage", $"/collections/{seed.Collection:D}?tab=overview"], ignoreOrder: true);

        // The route's filters: one kind, one department.
        var kbRoute = await client.GetFromJsonAsync<JsonElement>($"/api/costs?kind=collection&departmentId={seed.Department}", Ct);
        var kb = (await CallAsync(user, "get_cost_report", $$"""{ "kind": "collection", "departmentId": "{{seed.Department}}" }""")).Result.Content;
        kb.GetProperty("rows").GetProperty("items").EnumerateArray().Select(Row).ShouldBe(kbRoute.GetProperty("rows").EnumerateArray().Select(Row));
        kb.GetProperty("rows").GetProperty("items").EnumerateArray().ShouldHaveSingleItem().GetProperty("objectId").GetGuid().ShouldBe(seed.Collection);

        // limit cuts the rows, never the totals.
        var cut = (await CallAsync(user, "get_cost_report", """{ "limit": 1 }""")).Result.Content;
        cut.GetProperty("rows").GetProperty("total").GetInt32().ShouldBe(3);
        cut.GetProperty("rows").GetProperty("items").GetArrayLength().ShouldBe(1);
        cut.GetProperty("totals").ToString().ShouldBe(route.GetProperty("totals").ToString());
    }

    [Fact]
    public async Task Explain_access_holds_the_same_explanation_as_the_route()
    {
        var seed = await SeedAsync();
        using var client = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, seed.Code);
        var user = User(RagRoles.DepartmentAdmin, seed.Code);
        var asks = new[]
        {
            (Client: seed.Client, Subject: new Dictionary<string, object> { ["kind"] = "owui-user", ["id"] = "owui-explain" }, Action: (string?)null),
            (Client: seed.Client, Subject: new Dictionary<string, object> { ["kind"] = "entra-user", ["id"] = "o-explain", ["groups"] = new[] { "g1" } }, Action: "Search"),
            (Client: Guid.NewGuid(), Subject: new Dictionary<string, object> { ["kind"] = "owui-user", ["id"] = "owui-explain" }, Action: null),
        };
        foreach (var ask in asks)
        {
            var body = new Dictionary<string, object> { ["clientId"] = ask.Client, ["assistantId"] = seed.Demo, ["subject"] = ask.Subject };
            if (ask.Action is not null)
            {
                body["action"] = ask.Action;
            }

            using var response = await client.PostAsJsonAsync("/api/access/explain", body, Ct);
            response.EnsureSuccessStatusCode();
            var route = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var outcome = await CallAsync(user, "explain_access", JsonSerializer.Serialize(body));
            outcome.Succeeded.ShouldBeTrue();
            var tool = outcome.Result.Content;
            foreach (var field in new[] { "allowed", "step", "reason", "status", "effectiveLevel", "maxResidency", "configVersion" })
            {
                tool.GetProperty(field).ToString().ShouldBe(route.GetProperty(field).ToString(), $"{ask.Client} {field}");
            }

            tool.GetProperty("action").GetString().ShouldBe(ask.Action ?? "Chat");
            (tool.GetProperty("assistant").GetProperty("id").GetGuid(), tool.GetProperty("assistant").GetProperty("route").GetString())
                .ShouldBe((seed.Demo, $"/assistants/{seed.Demo:D}?tab=access"));
            // The subject's id is not echoed.
            tool.ToString().ShouldNotContain("-explain");
            outcome.Result.Level.ShouldBe(Classification.Public);
        }

        var known = (await CallAsync(user, "explain_access", $$"""{ "clientId": "{{seed.Client}}", "assistantId": "{{seed.Demo}}", "subject": { "kind": "owui-user", "id": "u" } }""")).Result;
        known.Content.GetProperty("client").GetProperty("name").GetString().ShouldBe($"Open WebUI {seed.Code}");
        var unknown = (await CallAsync(user, "explain_access", $$"""{ "clientId": "{{Guid.NewGuid()}}", "assistantId": "{{seed.Demo}}", "subject": { "kind": "owui-user", "id": "u" } }""")).Result;
        unknown.Content.GetProperty("client").ValueKind.ShouldBe(JsonValueKind.Null);

        // A key subject whose id is no key id is the route's 400.
        (await CallAsync(user, "explain_access", $$"""{ "clientId": "{{seed.Client}}", "assistantId": "{{seed.Demo}}", "subject": { "kind": "key", "id": "not-a-key" } }"""))
            .ShouldBe(AdminToolOutcome.InvalidArguments);
    }

    private static JsonElement.ArrayEnumerator Items(JsonElement content, string list) => content.GetProperty(list).GetProperty("items").EnumerateArray();
}

/// <summary>The registry's rules that need no host: a tool's method needs its attribute, the level, the cut of long text.</summary>
public sealed class AdminToolDefinitionTests
{
    [Fact]
    public void A_registered_method_without_the_attribute_or_with_an_open_schema_is_refused()
    {
        const string closed = """{ "type": "object", "properties": {}, "additionalProperties": false }""";
        var missing = Should.Throw<InvalidOperationException>(() => AdminTool.Of("unmarked", "A method without [AdminTool].", closed, Unmarked));
        missing.Message.ShouldContain("[AdminTool]");
        Should.Throw<InvalidOperationException>(() => AdminTool.Of("lambda", "A lambda's method has no attribute.", closed, (_, _) => Unmarked(null!, default)));
        Should.Throw<InvalidOperationException>(() => AdminTool.Of("open", "An open schema.", """{ "type": "object", "properties": {} }""", Marked));
        Should.Throw<InvalidOperationException>(() => AdminTool.Of("Not A Name", "A bad name.", closed, Marked));
        AdminTool.Of("marked", "A marked method.", closed, Marked).Policy.ShouldBe(AdminPolicies.Read);
    }

    private static Task<AdminToolResult> Unmarked(AdminToolCall call, CancellationToken ct) => throw new InvalidOperationException("Never called.");

    [AdminTool(AdminPolicies.Read, "GetOverview")]
    private static Task<AdminToolResult> Marked(AdminToolCall call, CancellationToken ct) => throw new InvalidOperationException("Never called.");

    [Fact]
    public void The_registry_holds_its_tools_on_their_marked_methods()
    {
        AdminToolRegistry.Tools.Select(t => t.Name).ShouldBe(
            [
                "get_overview", "list_assistants", "get_assistant", "list_collections", "get_collection", "list_sources", "list_runs", "get_run", "get_content_gaps",
                "get_object_costs", "get_cost_report", "explain_access", "search_handbook", "pause_source", "resume_source", "sync_source", "cancel_run",
                "save_assistant_draft",
            ]);
        foreach (var tool in AdminToolRegistry.Tools)
        {
            tool.Method.GetCustomAttributes(typeof(AdminToolAttribute), inherit: false).ShouldHaveSingleItem(tool.Name);
            // §18.4's policies: Manage for the cost report and explain access, Read for the rest; §18.12's write tools: Edit.
            var write = tool.Name is "pause_source" or "resume_source" or "sync_source" or "cancel_run" or "save_assistant_draft";
            var policy = write ? AdminPolicies.Edit : tool.Name is "get_cost_report" or "explain_access" ? AdminPolicies.Manage : AdminPolicies.Read;
            (tool.Policy, tool.Tier, tool.Parameters.GetProperty("additionalProperties").ValueKind)
                .ShouldBe((policy, write ? AdminToolTier.Write : AdminToolTier.Read, JsonValueKind.False), tool.Name);
        }

        AdminToolRegistry.Tools.Single(t => t.Name == "get_overview").Parameters.GetProperty("properties").GetProperty("limit").GetProperty("maximum").GetInt32()
            .ShouldBe(AdminToolRegistry.MaxLimit);
    }

    [Fact]
    public void The_level_is_the_highest_and_internal_without_objects()
    {
        AdminToolRegistry.Highest([]).ShouldBe(Classification.Internal);
        AdminToolRegistry.Highest([Classification.Public]).ShouldBe(Classification.Public);
        AdminToolRegistry.Highest([Classification.Public, Classification.Sensitive, Classification.Internal]).ShouldBe(Classification.Sensitive);
    }

    [Fact]
    public void Long_text_is_cut_at_8000_characters_with_a_marker()
    {
        AdminToolRegistry.Cut("kort").ShouldBe("kort");
        var exact = new string('a', AdminToolRegistry.MaxText);
        AdminToolRegistry.Cut(exact).ShouldBe(exact);
        AdminToolRegistry.Cut(exact + "bc").ShouldBe(exact + "\n[cut: 2 more characters]");
        // A surrogate pair across the cut is not split.
        var pair = new string('a', AdminToolRegistry.MaxText - 1) + "\U0001F600" + "z";
        AdminToolRegistry.Cut(pair).ShouldBe(new string('a', AdminToolRegistry.MaxText - 1) + "\n[cut: 3 more characters]");
    }
}
