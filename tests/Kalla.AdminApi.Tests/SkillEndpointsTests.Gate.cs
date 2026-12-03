using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Kalla.Domain.Admin;
using Kalla.TestKit;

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
