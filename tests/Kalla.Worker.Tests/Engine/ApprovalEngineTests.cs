using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Config;
using Kalla.Pipelines.Jobs;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A platform admin's approval in the engine (Decisions "Sources that need a sign-in"): a closed source fetches while it holds and stops at
/// once when it doesn't, a run that is going too, and nothing is deleted for it; and the other sources skip its hosts, keep what they have of
/// them, and get nothing of what it fetched.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class ApprovalEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string Host = ClosedKit.ClosedHost;
    private const string Reserved = "skipped host.reserved";

    [Fact]
    public async Task A_closed_source_fetches_nothing_before_it_is_approved_and_what_it_had_goes_on_answering()
    {
        await using var kit = await ClosedKit.StartAsync(database);
        kit.Pages[Host + "/a"] = [];
        kit.Pages[Host + "/b"] = [];
        var seed = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Closed("/a"))]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            // Fetched while it was open, then marked: as a closed source from before there were approvals.
            (await RunAsync(seed)).Counters.Added.ShouldBe(1);
            var before = await ClosedKit.DocumentsAsync(database, seed);
            await ClosedKit.MarkAsync(database, seed);
            await SetUrlsAsync(seed, kit.Closed("/a"), kit.Closed("/b"));
            kit.ClosedHits.Clear();

            foreach (var kind in new[] { SyncKind.Sync, SyncKind.RetryFailed })
            {
                (await JobResultAsync(await EngineKit.SyncNowAsync(database, seed, kind))).ShouldBe("""{"cancelled": "source.not_approved"}""");
            }

            kit.ClosedHits.ShouldBeEmpty();
            (await ClosedKit.DocumentsAsync(database, seed)).ShouldBe(before);

            // Approved for another host than it has: the same.
            await ClosedKit.ApproveAsync(database, seed, ["other.test"]);
            (await JobResultAsync(await EngineKit.SyncNowAsync(database, seed))).ShouldBe("""{"cancelled": "source.not_approved"}""");
            kit.ClosedHits.ShouldBeEmpty();

            // At once after the approval, whether or not the worker has heard of it yet.
            await ClosedKit.ApproveAsync(database, seed, [Host]);
            var (_, run) = await RunAsync(seed);
            (run.State, run.Added, run.Unchanged).ShouldBe((RunStates.Succeeded, 1, 1));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("crawl")]
    [InlineData("url-list")]
    public async Task An_approval_that_ends_stops_the_run_that_is_going_and_deletes_nothing(string type)
    {
        await using var kit = await ClosedKit.StartAsync(database);
        string[] pages = ["/a", "/b", "/c", "/d", "/e"];
        kit.Pages[Host + "/"] = pages;
        foreach (var page in pages)
        {
            kit.Pages[Host + page] = [];
        }

        var seed = type == "crawl"
            ? await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { kit.Closed("/") }, crawlWindow = "00:00-00:00", conditionalGet = false })
            : await EngineKit.SeedUrlListAsync(database, pages.Select(p => new Uri(kit.Closed(p))));
        await ClosedKit.MarkAsync(database, seed);
        await ClosedKit.ApproveAsync(database, seed, [Host]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot, settings: new Dictionary<string, string?> { ["Worker:Concurrency:fetch"] = "1" });
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(type == "crawl" ? 6 : 5);
            var before = await ClosedKit.DocumentsAsync(database, seed);

            // One page is held as the platform admin ends the approval; every page would answer 404 from then on.
            var (held, go) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            kit.Hits.Clear();
            kit.Before = async key =>
            {
                if (kit.Hits.Count == 2)
                {
                    held.TrySetResult();
                    await go.Task.WaitAsync(Ct);
                }
            };
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await held.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
            await ClosedKit.EndAsync(database, seed);
            foreach (var page in pages)
            {
                kit.Statuses[Host + page] = 404;
            }

            var asked = kit.Hits.Count;
            kit.Statuses.TryRemove(kit.Hits.Last(), out _); // the page on its way was there when it was asked for
            go.SetResult();
            var run = await EngineKit.WaitForRunAsync(database, runId);

            run.State.ShouldBe(RunStates.Cancelled);
            (run.Deleted, run.ProposedDeletions, run.Failed).ShouldBe((0, 0, 0));
            await Task.Delay(TimeSpan.FromSeconds(1), Ct); // what was released would have been asked for by now
            kit.Hits.Count.ShouldBe(asked, "nothing is asked for once the approval has ended");
            (await ClosedKit.DocumentsAsync(database, seed)).ShouldBe(before);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task The_time_a_source_was_stopped_is_no_failure_of_its_pages()
    {
        await using var kit = await ClosedKit.StartAsync(database);
        kit.Pages[Host + "/a"] = [];
        kit.Pages[Host + "/b"] = [];
        var seed = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Closed("/a")), new Uri(kit.Closed("/b"))]);
        await ClosedKit.MarkAsync(database, seed);
        await ClosedKit.ApproveAsync(database, seed, [Host]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(2);
            // It had failed three nights in a row when the approval ended, 120 days ago; it is approved again, and the page fails once more.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "ConsecutiveFailures" = 3, "LastSeenAt" = now() - interval '120 days' WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%/b'
                """, seed.SourceId);
            await ClosedKit.ApproveAsync(database, seed, [Host]);
            kit.Statuses[Host + "/b"] = 403;

            var (_, run) = await RunAsync(seed);
            (run.Failed, run.Deleted, run.ProposedDeletions).ShouldBe((1, 0, 0));

            // Two weeks later it is as for any source.
            await ClosedKit.ApproveAsync(database, seed, [Host], at: DateTimeOffset.UtcNow.AddDays(-15));
            (await RunAsync(seed)).Counters.Deleted.ShouldBe(1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_approval_ends_on_its_day_for_the_jobs_and_for_the_scheduler()
    {
        var at = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
        var until = at.AddMonths(12);
        var closed = await EngineKit.SeedUrlListAsync(database, [new Uri("https://closed.example/a")]);
        var open = await EngineKit.SeedUrlListAsync(database, [new Uri("https://open.example/a")]);
        await ClosedKit.MarkAsync(database, closed);
        await ClosedKit.ApproveAsync(database, closed, ["closed.example"], at, until);
        await EngineKit.PauseOtherSourcesAsync(database, closed, open);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE config."Sources" SET "Schedule" = '0 2 * * *', "CreatedAt" = $2 WHERE "Id" = ANY($1)
            """, new[] { closed.SourceId, open.SourceId }, at);
        var clock = new FakeTimeProvider(until.AddTicks(-1));
        var db = database.Database(RagDatabase.Worker);
        var reservations = new HostReservationSource(db);
        await reservations.ApplyAsync(new ConfigChange(-1, 1, FullReload: true, new HashSet<string>(), SecurityRelevant: true), Ct);
        var gate = new ApprovalGate(new RunStore(db), reservations, clock);
        var sources = new SourceContexts(db, NullLoggerFactory.Instance);
        var scheduler = new SyncScheduler(db, database.Queue(RagDatabase.Worker), new EngineSettings(db, TimeProvider.System, NullLogger<EngineSettings>.Instance), new RunStore(db),
            Options.Create(new WorkerOptions()), clock, NullLogger<SyncScheduler>.Instance);
        async Task<JobResult?> StopAsync(SourceSeed seed, Guid run) => await gate.StopAsync((await sources.GetAsync(seed.SourceId, Ct))!, run, Ct);

        // The last moment: the job goes on, and both sources are due.
        var going = await OpenRunAsync(closed);
        (await StopAsync(closed, going)).ShouldBeNull();
        (await StopAsync(open, Guid.NewGuid())).ShouldBeNull();

        // The day it ends: the job stops and its run ends, and only the open source gets a sync.
        clock.Advance(TimeSpan.FromTicks(1));
        (await StopAsync(closed, going)).ShouldBe(new JobResult.Success("""{"cancelled":"source.not_approved"}"""));
        (await StateAsync(going)).ShouldBe(RunStates.Cancelled);
        var other = await OpenRunAsync(closed);
        var reprocess = await OpenRunAsync(closed, RunKinds.Reprocess);
        (await scheduler.TickAsync(Ct)).ShouldBe(1);
        (await StateAsync(other)).ShouldBe(RunStates.Cancelled, "a run without a job to stop it, such as one that waits for the night");
        (await StateAsync(reprocess)).ShouldBe(RunStates.Running, "a reprocess fetches nothing");
        (await SyncsAsync(closed)).ShouldBe(0);
        (await SyncsAsync(open)).ShouldBe(1);

        // Renewed: due at once, since the nights it missed are one.
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Runs" SET "State" = 'cancelled' WHERE "Id" = $1""", reprocess);
        await ClosedKit.ApproveAsync(database, closed, ["closed.example"], until);
        clock.Advance(TimeSpan.FromDays(1));
        (await scheduler.TickAsync(Ct)).ShouldBe(1);
        (await SyncsAsync(closed)).ShouldBe(1);
        // Which the fetchers of this worker have not heard of: the job comes back, and its run goes on.
        var behind = await OpenRunAsync(closed);
        (await StopAsync(closed, behind)).ShouldBeOfType<JobResult.TransientError>().CountsAttempt.ShouldBeFalse();
        (await StateAsync(behind)).ShouldBe(RunStates.Running);
        await reservations.ApplyAsync(new ConfigChange(1, 2, FullReload: false, new HashSet<string> { "Assistants" }, SecurityRelevant: false), Ct);
        (await StopAsync(closed, behind)).ShouldBeOfType<JobResult.TransientError>("another table's change is no news of the sources");
        await reservations.ApplyAsync(new ConfigChange(2, 3, FullReload: false, new HashSet<string> { "Sources" }, SecurityRelevant: true), Ct);
        (await StopAsync(closed, behind)).ShouldBeNull();
    }

    [Theory]
    [InlineData("crawl")]
    [InlineData("url-list")]
    public async Task A_source_whose_host_is_approved_for_another_skips_it_and_loses_nothing_until_its_admin_takes_the_host_out(string type)
    {
        await using var kit = await ClosedKit.StartAsync(database);
        kit.Pages[TestSite.Host + "/"] = ["/a", kit.Closed("/x")];
        kit.Pages[TestSite.Host + "/a"] = [];
        // Only pages of the reserved host lead to /y, and from there to /under on the open one.
        kit.Pages[Host + "/x"] = ["/y"];
        kit.Pages[Host + "/y"] = [kit.Open("/under")];
        kit.Pages[TestSite.Host + "/under"] = [];
        var settings = new { startUrls = new[] { kit.Open("/") }, extraHosts = new[] { Host }, crawlWindow = "00:00-00:00" };
        var other = type == "crawl" ? await EngineKit.SeedCrawlAsync(database, settings)
            : await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Open("/a")), new Uri(kit.Open("/under")), new Uri(kit.Open("/")), new Uri(kit.Closed("/x")), new Uri(kit.Closed("/y"))]);
        var closed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { kit.Closed("/x") }, crawlWindow = "00:00-00:00" });
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            (await RunAsync(other)).Counters.Added.ShouldBe(5);
            await ClosedKit.MarkAsync(database, closed);
            await ClosedKit.ApproveAsync(database, closed, [Host]);
            await HeardAsync(worker);
            // The site closed before it was approved: its pages had failed often enough to go at the next look.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "ConsecutiveFailures" = 7, "LastSeenAt" = now() - interval '30 days' WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%closed.test%'
                """, other.SourceId);
            var before = await ClosedKit.DocumentsAsync(database, other);
            kit.ClosedHits.Clear();

            for (var i = 0; i < 2; i++)
            {
                var (runId, run) = await RunAsync(other);
                (await ClosedKit.ItemsAsync(database, runId)).ShouldBe($"{kit.Closed("/x")} {Reserved}\n{kit.Closed("/y")} {Reserved}");
                (run.Deleted, run.ProposedDeletions, run.Failed).ShouldBe((0, 0, 0));
                (await Sql.ScalarAsync<int>(database.Connection(null), """SELECT ("Report" ->> 'hostReserved')::int FROM content."Runs" WHERE "Id" = $1""", runId)).ShouldBe(2);
                (await ClosedKit.DocumentsAsync(database, other)).ShouldBe(before, "kept, answering, and no failure more");
            }

            kit.ClosedHits.ShouldBeEmpty();

            // The approved source fetches it, and its page is the only new thing there is.
            kit.Pages[Host + "/x"] = ["/y", "/hemlig-adress"];
            kit.Pages[Host + "/hemlig-adress"] = [];
            (await RunAsync(closed)).Counters.Added.ShouldBe(3);
            var (again, _) = await RunAsync(other);
            (await ClosedKit.ItemsAsync(database, again)).ShouldBe($"{kit.Closed("/x")} {Reserved}\n{kit.Closed("/y")} {Reserved}");
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT (SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%hemlig%')
                     + (SELECT count(*) FROM content."CrawlClaims" c JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
                         WHERE c."SourceId" = $1 AND f."Url" LIKE '%hemlig%')
                """, other.SourceId)).ShouldBe(0);

            // Its admin decides: the host taken out of the source, its pages go.
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "Settings" = $2::jsonb WHERE "Id" = $1""", other.SourceId, type == "crawl"
                ? JsonSerializer.Serialize(new { startUrls = new[] { kit.Open("/") }, crawlWindow = "00:00-00:00" })
                : JsonSerializer.Serialize(new { urls = new[] { kit.Open("/a"), kit.Open("/under"), kit.Open("/") } }));
            var (last, removed) = await RunAsync(other);
            removed.Deleted.ShouldBeGreaterThanOrEqualTo(2, await ClosedKit.ItemsAsync(database, last) + removed);
            (await ClosedKit.DocumentsAsync(database, other)).ShouldNotContain(Host);
        }
        finally
        {
            await EngineKit.PauseAsync(database, other);
            await EngineKit.PauseAsync(database, closed);
        }
    }

    [Fact]
    public async Task Two_closed_sources_that_are_approved_for_a_host_both_fetch_it()
    {
        await using var kit = await ClosedKit.StartAsync(database);
        kit.Pages[Host + "/a"] = [];
        var one = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Closed("/a"))]);
        var two = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Closed("/a"))]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            foreach (var seed in new[] { one, two })
            {
                await ClosedKit.MarkAsync(database, seed);
            }

            await ClosedKit.ApproveAsync(database, one, [Host]);
            (await RunAsync(one)).Counters.Added.ShouldBe(1);
            (await JobResultAsync(await EngineKit.SyncNowAsync(database, two))).ShouldBe("""{"cancelled": "source.not_approved"}""");
            await ClosedKit.ApproveAsync(database, two, [Host]);
            (await RunAsync(two)).Counters.Added.ShouldBe(1);

            // The end of one's approval is not the other's.
            await ClosedKit.EndAsync(database, one);
            (await JobResultAsync(await EngineKit.SyncNowAsync(database, one))).ShouldBe("""{"cancelled": "source.not_approved"}""");
            (await RunAsync(two)).Counters.Unchanged.ShouldBe(1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, one);
            await EngineKit.PauseAsync(database, two);
        }
    }

    /// <summary>Waits until the worker has read the config version the database has now.</summary>
    private async Task HeardAsync(WorkerHost worker)
    {
        var version = await Sql.ScalarAsync<long>(database.Connection(null), """SELECT "Version" FROM config."ConfigVersion" """);
        await Commands.WaitUntilAsync(() => Task.FromResult(worker.Services.GetRequiredService<ConfigVersionState>().Version >= version), TimeSpan.FromSeconds(30));
    }

    private async Task<(Guid Id, RunCounters Counters)> RunAsync(SourceSeed seed)
    {
        var id = await EngineKit.SyncNowAsync(database, seed);
        return (id, await EngineKit.WaitForRunAsync(database, id));
    }

    private Task SetUrlsAsync(SourceSeed seed, params string[] urls) => EngineKit.SetUrlsAsync(database, seed, urls.Select(u => new Uri(u)));

    private async Task<string> JobResultAsync(Guid job)
    {
        await Commands.WaitUntilAsync(async () => await Sql.ScalarAsync<string>(database.Connection(null), """SELECT "State" FROM content."Jobs" WHERE "Id" = $1""", job)
            is not (JobStates.Queued or JobStates.Running), TimeSpan.FromSeconds(60));
        return await Sql.ScalarAsync<string>(database.Connection(null), """SELECT coalesce("Result"::text, "State" || ' ' || "LastError") FROM content."Jobs" WHERE "Id" = $1""", job);
    }

    private async Task<Guid> OpenRunAsync(SourceSeed seed, string kind = RunKinds.Sync)
    {
        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "State", "Phase", "StartedAt") VALUES ($1, $2, $3, $4, 'manual', 'running', 'fetch', now())
            """, id, seed.SourceId, seed.Classification, kind);
        return id;
    }

    private Task<string> StateAsync(Guid run) => Sql.ScalarAsync<string>(database.Connection(null), """SELECT "State" FROM content."Runs" WHERE "Id" = $1""", run);

    private Task<long> SyncsAsync(SourceSeed seed) => Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(*) FROM content."Jobs" WHERE "Class" = 'sync' AND "Payload" ->> 'sourceId' = $1
        """, seed.SourceId.ToString());
}
