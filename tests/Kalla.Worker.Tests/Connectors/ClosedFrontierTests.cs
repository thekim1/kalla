using System.Text.Json;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Tests.Engine;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// A closed source's own rows in the frontier, against the real schema (connectors design §6.2): the key they have, an address in both parts
/// that is claimed, released, leased, failed and answered twice without one touching the other, the host's budget that holds for both, and a last
/// response from before the mark that serves nobody but the source it was fetched for.
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class ClosedFrontierTests(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private readonly Runs _running = new();
    private readonly RecordingJobQueue _queue = new();
    private readonly FixedCrawlPolicy _policy = new();
    private readonly string _host = $"{Guid.NewGuid():N}.example";

    private Infrastructure.Jobs.JobDatabase Worker => database.Database(RagDatabase.Worker);

    [Fact]
    public async Task The_key_is_the_one_that_the_statements_build()
    {
        var source = Guid.NewGuid();
        var url = $"https://{_host}/å?a=1";
        foreach (var partitioned in new[] { false, true })
        {
            (await Sql.ScalarAsync<string>(database.Connection(null), $"""
                SELECT encode({CrawlSql.KeyOfDocument}, 'hex') FROM (SELECT $1::uuid AS "SourceId", $2::boolean AS "Partitioned", sha256(convert_to($3, 'UTF8')) AS "IdentityHash") d
                """, source, partitioned, url)).ShouldBe(FrontierKey.Of(partitioned ? source : null, url));
            (await Sql.ScalarAsync<bool>(database.Connection(null), $"""
                SELECT {CrawlSql.IsPartitioned} FROM (SELECT decode($1, 'hex') AS "UrlHash", $2::text AS "Url") f
                """, FrontierKey.Of(partitioned ? source : null, url), url)).ShouldBe(partitioned);
        }

        FrontierKey.Of(source, url).ShouldNotBe(FrontierKey.Of(Guid.NewGuid(), url));
    }

    [Fact]
    public async Task One_address_in_both_parts_is_two_jobs_two_requests_and_two_answers_within_one_hosts_budget()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(2); // four at a time
        var (store, releaser) = Create();
        var open = await StartAsync(store, closed: false);
        var closed = await StartAsync(store, closed: true);
        var another = await StartAsync(store, closed: true);
        foreach (var run in new[] { open, closed, another })
        {
            (await store.AdmitAsync(run, [Admission("/a"), Admission("/b")], Ct)).Admitted.Count.ShouldBe(2);
        }

        (await releaser.TickAsync(Ct)).ShouldBe(4, "the host's budget is one, whoever's the addresses are");
        (await store.OpenLoadAsync(Ct)).ReleasedUrls[_host].ShouldBe(4);
        var jobs = _queue.Take();
        jobs.Select(j => j.DedupKey).ShouldBeUnique();
        foreach (var job in jobs.ToList())
        {
            await FinishAsync(store, new[] { open, closed, another }.Single(r => r.RunId == job.RunId), Hash(job));
        }

        (await releaser.TickAsync(Ct)).ShouldBe(2);
        jobs = [.. jobs, .. _queue.Take()];
        jobs.Select(j => j.DedupKey).Order(StringComparer.Ordinal).ShouldBe(new[] { open, closed, another }
            .SelectMany(r => new[] { "/a", "/b" }.Select(p => $"fetch:internal:{r.KeyOf(Url(p))}")).Order(StringComparer.Ordinal));
        (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."CrawlFrontier" WHERE "Url" = $1""", Url("/a"))).ShouldBe(3);

        // The page limit counts the source's own addresses, each once.
        (await store.AdmitAsync(closed, [Admission("/a"), Admission("/b")], Ct)).Admitted.ShouldBeEmpty();
        var more = await store.AdmitAsync(closed, [.. Enumerable.Range(0, 100).Select(i => Admission($"/more/{i}"))], Ct);
        (more.Admitted.Count, more.LimitHit, (await store.GetAsync(closed.RunId, Ct))!.Admitted).ShouldBe((98, true, 100));
    }

    [Fact]
    public async Task What_happens_to_one_parts_row_leaves_the_others_as_it_is()
    {
        _policy.Overrides[_host] = FixedCrawlPolicy.Budget(10);
        var (store, releaser) = Create();
        var open = await StartAsync(store, closed: false, row: true);
        var closed = await StartAsync(store, closed: true, row: true);
        await store.AdmitAsync(open, [Admission("/a") with { RemovalCheck = true }], Ct);
        await store.AdmitAsync(closed, [Admission("/a")], Ct);
        (await releaser.TickAsync(Ct)).ShouldBe(2);
        _queue.Take();
        var (its, own) = (open.KeyOf(Url("/a")), closed.KeyOf(Url("/a")));

        // Two requests at the same time: neither waits for the other's lease, and a removal check asks as if the other claim weren't there.
        (await store.AcquireRequestAsync(open, its, TimeSpan.FromMinutes(10), false, Ct)).ShouldBe(RequestLeaseResult.Acquired);
        (await store.AcquireRequestAsync(closed, own, TimeSpan.FromMinutes(10), false, Ct)).ShouldBe(RequestLeaseResult.Acquired);
        (await store.OpenClaimsAsync("internal", its, Ct)).ShouldHaveSingleItem().SourceId.ShouldBe(open.SourceId);
        (await store.OpenClaimsAsync("internal", own, Ct)).ShouldHaveSingleItem().SourceId.ShouldBe(closed.SourceId);

        // The closed one's answer is its own: the open one is still waiting for its request, and has no answer.
        await store.CompleteAsync(closed, own, new FrontierFacts(DateTimeOffset.UtcNow, 200, "\"e\"", null, new string('a', 64), null), Ct);
        (await store.GetAsync(open.SourceId, "internal", its, Ct)).ShouldNotBeNull().ShouldSatisfyAllConditions(r => r.State.ShouldBe(FrontierState.Released),
            r => r.LastFetchedAt.ShouldBeNull(), r => r.ContentHash.ShouldBeNull(), r => r.ETag.ShouldBeNull());

        // The open one's fetch fails for good: its claim alone is given up, and the orphan pass finds nothing of the closed source.
        await store.AdmitAsync(closed with { RunId = (await StartAsync(store, closed: true, closed.SourceId, row: true)).RunId }, [Admission("/a")], Ct);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = CASE WHEN "DedupKey" = $1 THEN 'dead' ELSE 'succeeded' END, "CompletedAt" = now() WHERE "DedupKey" = ANY($2) AND "State" = 'queued'
            """, "fetch:internal:" + its, new[] { "fetch:internal:" + its, "fetch:internal:" + own });
        (await releaser.TickAsync(Ct)).ShouldBe(2);
        _queue.Take().Select(j => (Hash(j), GiveUpOf(j))).ShouldBe([(its, FrontierReleaser.GiveUpReason), (own, null)], ignoreOrder: true);
    }

    [Fact]
    public async Task An_answer_from_before_a_source_was_marked_serves_that_source_alone()
    {
        var store = new PostgresCrawlStore(Worker, TimeProvider.System);
        var marked = await EngineKit.SeedUrlListAsync(database, [new Uri(Url("/a"))]);
        var other = await EngineKit.SeedUrlListAsync(database, [new Uri(Url("/a"))]);
        try
        {
            // Both were open: one's request served both. The document it made is there, with its raw content in the shared part.
            var its = await StartAsync(store, closed: false, marked.SourceId, row: true);
            var first = await StartAsync(store, closed: false, other.SourceId, row: true);
            var key = first.KeyOf(Url("/a"));
            foreach (var run in new[] { its, first })
            {
                await store.AdmitAsync(run, [Admission("/a")], Ct);
            }

            var hash = new string('b', 64);
            await store.CompleteAsync(its, key, new FrontierFacts(DateTimeOffset.UtcNow, 200, "\"e\"", null, hash, null), Ct);
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "MediaType",
                                                "FirstSeenAt", "LastSeenAt")
                VALUES (gen_random_uuid(), $1, 'internal', 'url', $2, sha256(convert_to($2, 'UTF8')), decode($3, 'hex'), 1, 'text/html', now(), now())
                """, marked.SourceId, Url("/a"), hash);
            var before = (await store.GetAsync(other.SourceId, "internal", key, Ct)).ShouldNotBeNull();
            (before.ContentHash, before.AnsweredSinceClaim, before.AnsweredForClosed).ShouldBe((hash, true, false));
            (await store.ResponseOfAsync(before, Ct)).ShouldNotBeNull();
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."CrawlClaims" SET "State" = 'released' WHERE "SourceId" = $1""", other.SourceId);
            (await store.AcquireRequestAsync(first, key, TimeSpan.FromMinutes(1), false, Ct)).ShouldBe(RequestLeaseResult.Answered);

            await ClosedKit.MarkAsync(database, marked);

            var after = (await store.GetAsync(other.SourceId, "internal", key, Ct)).ShouldNotBeNull();
            (after.LastFetchedAt, after.LastStatus, after.ETag, after.ContentHash, after.LastRunId, after.AnsweredForClosed).ShouldBe((null, null, null, null, null, true));
            (await store.ResponseOfAsync(before, Ct)).ShouldBeNull("also for a fetch that read the row before the mark");
            (await store.AcquireRequestAsync(first, key, TimeSpan.FromMinutes(1), after.AnsweredForClosed, Ct)).ShouldBe(RequestLeaseResult.Acquired, "it asks for itself");

            // Its own claim in the shared part still says what it has; in its own part it has no answer yet.
            (await store.GetAsync(marked.SourceId, "internal", key, Ct)).ShouldNotBeNull().ContentHash.ShouldBe(hash);
            var closed = await StartAsync(store, closed: true, marked.SourceId, row: true);
            closed.Owns((await store.GetAsync(marked.SourceId, "internal", key, Ct))!).ShouldBeFalse();
            await store.AdmitAsync(closed, [Admission("/a")], Ct);
            var own = (await store.GetAsync(marked.SourceId, "internal", closed.KeyOf(Url("/a")), Ct)).ShouldNotBeNull();
            closed.Owns(own).ShouldBeTrue();
            (own.LastFetchedAt, own.SourceContentHash).ShouldBe((null, null), "a document in the shared part is no answer in its own");
        }
        finally
        {
            await EngineKit.PauseAsync(database, marked);
            await EngineKit.PauseAsync(database, other);
        }
    }

    private (PostgresCrawlStore Store, FrontierReleaser Releaser) Create()
    {
        var store = new PostgresCrawlStore(Worker, TimeProvider.System);
        var budget = new HostBudget(new PostgresCrawlHostStore(Worker), _policy, TimeProvider.System);
        var jobs = new RecordingDatabaseQueue(_queue, new Infrastructure.Jobs.PostgresJobQueue(Worker, new Infrastructure.Jobs.JobWakeUps(TimeProvider.System)));
        return (store, new FrontierReleaser(store, store, _running, budget, _policy, jobs, TimeProvider.System));
    }

    private async Task FinishAsync(PostgresCrawlStore store, CrawlRunKey run, string hash)
    {
        await store.CompleteAsync(run, hash, null, Ct);
        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."Jobs" SET "State" = 'succeeded', "CompletedAt" = now() WHERE "DedupKey" = $1 AND "State" IN ('queued', 'running')
            """, $"fetch:{run.Classification}:{hash}");
    }

    private async Task<CrawlRunKey> StartAsync(PostgresCrawlStore store, bool closed, Guid? source = null, bool row = false)
    {
        var id = source ?? Guid.NewGuid();
        var run = new CrawlRunKey(id, "internal", Guid.NewGuid(), closed ? id : null);
        await store.StartAsync(new CrawlRunRecord { RunId = run.RunId, Classification = run.Classification, SourceId = run.SourceId, MaxPages = 100, MaxDepth = 10 }, Ct);
        _running.Add(new ReleaseRun(run.RunId, run.SourceId, null, true, null));
        if (row)
        {
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."Runs" ("Id", "Classification", "SourceId", "Kind", "Trigger", "State", "StartedAt") VALUES ($1, 'internal', $2, 'sync', 'manual', 'running', now())
                """, run.RunId, run.SourceId);
        }

        return run;
    }

    private string Url(string path) => $"https://{_host}{path}";

    private FrontierAdmission Admission(string path) => new(Url(path), _host, 0, false);

    private static string Hash(Domain.Ports.JobRequest job) => JsonDocument.Parse(job.Payload).RootElement.GetProperty("urlHash").GetString()!;

    private static string? GiveUpOf(Domain.Ports.JobRequest job) =>
        JsonDocument.Parse(job.Payload).RootElement.TryGetProperty("giveUp", out var reason) && reason.ValueKind == JsonValueKind.String ? reason.GetString() : null;

    private sealed class Runs : IReleaseRuns
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ReleaseRun> _runs = new();

        public void Add(ReleaseRun run) => _runs[run.RunId] = run;

        public Task<IReadOnlyList<ReleaseRun>> RunningAsync(IReadOnlyCollection<Guid> runIds, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ReleaseRun>>([.. runIds.Where(_runs.ContainsKey).Select(id => _runs[id])]);
    }
}
