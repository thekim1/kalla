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
/// played to its end: each round the releaser ticks (measured) and each host's fetches finish at its rate. At about 10 %,
/// 50 % and 90 % served, the tables are analyzed and the four queries explained (<c>EXPLAIN (ANALYZE, BUFFERS)</c>, five
/// times, warm). Explicit, so it runs only on request (about two minutes):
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

    private static readonly string[] Municipal = ["www.umea.se", "bibliotek.umea.se", "visitumea.se", "gymnasieantagningen.umea.se", "kommunfakta.umea.se"];

    // The other sources' sites: their claims are idle, under succeeded runs. F once crawled a part of www.umea.se.
    private static readonly (string Host, string Group, int Count)[] Others =
    [
        ("www.umevatten.se", "d", 4_000),
        ("www.vakin.se", "e", 3_000),
        ("www.umea.se", "a", 3_000),
    ];

    private readonly StringBuilder _report = new();

    [Fact(Explicit = true)]
    public async Task The_releasers_queries_and_tick_on_a_frontier_of_umea_se_size()
    {
        var a = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://www.umea.se/" }, crawlWindow = "00:00-00:00" }, Level);
        var b = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://bibliotek.umea.se/" }, crawlWindow = "00:00-00:00" }, Level);
        var c = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { "https://www.umea.se/a/" } }, Level);
        var others = new List<SourceSeed>();
        foreach (var other in Others)
        {
            others.Add(await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { $"https://{other.Host}/" } }, Level));
        }

        var sources = new[] { a, b, c }.Concat(others).ToArray();
        try
        {
            await MeasureAsync(a, b, c, others);
        }
        finally
        {
            var report = _report.ToString();
            TestContext.Current.TestOutputHelper!.WriteLine(report);
            if (Environment.GetEnvironmentVariable("KALLA_MEASURE_REPORT") is { Length: > 0 } path)
            {
                await File.WriteAllTextAsync(path, report, Ct);
            }

            await CleanUpAsync(sources);
        }
    }

    private async Task MeasureAsync(SourceSeed a, SourceSeed b, SourceSeed c, List<SourceSeed> others)
    {
        // 26 weekly runs of every source, each with its crawl run; then A's scheduled run and B's manual run running, and C's
        // run cancelled two hours ago.
        var past = new Dictionary<Guid, Guid>();
        foreach (var source in new[] { a, b, c }.Concat(others))
        {
            for (var week = 26; week >= 1; week--)
            {
                past[source.SourceId] = await RunAsync(source, RunTriggers.Schedule, RunStates.Succeeded, TimeSpan.FromDays(7 * week));
            }
        }

        var runA = await RunAsync(a, RunTriggers.Schedule, RunStates.Running, TimeSpan.FromHours(1));
        var runB = await RunAsync(b, RunTriggers.Manual, RunStates.Running, TimeSpan.FromMinutes(50));
        var runC = await RunAsync(c, RunTriggers.Schedule, RunStates.Cancelled, TimeSpan.FromHours(2));
        Guid[] running = [runA, runB];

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
                FROM content."Jobs" WHERE "Class" = 'fetch' AND get_byte(decode(substr("DedupKey", 14, 2), 'hex'), 0) < 51
                """, kind);
        }

        await Admin("""
            INSERT INTO content."Jobs" ("Id", "EnqueuedAt", "Class", "Classification", "DedupKey", "Payload", "State", "AvailableAt", "Attempts", "MaxAttempts", "RunId", "CompletedAt")
            SELECT gen_random_uuid(), now() - interval '2 hours', 'fetch', c."Classification", 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex'), '{}',
                   'cancelled', now() - interval '2 hours', 0, 5, c."RunId", now() - interval '90 minutes'
            FROM content."CrawlClaims" c WHERE c."RunId" = $1 AND c."State" = 'released'
            """, runC);

        await ShapeAsync("generated", running);
        // A deployment's tables carry statistics from earlier runs and autovacuum's analyze; freshly generated ones have none.
        await AnalyzeAsync();

        // The crawl played to its end. Each round: one tick, measured by its own metric, then each host's released fetches finish
        // at its rate (municipal 10/s, external 1/s, connectors §6.3; one round = one second).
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
        var total = await CountAsync("""SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1)""", running);
        var enqueued = 0;
        for (var round = 0; round < 5_000; round++)
        {
            var served = await CountAsync("""SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1) AND "State" = 'idle'""", running) / (double)total;
            if (next < marks.Length && served >= marks[next])
            {
                await ShapeAsync($"{served:P0} served (round {round})", running);
                await ExplainAllAsync(running, runB);
                next++;
            }

            var before = ticks.GetMeasurementSnapshot().Count;
            enqueued += await releaser.TickAsync(Ct);
            var measured = ticks.GetMeasurementSnapshot();
            measured.Count.ShouldBe(before + 1);
            phases.Add((served, measured[^1].Value));

            var finished = await FinishAsync(running);
            if (finished == 0 && await CountAsync("""SELECT count(*) FROM content."CrawlClaims" WHERE "RunId" = ANY($1) AND "State" <> 'idle'""", running) == 0)
            {
                break;
            }
        }

        Line($"\n## rag.crawl.releaser.duration over the crawl\n\n{phases.Count} ticks, {enqueued} fetch jobs enqueued.\n");
        Line("| Ticks | Count | p50 | p95 | p99 | Max |");
        Line("|---|---|---|---|---|---|");
        Line(Stats("All", phases.Select(p => p.Seconds)));
        foreach (var (from, to) in new[] { (0.0, 0.1), (0.1, 0.5), (0.5, 0.9), (0.9, 1.01) })
        {
            Line(Stats($"Served {from:P0} to {Math.Min(to, 1):P0}", phases.Where(p => p.Served >= from && p.Served < to).Select(p => p.Seconds)));
        }

        Line(Stats("First 10", phases.Take(10).Select(p => p.Seconds)));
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

        // A burst of orphans: 20 released URLs whose fetch jobs died (a worker lost), in a transaction rolled back.
        await ExplainAsync("OrphanedSql", [], "with 20 orphans whose jobs died", """
            UPDATE content."Jobs" SET "State" = 'dead', "CompletedAt" = now()
            WHERE "Id" IN (SELECT "Id" FROM content."Jobs" WHERE "Class" = 'fetch' AND "State" IN ('queued', 'running') ORDER BY "Id" LIMIT 20)
            """);
    }

    private async Task ExplainAsync(string name, object[] parameters, string? variant = null, string? setup = null)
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
            if (setup is not null)
            {
                await using var prepare = new NpgsqlCommand(setup, connection, transaction);
                await prepare.ExecuteNonQueryAsync(Ct);
            }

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
        Line($"\n### {name}{(variant is null ? "" : $" ({variant})")}\n");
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

    /// <summary>One round of fetches: on each host up to its rate of released URLs of the running runs end, as their fetch would.</summary>
    private async Task<long> FinishAsync(Guid[] running)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            WITH picked AS MATERIALIZED (
                SELECT "Classification", "UrlHash" FROM (
                    SELECT u.*, row_number() OVER (PARTITION BY u."Host" ORDER BY random()) AS n FROM (
                        SELECT DISTINCT c."Classification", c."UrlHash", f."Host"
                        FROM content."CrawlClaims" c JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
                        WHERE c."State" = 'released' AND c."RunId" = ANY($1)) u) x
                WHERE n <= CASE WHEN "Host" = $2 THEN 1 ELSE 10 END),
            frontier AS (
                UPDATE content."CrawlFrontier" f SET
                    "State" = CASE WHEN EXISTS (SELECT 1 FROM content."CrawlClaims" o WHERE o."Classification" = f."Classification" AND o."UrlHash" = f."UrlHash"
                                                                                         AND o."State" = 'pending') THEN 'pending' ELSE 'idle' END,
                    "NextFetchAt" = NULL, "LeaseRunId" = NULL, "LastFetchedAt" = now(), "LastStatus" = 200
                FROM picked p WHERE f."Classification" = p."Classification" AND f."UrlHash" = p."UrlHash"),
            claims AS (
                UPDATE content."CrawlClaims" c SET "State" = 'idle'
                FROM picked p WHERE c."Classification" = p."Classification" AND c."UrlHash" = p."UrlHash" AND c."State" = 'released' AND c."RunId" = ANY($1)),
            jobs AS (
                UPDATE content."Jobs" j SET "State" = 'succeeded', "Attempts" = 1, "CompletedAt" = now()
                FROM picked p WHERE j."DedupKey" = 'fetch:' || p."Classification" || ':' || encode(p."UrlHash", 'hex') AND j."State" IN ('queued', 'running'))
            SELECT count(*) FROM picked
            """, connection) { Parameters = { new NpgsqlParameter { Value = running }, new NpgsqlParameter { Value = External } } };
        return (long)(await command.ExecuteScalarAsync(Ct))!;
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

    private async Task CleanUpAsync(SourceSeed[] sources)
    {
        var ids = sources.Select(s => s.SourceId).ToArray();
        string[] hosts = [.. Groups.Select(g => g.Host).Concat(Others.Select(o => o.Host)).Distinct()];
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
