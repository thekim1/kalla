using Npgsql;
using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The parts of the crawl frontier and of the raw content that closed sources have to themselves, read from the tables and from the files of the
/// blob store: what is in whose part, and what is where it does not belong.
/// </summary>
internal static class ClosedPartitionKit
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>
    /// What <paramref name="seed"/> has in its own part, or in the shared one: its documents, claims with their addresses' rows, fetch jobs and
    /// raw files. A file in the shared part is no one's by its name: the ones of a content that a document of the source has there are listed.
    /// </summary>
    public static async Task<IReadOnlyList<string>> OfAsync(RagDatabaseFixture database, DirectoryInfo blobs, SourceSeed seed, bool own)
    {
        var all = (await RowsAsync(database)).Where(r => r.SourceId == seed.SourceId && r.Own == own).Select(r => $"{r.Kind} {r.Name}").ToList();
        if (own)
        {
            all.AddRange(Files(blobs).Where(f => f.Contains($"/{seed.SourceId:D}/", StringComparison.Ordinal)).Select(f => "file " + f));
        }
        else
        {
            var contents = await ContentsAsync(database, seed);
            all.AddRange(Files(blobs).Where(f => f.Split('/') is [_, _, var file] && contents.Contains(file.Split('.')[0])).Select(f => "file " + f));
        }

        all.Sort(StringComparer.Ordinal);
        return all;
    }

    /// <summary>
    /// Everything in the store and in the tables of <paramref name="seeds"/>, which are all the sources of the store, that is in a part it does not
    /// belong to: a closed source's rows, jobs and files outside its own part, and anything of another source, or of no document, inside it; and the
    /// parse outputs of web pages, by the source they were made for. Empty when each source has what is its own.
    /// </summary>
    public static async Task<IReadOnlyList<string>> StraysAsync(RagDatabaseFixture database, DirectoryInfo blobs, params SourceSeed[] seeds)
    {
        var closed = (await Sql.ScalarAsync<Guid[]>(database.Connection(null), """SELECT coalesce(array_agg("Id"), '{}') FROM config."Sources" WHERE "Closed" """)).ToHashSet();
        var rows = (await RowsAsync(database)).Where(r => seeds.Any(s => s.SourceId == r.SourceId)).ToList();
        var strays = rows.Where(r => r.Own != closed.Contains(r.SourceId)).Select(r => $"{r.Kind} {r.Name} of {(closed.Contains(r.SourceId) ? "a closed" : "an open")} source").ToList();

        // An address's row in the frontier, by whose claims are on it: a closed source's is claimed by that source alone.
        strays.AddRange(rows.Where(r => r is { Kind: "claim", Own: true }).GroupBy(r => r.Key).Where(g => g.Count() > 1).Select(g => $"{g.Count()} sources share {g.First().Name}"));
        strays.AddRange(rows.Where(r => r is { Kind: "claim", Own: true } && !r.Key.EndsWith(' ' + FrontierKey.Of(r.SourceId, r.Name), StringComparison.Ordinal))
            .Select(r => $"claim {r.Name} by another source's key"));
        strays.AddRange((await RowlessAsync(database, [.. rows.Where(r => r.Kind == "claim").Select(r => new Uri(r.Name).Authority).Distinct()])).Select(u => $"frontier row {u} without a claim"));

        var contents = rows.Where(r => r.Kind == "document").Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        strays.AddRange(Files(blobs).Where(f => !contents.Contains(f.EndsWith(".links.json.gz", StringComparison.Ordinal) ? f[..^14] : f)).Select(f => $"file {f} of no document"));
        strays.AddRange(await Sql.ScalarAsync<string[]>(database.Connection(null), ParseStraysSql, (object)seeds.Select(s => s.SourceId).ToArray()));
        return strays;
    }

    // A web page of a closed source's own part that is not parsed for that source alone, another's document that has such a parse, and one of a
    // source that has no document with the content.
    private const string ParseStraysSql = """
        SELECT coalesce(array_agg(s.line ORDER BY s.line), '{}') FROM (
            SELECT 'parse of ' || d."CanonicalIdentity" || ' for ' || coalesce(n."Partition"::text, 'every source') AS line
              FROM content."Documents" d JOIN content."NodeOutputs" n ON n."CacheKey" = d."ParseCacheKey" AND n."Classification" = d."Classification"
             WHERE d."SourceId" = ANY($1) AND d."IdentityKind" = 'url' AND d."MediaType" = 'text/html' AND n."Partition" IS DISTINCT FROM CASE WHEN d."Partitioned" THEN d."SourceId" END
            UNION ALL
            SELECT 'parse ' || n."BlobPath" || ' of no document' FROM content."NodeOutputs" n
             WHERE n."Partition" = ANY($1) AND NOT EXISTS (SELECT 1 FROM content."Documents" d WHERE d."SourceId" = n."Partition" AND d."Partitioned" AND d."Classification" = n."Classification"
                                                              AND d."ContentHash" = n."InputHash")) s
        """;

    /// <summary>The raw files, as keys.</summary>
    public static IReadOnlyList<string> Files(DirectoryInfo blobs)
    {
        var raw = new DirectoryInfo(Path.Combine(blobs.FullName, "raw"));
        return raw.Exists ? [.. raw.EnumerateFiles("*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(blobs.FullName, f.FullName).Replace('\\', '/')).Order(StringComparer.Ordinal)] : [];
    }

    /// <summary>
    /// Every document with a content, claim and fetch job, and whether it is in a closed source's own part; the jobs of a source that was marked
    /// closed are those from after the mark.
    /// </summary>
    private static async Task<List<(string Kind, Guid SourceId, string Name, bool Own, string Key)>> RowsAsync(RagDatabaseFixture database)
    {
        var rows = new List<(string, Guid, string, bool, string)>();
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT 'document', d."SourceId", d."CanonicalIdentity", d."Partitioned",
                   'raw/' || d."Classification" || '/' || CASE WHEN d."Partitioned" THEN d."SourceId" || '/' ELSE '' END || encode(d."ContentHash", 'hex')
              FROM content."Documents" d WHERE d."ContentHash" IS NOT NULL
            UNION ALL
            SELECT 'claim', c."SourceId", f."Url", c."UrlHash" <> sha256(convert_to(f."Url", 'UTF8')), c."Classification" || ' ' || encode(c."UrlHash", 'hex')
              FROM content."CrawlClaims" c JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
            UNION ALL
            SELECT 'job', (j."Payload" ->> 'sourceId')::uuid, f."Url", f."UrlHash" <> sha256(convert_to(f."Url", 'UTF8')), j."DedupKey"
              FROM content."Jobs" j JOIN content."CrawlFrontier" f ON f."Classification" = j."Classification" AND j."DedupKey" = 'fetch:' || f."Classification" || ':' || encode(f."UrlHash", 'hex')
              JOIN config."Sources" s ON s."Id" = (j."Payload" ->> 'sourceId')::uuid AND j."EnqueuedAt" > coalesce(s."ClosedAt", '-infinity')
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetString(0), reader.GetGuid(1), reader.GetString(2), reader.GetBoolean(3), reader.GetString(4)));
        }

        return rows;
    }

    private static Task<string[]> RowlessAsync(RagDatabaseFixture database, string[] hosts) => Sql.ScalarAsync<string[]>(database.Connection(null), """
        SELECT coalesce(array_agg(f."Url"), '{}') FROM content."CrawlFrontier" f
         WHERE f."Host" = ANY($1)
           AND NOT EXISTS (SELECT 1 FROM content."CrawlClaims" c WHERE c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash")
        """, (object)hosts);

    private static async Task<HashSet<string>> ContentsAsync(RagDatabaseFixture database, SourceSeed seed) => [.. await Sql.ScalarAsync<string[]>(database.Connection(null), """
        SELECT coalesce(array_agg(encode("ContentHash", 'hex')), '{}') FROM content."Documents" WHERE "SourceId" = $1 AND NOT "Partitioned" AND "ContentHash" IS NOT NULL
        """, seed.SourceId)];
}
