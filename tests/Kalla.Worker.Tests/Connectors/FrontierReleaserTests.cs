using System.Text.Json;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Persistence;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// The frontier releaser against the real schema (connectors design §6.3, §6.5): per host at most ⌈rate × 2 s⌉ released
/// claims across every source, spaced by the host's interval; removal checks, then manual runs, then depth; a run outside its
/// night window releases nothing unless the host's profile says <c>crawlWindow: any</c>; a host the run paused three times, and
/// a run that is not running, get nothing; one job per URL releases every open run's claim of it, and a claim that comes while
/// that job is in flight waits for it.
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class FrontierReleaserTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private readonly Runs _running = new();
    private readonly RecordingJobQueue _queue = new();
    private readonly FixedCrawlPolicy _policy = new();
    private readonly string _host = $"{Guid.NewGuid():N}.example";

    private Infrastructure.Jobs.JobDatabase Worker => database.Database(RagDatabase.Worker);

    [Fact]
    public async Task A_host_never_holds_more_than_rate_times_two_seconds_released_across_sources_and_gets_more_as_they_finish()
    {
        // 2 requests a second: ⌈2 × 2 s⌉ = 4 released at a time, whichever source's.
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(2);
        var (store, releaser) = Create();
        var one = await StartAsync(store, manual: true);
        var two = await StartAsync(store, manual: true);
        await store.AdmitAsync(one, [.. Enumerable.Range(0, 10).Select(i => Admission($"/one/{i}", 1))], Ct);
        await store.AdmitAsync(two, [.. Enumerable.Range(0, 10).Select(i => Admission($"/two/{i}", 1))], Ct);

        (await releaser.TickAsync(Ct)).ShouldBe(4);
        var jobs = _queue.Take();
        // From the host's next free time on, spaced by its interval (0.5 s).
        jobs[0].Delay.ShouldBeLessThan(TimeSpan.FromSeconds(0.5));
        jobs.Zip(jobs.Skip(1)).Select(p => p.Second.Delay - p.First.Delay).ShouldAllBe(d => d == TimeSpan.FromSeconds(0.5));
        jobs.ShouldAllBe(j => j.Class == "fetch" && j.DedupKey!.StartsWith("fetch:", StringComparison.Ordinal));
        // Negative proof: nothing more while all four are open.
        (await releaser.TickAsync(Ct)).ShouldBe(0);

        var first = Hash(jobs[0]);
        await FinishAsync(store, jobs[0].RunId == one.RunId ? one : two, first);
        (await releaser.TickAsync(Ct)).ShouldBe(1, "one finished, one more released");
        (await store.OpenLoadAsync(Ct)).ReleasedUrls[_host].ShouldBe(4);
    }

    [Fact]
    public async Task Removal_checks_go_first_then_a_manual_runs_claims_then_the_lowest_depth()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var scheduled = await StartAsync(store, manual: false);
        var manual = await StartAsync(store, manual: true);
        await store.AdmitAsync(scheduled, [Admission("/shallow", 0), Admission("/deeper", 2)], Ct);
        await store.AdmitAsync(manual, [Admission("/manual", 3)], Ct);
        await store.AdmitAsync(scheduled, [Admission("/gone", 0) with { RemovalCheck = true }], Ct);

        (await releaser.TickAsync(Ct)).ShouldBe(4);

        _queue.Take().Select(j => (j.RunId, Hash(j))).ShouldBe([
            (scheduled.RunId, Admission("/gone", 0).UrlHash),
            (manual.RunId, Admission("/manual", 3).UrlHash),
            (scheduled.RunId, Admission("/shallow", 0).UrlHash),
            (scheduled.RunId, Admission("/deeper", 2).UrlHash),
        ]);
    }

    [Fact]
    public async Task A_run_outside_its_night_window_releases_nothing_unless_the_hosts_profile_says_any_time()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));
        // A one-minute window an hour from now (Stockholm time) is closed now.
        var run = await StartAsync(store, manual: false, window: $"{local.AddHours(1):HH:mm}-{local.AddHours(1).AddMinutes(1):HH:mm}");
        await store.AdmitAsync(run, [Admission("/a", 0), Admission("/b", 1)], Ct);

        (await releaser.TickAsync(Ct)).ShouldBe(0);
        (await store.HostLoadAsync(run, Ct)).Single().ShouldBe(new HostLoad(_host, 2, 0));

        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10) with { CrawlWindow = "any" };
        (await releaser.TickAsync(Ct)).ShouldBe(2, "a crawlWindow: any host is crawled at any time (§6.6)");
    }

    [Fact]
    public async Task A_host_the_run_paused_three_times_and_a_run_that_is_not_running_get_nothing()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var paused = await StartAsync(store, manual: true);
        var ended = await StartAsync(store, manual: true);
        await store.AdmitAsync(paused, [Admission("/p", 0)], Ct);
        await store.AdmitAsync(ended, [Admission("/e", 0)], Ct);
        _running.Remove(ended.RunId);
        for (var i = 0; i < FrontierReleaser.MaxPausesPerRun; i++)
        {
            await store.PauseHostAsync(paused.RunId, _host, "crawl.breaker", null, Ct);
        }

        (await releaser.TickAsync(Ct)).ShouldBe(0);

        // Negative proof: two pauses leave the host to the run.
        var again = await StartAsync(store, manual: true);
        await store.AdmitAsync(again, [Admission("/again", 0)], Ct);
        for (var i = 0; i < FrontierReleaser.MaxPausesPerRun - 1; i++)
        {
            await store.PauseHostAsync(again.RunId, _host, "crawl.breaker", null, Ct);
        }

        (await releaser.TickAsync(Ct)).ShouldBe(1);
        _queue.Take().Single().RunId.ShouldBe(again.RunId);
    }

    [Fact]
    public async Task One_job_releases_a_urls_claims_of_every_open_run_led_by_one_that_may_fetch_and_a_later_claim_waits_for_it()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var local = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Stockholm"));
        var waiting = await StartAsync(store, manual: false, window: $"{local.AddHours(1):HH:mm}-{local.AddHours(1).AddMinutes(1):HH:mm}");
        var manual = await StartAsync(store, manual: true);
        await store.AdmitAsync(waiting, [Admission("/shared", 0)], Ct);
        await store.AdmitAsync(manual, [Admission("/shared", 1)], Ct);

        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var job = _queue.Take().ShouldHaveSingleItem();
        // The run outside its window is served; the request is the manual run's, though the other claim came first and lies shallower.
        (job.RunId, job.DedupKey).ShouldBe(((Guid?)manual.RunId, $"fetch:public:{Admission("/shared", 0).UrlHash}"));
        (await store.GetAsync(waiting.SourceId, "public", Hash(job), Ct))!.State.ShouldBe(FrontierState.Released);
        (await store.OpenLoadAsync(Ct)).ReleasedUrls[_host].ShouldBe(1, "one URL, whatever its claims");

        // A third source's claim of the URL while its job is in flight waits for it (the queue keeps one job per key).
        var late = await StartAsync(store, manual: true);
        await store.AdmitAsync(late, [Admission("/shared", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(0);
        await store.CompleteAsync(manual, Hash(job), null, Ct);
        await FinishAsync(store, waiting, Hash(job));
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        _queue.Take().ShouldHaveSingleItem().RunId.ShouldBe(late.RunId);
    }

    [Fact]
    public async Task A_cancelled_runs_released_claim_does_not_hold_a_url_back_and_a_live_fetch_job_does_until_it_ends()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var cancelled = await StartAsync(store, manual: true);
        await store.AdmitAsync(cancelled, [Admission("/a", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var hash = Hash(_queue.Take().ShouldHaveSingleItem());

        // The run is cancelled with its claim released (a cancel cancels the run's jobs and leaves its claims as they are):
        // another source's claim of the URL is released all the same.
        _running.Remove(cancelled.RunId);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Runs" ("Id", "Classification", "SourceId", "Kind", "Trigger", "State", "StartedAt", "FinishedAt")
            VALUES ($1, 'public', $2, 'sync', 'manual', 'cancelled', now(), now())
            """, cancelled.RunId, cancelled.SourceId);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'cancelled', "CompletedAt" = now() WHERE "RunId" = $1
            """, cancelled.RunId);
        var other = await StartAsync(store, manual: true);
        await store.AdmitAsync(other, [Admission("/a", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(1, "a cancelled run's claim holds nothing back");
        _queue.Take().ShouldHaveSingleItem().RunId.ShouldBe(other.RunId);

        // The URL's job still queued or running (its last claim committed, the dispatcher not yet done) holds a new claim back,
        // as the queue would drop a second job of its key.
        await store.CompleteAsync(other, hash, null, Ct);
        var third = await StartAsync(store, manual: true);
        await store.AdmitAsync(third, [Admission("/a", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(0, "the URL's job is still queued");
        await FinishAsync(store, other, hash);
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        _queue.Take().ShouldHaveSingleItem().RunId.ShouldBe(third.RunId);
    }

    [Fact]
    public async Task When_the_budget_cuts_the_release_the_removal_check_and_the_manual_runs_claim_are_the_ones_released()
    {
        // 1 request a second: ⌈1 × 2 s⌉ = 2 of the four pending, chosen by the SQL's order (not only sorted after it).
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(1);
        var (store, releaser) = Create();
        var scheduled = await StartAsync(store, manual: false);
        var manual = await StartAsync(store, manual: true);
        await store.AdmitAsync(scheduled, [Admission("/shallow", 0), Admission("/deeper", 2)], Ct);
        await store.AdmitAsync(manual, [Admission("/manual", 3)], Ct);
        await store.AdmitAsync(scheduled, [Admission("/gone", 0) with { RemovalCheck = true }], Ct);

        (await releaser.TickAsync(Ct)).ShouldBe(2);
        var jobs = _queue.Take();
        jobs.Select(j => (j.RunId, Hash(j))).ShouldBe([
            (scheduled.RunId, Admission("/gone", 0).UrlHash),
            (manual.RunId, Admission("/manual", 3).UrlHash),
        ]);

        await FinishAsync(store, scheduled, Hash(jobs[0]));
        await FinishAsync(store, manual, Hash(jobs[1]));
        (await releaser.TickAsync(Ct)).ShouldBe(2);
        _queue.Take().Select(Hash).ShouldBe([Admission("/shallow", 0).UrlHash, Admission("/deeper", 2).UrlHash]);
    }

    [Fact]
    public async Task New_jobs_are_spaced_after_the_ones_still_out_and_a_paused_host_gets_none_while_a_blocked_one_is_released()
    {
        // 2 requests a second (0.5 s apart): four out, two of them done, the next two come after the two still out.
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(2);
        var (store, releaser) = Create();
        var run = await StartAsync(store, manual: true);
        await store.AdmitAsync(run, [.. Enumerable.Range(0, 8).Select(n => Admission($"/p{n}", 1))], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(4);
        var out1 = _queue.Take();
        await FinishAsync(store, run, Hash(out1[0]));
        await FinishAsync(store, run, Hash(out1[1]));

        // Of the two still out one is running (its slot taken, which NextAllowedAt holds), one queued: the next two come after
        // the queued one only.
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'running', "LeaseOwner" = gen_random_uuid(), "LeaseUntil" = now() + interval '5 minutes' WHERE "DedupKey" = $1
            """, $"fetch:public:{Hash(out1[2])}");
        (await releaser.TickAsync(Ct)).ShouldBe(2);
        var next = _queue.Take();
        next[0].Delay.ShouldBeGreaterThanOrEqualTo(TimeSpan.FromSeconds(0.45), "after the queued one");
        next[0].Delay.ShouldBeLessThan(TimeSpan.FromSeconds(0.95), "not after the running one too");
        (next[1].Delay - next[0].Delay).ShouldBe(TimeSpan.FromSeconds(0.5));

        // Paused (a 429's back-off, §6.4): nothing more for the host. Blocked: its claims are released, and their fetches end
        // them as not reached.
        foreach (var job in out1.Skip(2).Concat(next))
        {
            await FinishAsync(store, run, Hash(job));
        }

        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."CrawlHosts" SET "PausedUntil" = now() + interval '5 minutes' WHERE "Host" = $1""", _host);
        (await releaser.TickAsync(Ct)).ShouldBe(0, "paused");
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."CrawlHosts" SET "BlockedAt" = now() WHERE "Host" = $1""", _host);
        (await releaser.TickAsync(Ct)).ShouldBe(2, "blocked: released to be ended");
    }

    [Fact]
    public async Task A_released_url_whose_job_was_lost_is_enqueued_again_once()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var run = await StartAsync(store, manual: true);
        await store.AdmitAsync(run, [Admission("/a", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var hash = Hash(_queue.Take().ShouldHaveSingleItem());
        (await releaser.TickAsync(Ct)).ShouldBe(0, "its job is queued");

        // The job is gone with its claim still released (an enqueue lost to a tick cut short, or a job cancelled by hand).
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "DedupKey" = $1""", $"fetch:public:{hash}");
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var again = _queue.Take().ShouldHaveSingleItem();
        (again.RunId, Hash(again), again.Delay).ShouldBe((run.RunId, hash, FrontierReleaser.OrphanDelay));
        (await releaser.TickAsync(Ct)).ShouldBe(0, "enqueued again once");
    }

    [Fact]
    public async Task A_url_whose_job_failed_for_good_gets_one_job_that_gives_its_claims_up_and_no_cancelled_runs_failure_does()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var run = await StartAsync(store, manual: true);
        var other = await StartAsync(store, manual: true);
        var cancelled = await StartAsync(store, manual: true);
        var a = Admission("/a", 0).UrlHash;

        // A job of the URL that died in an earlier run says nothing about this one's claims: they are fetched. Nor does one that
        // died under a run cancelled with its claim of the URL still released (a cancel leaves its claims as they are).
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Jobs" ("Id", "Class", "DepartmentId", "Classification", "Payload", "MaxAttempts", "DedupKey", "State", "RunId", "EnqueuedAt", "CompletedAt")
            VALUES (gen_random_uuid(), 'fetch', NULL, 'public', '{}', 5, $1, 'dead', gen_random_uuid(), now() - interval '1 day', now() - interval '1 day')
            """, $"fetch:public:{a}");
        await store.AdmitAsync(cancelled, [Admission("/a", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        _queue.Take().ShouldHaveSingleItem();
        _running.Remove(cancelled.RunId);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Runs" ("Id", "Classification", "SourceId", "Kind", "Trigger", "State", "StartedAt", "FinishedAt")
            VALUES ($1, 'public', $2, 'sync', 'manual', 'cancelled', now(), now())
            """, cancelled.RunId, cancelled.SourceId);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'dead', "CompletedAt" = now() WHERE "RunId" = $1 AND "State" = 'queued'
            """, cancelled.RunId);

        await store.AdmitAsync(run, [Admission("/a", 0)], Ct);
        await store.AdmitAsync(other, [Admission("/a", 1)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var hash = Hash(_queue.Take().ShouldHaveSingleItem());

        // Its job is lost: with only those failures on record, the URL is enqueued again to be fetched.
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "DedupKey" = $1 AND "State" = 'queued'""", $"fetch:public:{hash}");
        (await releaser.TickAsync(Ct)).ShouldBe(1, "the old failures do not end the new claims");
        GiveUpOf(_queue.Take().ShouldHaveSingleItem()).ShouldBeNull();

        // This job dies (its attempts spent): one job, at once, that fetches nothing and ends both running runs' claims as
        // failed (the engine's part: EngineCrawlTests); until it has, they stay released and nothing more is enqueued.
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'dead', "CompletedAt" = now() WHERE "DedupKey" = $1 AND "State" = 'queued'
            """, $"fetch:public:{hash}");
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var giveUp = _queue.Take().ShouldHaveSingleItem();
        (giveUp.RunId, GiveUpOf(giveUp), giveUp.Delay).ShouldBe((run.RunId, FrontierReleaser.GiveUpReason, TimeSpan.Zero));
        (await releaser.TickAsync(Ct)).ShouldBe(0, "its job is queued");

        // Should the job that gives up fail for good too, the claims end here and nothing more is enqueued for the URL.
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'failed', "CompletedAt" = now() WHERE "DedupKey" = $1 AND "State" = 'queued'
            """, $"fetch:public:{hash}");
        (await releaser.TickAsync(Ct)).ShouldBe(0, "no give-up after a failed give-up");
        _queue.Take().ShouldBeEmpty();
        (await Sql.ScalarAsync<long>(database.Connection(null), """
            SELECT count(*) FROM content."CrawlClaims" WHERE "UrlHash" = decode($1, 'hex') AND "RunId" = ANY($2) AND "State" <> 'idle'
            """, hash, new[] { run.RunId, other.RunId })).ShouldBe(0);
    }

    [Fact]
    public async Task Orphaned_claims_come_by_url_then_depth_with_whether_the_url_failed_for_good_and_whether_a_give_up_did()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var run = await StartAsync(store, manual: true);
        var other = await StartAsync(store, manual: true);
        await store.AdmitAsync(run, [Admission("/a", 1), Admission("/b", 0)], Ct);
        await store.AdmitAsync(other, [Admission("/a", 0)], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(2);
        var hashes = _queue.Take().Select(Hash).ToList();
        var a = Admission("/a", 0).UrlHash;
        var b = Admission("/b", 0).UrlHash;
        hashes.ShouldBe([a, b], ignoreOrder: true);

        // Both jobs are gone; /a's fetch failed for good in this run (a dead job) and so did the job that gave its claims up.
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "DedupKey" = ANY($1)""",
            (object)hashes.Select(h => $"fetch:public:{h}").ToArray());
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."Jobs" ("Id", "Class", "DepartmentId", "Classification", "Payload", "MaxAttempts", "DedupKey", "State", "RunId", "EnqueuedAt", "CompletedAt")
            VALUES (gen_random_uuid(), 'fetch', NULL, 'public', '{}', 5, $1, 'dead', $2, now(), now()),
                   (gen_random_uuid(), 'fetch', NULL, 'public', '{"giveUp": "fetch.abandoned"}', 5, $1, 'failed', $2, now(), now())
            """, $"fetch:public:{a}", run.RunId);

        var orphaned = (await store.OrphanedAsync(Ct)).Where(o => o.Claim.RunId == run.RunId || o.Claim.RunId == other.RunId).ToList();

        // By URL hash, then depth: /a's claim of the other run (depth 0) before this run's (depth 1), each with /a's failures.
        var expected = new[]
        {
            (a, other.RunId, true, true),
            (a, run.RunId, true, true),
            (b, run.RunId, false, false),
        }.OrderBy(e => e.Item1, StringComparer.Ordinal).ToList();
        orphaned.Select(o => (o.Claim.UrlHash, o.Claim.RunId, o.Failed, o.GaveUp)).ShouldBe(expected);
    }

    private static string? GiveUpOf(Domain.Ports.JobRequest job) =>
        JsonDocument.Parse(job.Payload).RootElement.TryGetProperty("giveUp", out var reason) && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;

    [Fact]
    public async Task A_run_whose_window_cannot_be_read_sends_nothing_and_holds_no_other_source_back()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var unreadable = await StartAsync(store, manual: false, window: "22-06");
        var manual = await StartAsync(store, manual: true);
        await store.AdmitAsync(unreadable, [Admission("/a", 0), Admission("/only", 0)], Ct);
        await store.AdmitAsync(manual, [Admission("/a", 0)], Ct);

        // The host goes on: /a goes out on the manual run's claim and serves the other's with it; /only waits.
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        var job = _queue.Take().ShouldHaveSingleItem();
        (job.RunId, Hash(job)).ShouldBe((manual.RunId, Admission("/a", 0).UrlHash));
        (await Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT "State" FROM content."CrawlClaims" WHERE "RunId" = $1 AND "UrlHash" = decode($2, 'hex')
            """, unreadable.RunId, Admission("/a", 0).UrlHash)).ShouldBe("released");
    }

    private (PostgresCrawlStore Store, FrontierReleaser Releaser) Create()
    {
        var store = new PostgresCrawlStore(Worker, TimeProvider.System);
        var budget = new HostBudget(new PostgresCrawlHostStore(Worker), _policy, TimeProvider.System);
        var jobs = new RecordingDatabaseQueue(_queue, new Infrastructure.Jobs.PostgresJobQueue(Worker, new Infrastructure.Jobs.JobWakeUps(TimeProvider.System)));
        return (store, new FrontierReleaser(store, store, _running, budget, _policy, jobs, TimeProvider.System));
    }

    /// <summary>The URL's fetch is done: its claim of <paramref name="run"/> and the URL's job (the dispatcher's completion).</summary>
    private async Task FinishAsync(PostgresCrawlStore store, CrawlRunKey run, string hash)
    {
        await store.CompleteAsync(run, hash, null, Ct);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'succeeded', "CompletedAt" = now() WHERE "DedupKey" = $1 AND "State" IN ('queued', 'running')
            """, $"fetch:{run.Classification}:{hash}");
    }

    private async Task<CrawlRunKey> StartAsync(PostgresCrawlStore store, bool manual, string? window = null)
    {
        var run = new CrawlRunKey(Guid.NewGuid(), "public", Guid.NewGuid(), null);
        await store.StartAsync(new CrawlRunRecord { RunId = run.RunId, Classification = run.Classification, SourceId = run.SourceId, MaxPages = 100, MaxDepth = 10 }, Ct);
        _running.Add(new ReleaseRun(run.RunId, run.SourceId, null, manual, manual ? null : window));
        return run;
    }

    private FrontierAdmission Admission(string path, short depth)
    {
        var url = $"https://{_host}{path}";
        return new FrontierAdmission(url, _host, depth, false);
    }

    private static string Hash(Domain.Ports.JobRequest job) => JsonDocument.Parse(job.Payload).RootElement.GetProperty("urlHash").GetString()!;

    private sealed class Runs : IReleaseRuns
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ReleaseRun> _runs = new();

        public void Add(ReleaseRun run) => _runs[run.RunId] = run;

        public void Remove(Guid runId) => _runs.TryRemove(runId, out _);

        public Task<IReadOnlyList<ReleaseRun>> RunningAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReleaseRun>>([.. runIds.Where(_runs.ContainsKey).Select(id => _runs[id])]);
    }
}
