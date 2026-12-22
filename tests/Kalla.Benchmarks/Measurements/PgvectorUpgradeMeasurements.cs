using System.Diagnostics;
using System.Globalization;
using System.Text;
using Npgsql;
using Pgvector;
using Kalla.Retrieval;
using Kalla.Retrieval.Postgres;
using Kalla.TestKit;

namespace Kalla.Benchmarks.Measurements;

/// <summary>
/// Statement V's approximate search on two running databases, for a new pgvector version: recall@10 against the exact search
/// and the latency, for the whole profile and for one of its five collections, as the role of the given connection
/// strings (the api's). <c>measure pgvector-seed WORKER ADMIN [chunks]</c> fills a migrated ragdb;
/// <c>measure pgvector-compare NAME=API NAME=API [rounds] [queries]</c> compares a database and its copy on the other version. README.md has the
/// steps around them. The data is synthetic: vectors clustered by topic, not real embeddings.
/// </summary>
public static class PgvectorUpgradeMeasurements
{
    private const int Topics = 200;
    private const int Collections = 5;
    private const int ChunksPerDocument = 10;

    /// <summary>The candidate depth of a search.</summary>
    private const int Depth = 100;

    private static readonly string[] Levels = ["public"];

    public static async Task SeedAsync(string worker, string admin, int chunks)
    {
        await using var writer = new ContentFixtureWriter(worker, admin);
        var profile = await writer.AddEmbeddingProfileAsync(BenchData.Dimensions);
        var collections = Enumerable.Range(0, Collections).Select(_ => Guid.NewGuid()).ToArray();
        var sources = collections.Select(_ => Guid.NewGuid()).ToArray();
        var centroids = Centroids();
        var random = new Random(23);
        var watch = Stopwatch.StartNew();
        for (var d = 0; d < chunks / ChunksPerDocument; d++)
        {
            // Half of a collection's documents are on its own topics, half on any: a filter that is neither independent of
            // the vectors nor the same as their clusters.
            var c = d % Collections;
            var topic = random.Next(2) == 0 ? c + (Collections * random.Next(Topics / Collections)) : random.Next(Topics);
            await writer.AddDocumentAsync(
                new FixtureDocumentSpec
                {
                    CollectionId = collections[c], EmbeddingProfileId = profile, SourceId = sources[c], Url = $"https://www.umea.se/omrade{d % 37}/sida-{d}",
                    Title = $"Sida {d}", SourceModifiedAt = DateTimeOffset.UtcNow.AddDays(-(d % 900)),
                },
                [.. Enumerable.Range(0, ChunksPerDocument).Select(i =>
                {
                    var text = $"ämne{topic} " + BenchData.SwedishText(60, seed: (d * 31) + i);
                    return new FixtureChunk(text) { SearchText = text, Embedding = Near(centroids[topic], random, 0.25f), TokenCount = 120 };
                })]);
        }

        Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"seeded {chunks} chunks of profile {profile} in {watch.Elapsed.TotalSeconds:F0} s"));
    }

    public static async Task CompareAsync(IReadOnlyList<(string Name, string Connection)> databases, int rounds, int queryCount)
    {
        var centroids = Centroids();
        var random = new Random(99);
        var queries = Enumerable.Range(0, queryCount).Select(i => Near(centroids[i % Topics], random, 0.15f)).ToArray();
        var sides = new List<Side>();
        foreach (var (name, connection) in databases)
        {
            var source = RetrievalDataSource.Create(connection);
            sides.Add(new Side(name, source, new PostgresSearchIndex(source), await ProfileAsync(source)));
        }

        Console.WriteLine("| database | role | scope | plan of V (approximate) |");
        Console.WriteLine("|---|---|---|---|");
        foreach (var side in sides)
        {
            foreach (var one in new[] { false, true })
            {
                Console.WriteLine($"| {side.Name} | {await ScalarAsync(side.Source, "SELECT current_user::text")} | {Label(one)} | {await PlanAsync(side, one, queries[0])} |");
            }
        }

        // The exact top 10 of each query, once per database: the copies hold the same rows, but nothing here assumes it.
        var exact = new Dictionary<(string, bool), HashSet<Guid>[]>();
        foreach (var side in sides)
        {
            foreach (var one in new[] { false, true })
            {
                var sets = new HashSet<Guid>[queries.Length];
                for (var q = 0; q < queries.Length; q++)
                {
                    sets[q] = [.. (await side.Index.VectorAsync(side.Scope(one), queries[q], null, 10, VectorSearch.Exact, CancellationToken.None)).Select(h => h.ChunkId)];
                }

                exact[(side.Name, one)] = sets;
            }
        }

        // Round 0 warms the caches and the prepared statements. The databases alternate per query, and which goes first alternates too,
        // so a slow moment of the machine falls on both.
        var runs = new Dictionary<(string, bool), List<(double Recall, double RecallAt10, double P50, double P95)>>();
        for (var round = 0; round <= rounds; round++)
        {
            foreach (var one in new[] { false, true })
            {
                var times = sides.ToDictionary(s => s.Name, _ => new List<double>());
                var found = sides.ToDictionary(s => s.Name, _ => 0);
                var foundAt10 = sides.ToDictionary(s => s.Name, _ => 0);
                for (var q = 0; q < queries.Length; q++)
                {
                    foreach (var side in (q + round) % 2 == 0 ? sides : Enumerable.Reverse(sides))
                    {
                        var start = Stopwatch.GetTimestamp();
                        var hits = await side.Index.VectorAsync(side.Scope(one), queries[q], null, Depth, VectorSearch.Approximate, CancellationToken.None);
                        times[side.Name].Add(Stopwatch.GetElapsedTime(start).TotalMilliseconds);
                        var expected = exact[(side.Name, one)][q];
                        found[side.Name] += hits.OrderBy(h => h.Distance).Take(10).Count(h => expected.Contains(h.ChunkId));
                        if (round <= 1)
                        {
                            // The depth the index-health check uses, untimed.
                            var ten = await side.Index.VectorAsync(side.Scope(one), queries[q], null, 10, VectorSearch.Approximate, CancellationToken.None);
                            foundAt10[side.Name] += ten.Count(h => expected.Contains(h.ChunkId));
                        }
                    }
                }

                if (round == 0)
                {
                    continue;
                }

                foreach (var side in sides)
                {
                    var sorted = times[side.Name].Order().ToArray();
                    var key = (side.Name, one);
                    if (!runs.TryGetValue(key, out var list))
                    {
                        runs[key] = list = [];
                    }

                    list.Add((found[side.Name] / (10.0 * queries.Length), round == 1 ? foundAt10[side.Name] / (10.0 * queries.Length) : list[0].RecallAt10,
                        (sorted[(sorted.Length - 1) / 2] + sorted[sorted.Length / 2]) / 2, sorted[(int)Math.Ceiling(0.95 * sorted.Length) - 1]));
                }
            }
        }

        Console.WriteLine();
        Console.WriteLine($"{queryCount} queries a run, {rounds} runs after a warm-up, the databases alternating per query. Recall@10 against the exact search, from the {Depth} candidates of a search, and with a limit of 10.");
        Console.WriteLine();
        Console.WriteLine("| scope | database | recall@10, min–max of the runs | recall@10 at limit 10 | p50 ms, median (min–max) | p95 ms, median (min–max) |");
        Console.WriteLine("|---|---|---:|---:|---:|---:|");
        foreach (var one in new[] { false, true })
        {
            foreach (var side in sides)
            {
                var r = runs[(side.Name, one)];
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"| {Label(one)} | {side.Name} | {r.Min(x => x.Recall):F4}–{r.Max(x => x.Recall):F4} | {r[0].RecallAt10:F4} | {Spread(r.Select(x => x.P50))} | {Spread(r.Select(x => x.P95))} |"));
            }
        }

        foreach (var side in sides)
        {
            await side.Source.DisposeAsync();
        }
    }

    private static string Label(bool one) => one ? "one collection of five" : "the whole profile";

    private static string Spread(IEnumerable<double> values)
    {
        var v = values.Order().ToArray();
        return string.Create(CultureInfo.InvariantCulture, $"{(v[(v.Length - 1) / 2] + v[v.Length / 2]) / 2:F2} ({v[0]:F2}–{v[^1]:F2})");
    }

    private static async Task<(Guid Profile, Guid[] Collections)> ProfileAsync(NpgsqlDataSource source)
    {
        await using var command = source.CreateCommand("""
            SELECT "EmbeddingProfileId", array_agg("CollectionId" ORDER BY "CollectionId")
            FROM (SELECT DISTINCT "EmbeddingProfileId", "CollectionId" FROM content."Chunks" WHERE "DeletedAt" IS NULL AND "Embedding" IS NOT NULL) c
            GROUP BY 1
            """);
        await using var reader = await command.ExecuteReaderAsync();
        await reader.ReadAsync();
        var result = (reader.GetGuid(0), reader.GetFieldValue<Guid[]>(1));
        return await reader.ReadAsync() ? throw new InvalidOperationException("More than one profile: use a database only pgvector-seed filled.") : result;
    }

    private static async Task<string> PlanAsync(Side side, bool one, float[] query)
    {
        await using var command = side.Source.CreateCommand(
            "EXPLAIN (ANALYZE, TIMING OFF) " + RetrievalStatements.VectorApproximate(side.Data.Profile, BenchData.Dimensions, Depth, FilterFragments.None));
        command.Parameters.Add(new NpgsqlParameter { Value = new Vector(query) });
        command.Parameters.Add(new NpgsqlParameter { Value = side.Scope(one).Collections.Select(c => c.CollectionId).ToArray() });
        command.Parameters.Add(new NpgsqlParameter { Value = Levels });
        var plan = new StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            var line = reader.GetString(0).Trim();
            if (line.Contains("Chunks", StringComparison.Ordinal))
            {
                plan.Append('`').Append(line).Append("` ");
            }
        }

        return plan.ToString();
    }

    private static async Task<string> ScalarAsync(NpgsqlDataSource source, string sql)
    {
        await using var command = source.CreateCommand(sql);
        return (string)(await command.ExecuteScalarAsync())!;
    }

    private static float[][] Centroids()
    {
        var random = new Random(7);
        return [.. Enumerable.Range(0, Topics).Select(_ => BenchData.UnitVector(random))];
    }

    private static float[] Near(float[] centroid, Random random, float noise) => HotPathMeasurements.Near(centroid, random, noise);

    private sealed record Side(string Name, NpgsqlDataSource Source, PostgresSearchIndex Index, (Guid Profile, Guid[] Collections) Data)
    {
        public SearchScope Scope(bool one) => new(Data.Profile, BenchData.Dimensions,
            [.. (one ? Data.Collections.Take(1) : Data.Collections).Select(c => new CollectionInScope(c, RetrievalSettings.Default))], Levels,
            RetrievalPlatformSettings.Default);
    }
}
