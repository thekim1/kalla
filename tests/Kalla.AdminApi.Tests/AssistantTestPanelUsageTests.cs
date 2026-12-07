extern alias fakegateway;

using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Answering;
using Kalla.Answering.Chat;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using FakeGatewayProgram = fakegateway::Program;
using FakeUsage = fakegateway::Kalla.FakeGateway.FakeUsage;
using Kalla.AdminApi.Assistants;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The test panel's usage (admin design §4.9, cost-attribution §5 C2; B-39): every model call of a test turn is upserted into
/// <c>AssistantDailyUsage</c> under the assistant and the <c>admin-console</c> client row with the FakeGateway's tokens and
/// cost, never into <c>AssistantDailyTotals</c>; the response's <c>costUsd</c> is the sum of the turn's calls and
/// <c>costEstimated</c> is true on <c>fake-no-cost</c>; the turn and its cost under its outcome in <c>AssistantDailyOutcomes</c>
/// (Decisions "Cost per outcome"), and a not-found test turn is no content gap (Decisions "Content-gap report"); a failed write
/// leaves the answer intact.
/// </summary>
[Collection(AdminDatabaseGroup4.Name)]
public sealed class AssistantTestPanelUsageTests(AdminDatabaseFixture database)
{
    private static readonly string[] PanelSteps = ["condense", "condense-long", "query-embed", "rerank", "chat-answer"];
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// The admin API on <paramref name="gateway"/>, whose query embedding waits as long as the turn may take: the first one's
    /// attempt also starts the in-process FakeGateway, and at the 1.5 s default a slow start could time it out after the fake
    /// had served it, so the turn went keyword-only without that call's cost (#1273).
    /// </summary>
    private WebApplicationFactory<Program> Admin(WebApplicationFactory<FakeGatewayProgram> gateway) => database.HeaderFactory().WithWebHostBuilder(web =>
    {
        web.UseSetting("Retrieval:AttemptTimeout", "00:00:30");
        web.UseSetting("Retrieval:TotalTimeout", "00:00:30");
    }).AdminWith(gateway, [GatewayChatClient.HttpClientName, GatewayQueryEmbedder.HttpClientName, Kalla.Retrieval.ChatModelReranker.HttpClientName]);

    [Fact]
    public async Task A_test_turn_writes_its_steps_under_admin_console_and_no_totals()
    {
        var code = "U" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var adminConsole = await AdminConsoleAsync(db);
        var assistant = await SeedAsync(db, code);

        await using var gateway = AdminGateway.Create();
        await using var factory = Admin(gateway);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
        var path = $"/api/assistants/{assistant.Id}/test";

        // The gateway's cost: every step's row equals what the FakeGateway served and charged.
        using (var response = await editor.PostAsJsonAsync(path, new { question = $"Hur komposterar jag {code}?" }, Ct))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            var call = result.GetProperty("gateway");
            result.GetProperty("retrieval").GetProperty("degraded").GetString().ShouldBeNull(Served(result, gateway));
            // The turn's own calls: those under its run id (its message's), which its answer's call carries.
            var records = gateway.Services.GetRequiredService<FakeUsage>().Records;
            var run = records.Single(r => r.Step == "chat-answer").RunId;
            var served = records.Where(r => r.RunId == run && PanelSteps.Contains(r.Step)).ToList();
            served.Select(r => r.Step).ShouldContain("query-embed");
            call.GetProperty("costUsd").GetDecimal().ShouldBe(served.Sum(r => r.CostUsd), Served(result, gateway));
            call.GetProperty("costEstimated").GetBoolean().ShouldBeFalse();

            var rows = await db.AssistantDailyUsage.AsNoTracking().Where(u => u.AssistantId == assistant.Id).ToListAsync(Ct);
            rows.ShouldAllBe(u => u.ClientId == adminConsole && u.Classification == Classification.Internal && u.DepartmentId == assistant.DepartmentId);
            rows.Select(u => u.Step).Order(StringComparer.Ordinal).ShouldBe(served.Select(r => r.Step!).Distinct().Order(StringComparer.Ordinal));
            foreach (var row in rows)
            {
                var step = served.Where(r => r.Step == row.Step).ToList();
                (row.Calls, row.InputTokens, row.OutputTokens, row.CostUsd, row.EstimatedCalls, row.EstimatedCostUsd)
                    .ShouldBe((step.Count, step.Sum(r => r.InputTokens), step.Sum(r => r.OutputTokens), step.Sum(r => r.CostUsd), 0, 0m), row.Step);
            }

            // Decisions "Cost per outcome": one turn under the answer's outcome with the cost of all its calls, under admin-console.
            var outcome = await db.AssistantDailyOutcomes.AsNoTracking().SingleAsync(o => o.AssistantId == assistant.Id, Ct);
            (outcome.ClientId, outcome.Classification, outcome.DepartmentId, outcome.Outcome, outcome.Turns, outcome.CostUsd, outcome.EstimatedCostUsd)
                .ShouldBe((adminConsole, Classification.Internal, assistant.DepartmentId, result.GetProperty("answer").GetProperty("outcome").GetString()!, 1,
                    served.Sum(r => r.CostUsd), 0m));
        }

        (await db.AssistantDailyTotals.AsNoTracking().CountAsync(t => t.AssistantId == assistant.Id, Ct)).ShouldBe(0);
        (await db.Conversations.AsNoTracking().CountAsync(c => c.AssistantId == assistant.Id, Ct)).ShouldBe(0);

        // fake-no-cost: the answer has no gateway cost, so it is estimated and counted in EstimatedCalls (the same question: the
        // query embedding is cached and adds nothing).
        await db.AssistantVersions.Where(v => v.AssistantId == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(v => v.GatewayModel, "fake-no-cost"), Ct);
        using (var response = await editor.PostAsJsonAsync(path, new { question = $"Hur komposterar jag {code}?" }, Ct))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            var body = await response.Content.ReadAsStringAsync(Ct);
            JsonDocument.Parse(body).RootElement.GetProperty("gateway").GetProperty("costEstimated").GetBoolean().ShouldBeTrue(body);
            (await db.AssistantDailyUsage.AsNoTracking().SingleAsync(u => u.AssistantId == assistant.Id && u.Step == "query-embed", Ct)).Calls.ShouldBe(1);
            var answer = await db.AssistantDailyUsage.AsNoTracking().SingleAsync(u => u.AssistantId == assistant.Id && u.Step == "chat-answer", Ct);
            (answer.Calls, answer.EstimatedCalls).ShouldBe((2, 1));

            // The two turns' cost by outcome equals their usage, the estimate apart.
            var outcomes = await db.AssistantDailyOutcomes.AsNoTracking().Where(o => o.AssistantId == assistant.Id).ToListAsync(Ct);
            var usage = await db.AssistantDailyUsage.AsNoTracking().Where(u => u.AssistantId == assistant.Id).ToListAsync(Ct);
            outcomes.Sum(o => o.Turns).ShouldBe(2);
            (outcomes.Sum(o => o.CostUsd), outcomes.Sum(o => o.EstimatedCostUsd)).ShouldBe((usage.Sum(u => u.CostUsd), usage.Sum(u => u.EstimatedCostUsd)));
            outcomes.Sum(o => o.EstimatedCostUsd).ShouldBe(answer.EstimatedCostUsd);
        }

        // Decisions "Content-gap report": a not-found test turn counts under its outcome's cost, never as a content gap.
        using (var response = await editor.PostAsJsonAsync(path, new { question = "Hur långt är det till månen i kilometer?" }, Ct))
        {
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("answer").GetProperty("outcome").GetString().ShouldBe("not-found");
            (await db.AssistantDailyOutcomes.AsNoTracking().SingleAsync(o => o.AssistantId == assistant.Id && o.Outcome == "not-found", Ct)).Turns.ShouldBe(1);
        }

        (await db.AssistantDailyGaps.AsNoTracking().CountAsync(g => g.AssistantId == assistant.Id, Ct)).ShouldBe(0);
        (await db.AssistantDailyTotals.AsNoTracking().CountAsync(t => t.AssistantId == assistant.Id, Ct)).ShouldBe(0);
    }

    [Fact]
    public async Task A_failed_usage_write_leaves_the_answer_intact()
    {
        var code = "F" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        await AdminConsoleAsync(db);
        var assistant = await SeedAsync(db, code);
        var trigger = "panel_usage_fails_" + code.ToLowerInvariant();
        // Only this assistant's rows fail, so the other tests of the group are not touched.
        // DDL takes no parameters; the names and the id are the test's own.
        var create = $"""
            CREATE FUNCTION chat.{trigger}() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF NEW."AssistantId" = '{assistant.Id}' THEN RAISE EXCEPTION 'usage write refused'; END IF;
                RETURN NEW;
            END $$;
            CREATE TRIGGER {trigger} BEFORE INSERT ON chat."AssistantDailyUsage" FOR EACH ROW EXECUTE FUNCTION chat.{trigger}();
            """;
        await db.Database.ExecuteSqlRawAsync(create, Ct);
        try
        {
            await using var gateway = AdminGateway.Create();
            await using var factory = Admin(gateway);
            using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
            using var response = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test", new { question = $"Hur komposterar jag {code}?" }, Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
            var result = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
            result.GetProperty("answer").GetProperty("delivered").GetString().ShouldNotBeNullOrWhiteSpace();
            result.GetProperty("gateway").GetProperty("costUsd").GetDecimal().ShouldBeGreaterThan(0m);
            (await db.AssistantDailyUsage.AsNoTracking().CountAsync(u => u.AssistantId == assistant.Id, Ct)).ShouldBe(0);
            (await db.AssistantDailyOutcomes.AsNoTracking().CountAsync(o => o.AssistantId == assistant.Id, Ct)).ShouldBe(0); // one transaction
        }
        finally
        {
            var drop = $"""
                DROP TRIGGER {trigger} ON chat."AssistantDailyUsage";
                DROP FUNCTION chat.{trigger}();
                """;
            await db.Database.ExecuteSqlRawAsync(drop, CancellationToken.None);
        }
    }

    [Fact]
    public async Task A_disabled_key_shows_chats_reason_on_the_panel_and_makes_no_model_call()
    {
        // B-44 (chat §3.6): the panel runs chat's step 7, so an unusable key in the mirror refuses before any call, with chat's reason.
        var code = "D" + Random.Shared.Next(100_000, 999_999);
        await using var db = TestPostgres.Context(database.Connection(null));
        var assistant = await SeedAsync(db, code);
        var key = Guid.CreateVersion7();
        db.GatewayKeys.Add(new GatewayKey
        {
            Id = key, Name = "Panel " + code, TeamId = Guid.CreateVersion7(), DepartmentId = assistant.DepartmentId, Status = "Disabled", OwnerActive = true,
            Usable = true, PiiPolicy = "Off", ContentGuardPolicy = "Off", SyncedAt = DateTimeOffset.UtcNow,
        });
        await db.SaveChangesAsync(Ct);
        await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.GatewayKeyId, key), Ct);

        await using var gateway = AdminGateway.Create();
        await using var factory = Admin(gateway);
        using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.Editor, code);
        using var response = await editor.PostAsJsonAsync($"/api/assistants/{assistant.Id}/test", new { question = $"Hur komposterar jag {code}?" }, Ct);

        response.StatusCode.ShouldBe(HttpStatusCode.ServiceUnavailable, await response.Content.ReadAsStringAsync(Ct));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        problem.GetProperty("code").GetString().ShouldBe("test_assistant_unavailable");
        problem.GetProperty("params").GetProperty("reason").GetString().ShouldBe("The assistant is unavailable: its gateway key is disabled.");
        gateway.Services.GetRequiredService<FakeUsage>().Records.ShouldBeEmpty();
        // A failed test turn counts only once it has paid for a model call (Decisions "Cost per outcome"): none here.
        (await db.AssistantDailyOutcomes.AsNoTracking().CountAsync(o => o.AssistantId == assistant.Id, Ct)).ShouldBe(0);
    }

    /// <summary>For a failure message: the turn's degradation and every call the fake served, with its run id and step.</summary>
    private static string Served(JsonElement result, WebApplicationFactory<FakeGatewayProgram> gateway) =>
        $"degraded: {result.GetProperty("retrieval").GetProperty("degraded")}, served:\n  " + string.Join("\n  ", gateway.Services.GetRequiredService<FakeUsage>().Records
            .Select(r => $"{r.At:HH:mm:ss.fff} run {r.RunId ?? "-"} step {r.Step ?? "-"} {r.Endpoint} {r.Model} {r.InputTokens}/{r.OutputTokens} {r.CostUsd}"));

    /// <summary>The <c>admin-console</c> row of identity §4.1 (as kalla-migrate adds it, managed by the deployment), inserted once for the group.</summary>
    private static async Task<Guid> AdminConsoleAsync(Infrastructure.Persistence.RagDbContext db)
    {
        var id = await db.Clients.AsNoTracking().Where(c => c.Kind == ClientKinds.Internal && c.Name == AdminTestPanel.ClientName && c.IsManagedByDeployment)
            .Select(c => (Guid?)c.Id)
            .SingleOrDefaultAsync(Ct);
        if (id is { } known)
        {
            return known;
        }

        var row = new Client
        {
            Name = AdminTestPanel.ClientName, Kind = ClientKinds.Internal, ClassificationCeiling = Classification.Sensitive, IsManagedByDeployment = true,
            UpdatedAt = DateTimeOffset.UtcNow, UpdatedBy = "test",
        };
        db.Clients.Add(row);
        await db.SaveChangesAsync(Ct);
        return row.Id;
    }

    /// <summary>An assistant with a draft on <c>fors/chat-eu</c> over an unpublished collection with one document, embedded as the FakeGateway embeds.</summary>
    private async Task<Assistant> SeedAsync(Infrastructure.Persistence.RagDbContext db, string code)
    {
        await using var writer = new ContentFixtureWriter(database.Connection(RagDatabase.Worker), database.Connection(RagDatabase.Admin),
            (text, dims) => fakegateway::Kalla.FakeGateway.FakeContent.Vector(text, dims));
        var profile = await writer.AddEmbeddingProfileAsync(1024, Ct);
        await db.EmbeddingProfiles.Where(p => p.Id == profile).ExecuteUpdateAsync(u => u.SetProperty(p => p.GatewayModel, "bge-m3"), Ct);
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Usage " + code, CostCenterCode = code, SyncedAt = DateTimeOffset.UtcNow };
        var collection = new Collection
        {
            Slug = "usage-" + code.ToLowerInvariant(), Name = "Kompost " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            EmbeddingProfileId = profile, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var assistant = new Assistant
        {
            Slug = "usage-" + code.ToLowerInvariant(), Name = "Kompostguiden " + code, DepartmentId = department.Id, Classification = Classification.Internal,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        var draft = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = "fors/chat-eu", SystemPrompt = "Svara kort.", CollectionLinks = [CollectionLink.Whole(collection.Id)],
            CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
        };
        var pipeline = new Pipeline { Name = "usage-" + code, TemplateId = "url-list", UpdatedAt = DateTimeOffset.UtcNow };
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "Sidor", Classification = Classification.Internal, PipelineId = pipeline.Id,
            UpdatedAt = DateTimeOffset.UtcNow,
        };
        db.AddRange(department, collection, assistant, pipeline, source);
        await db.SaveChangesAsync(Ct);
        db.Add(draft);
        await db.SaveChangesAsync(Ct);
        await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.DraftVersionId, draft.Id), Ct);
        await writer.AddDocumentAsync(new FixtureDocumentSpec
        {
            CollectionId = collection.Id, EmbeddingProfileId = profile, SourceId = source.Id, Classification = Classification.Internal, Title = "Kompostering",
            Url = $"https://www.umea.se/{code}/kompost",
        }, [new FixtureChunk($"Så komposterar du {code} hemma i Umeå.") { HeadingPath = "Avfall › Kompost" }], Ct);
        return assistant;
    }
}
