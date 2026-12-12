using Kalla.TestKit;
using Kalla.Worker.Engine;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The runs the frontier releaser may release and enqueue claims of (connectors design §6.3): a running run of an active source.
/// A paused or deleted source's run is left out, so nothing keeps a job queued under it and the finalizer can end it
/// (<c>source.paused</c>); before, the releaser enqueued its released URLs again every tick and the run never went idle.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class ReleaseRunsTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{

    [Fact]
    public async Task A_paused_or_deleted_sources_running_run_is_not_released()
    {
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://releaseruns.example.se/" } });
        var runId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(RagDatabase.Worker), """
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "Phase", "State", "StartedAt",
                                       "Added", "Updated", "Unchanged", "Deleted", "Failed", "ProposedDeletions", "CostUsd")
            VALUES ($1, $2, $3, 'sync', 'manual', 'fetch', 'running', now(), 0, 0, 0, 0, 0, 0, 0)
            """, runId, seed.SourceId, seed.Classification);
        var runs = new EngineReleaseRuns(database.Database(RagDatabase.Worker));

        (await runs.RunningAsync([runId], Ct)).ShouldHaveSingleItem().RunId.ShouldBe(runId);

        await EngineKit.PauseAsync(database, seed);
        (await runs.RunningAsync([runId], Ct)).ShouldBeEmpty("paused");

        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "State" = 'active', "DeletedAt" = now() WHERE "Id" = $1""", seed.SourceId);
        (await runs.RunningAsync([runId], Ct)).ShouldBeEmpty("deleted");
    }
}
