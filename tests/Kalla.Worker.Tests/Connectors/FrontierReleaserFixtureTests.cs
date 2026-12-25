using System.Text.Json;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Persistence;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// A-51's fixtures against the real schema (connectors design §6.3): a 10,000-URL crawl of two sources never holds more than
/// ⌈rate × 2 s⌉ released fetches on its host, however the fetches finish; and the slot statement still spaces the requests of
/// two sources' released fetches and a preview on the same host by the host's interval.
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class FrontierReleaserFixtureTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private readonly Runs _running = new();
    private readonly RecordingJobQueue _queue = new();
    private readonly FixedCrawlPolicy _policy = new();
    private readonly string _host = $"{Guid.NewGuid():N}.example";

    private Infrastructure.Jobs.JobDatabase Worker => database.Database(RagDatabase.Worker);

    [Fact]
    public async Task A_ten_thousand_url_crawl_of_two_sources_never_holds_more_than_rate_times_two_seconds_released_on_its_host()
    {
        // 25 requests a second: ⌈25 × 2 s⌉ = 50 released at a time.
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(25);
        var (store, releaser) = Create();
        var runs = new[] { await StartAsync(store, manual: true), await StartAsync(store, manual: false) };
        foreach (var (run, index) in runs.Select((r, i) => (r, i)))
        {
            foreach (var chunk in Enumerable.Range(0, 5_000).Chunk(1_000))
            {
                await store.AdmitAsync(run, [.. chunk.Select(n => new FrontierAdmission($"https://{_host}/s{index}/p{n}", _host, (short)(n % 4), false))], Ct);
            }
        }

        // Each round the releaser ticks and some of the open fetches finish, in a random order and number (seeded).
        var random = new Random(51);
        var open = new List<(CrawlRunKey Run, string Hash)>();
        var released = 0;
        var most = 0;
        for (var round = 0; round < 2_000 && (released < 10_000 || open.Count > 0); round++)
        {
            released += await releaser.TickAsync(Ct);
            open.AddRange(_queue.Take().Select(j => (runs.Single(r => r.RunId == j.RunId), Hash(j))));
            var held = await ReleasedOnHostAsync();
            held.ShouldBe(open.Count);
            most = Math.Max(most, held);
            held.ShouldBeLessThanOrEqualTo(50, $"round {round}");

            foreach (var done in open.OrderBy(_ => random.Next()).Take(random.Next(0, open.Count + 1)).ToList())
            {
                await FinishAsync(store, done.Run, done.Hash);
                open.Remove(done);
            }
        }

        released.ShouldBe(10_000, "every URL released, none twice");
        most.ShouldBe(50, "the cap is reached, not only kept");
    }

    [Fact]
    public async Task The_slot_statement_spaces_two_sources_released_fetches_and_a_preview_on_one_host_by_its_interval()
    {
        // 4 requests a second: the releaser holds 8 released, and every request takes a slot from the one statement.
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(4);
        var hosts = new PostgresCrawlHostStore(Worker);
        var state = await hosts.EnsureAsync(new CrawlHostState { Host = _host, Kind = HostKind.Municipal, RequestsPerSecond = 4, MaxConnections = 4 }, Ct);
        var interval = HostBudgetPolicy.Interval(state, PolitenessProfile.Municipal);
        var (store, releaser) = Create();
        var one = await StartAsync(store, manual: true);
        var two = await StartAsync(store, manual: false);
        await store.AdmitAsync(one, [.. Enumerable.Range(0, 6).Select(n => new FrontierAdmission($"https://{_host}/one/{n}", _host, 1, false))], Ct);
        await store.AdmitAsync(two, [.. Enumerable.Range(0, 6).Select(n => new FrontierAdmission($"https://{_host}/two/{n}", _host, 1, false))], Ct);

        (await releaser.TickAsync(Ct)).ShouldBe(8);
        var jobs = _queue.Take();
        jobs.Select(j => j.RunId).Distinct().Count().ShouldBe(2, "both sources' fetches are released");

        // Every released fetch and four preview requests take their slots at once.
        async Task<DateTimeOffset> SlotAsync()
        {
            var slot = (await hosts.TryTakeSlotAsync(_host, interval, TimeSpan.FromMinutes(1), Ct))!;
            slot.Taken.ShouldBeTrue();
            return slot.At;
        }

        var fetches = jobs.Select(_ => SlotAsync());
        var preview = Enumerable.Range(0, 4).Select(_ => SlotAsync());
        var slots = (await Task.WhenAll(fetches.Concat(preview))).Order().ToList();

        slots.Count.ShouldBe(12);
        slots.Zip(slots.Skip(1)).ShouldAllBe(p => p.Second - p.First >= interval);
        foreach (var slot in slots)
        {
            slots.Count(s => s >= slot && s < slot.AddSeconds(1)).ShouldBeLessThanOrEqualTo(4);
        }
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

    private async Task<CrawlRunKey> StartAsync(PostgresCrawlStore store, bool manual)
    {
        var run = new CrawlRunKey(Guid.NewGuid(), "public", Guid.NewGuid(), null);
        await store.StartAsync(new CrawlRunRecord { RunId = run.RunId, Classification = run.Classification, SourceId = run.SourceId, MaxPages = 10_000, MaxDepth = 10 }, Ct);
        // A scheduled run in an always-open window, so the fixture runs at any hour.
        _running.Add(new ReleaseRun(run.RunId, run.SourceId, null, manual, manual ? null : "00:00-00:00"));
        return run;
    }

    /// <summary>The URLs released on the host and not yet finished, whichever source's.</summary>
    private async Task<int> ReleasedOnHostAsync() => (int)await Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(DISTINCT (c."Classification", c."UrlHash")) FROM content."CrawlClaims" c
        JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
        WHERE f."Host" = $1 AND c."State" = 'released'
        """, _host);

    private static string Hash(Domain.Ports.JobRequest job) => JsonDocument.Parse(job.Payload).RootElement.GetProperty("urlHash").GetString()!;

    private sealed class Runs : IReleaseRuns
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ReleaseRun> _runs = new();

        public void Add(ReleaseRun run) => _runs[run.RunId] = run;

        public Task<IReadOnlyList<ReleaseRun>> RunningAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReleaseRun>>([.. runIds.Where(_runs.ContainsKey).Select(id => _runs[id])]);
    }
}
