using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Worker.Jobs;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A page's failure count in the fenced terminal commit (#1505, engine design §7.5): a known document's
/// <c>ConsecutiveFailures</c> goes up with the job's completion, so an execution that lost its lease counts nothing and the
/// execution that finishes the job counts the failure once.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class FailureCountLeaseTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    [Fact]
    public async Task A_failure_counted_by_an_execution_whose_commit_is_refused_is_not_counted_and_the_rerun_counts_it_once()
    {
        var failing = false;
        var hits = 0;
        var reclaimed = new TaskCompletionSource<JobLeaseId>(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Uri? page = null;
        await using var site = await EngineKit.SiteAsync(async (name, _) =>
        {
            if (!Volatile.Read(ref failing) || name != "a")
            {
                return EngineKit.Html(EngineKit.Page("skola " + name));
            }

            if (Interlocked.Increment(ref hits) == 1)
            {
                // While the first execution fetches, the reaper takes its job back from this live instance (a late heartbeat).
                reclaimed.TrySetResult(await ReclaimFetchAsync(page!));
            }
            else
            {
                await gate.Task.WaitAsync(TimeSpan.FromSeconds(30));
            }

            return Results.StatusCode(StatusCodes.Status401Unauthorized);
        });
        page = site.Url("/p/a");
        var seed = await EngineKit.SeedUrlListAsync(database, [page]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        var running = worker.Services.GetRequiredService<RunningJobs>();
        try
        {
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Added.ShouldBe(1);
            var before = await FailuresAsync(seed, page);

            Volatile.Write(ref failing, true);
            var runId = await EngineKit.SyncNowAsync(database, seed);
            var first = await reclaimed.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            // The first execution's 401 is a failure of the known document, but its terminal commit is refused: nothing counted.
            await Commands.WaitUntilAsync(() => Task.FromResult(!running.Contains(first) && Volatile.Read(ref hits) == 2));
            (await FailuresAsync(seed, page)).ShouldBe(before, "the refused commit counts no failure");
            (await FailedItemsAsync(runId)).ShouldBe(0);

            // The execution that leased the job again gets the same 401 and finishes the job: one failure, one item.
            gate.SetResult();
            (await EngineKit.WaitForRunAsync(database, runId)).Failed.ShouldBe(1);
            (await FailuresAsync(seed, page)).ShouldBe((short)(before + 1));
            (await FailedItemsAsync(runId)).ShouldBe(1);
            (await Sql.JobAsync(database.Connection(null), first.JobId)).Reclaims.ShouldBe((short)1);
        }
        finally
        {
            gate.TrySetResult();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>
    /// The reaper's reclaim (engine design §9.4) of the running <c>fetch</c> job of <paramref name="url"/> alone, with its
    /// notification; returns the lease the reclaimed execution held.
    /// </summary>
    private async Task<JobLeaseId> ReclaimFetchAsync(Uri url)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            WITH reclaimed AS (
                UPDATE content."Jobs" j SET "Reclaims" = j."Reclaims" + 1, "LeaseNumber" = j."LeaseNumber" + 1,
                       "Attempts" = greatest(j."Attempts" - 1, 0), "State" = 'queued', "AvailableAt" = now(), "LeaseOwner" = NULL, "LeaseUntil" = NULL
                FROM content."CrawlFrontier" f
                WHERE j."Class" = 'fetch' AND j."State" = 'running' AND f."Url" = $1
                  AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
                RETURNING j."Id", j."LeaseNumber" - 1 AS "Held")
            SELECT r."Id", r."Held", pg_notify('rag_jobs', 'fetch') FROM reclaimed r
            """, connection) { Parameters = { new NpgsqlParameter { Value = url.AbsoluteUri } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue($"a running fetch job of {url}");
        return new JobLeaseId(reader.GetGuid(0), reader.GetInt32(1));
    }

    private Task<short> FailuresAsync(SourceSeed seed, Uri url) =>
        Sql.ScalarAsync<short>(database.Connection(null), """
            SELECT "ConsecutiveFailures" FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NULL AND "CanonicalIdentity" = $2
            """, seed.SourceId, url.AbsoluteUri);

    private Task<long> FailedItemsAsync(Guid runId) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'failed'""", runId);
}
