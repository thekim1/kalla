using System.Globalization;
using System.Reflection;
using System.Text;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Crawl;
using Kalla.Worker.Connectors.Hosts;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Engine;
using Kalla.Worker.Tests.Engine;

namespace Kalla.Worker.Tests.Connectors;

/// <summary>
/// K-28 (#1476, to-verify row 196): what the frontier releaser's per-second queries cost on a frontier of umea.se's size, and
/// <c>rag.crawl.releaser.duration</c>'s p95 against connectors design §6.3's 0.5 s. The frontier is generated in the real
/// schema: two running crawl runs with 13,700 claims over six hosts (3,500 URLs claimed by both), a cancelled run's 300
/// claims, three other sources' 10,000 idle claims, 26 weeks of past runs and a week of terminal jobs. The crawl is then
/// played to its end, one round a simulated second: the releaser ticks (measured), then the fetch jobs due in that second
/// run as the engine's would (<see cref="RunDueJobsAsync"/>): one job serves every released claim of its URL, at most the
/// host's rate of requests a second, and the response serves a shared URL's other claims in the same job (connectors design
/// §6.2 step 4). Every response here is one any source may take (one fetch mode, a 200), so a URL costs one request; in the
/// engine a later claim the response cannot serve sends its own (§6.2 step 2). At about 10 %, 50 % and 90 % served, the
/// tables are analyzed and the four queries explained (<c>EXPLAIN (ANALYZE, BUFFERS)</c>, five times, warm). With closed
/// sources beside them (K-62): two that crawl the same 3,000 addresses of one website, each in its own part of the frontier. Explicit, so
/// it runs only on request (about a minute):
/// <c>dotnet test --project tests/Kalla.Worker.Tests -- --filter-class "*FrontierReleaserCostMeasurements" --explicit only
/// --output Detailed</c>; <c>KALLA_MEASURE_REPORT</c> names a file the report is also written to.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class FrontierReleaserCostMeasurements(RagDatabaseFixture database) : DatabaseTest(database.ResetAsync)
{
    private const string Level = Classification.Public;
    private const string External = "www.vasterbottensmuseum.se";
    private const int Explains = 5;

    // Each host's URL groups: (host, group, URLs, claimed by A, claimed by B). A crawls the whole of www.umea.se, B a department's
    // part of it and its own sites; both reach visitumea.se and an external museum.
    private static readonly (string Host, string Group, int Count, bool A, bool B)[] Groups =
    [
        ("www.umea.se", "shared", 3_000, true, true),
        ("www.umea.se", "a", 4_000, true, false),
        ("www.umea.se", "b", 500, false, true),
        ("bibliotek.umea.se", "b", 1_200, false, true),
        ("visitumea.se", "shared", 300, true, true),
        ("visitumea.se", "a", 200, true, false),
        ("gymnasieantagningen.umea.se", "b", 500, false, true),
        ("kommunfakta.umea.se", "a", 200, true, false),
        (External, "shared", 200, true, true),
        (External, "a", 100, true, false),
    ];

    private static readonly string[] Municipal = ["www.umea.se", "bibliotek.umea.se", "visitumea.se", "gymnasieantagningen.umea.se", "kommunfakta.umea.se", Intranet];

    // The other sources' sites: their claims are idle, under succeeded runs. F once crawled a part of www.umea.se.
    private static readonly (string Host, string Group, int Count)[] Others =
    [
        ("www.umevatten.se", "d", 4_000),
        ("www.vakin.se", "e", 3_000),
        ("www.umea.se", "a", 3_000),
    ];

    // The website of the two closed sources, which both crawl all of it.
    private const string Intranet = "intranet.example";
    private const int ClosedPages = 3_000;

    private readonly StringBuilder _report = new();

    // The round each fetch job is due in, and each host's requests and responses served (RunDueJobsAsync).
    private readonly Dictionary<Guid, int> _due = [];
    private readonly Dictionary<string, (int Requests, int Answered, int First, int Last)> _hosts = new(StringComparer.Ordinal);

    [Theory(Explicit = true)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_releasers_queries_and_tick_on_a_frontier_of_umea_se_size(bool withClosed)
    {
        var a = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://www.umea.se/" }, crawlWindow = "00:00-00:00" }, Level);
        var b = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://bibliotek.umea.se/" }, crawlWindow = "00:00-00:00" }, Level);
        var c = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://www.umea.se/a/" } }, Level);
        var others = new List<SourceSeed>();
        foreach (var other in Others)
        {
            others.Add(await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{other.Host}/" } }, Level));
        }

        var closed = new List<SourceSeed>();
        for (var i = 0; withClosed && i < 2; i++)
        {
            closed.Add(await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{Intranet}/" }, crawlWindow = "00:00-00:00" }));
        }

        var sources = new[] { a, b, c }.Concat(others).Concat(closed).ToArray();
        try
        {
            await MeasureAsync(a, b, c, others, closed);
        }
        finally
        {
            var report = _report.ToString();
            TestContext.Current.TestOutputHelper!.WriteLine(report);
            if (Environment.GetEnvironmentVariable("KALLA_MEASURE_REPORT") is { Length: > 0 } path)
            {
                await File.WriteAllTextAsync(withClosed ? path + ".closed" : path, report, Ct);
            }

            await CleanUpAsync(sources);
        }
    }

    private async Task MeasureAsync(SourceSeed a, SourceSeed b, SourceSeed c, List<SourceSeed> others, List<SourceSeed> closed)
    {
        // 26 weekly runs of every source, each with its crawl run; then A's scheduled run and B's manual run running, and C's
        // run cancelled two hours ago.
        var past = new Dictionary<Guid, Guid>();
        foreach (var source in new[] { a, b, c }.Concat(others).Concat(closed))
        {
            for (var week = 26; week >= 1; week--)
            {
                past[source.SourceId] = await RunAsync(source, RunTriggers.Schedule, RunStates.Succeeded, TimeSpan.FromDays(7 * week));
            }
        }

        var runA = await RunAsync(a, RunTriggers.Schedule, RunStates.Running, TimeSpan.FromHours(1));
        var runB = await RunAsync(b, RunTriggers.Manual, RunStates.Running, TimeSpan.FromMinutes(50));
        var runC = await RunAsync(c, RunTriggers.Schedule, RunStates.Cancelled, TimeSpan.FromHours(2));
        List<Guid> running = [runA, runB];
        foreach (var source in closed)
        {
            var run = await RunAsync(source, RunTriggers.Schedule, RunStates.Running, TimeSpan.FromHours(1));
            running.Add(run);
            await OwnAsync(source, run);
        }

        foreach (var group in Groups)
        {
            await FrontierAsync(group.Host, group.Group, group.Count);
            if (group.A)
            {
                await ClaimsAsync(group.Host, group.Group, 0, group.Count, a.SourceId, runA, "pending");
            }

            if (group.B)
            {
                await ClaimsAsync(group.Host, group.Group, 0, group.Count, b.SourceId, runB, "pending");
            }
        }

        // C's cancelled run: 300 of A's URLs on www.umea.se, about 60 % left pending, 7 % released (their jobs cancelled), the rest idle.
        await ClaimsAsync("www.umea.se", "a", 0, 300, c.SourceId, runC, "pending");
        await Admin("""
            UPDATE content."CrawlClaims" SET "State" = CASE WHEN get_byte("UrlHash", 1) < 17 THEN 'released' WHEN get_byte("UrlHash", 1) < 102 THEN 'idle' ELSE 'pending' END
            WHERE "SourceId" = $1
            """, c.SourceId);
        foreach (var ((host, group, count), source) in Others.Zip(others))
        {
            await FrontierAsync(host, group, count);
            await ClaimsAsync(host, group, 0, count, source.SourceId, past[source.SourceId], "idle");
        }

        // About 2 % of A's and B's URLs were not found again in this run (yet): their claims stay idle under the last run.
        await Admin("""
            UPDATE content."CrawlClaims" SET "RunId" = CASE WHEN "SourceId" = $1 THEN $3 ELSE $4 END, "State" = 'idle'
            WHERE "SourceId" IN ($1, $2) AND get_byte("UrlHash", 0) < 5
            """, a.SourceId, b.SourceId, past[a.SourceId], past[b.SourceId]);
        await Admin("""
            UPDATE content."CrawlFrontier" f SET
                "State" = CASE WHEN EXISTS (SELECT 1 FROM content."CrawlClaims" c WHERE c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash" AND c."State" = 'pending') THEN 'pending'
                               WHEN EXISTS (SELECT 1 FROM content."CrawlClaims" c WHERE c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash" AND c."State" = 'released') THEN 'released'
                               ELSE 'idle' END
            """);
        await Admin("""
            UPDATE content."CrawlFrontier" SET "NextFetchAt" = now() - interval '90 minutes', "LeaseRunId" = $1 WHERE "State" = 'released'
            """, runC);

        // A week of terminal jobs (data-model §4.4 keeps 7 days): last week's fetch of every claimed URL by every source's last
        // run (1 % failed), and a parse and an embed job for one page in five; C's released fetches cancelled with its run.
        await Admin("""
            INSERT INTO content."Jobs" ("Id", "EnqueuedAt", "Class", "Classification", "DedupKey", "Payload", "State", "AvailableAt", "Attempts", "MaxAttempts", "RunId", "CompletedAt")
            SELECT gen_random_uuid(), t, 'fetch', c."Classification", 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex'), '{}',
                   CASE WHEN get_byte(c."UrlHash", 2) < 3 THEN 'failed' ELSE 'succeeded' END, t, 1, 5, r."RunId", t + interval '2 s'
            FROM content."CrawlClaims" c
            JOIN unnest($1::uuid[], $2::uuid[]) AS r("SourceId", "RunId") ON r."SourceId" = c."SourceId"
            CROSS JOIN LATERAL (SELECT now() - interval '6 days' + get_byte(c."UrlHash", 3) * interval '1 minute' AS t) x
            """, past.Keys.ToArray(), past.Values.ToArray());
        foreach (var kind in new[] { "parse", "embed" })
        {
            await Admin("""
                INSERT INTO content."Jobs" ("Id", "EnqueuedAt", "Class", "Classification", "DedupKey", "Payload", "State", "AvailableAt", "Attempts", "MaxAttempts", "RunId", "CompletedAt")
                SELECT gen_random_uuid(), "EnqueuedAt", $1, "Classification", NULL, '{}', 'succeeded', "AvailableAt", 1, 5, "RunId", "CompletedAt" + interval '5 s'
                FROM content."Jobs" WHERE "Class" = 'fetch' AND get_byte(decode(left(right("DedupKey", 64), 2), 'hex'), 0) < 51
                """, kind);
        }

        await Admin("""
            INSERT INTO content."Jobs" ("Id", "EnqueuedAt", "Class", "Classification", "DedupKey", "Payload", "State", "AvailableAt", "Attempts", "MaxAttempts", "RunId", "CompletedAt")
            SELECT gen_random_uuid(), now() - interval '2 hours', 'fetch', c."Classification", 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex'), '{}',
                   'cancelled', now() - interval '2 hours', 0, 5, c."RunId", now() - interval '90 minutes'
            FROM content."CrawlClaims" c WHERE c."RunId" = $1 AND c."State" = 'released'
            """, runC);

        var runs = running.ToArray();
        await ShapeAsync("generated", runs);
        // A deployment's tables carry statistics from earlier runs and autovacuum's analyze; freshly generated ones have none.
        await AnalyzeAsync();

        // The crawl played to its end. Each round (a simulated second): the orphan pass's query timed on its own, one tick measured
        // by its own metric, then the fetch jobs due in that second run (municipal 10 requests/s, external 1/s, connectors §6.3).
        using var meters = new TestMeters();
        using var ticks = meters.Collect<double>("rag.crawl.releaser.duration");
        var policy = new FixedCrawlPolicy(Municipal);
        var store = new PostgresCrawlStore(Worker, TimeProvider.System);
        var budget = new HostBudget(new PostgresCrawlHostStore(Worker), policy, TimeProvider.System);
        var queue = new Infrastructure.Jobs.PostgresJobQueue(Worker, new Infrastructure.Jobs.JobWakeUps(TimeProvider.System));
        var releaser = new FrontierReleaser(store, store, new EngineReleaseRuns(Worker), budget, policy, queue, TimeProvider.System, meters.Connector);

        double[] marks = [0.10, 0.50, 0.90];
        var next = 0;
        var phases = new List<(double Served, double Seconds)>();
        var orphans = new List<(int Count, double Ms)>();
        var total = await CountAsync("""SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1)""", runs);
        var enqueued = 0;
        var ended = false;
        for (var round = 0; round < 20_000; round++)
        {
            var served = await CountAsync("""SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1) AND "State" = 'idle'""", runs) / (double)total;
            if (next < marks.Length && served >= marks[next])
            {
                await ShapeAsync($"{served:P0} served (round {round})", runs);
                await ExplainAllAsync(runs, runB);
                next++;
            }

            var started = System.Diagnostics.Stopwatch.GetTimestamp();
            var orphaned = await store.OrphanedAsync(Ct);
            orphans.Add((orphaned.Count, System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));

            var before = ticks.GetMeasurementSnapshot().Count;
            enqueued += await releaser.TickAsync(Ct);
            var measured = ticks.GetMeasurementSnapshot();
            measured.Count.ShouldBe(before + 1);
            phases.Add((served, measured[^1].Value));

            var finished = await RunDueJobsAsync(round);
            if (finished == 0 && await CountAsync("""SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1) AND "State" <> 'idle'""", runs) == 0)
            {
                ended = true;
                break;
            }
        }

        // The releaser swallows a host's error when it has no logger, so a failing query would make each tick a cheap no-op:
        // the numbers count only if the crawl reached its end and passed every mark.
        ended.ShouldBeTrue("the crawl did not reach its end in 20,000 rounds");
        next.ShouldBe(marks.Length);

        Line($"\n## rag.crawl.releaser.duration over the crawl\n\n{phases.Count} ticks, {enqueued} fetch jobs enqueued.\n");
        Line("| Ticks | Count | p50 | p95 | p99 | Max |");
        Line("|---|---|---|---|---|---|");
        Line(Stats("All", phases.Select(p => p.Seconds)));
        foreach (var (from, to) in new[] { (0.0, 0.1), (0.1, 0.5), (0.5, 0.9), (0.9, 1.01) })
        {
            Line(Stats($"Served {from:P0} to {Math.Min(to, 1):P0}", phases.Where(p => p.Served >= from && p.Served < to).Select(p => p.Seconds)));
        }

        Line(Stats("First 10", phases.Take(10).Select(p => p.Seconds)));

        var with = orphans.Where(o => o.Count > 0).ToList();
        Line($"\n## The orphan pass's query (OrphanedSql, timed apart before each tick)\n\n{with.Count} of {orphans.Count} ticks had orphans, " +
             $"{(with.Count == 0 ? 0 : with.Average(o => o.Count)).ToString("0.0", CultureInfo.InvariantCulture)} on average when any (most {(with.Count == 0 ? 0 : with.Max(o => o.Count))}).\n");
        Line("| Ticks | Count | p50 | p95 | p99 | Max |");
        Line("|---|---|---|---|---|---|");
        Line(Stats("All", orphans.Select(o => o.Ms / 1000)));
        Line(Stats("With orphans", with.Select(o => o.Ms / 1000)));
        Line(Stats("Without", orphans.Where(o => o.Count == 0).Select(o => o.Ms / 1000)));

        Line($"\n## Requests by host\n\nThe crawl took {phases.Count} rounds (simulated seconds).\n");
        Line("| Host | Requests | Served from a response | First round | Last round | Requests/s while active |");
        Line("|---|---|---|---|---|---|");
        foreach (var (host, stat) in _hosts.OrderByDescending(h => h.Value.Requests))
        {
            var active = stat.Last - stat.First + 1;
            Line($"| {host} | {stat.Requests} | {stat.Answered} | {stat.First} | {stat.Last} | " +
                 $"{((double)stat.Requests / active).ToString("0.00", CultureInfo.InvariantCulture)} |");
        }
    }

    /// <summary>The four queries, each explained <see cref="Explains"/> times; the last plan is printed whole.</summary>
    private async Task ExplainAllAsync(Guid[] running, Guid manual)
    {
        await AnalyzeAsync();
        var host = "www.umea.se";
        var want = (long)Math.Ceiling(HostBudgetPolicy.MunicipalRequestsPerSecond * FrontierReleaser.Horizon.TotalSeconds);
        await ExplainAsync("OpenLoadSql", []);
        await ExplainAsync("ReleasedUrlsSql", []);
        await ExplainAsync("OrphanedSql", []);
        await ExplainAsync("ReleaseHostSql", [host, running, new[] { manual }, running, want]);
    }

    private async Task ExplainAsync(string name, object[] parameters)
    {
        var sql = (string)typeof(PostgresCrawlStore).GetField(name, BindingFlags.NonPublic | BindingFlags.Static)!.GetRawConstantValue()!;
        var times = new List<(double Planning, double Execution)>();
        var plan = "";
        await using var connection = new NpgsqlConnection(database.Connection(RagDatabase.Worker));
        await connection.OpenAsync(Ct);
        for (var i = 0; i < Explains; i++)
        {
            // Every run in a transaction rolled back: ReleaseHostSql's UPDATE changes nothing for the next.
            await using var transaction = await connection.BeginTransactionAsync(Ct);
            await using var command = new NpgsqlCommand("EXPLAIN (ANALYZE, BUFFERS) " + sql, connection, transaction);
            foreach (var parameter in parameters)
            {
                command.Parameters.Add(new NpgsqlParameter { Value = parameter });
            }

            var lines = new List<string>();
            await using (var reader = await command.ExecuteReaderAsync(Ct))
            {
                while (await reader.ReadAsync(Ct))
                {
                    lines.Add(reader.GetString(0));
                }
            }

            await transaction.RollbackAsync(Ct);
            times.Add((Ms(lines, "Planning Time: "), Ms(lines, "Execution Time: ")));
            plan = string.Join('\n', lines);
        }

        var execution = times.Select(t => t.Execution).Order().ToList();
        Line($"\n### {name}\n");
        Line($"Execution ms over {Explains} runs: {string.Join(", ", times.Select(t => t.Execution.ToString("0.###", CultureInfo.InvariantCulture)))}; " +
             $"median {execution[execution.Count / 2].ToString("0.###", CultureInfo.InvariantCulture)}, " +
             $"planning median {times.Select(t => t.Planning).Order().ElementAt(times.Count / 2).ToString("0.###", CultureInfo.InvariantCulture)}.\n");
        Line("```\n" + plan + "\n```");
    }

    private static double Ms(List<string> lines, string label) =>
        double.Parse(lines.Single(l => l.StartsWith(label, StringComparison.Ordinal))[label.Length..].Replace(" ms", "", StringComparison.Ordinal), CultureInfo.InvariantCulture);

    /// <summary>The frontier's and claims' shape: claims by run kind and state, rows per table.</summary>
    private async Task ShapeAsync(string label, Guid[] running)
    {
        Line($"\n## Frontier at {label}\n");
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT CASE WHEN c."RunId" = ANY($1) THEN 'running' ELSE coalesce(r."State", 'none') END, c."State", count(*)
            FROM content."CrawlClaims" c LEFT JOIN content."Runs" r ON r."Id" = c."RunId"
            GROUP BY 1, 2 ORDER BY 1, 2
            """, connection) { Parameters = { new NpgsqlParameter { Value = running } } };
        var rows = new List<string>();
        await using (var reader = await command.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                rows.Add($"{reader.GetString(0)} run, {reader.GetString(1)}: {reader.GetInt64(2)}");
            }
        }

        Line("Claims: " + string.Join("; ", rows) + ".");
        await using var sizes = new NpgsqlCommand("""
            SELECT (SELECT count(*) FROM content."CrawlClaims"), (SELECT count(*) FROM content."CrawlFrontier"), (SELECT count(*) FROM content."CrawlRuns"),
                   (SELECT count(*) FROM content."Runs"), (SELECT count(*) FROM content."Jobs"),
                   (SELECT count(*) FROM content."Jobs" WHERE "State" IN ('queued', 'running'))
            """, connection);
        await using var size = await sizes.ExecuteReaderAsync(Ct);
        await size.ReadAsync(Ct);
        Line($"Rows: CrawlClaims {size.GetInt64(0)}, CrawlFrontier {size.GetInt64(1)}, CrawlRuns {size.GetInt64(2)}, Runs {size.GetInt64(3)}, " +
             $"Jobs {size.GetInt64(4)} ({size.GetInt64(5)} queued or running).");
    }

    /// <summary>
    /// One second of fetch jobs, as the engine runs them (ContentJobHandlers' one job per URL, EngineStore's <c>FrontierSql</c>
    /// and <c>FrontierIdleSql</c>): each queued <c>fetch</c> job is due <c>AvailableAt − EnqueuedAt</c> whole seconds after the
    /// round that first saw it, and serves every released claim of its URL under a running run (connectors design §6.2 step 4).
    /// When the URL got a response since each of those claims was admitted, they are all served from it, without a request;
    /// otherwise one request, at most the host's rate a second (the slot), serves the job's own claim, and the response then
    /// serves the others (<c>fetch.shared</c>). A host's "served from a response" counts the claims answered without a
    /// request of their own. Returns the jobs that ran.
    /// </summary>
    private async Task<int> RunDueJobsAsync(int round)
    {
        var jobs = new List<(Guid Id, string Classification, Guid SourceId, Guid RunId, byte[] Hash, string Host, bool Answered, double Delay)>();
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using (var read = new NpgsqlCommand("""
            SELECT j."Id", j."Classification", (j."Payload" ->> 'sourceId')::uuid, (j."Payload" ->> 'runId')::uuid, decode(j."Payload" ->> 'urlHash', 'hex'), f."Host",
                   j."Payload" ->> 'giveUp' IS NOT NULL
                   OR NOT EXISTS (SELECT 1 FROM content."CrawlClaims" o JOIN content."Runs" r ON r."Id" = o."RunId" AND r."State" = 'running'
                                  WHERE o."Classification" = j."Classification" AND o."UrlHash" = f."UrlHash" AND o."State" = 'released'
                                    AND NOT coalesce(f."LastFetchedAt" >= o."ClaimedAt", false)),
                   extract(epoch FROM j."AvailableAt" - j."EnqueuedAt")::float8
            FROM content."Jobs" j
            JOIN content."CrawlFrontier" f ON f."Classification" = j."Classification" AND f."UrlHash" = decode(j."Payload" ->> 'urlHash', 'hex')
            WHERE j."Class" = 'fetch' AND j."State" = 'queued'
            ORDER BY j."AvailableAt"
            """, connection))
        await using (var reader = await read.ExecuteReaderAsync(Ct))
        {
            while (await reader.ReadAsync(Ct))
            {
                jobs.Add((reader.GetGuid(0), reader.GetString(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetFieldValue<byte[]>(4), reader.GetString(5),
                    reader.GetBoolean(6), reader.GetDouble(7)));
            }
        }

        var requests = new Dictionary<string, int>(StringComparer.Ordinal);
        var ran = 0;
        foreach (var job in jobs)
        {
            if (!_due.TryGetValue(job.Id, out var due))
            {
                _due[job.Id] = due = round + (int)Math.Floor(job.Delay);
            }

            if (due > round)
            {
                continue;
            }

            (int Requests, int Answered, int First, int Last) stat = _hosts.GetValueOrDefault(job.Host, (0, 0, round, round));
            if (!job.Answered)
            {
                var sent = requests.GetValueOrDefault(job.Host);
                if (sent >= (job.Host == External ? 1 : 10))
                {
                    continue; // no slot this second: the next one
                }

                requests[job.Host] = sent + 1;
                stat = (stat.Requests + 1, stat.Answered, stat.Requests == 0 ? round : stat.First, round);
            }

            // The URL's released claims under running runs, as ContentJobHandlers reads them; the CTE's updates are not visible to
            // the statement's other parts, so the frontier's check leaves out the sources served here.
            await using var command = new NpgsqlCommand(job.Answered
                ? """
                  WITH c AS (
                      UPDATE content."CrawlClaims" SET "State" = 'idle',
                             "SharedRunId" = (SELECT nullif(f."LastRunId", content."CrawlClaims"."RunId") FROM content."CrawlFrontier" f
                                           WHERE f."Classification" = $1 AND f."UrlHash" = $3)
                       WHERE "Classification" = $1 AND "UrlHash" = $3 AND "State" = 'released'
                         AND "RunId" IN (SELECT "Id" FROM content."Runs" WHERE "State" = 'running')
                      RETURNING "UrlHash", "SourceId"),
                  f AS (
                      UPDATE content."CrawlFrontier" f SET "State" = 'idle'
                      WHERE f."Classification" = $1 AND f."UrlHash" = $3 AND f."State" = 'pending'
                        AND NOT EXISTS (SELECT 1 FROM content."CrawlClaims" o
                                        WHERE o."Classification" = $1 AND o."UrlHash" = $3 AND o."State" <> 'idle'
                                          AND o."SourceId" NOT IN (SELECT "SourceId" FROM c)))
                  UPDATE content."Jobs" SET "State" = 'succeeded', "Attempts" = 1, "CompletedAt" = now() WHERE "Id" = $5
                  RETURNING (SELECT count(*) FROM c)
                  """
                : """
                  WITH c AS (
                      UPDATE content."CrawlClaims" SET "State" = 'idle', "SharedRunId" = CASE WHEN "SourceId" = $2 AND "RunId" = $4 THEN NULL ELSE $4 END
                       WHERE "Classification" = $1 AND "UrlHash" = $3 AND "State" = 'released'
                         AND "RunId" IN (SELECT "Id" FROM content."Runs" WHERE "State" = 'running')
                      RETURNING "UrlHash"),
                  f AS (
                      UPDATE content."CrawlFrontier" f SET "State" = 'idle', "NextFetchAt" = NULL, "LeaseRunId" = NULL, "LastFetchedAt" = now(),
                             "LastStatus" = 200, "LastRunId" = $4
                      WHERE f."Classification" = $1 AND f."UrlHash" = $3)
                  UPDATE content."Jobs" SET "State" = 'succeeded', "Attempts" = 1, "CompletedAt" = now() WHERE "Id" = $5
                  RETURNING (SELECT count(*) FROM c)
                  """, connection)
            {
                Parameters =
                {
                    new NpgsqlParameter { Value = job.Classification }, new NpgsqlParameter { Value = job.SourceId }, new NpgsqlParameter { Value = job.Hash },
                    new NpgsqlParameter { Value = job.RunId }, new NpgsqlParameter { Value = job.Id },
                },
            };
            var served = (int)(long)(await command.ExecuteScalarAsync(Ct))!;
            stat.Answered += job.Answered ? served : Math.Max(0, served - 1);
            _hosts[job.Host] = stat;
            ran++;
        }

        return ran;
    }

    private async Task<Guid> RunAsync(SourceSeed source, string trigger, string state, TimeSpan ago)
    {
        var id = Guid.CreateVersion7();
        await Admin("""
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "Phase", "State", "StartedAt", "FinishedAt")
            VALUES ($1, $2, $3, 'sync', $4, CASE WHEN $5 = 'running' THEN 'fetch' END, $5, now() - $6, CASE WHEN $5 <> 'running' THEN now() - $6 + interval '3 hours' END)
            """, id, source.SourceId, source.Classification, trigger, state, ago);
        await Admin("""
            INSERT INTO content."CrawlRuns" ("RunId", "Classification", "SourceId", "Admitted", "MaxPages", "MaxDepth", "LimitHit", "Seeds", "SeedsFailed", "Complete")
            VALUES ($1, $2, $3, 0, 10000, 10, false, 0, 0, $4)
            """, id, source.Classification, source.SourceId, state == RunStates.Succeeded);
        return id;
    }

    private Task FrontierAsync(string host, string group, int count) => Admin("""
        INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State", "LastFetchedAt", "LastStatus", "ContentHash")
        SELECT $4, sha256(convert_to(u, 'UTF8')), u, $1, 'idle', now() - interval '7 days', 200, sha256(convert_to(u || '#content', 'UTF8'))
        FROM generate_series(0, $3 - 1) n CROSS JOIN LATERAL (SELECT 'https://' || $1 || '/' || $2 || '/sida-' || n AS u) x
        ON CONFLICT DO NOTHING
        """, host, group, count, Level);

    // Depths 0–4 (one URL in ten at depth 0, three at 1, three at 2, two at 3, one at 4), a third leaves, seven in ten listed with a
    // lastmod, one in 200 a removal check; claimed over the last hour.
    private Task ClaimsAsync(string host, string group, int from, int count, Guid sourceId, Guid runId, string state) => Admin("""
        INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "State", "ClaimedAt")
        SELECT $8, sha256(convert_to('https://' || $1 || '/' || $2 || '/sida-' || n, 'UTF8')), $5, $6, (ARRAY[0, 1, 1, 1, 2, 2, 2, 3, 3, 4])[n % 10 + 1],
               n % 3 = 0, n % 10 < 7, n % 200 = 0, $7, now() - interval '1 hour' + n * interval '200 ms'
        FROM generate_series($3, $3 + $4 - 1) n
        """, host, group, from, count, sourceId, runId, state, Level);

    /// <summary>A closed source's pages in its own part of the frontier (<see cref="FrontierKey"/>), with the shapes of the others'.</summary>
    private async Task OwnAsync(SourceSeed source, Guid run)
    {
        const string Page = "SELECT n, 'https://' || $2 || '/sida-' || n AS u FROM generate_series(0, $3 - 1) n";
        const string Key = "sha256(uuid_send($1) || sha256(convert_to(u, 'UTF8')))";
        await Admin($"INSERT INTO content.\"CrawlFrontier\" (\"Classification\", \"UrlHash\", \"Url\", \"Host\", \"State\", \"LastFetchedAt\", \"LastStatus\", \"ContentHash\") "
            + $"SELECT $4, {Key}, u, $2, 'idle', now() - interval '7 days', 200, sha256(convert_to(u || '#content', 'UTF8')) FROM ({Page}) p", source.SourceId, Intranet, ClosedPages,
            source.Classification);
        await Admin($"INSERT INTO content.\"CrawlClaims\" (\"Classification\", \"UrlHash\", \"SourceId\", \"RunId\", \"Depth\", \"Leaf\", \"Listed\", \"RemovalCheck\", \"State\", \"ClaimedAt\") "
            + $"SELECT $4, {Key}, $1, $5, (ARRAY[0, 1, 1, 1, 2, 2, 2, 3, 3, 4])[n % 10 + 1], n % 3 = 0, n % 10 < 7, n % 200 = 0, 'pending', now() - interval '1 hour' + n * interval '200 ms' FROM ({Page}) p",
            source.SourceId, Intranet, ClosedPages, source.Classification, run);
    }

    private async Task CleanUpAsync(SourceSeed[] sources)
    {
        var ids = sources.Select(s => s.SourceId).ToArray();
        string[] hosts = [.. Groups.Select(g => g.Host).Concat(Others.Select(o => o.Host)).Append(Intranet).Distinct()];
        await Admin("""DELETE FROM content."CrawlClaims" WHERE "SourceId" = ANY($1)""", ids);
        await Admin("""DELETE FROM content."CrawlFrontier" WHERE "Host" = ANY($1)""", (object)hosts);
        await Admin("""DELETE FROM content."CrawlHosts" WHERE "Host" = ANY($1)""", (object)hosts);
        await Admin("""DELETE FROM content."CrawlRuns" WHERE "SourceId" = ANY($1)""", ids);
        await Admin("""DELETE FROM content."Runs" WHERE "SourceId" = ANY($1)""", ids);
        await Admin("""DELETE FROM content."Jobs" """);
        foreach (var source in sources)
        {
            await EngineKit.PauseAsync(database, source);
        }
    }

    private Task AnalyzeAsync() =>
        Admin("""ANALYZE content."CrawlClaims"; ANALYZE content."CrawlFrontier"; ANALYZE content."CrawlRuns"; ANALYZE content."Runs"; ANALYZE content."Jobs";""");

    private Infrastructure.Jobs.JobDatabase Worker => database.Database(RagDatabase.Worker);

    private Task Admin(string sql, params object[] parameters) => Sql.ExecuteAsync(database.Connection(null), sql, parameters);

    private Task<long> CountAsync(string sql, params object[] parameters) => Sql.ScalarAsync<long>(database.Connection(null), sql, parameters);

    private void Line(string text) => _report.AppendLine(text);

    private static string Stats(string label, IEnumerable<double> seconds)
    {
        var sorted = seconds.Select(s => s * 1000).Order().ToList();
        if (sorted.Count == 0)
        {
            return $"| {label} | 0 | | | | |";
        }

        string At(double q) => sorted[Math.Min(sorted.Count - 1, (int)Math.Ceiling(q * sorted.Count) - 1)].ToString("0.0", CultureInfo.InvariantCulture) + " ms";
        return $"| {label} | {sorted.Count} | {At(0.50)} | {At(0.95)} | {At(0.99)} | {sorted[^1].ToString("0.0", CultureInfo.InvariantCulture)} ms |";
    }
}
