using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Kalla.Domain;
using Kalla.Domain.Admin;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Assistants;
using Kalla.AdminApi.Skills;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// B-96 (tools design §3.7, V18): publishing a version starts its gate run; serve waits for it; a run a restart left
/// unfinished is started again; the report gives each model's retrieval, tool use and restraint against the served version.
/// </summary>
public sealed partial class SkillEndpointsTests
{
    [Fact]
    public async Task Serve_waits_for_the_versions_gate_run_and_a_run_left_by_a_restart_is_started_again()
    {
        var seed = await SeedAsync();
        using var editor = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.SkillEditor, seed.OwnerCode);
        var slug = "gate-" + seed.N;
        var id = (await CreateAsync(editor, slug, seed.Owner)).GetProperty("id").GetGuid();
        await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), testQuestions: Evals(slug)));
        var published = await OkJson(await PublishAsync(editor, id, "1.0.0"));
        var run = published.GetProperty("gateRunId").GetGuid();

        // The host's runner finishes it (no assistant links the skill yet, so it has no model to run on); then a restart is
        // made to have left it unfinished.
        await EventuallyAsync(async () => await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.0.0/gate", Ct),
            r => r.GetProperty("state").GetString() == "finished");
        await using (var scope = host.Factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<Kalla.Infrastructure.Persistence.RagDbContext>();
            await db.EvaluationRuns.Where(r => r.Id == run).ExecuteUpdateAsync(u => u.SetProperty(r => r.FinishedAt, (DateTimeOffset?)null), Ct);
        }

        // V18: while the run is unfinished, serve is refused and the report says it is running.
        await RefusedAsync(await editor.PostAsJsonAsync($"/api/skills/{id}/serve", new { versionLabel = "1.0.0", version = await SkillVersionAsync(editor, id) }, Ct),
            HttpStatusCode.Conflict, AdminErrorCodes.GateNotFinished.Code);
        var running = await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.0.0/gate", Ct);
        (running.GetProperty("runId").GetGuid(), running.GetProperty("state").GetString(), running.GetProperty("questions").GetInt32()).ShouldBe((run, "running", 5));

        // A restart: a new runner finds the unfinished run at start-up and finishes it.
        using var restarted = new SkillGateRunner(host.Factory.Services.GetRequiredService<IServiceScopeFactory>(),
            host.Factory.Services.GetRequiredService<AdminTestPanel>(), TimeProvider.System, NullLogger<SkillGateRunner>.Instance);
        await restarted.StartAsync(Ct);
        var finished = await EventuallyAsync(async () => await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.0.0/gate", Ct),
            r => r.GetProperty("state").GetString() == "finished");
        await restarted.StopAsync(Ct);
        finished.GetProperty("state").GetString().ShouldBe("finished");
        finished.GetProperty("models").GetArrayLength().ShouldBe(0);

        (await editor.PostAsJsonAsync($"/api/skills/{id}/serve", new { versionLabel = "1.0.0", version = await SkillVersionAsync(editor, id) }, Ct))
            .StatusCode.ShouldBe(HttpStatusCode.OK);
        // Run again: a new run of the served version.
        var again = await OkJson(await editor.PostAsync($"/api/skills/{id}/versions/1.0.0/gate", null, Ct));
        again.GetProperty("runId").GetGuid().ShouldNotBe(run);
    }

    [Fact]
    public async Task The_gate_reports_each_model_s_measures_against_the_served_version_and_lists_what_got_worse()
    {
        var seed = await SeedAsync();
        const string model = "fors/chat-eu"; // one the FakeGateway serves; its mirror row gets tools and a price for this test and is put back after
        await using var db = TestPostgres.Context(database.Connection(null));
        // The fee tool approved by two people, so a run may offer it; the panel's client (admin-console) at tool policy read.
        var definition = await db.Tools.AsNoTracking().Where(t => t.Id == seed.Granted).Select(t => t.PinnedDefinitionId!.Value).SingleAsync(Ct);
        db.AddRange(
            new ToolApproval { ToolDefinitionId = definition, ApproverKind = ToolApproverKinds.PlatformAdmin, Approver = "admin-" + seed.N, ApprovedAt = DateTimeOffset.UtcNow },
            new ToolApproval { ToolDefinitionId = definition, ApproverKind = ToolApproverKinds.SystemOwner, Approver = "owner-" + seed.N, ApprovedAt = DateTimeOffset.UtcNow });
        var console = await db.Clients.SingleOrDefaultAsync(c => c.Kind == ClientKinds.Internal && c.Name == AdminTestPanel.ClientName && c.IsManagedByDeployment, Ct);
        var policyBefore = console?.ToolPolicy ?? Kalla.Domain.Tools.ClientToolPolicies.None;
        if (console is null)
        {
            console = new Client
            {
                Name = AdminTestPanel.ClientName, Kind = ClientKinds.Internal, ClassificationCeiling = Classification.Sensitive, IsManagedByDeployment = true,
                UpdatedAt = DateTimeOffset.UtcNow, UpdatedBy = "test",
            };
            db.Clients.Add(console);
        }

        console.ToolPolicy = Kalla.Domain.Tools.ClientToolPolicies.Read;
        var row = await db.GatewayModels.SingleOrDefaultAsync(m => m.Name == model, Ct);
        (decimal?, decimal?, bool)? before = row is null ? null : (row.InputPerMillionUsd, row.OutputPerMillionUsd, row.SupportsTools);
        if (row is null)
        {
            row = new GatewayModel { Name = model, Residencies = ["Eu"] };
            db.GatewayModels.Add(row);
        }

        (row.InputPerMillionUsd, row.OutputPerMillionUsd, row.SupportsTools) = (0.10m, 0.10m, true);
        await db.SaveChangesAsync(Ct);
        try
        {
            // A host whose chat calls reach the FakeGateway (as the test panel's tests), recording each call's step.
            var calls = new System.Collections.Concurrent.ConcurrentQueue<RecordedRequest>();
            await using var gateway = AdminGateway.Create();
            await using var factory = database.HeaderFactory().AdminWith(gateway, [Kalla.Answering.GatewayQueryEmbedder.HttpClientName], services =>
                services.AddHttpClient(Kalla.Answering.Chat.GatewayChatClient.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(gateway.Server.CreateHandler(), calls)));
            using var editor = await AdminDatabaseFixture.UserAsync(factory, RagRoles.SkillEditor, seed.OwnerCode);
            var slug = "gate-b-" + seed.N;
            var id = (await CreateAsync(editor, slug, seed.Owner)).GetProperty("id").GetGuid();
            const string Fee = "fake-tools:steps-2 Vad kostar bygglovet för ett garage?";
            const string Moon = "fake-tools:steps-2 Hur långt är det till månen?";
            var evals = new System.Text.Json.Nodes.JsonObject
            {
                ["skill_name"] = slug,
                ["evals"] = new System.Text.Json.Nodes.JsonArray(
                    Question(1, Fee, true, tools: [$"k{seed.N}/calculate_fee"]),
                    Question(2, Moon, false), // calls the skill's tool anyway: not restrained
                    Question(3, "Hur många invånare har Umeå?", false), // no tool: restrained
                    Question(4, "Vad gäller för altaner?", true, documents: ["0199a1b2-0000-7000-8000-000000000001"]),
                    Question(5, "Behöver jag bygglov för ett plank?", true)),
            };
            await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), toolIds: [seed.Granted], testQuestions: evals));
            (await PublishAsync(editor, id, "1.0.0")).StatusCode.ShouldBe(HttpStatusCode.OK);
            var first = (await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.0.0", Ct)).GetProperty("gateRunId").GetGuid();
            await factory.Services.GetRequiredService<SkillGateRunner>().RunAsync(first, Ct);
            (await editor.PostAsJsonAsync($"/api/skills/{id}/serve", new { versionLabel = "1.0.0", version = await SkillVersionAsync(editor, id) }, Ct))
                .StatusCode.ShouldBe(HttpStatusCode.OK);
            // The served version's last run had the moon question restrained on this model.
            var served = await db.SkillVersions.AsNoTracking().SingleAsync(v => v.SkillId == id && v.VersionLabel == "1.0.0", Ct);
            db.EvaluationResults.Add(new EvaluationResult
            {
                RunId = served.GateRunId!.Value, QuestionId = Guid.CreateVersion7(), Classification = Classification.Public, Question = Moon, Model = model, Restrained = true,
            });

            // An active assistant of the department, on the model, links the skill.
            var assistant = new Assistant
            {
                Slug = "gate-" + seed.N, Name = "Bygglovsguiden " + seed.N, DepartmentId = seed.Owner, Classification = Classification.Public, UpdatedAt = DateTimeOffset.UtcNow,
            };
            var published = new AssistantVersion
            {
                AssistantId = assistant.Id, Number = 1, GatewayModel = model, SystemPrompt = "Svara kort.", Skills = [new SkillLink(id, [])],
                State = AssistantVersionStates.Published, PublishedAt = DateTimeOffset.UtcNow, PublishedBy = "test", CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.AddRange(assistant, published);
            await db.SaveChangesAsync(Ct);
            await db.Assistants.Where(a => a.Id == assistant.Id).ExecuteUpdateAsync(u => u.SetProperty(a => a.PublishedVersionId, published.Id), Ct);

            await SaveDraftAsync(editor, id, Draft(await DraftVersionAsync(editor, id), instructions: "# Bygglov\nSvara kort utifrån plan- och bygglagen.",
                toolIds: [seed.Granted], testQuestions: evals));
            // §3.7: the cost before the publish: five questions on the one model, two steps each (the draft links a tool).
            var estimate = await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/draft/gate-estimate", Ct);
            (estimate.GetProperty("questions").GetInt32(), estimate.GetProperty("models").EnumerateArray().Single().GetString(), estimate.GetProperty("stepsPerQuestion").GetInt32())
                .ShouldBe((5, model, 2));
            estimate.GetProperty("estimatedUsd").GetDecimal().ShouldBeGreaterThan(0m);
            var next = await OkJson(await PublishAsync(editor, id, "1.1.0"));
            var answering = (await SkillGateRunner.AssistantsAsync(db, id, Ct)).Select(a => a.Published.Id).ToList();
            answering.ShouldNotBeEmpty();
            var linked = Guid.NewGuid();
            await db.AssistantVersions.Where(v => answering.Contains(v.Id)).ExecuteUpdateAsync(s => s.SetProperty(v => v.CollectionLinks, [CollectionLink.Whole(linked)]), Ct);
            await factory.Services.GetRequiredService<SkillGateRunner>().RunAsync(next.GetProperty("gateRunId").GetGuid(), Ct);
            // Which knowledge bases its stored answers could use: the answering assistants'.
            (await db.EvaluationRuns.AsNoTracking().SingleAsync(r => r.Id == next.GetProperty("gateRunId").GetGuid(), Ct)).LinkedCollectionIds.ShouldBe([linked]);

            var report = await editor.GetFromJsonAsync<JsonElement>($"/api/skills/{id}/versions/1.1.0/gate", Ct);
            report.GetProperty("state").GetString().ShouldBe("finished");
            report.GetProperty("comparedVersion").GetString().ShouldBe("1.0.0");
            var only = report.GetProperty("models").EnumerateArray().ShouldHaveSingleItem();
            only.GetProperty("model").GetString().ShouldBe(model);
            var rows = await db.EvaluationResults.AsNoTracking().Where(r => r.RunId == next.GetProperty("gateRunId").GetGuid()).ToListAsync(Ct);
            var dump = string.Join("\n", rows.Select(r => $"{r.Question} | tool={r.ToolUse} restrained={r.Restrained} hit={r.Hit} note={r.JudgeNote} answer={r.Answer?[..Math.Min(80, r.Answer.Length)]}"));
            var restraint = only.GetProperty("restraint");
            (restraint.GetProperty("questions").GetInt32(), restraint.GetProperty("value").GetDecimal(), restraint.GetProperty("compared").GetDecimal()).ShouldBe((2, 0.5m, 1m), dump);
            only.GetProperty("toolUse").GetProperty("questions").GetInt32().ShouldBe(1);
            var retrieval = only.GetProperty("retrieval");
            (retrieval.GetProperty("questions").GetInt32(), retrieval.GetProperty("tooFew").GetBoolean()).ShouldBe((1, true));
            report.GetProperty("worse").EnumerateArray().Select(w => (w.GetProperty("question").GetString(), w.GetProperty("measure").GetString()))
                .ShouldBe([(Moon, "restraint")]);
            // Every question ran on the model, its steps as skill-gate (§3.7).
            calls.Where(c => c.Header("x-fors-step") is { } step && step.StartsWith("agent-", StringComparison.Ordinal)).ShouldBeEmpty();
            calls.Count(c => c.Header("x-fors-step") == SkillGate.Step).ShouldBeGreaterThanOrEqualTo(5);
            (await db.EvaluationResults.AsNoTracking().CountAsync(r => r.RunId == next.GetProperty("gateRunId").GetGuid() && r.Model == model, Ct)).ShouldBe(5);
        }
        finally
        {
            console.ToolPolicy = policyBefore;
            if (before is { } was)
            {
                (row.InputPerMillionUsd, row.OutputPerMillionUsd, row.SupportsTools) = was;
            }
            else
            {
                db.GatewayModels.Remove(row);
            }

            await db.SaveChangesAsync(CancellationToken.None);
        }

        static System.Text.Json.Nodes.JsonNode Question(int id, string prompt, bool expectSkill, string[]? tools = null, string[]? documents = null) =>
            new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = id, ["prompt"] = prompt,
                ["kalla"] = new System.Text.Json.Nodes.JsonObject
                {
                    ["expect_skill"] = expectSkill,
                    ["expected_tools"] = new System.Text.Json.Nodes.JsonArray([.. (tools ?? []).Select(t => (System.Text.Json.Nodes.JsonNode?)t)]),
                    ["expected_documents"] = new System.Text.Json.Nodes.JsonArray([.. (documents ?? []).Select(d => (System.Text.Json.Nodes.JsonNode?)new System.Text.Json.Nodes.JsonObject { ["document_id"] = d })]),
                },
            };
    }

    /// <summary>Polls <paramref name="read"/> until <paramref name="done"/>, at most 30 s.</summary>
    private static async Task<T> EventuallyAsync<T>(Func<Task<T>> read, Func<T, bool> done)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            var value = await read();
            if (done(value) || waited.Elapsed > TimeSpan.FromSeconds(30))
            {
                return value;
            }

            await Task.Delay(200, Ct);
        }
    }
}
