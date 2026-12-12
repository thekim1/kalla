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
        await store.CompleteAsync(jobs[0].RunId == one.RunId ? one : two, first, null, Ct);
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
        await store.CompleteAsync(waiting, Hash(job), null, Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(1);
        _queue.Take().ShouldHaveSingleItem().RunId.ShouldBe(late.RunId);
    }

    private (PostgresCrawlStore Store, FrontierReleaser Releaser) Create()
    {
        var store = new PostgresCrawlStore(Worker, TimeProvider.System);
        var budget = new HostBudget(new PostgresCrawlHostStore(Worker), _policy, TimeProvider.System);
        return (store, new FrontierReleaser(store, store, _running, budget, _policy, _queue, TimeProvider.System));
    }

    private async Task<CrawlRunKey> StartAsync(PostgresCrawlStore store, bool manual, string? window = null)
    {
        var run = new CrawlRunKey(Guid.NewGuid(), "public", Guid.NewGuid());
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
