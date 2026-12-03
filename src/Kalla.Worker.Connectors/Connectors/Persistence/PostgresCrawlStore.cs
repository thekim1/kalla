using System.Text.Json;
using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Connectors.Persistence;

/// <summary>
/// <see cref="ICrawlFrontierStore"/> and <see cref="ICrawlRunStore"/> over the shared <c>content."CrawlFrontier"</c> (PK
/// (<c>Classification</c>, <c>UrlHash</c>): the last response's facts), its <c>content."CrawlClaims"</c> (PK
/// (<c>Classification</c>, <c>UrlHash</c>, <c>SourceId</c>): the per-source fields; connectors design §6.1, §6.2) and
/// <c>content."CrawlRuns"</c>. Admission locks the run's <c>CrawlRuns</c> row, so concurrent fetch jobs of one run count
/// <c>Admitted</c> exactly and never pass <c>MaxPages</c>; the claims upsert's <c>RunId IS DISTINCT FROM</c> condition
/// returns only the claims new to the run, so a repeated admission (a resumed listing, a link on many pages) is a no-op.
/// Frontier rows are written in URL-hash order, so concurrent admissions of two runs take their row locks in one order.
/// </summary>
internal sealed class PostgresCrawlStore(JobDatabase database, TimeProvider? time = null) : ICrawlFrontierStore, ICrawlRunStore
{
    private const string Columns = """
        c."Classification", c."SourceId", c."UrlHash", f."Url", f."Host", c."State", f."State", c."RunId", c."Depth", c."Leaf", c."Listed", c."ClaimedAt",
        f."LastFetchedAt", f."LastStatus", f."RedirectTo", f."ETag", f."LastModified", f."ContentHash", f."SitemapLastMod", c."RemovalCheck", c."FetchUrl"
        """;

    private const string Joined = """
        content."CrawlClaims" c JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"
        """;

    // The frontier's last response serves the claim (FrontierRow.ServableBy): at or after the claim, or within the freshness window ($fresh seconds).
    private const string Servable = """
        coalesce(f."LastFetchedAt" >= c."ClaimedAt" - make_interval(secs => {0}) AND f."RedirectTo" IS NULL
                 AND (f."LastStatus" IN (404, 410) OR (f."LastStatus" IN (200, 304) AND f."ContentHash" IS NOT NULL)), false)
        """;

    // Another claim's job holds the URL's request: a released claim whose run has not ended (a claim without a Runs row counts).
    private const string HeldElsewhere = """
        EXISTS (SELECT 1 FROM content."CrawlClaims" o
                WHERE o."Classification" = f."Classification" AND o."UrlHash" = f."UrlHash" AND o."State" = 'released' AND o."SourceId" <> {0}
                  AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = o."RunId" AND r."State" <> 'running'))
        """;

    private const string LockRunSql = """SELECT "Admitted", "MaxPages" FROM content."CrawlRuns" WHERE "RunId" = $1 FOR UPDATE""";

    private const string OfRunSql = """
        SELECT "UrlHash" FROM content."CrawlClaims"
        WHERE "Classification" = $1 AND "SourceId" = $2 AND "RunId" = $3 AND "UrlHash" = ANY($4)
        """;

    // §6.2 step 1: only claims new to the run come back. FetchUrl: the latest path form found wins; an admission without one
    // keeps the stored one (#228). A seed with a sitemap lastmod is Listed; a removal check clears it (§6.2, Removal checks).
    private const string ClaimSql = """
        INSERT INTO content."CrawlClaims" AS c ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "FetchUrl",
                                               "ClaimedAt", "State", "Shared")
        SELECT $1, u.h, $2, $3, u.depth, u.leaf, u.lastmod IS NOT NULL AND NOT u.removal, u.removal, u.fetch_url, $4, 'pending', false
        FROM unnest($5::bytea[], $6::smallint[], $7::boolean[], $8::timestamptz[], $9::boolean[], $10::text[]) AS u(h, depth, leaf, lastmod, removal, fetch_url)
        ON CONFLICT ("Classification", "UrlHash", "SourceId") DO UPDATE
           SET "RunId" = EXCLUDED."RunId", "Depth" = EXCLUDED."Depth", "Leaf" = EXCLUDED."Leaf", "RemovalCheck" = EXCLUDED."RemovalCheck",
               "Listed" = CASE WHEN EXCLUDED."RemovalCheck" THEN false ELSE c."Listed" OR EXCLUDED."Listed" END,
               "FetchUrl" = coalesce(EXCLUDED."FetchUrl", c."FetchUrl"), "ClaimedAt" = EXCLUDED."ClaimedAt", "State" = 'pending', "Shared" = false
         WHERE c."RunId" IS DISTINCT FROM EXCLUDED."RunId"
        RETURNING c."UrlHash"
        """;

    // §6.2 step 2: the URL's row is inserted pending, and an idle one goes back to pending unless it was fetched within the
    // run's freshness window ($4 - $5 seconds): then its last response serves the claim without a request.
    private const string FrontierSql = """
        INSERT INTO content."CrawlFrontier" AS f ("Classification", "UrlHash", "Url", "Host", "State", "SitemapLastMod")
        SELECT $1, u.h, u.url, u.host, 'pending', u.lastmod
        FROM unnest($2::bytea[], $3::text[], $6::text[], $7::timestamptz[]) AS u(h, url, host, lastmod)
        ON CONFLICT ("Classification", "UrlHash") DO UPDATE
           SET "State" = CASE WHEN f."State" = 'idle' AND (f."LastFetchedAt" IS NULL OR f."LastFetchedAt" < $4 - make_interval(secs => $5)) THEN 'pending'
                              ELSE f."State" END,
               "SitemapLastMod" = coalesce(EXCLUDED."SitemapLastMod", f."SitemapLastMod")
        """;

    // A removal check's URL left the source's sitemap: its lastmod no longer says anything about it (§5.4).
    private const string ClearLastModSql = """
        UPDATE content."CrawlFrontier" SET "SitemapLastMod" = NULL WHERE "Classification" = $1 AND "UrlHash" = ANY($2)
        """;

    private const string CountSql = """
        UPDATE content."CrawlRuns" SET "Admitted" = "Admitted" + $2, "Seeds" = "Seeds" + $3, "LimitHit" = "LimitHit" OR $4 WHERE "RunId" = $1
        """;

    private const string ClaimsSql = $"""
        SELECT {Columns} FROM {Joined}
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."UrlHash" = ANY($3)
        """;

    // An incremental run's unchanged seeds: listed for the run without a fetch (connectors design §5.4).
    private const string MarkListedSql = """
        UPDATE content."CrawlClaims" c
           SET "RunId" = $3, "RemovalCheck" = false, "Listed" = c."Listed" OR u.lastmod IS NOT NULL, "FetchUrl" = coalesce(u.fetch_url, c."FetchUrl")
        FROM unnest($4::bytea[], $5::timestamptz[], $6::text[]) AS u(h, lastmod, fetch_url), content."CrawlFrontier" f
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."UrlHash" = u.h AND c."State" = 'idle' AND c."RunId" IS DISTINCT FROM $3
          AND f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash" AND f."LastFetchedAt" IS NOT NULL
          AND (u.lastmod IS NULL OR u.lastmod <= f."LastFetchedAt")
        RETURNING c."UrlHash"
        """;

    private const string ListedLastModSql = """
        UPDATE content."CrawlFrontier" f SET "SitemapLastMod" = u.lastmod
        FROM unnest($2::bytea[], $3::timestamptz[]) AS u(h, lastmod)
        WHERE f."Classification" = $1 AND f."UrlHash" = u.h AND u.lastmod IS NOT NULL
        """;

    private const string LeftSitemapSql = $"""
        SELECT {Columns} FROM {Joined}
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."State" = 'idle' AND c."RunId" IS DISTINCT FROM $3 AND c."Listed"
        ORDER BY f."Url"
        """;

    private const string GetSql = $"""
        SELECT {Columns} FROM {Joined} WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."UrlHash" = $3
        """;

    private const string LoadSql = $"""
        SELECT f."Host", count(*) FILTER (WHERE c."State" = 'pending'), count(*) FILTER (WHERE c."State" = 'released')
        FROM {Joined}
        WHERE c."RunId" = $3 AND c."Classification" = $1 AND c."SourceId" = $2 AND c."State" <> 'idle'
        GROUP BY f."Host"
        """;

    // Removal checks first, then lowest depth (BFS). A claim the last response serves leaves the request alone; any other takes
    // it, unless another run's job holds it. SKIP LOCKED keeps two top-ups from releasing a claim, or taking a request, twice.
    private static readonly string ReleaseSql = $"""
        WITH next AS (
            SELECT c."UrlHash" AS h, {string.Format(System.Globalization.CultureInfo.InvariantCulture, Servable, "$6")} AS serve
            FROM {Joined}
            WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3 AND c."State" = 'pending' AND f."Host" = $4
              AND ({string.Format(System.Globalization.CultureInfo.InvariantCulture, Servable, "$6")} OR f."State" IN ('pending', 'idle')
                   OR NOT {string.Format(System.Globalization.CultureInfo.InvariantCulture, HeldElsewhere, "$2")})
            ORDER BY c."RemovalCheck" DESC, c."Depth", f."Url"
            LIMIT $5
            FOR UPDATE OF c, f SKIP LOCKED
        ), took AS (
            UPDATE content."CrawlFrontier" f SET "State" = 'released' FROM next WHERE f."Classification" = $1 AND f."UrlHash" = next.h AND NOT next.serve
        )
        UPDATE content."CrawlClaims" c SET "State" = 'released'
        FROM next WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."UrlHash" = next.h
        RETURNING c."UrlHash"
        """;

    private static readonly string TakeSql = $"""
        UPDATE content."CrawlFrontier" f SET "State" = 'released'
        WHERE f."Classification" = $1 AND f."UrlHash" = $2
          AND (f."State" IN ('pending', 'idle') OR NOT {string.Format(System.Globalization.CultureInfo.InvariantCulture, HeldElsewhere, "$3")})
        RETURNING 1
        """;

    private const string TakeClaimSql = """
        UPDATE content."CrawlClaims" SET "State" = 'released'
        WHERE "Classification" = $1 AND "UrlHash" = $2 AND "SourceId" = $3 AND "RunId" = $4 AND "State" <> 'idle'
        """;

    private const string OpenClaimsSql = """
        SELECT c."SourceId", c."RunId", c."Depth", c."RemovalCheck", c."FetchUrl", c."ClaimedAt", c."State"
        FROM content."CrawlClaims" c
        WHERE c."Classification" = $1 AND c."UrlHash" = $2 AND c."State" <> 'idle'
          AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = c."RunId" AND r."State" <> 'running')
        ORDER BY c."Depth", c."ClaimedAt", c."SourceId"
        """;

    // The claim is served; the URL's request is done with the response's facts ...
    private const string CompleteSql = """
        WITH claim AS (
            UPDATE content."CrawlClaims" SET "State" = 'idle', "Shared" = false
            WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3 AND "RunId" = $4
            RETURNING 1)
        UPDATE content."CrawlFrontier"
           SET "State" = 'idle', "LastFetchedAt" = $5, "LastStatus" = $6, "ETag" = $7, "LastModified" = $8, "ContentHash" = $9, "RedirectTo" = $10
         WHERE "Classification" = $1 AND "UrlHash" = $3 AND EXISTS (SELECT 1 FROM claim)
        """;

    // ... or without a request (the last response's facts stay).
    private const string IdleSql = """
        WITH claim AS (
            UPDATE content."CrawlClaims" SET "State" = 'idle', "Shared" = false
            WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3 AND "RunId" = $4
            RETURNING 1)
        UPDATE content."CrawlFrontier" SET "State" = 'idle'
         WHERE "Classification" = $1 AND "UrlHash" = $3 AND "State" = 'released' AND EXISTS (SELECT 1 FROM claim)
        """;

    private const string TargetSql = """
        INSERT INTO content."CrawlFrontier" AS f ("Classification", "UrlHash", "Url", "Host", "State", "LastFetchedAt", "LastStatus", "ETag", "LastModified",
                                                 "ContentHash", "RedirectTo")
        VALUES ($1, $2, $3, $4, 'idle', $5, $6, $7, $8, $9, NULL)
        ON CONFLICT ("Classification", "UrlHash") DO UPDATE
           SET "State" = CASE WHEN f."State" = 'released' THEN 'released' ELSE 'idle' END, "LastFetchedAt" = EXCLUDED."LastFetchedAt",
               "LastStatus" = EXCLUDED."LastStatus", "ETag" = EXCLUDED."ETag", "LastModified" = EXCLUDED."LastModified", "ContentHash" = EXCLUDED."ContentHash",
               "RedirectTo" = NULL
        """;

    private const string TargetClaimSql = """
        INSERT INTO content."CrawlClaims" AS c ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "RemovalCheck", "ClaimedAt", "State", "Shared")
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, 'idle', false)
        ON CONFLICT ("Classification", "UrlHash", "SourceId") DO UPDATE
           SET "RunId" = EXCLUDED."RunId", "Depth" = EXCLUDED."Depth", "Leaf" = EXCLUDED."Leaf", "RemovalCheck" = EXCLUDED."RemovalCheck", "State" = 'idle',
               "Shared" = false
        """;

    private const string StartSql = """
        INSERT INTO content."CrawlRuns" ("RunId", "Classification", "SourceId", "Admitted", "MaxPages", "MaxDepth", "LimitHit", "Seeds", "SeedsFailed", "Complete")
        VALUES ($1, $2, $3, 0, $4, $5, false, 0, 0, false)
        ON CONFLICT ("RunId") DO NOTHING
        """;

    private const string RunSql = """
        SELECT "RunId", "Classification", "SourceId", "Admitted", "MaxPages", "MaxDepth", "LimitHit", "Seeds", "SeedsFailed",
               "PausedHosts"::text, "TrapStats"::text, "Complete", "Incremental"
        FROM content."CrawlRuns" WHERE "RunId" = $1
        """;

    private const string SeedFailedSql = """UPDATE content."CrawlRuns" SET "SeedsFailed" = "SeedsFailed" + 1 WHERE "RunId" = $1""";

    // PausedHosts: { host: { count, reason, until } } (HostPause in camelCase, as JsonSerializerOptions.Web reads it).
    private const string PauseSql = """
        UPDATE content."CrawlRuns"
           SET "PausedHosts" = coalesce("PausedHosts", '{}'::jsonb) || jsonb_build_object($2::text, jsonb_build_object(
                   'count', coalesce(("PausedHosts" -> $2::text ->> 'count')::int, 0) + 1, 'reason', $3::text, 'until', $4::timestamptz))
         WHERE "RunId" = $1
        RETURNING ("PausedHosts" -> $2::text ->> 'count')::int
        """;

    private const string LockTrapsSql = """SELECT "TrapStats"::text FROM content."CrawlRuns" WHERE "RunId" = $1 FOR UPDATE""";

    private const string TrapsSql = """UPDATE content."CrawlRuns" SET "TrapStats" = $2::jsonb WHERE "RunId" = $1""";

    private const string CompleteRunSql = """UPDATE content."CrawlRuns" SET "Complete" = $2 WHERE "RunId" = $1""";

    private const string IncrementalSql = """UPDATE content."CrawlRuns" SET "Incremental" = $2 WHERE "RunId" = $1""";


    private readonly TimeProvider _time = time ?? TimeProvider.System;

    public async Task<AdmitResult> AdmitAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> urls, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(urls);
        var distinct = FrontierAdmission.OnePerIdentity(urls);
        if (distinct.Count == 0)
        {
            return new AdmitResult([], false);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        int admitted, maxPages;
        await using (var lockRun = new NpgsqlCommand(LockRunSql, connection, transaction) { Parameters = { Db.P(run.RunId) } })
        await using (var reader = await lockRun.ExecuteReaderAsync(cancellationToken))
        {
            if (!await reader.ReadAsync(cancellationToken))
            {
                throw new InvalidOperationException("The crawl run has no CrawlRuns row.");
            }

            (admitted, maxPages) = (reader.GetInt32(0), reader.GetInt32(1));
        }

        var known = await HashesAsync(new NpgsqlCommand(OfRunSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId), Db.P(distinct.Select(u => Db.Bytes(u.UrlHash)).ToArray()) },
        }, cancellationToken);
        var fresh = distinct.Where(u => !known.Contains(u.UrlHash)).ToList();
        var room = Math.Max(0, maxPages - admitted);
        var take = fresh.Take(room).ToList();
        var limitHit = fresh.Count > take.Count;
        var rows = new List<FrontierRow>();
        if (take.Count > 0)
        {
            var claimedAt = _time.GetUtcNow().ToUniversalTime();
            var ordered = take.OrderBy(u => u.UrlHash, StringComparer.Ordinal).ToList();
            var claimed = await HashesAsync(new NpgsqlCommand(ClaimSql, connection, transaction)
            {
                Parameters =
                {
                    Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId), Db.P(claimedAt),
                    Db.P(ordered.Select(u => Db.Bytes(u.UrlHash)).ToArray()), Db.P(ordered.Select(u => u.Depth).ToArray()), Db.P(ordered.Select(u => u.Leaf).ToArray()),
                    Db.P(ordered.Select(u => Db.Utc(u.SitemapLastMod)).ToArray()), Db.P(ordered.Select(u => u.RemovalCheck).ToArray()),
                    Db.P(ordered.Select(u => u.StoredFetchUrl).ToArray()),
                },
            }, cancellationToken);
            var claimedUrls = ordered.Where(u => claimed.Contains(u.UrlHash)).ToList();
            if (claimedUrls.Count > 0)
            {
                await using (var upsert = new NpgsqlCommand(FrontierSql, connection, transaction)
                {
                    Parameters =
                    {
                        Db.P(run.Classification), Db.P(claimedUrls.Select(u => Db.Bytes(u.UrlHash)).ToArray()), Db.P(claimedUrls.Select(u => u.Url).ToArray()),
                        Db.P(claimedAt), Db.P(run.Freshness.TotalSeconds), Db.P(claimedUrls.Select(u => u.Host).ToArray()),
                        Db.P(claimedUrls.Select(u => u.RemovalCheck ? null : Db.Utc(u.SitemapLastMod)).ToArray()),
                    },
                })
                {
                    await upsert.ExecuteNonQueryAsync(cancellationToken);
                }

                var checks = claimedUrls.Where(u => u.RemovalCheck).Select(u => Db.Bytes(u.UrlHash)).ToArray();
                if (checks.Length > 0)
                {
                    await using var clear = new NpgsqlCommand(ClearLastModSql, connection, transaction) { Parameters = { Db.P(run.Classification), Db.P(checks) } };
                    await clear.ExecuteNonQueryAsync(cancellationToken);
                }

                var byHash = (await ReadAsync(new NpgsqlCommand(ClaimsSql, connection, transaction)
                {
                    Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(claimedUrls.Select(u => Db.Bytes(u.UrlHash)).ToArray()) },
                }, cancellationToken)).ToDictionary(r => r.UrlHash, StringComparer.Ordinal);
                rows.AddRange(take.Where(u => byHash.ContainsKey(u.UrlHash)).Select(u => byHash[u.UrlHash]));
            }
        }

        await using (var count = new NpgsqlCommand(CountSql, connection, transaction)
        {
            Parameters = { Db.P(run.RunId), Db.P(rows.Count), Db.P(rows.Count(r => r.Depth == 0 && !r.RemovalCheck)), Db.P(limitHit) },
        })
        {
            await count.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new AdmitResult(rows, limitHit);
    }

    public async Task<IReadOnlySet<string>> MarkListedAsync(CrawlRunKey run, IReadOnlyList<FrontierAdmission> seeds, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(seeds);
        var distinct = FrontierAdmission.OnePerIdentity(seeds).OrderBy(u => u.UrlHash, StringComparer.Ordinal).ToList();
        if (distinct.Count == 0)
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var listed = await HashesAsync(new NpgsqlCommand(MarkListedSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId),
                Db.P(distinct.Select(u => Db.Bytes(u.UrlHash)).ToArray()), Db.P(distinct.Select(u => Db.Utc(u.SitemapLastMod)).ToArray()),
                Db.P(distinct.Select(u => u.StoredFetchUrl).ToArray()),
            },
        }, cancellationToken);
        var lastmods = distinct.Where(u => listed.Contains(u.UrlHash) && u.SitemapLastMod is not null).ToList();
        if (lastmods.Count > 0)
        {
            await using var update = new NpgsqlCommand(ListedLastModSql, connection, transaction)
            {
                Parameters =
                {
                    Db.P(run.Classification), Db.P(lastmods.Select(u => Db.Bytes(u.UrlHash)).ToArray()), Db.P(lastmods.Select(u => Db.Utc(u.SitemapLastMod)).ToArray()),
                },
            };
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return listed;
    }

    public async Task<IReadOnlyList<FrontierRow>> LeftSitemapAsync(CrawlRunKey run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        return await ReadAsync(new NpgsqlCommand(LeftSitemapSql, connection) { Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId) } },
            cancellationToken);
    }

    public async Task<FrontierRow?> GetAsync(Guid sourceId, string classification, string urlHash, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        return (await ReadAsync(new NpgsqlCommand(GetSql, connection) { Parameters = { Db.P(classification), Db.P(sourceId), Db.P(Db.Bytes(urlHash)) } },
            cancellationToken)).SingleOrDefault();
    }

    public async Task<IReadOnlyList<HostLoad>> HostLoadAsync(CrawlRunKey run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(LoadSql, connection) { Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var loads = new List<HostLoad>();
        while (await reader.ReadAsync(cancellationToken))
        {
            loads.Add(new HostLoad(reader.GetString(0), (int)reader.GetInt64(1), (int)reader.GetInt64(2)));
        }

        return loads;
    }

    public async Task<IReadOnlyList<FrontierRow>> ReleaseAsync(CrawlRunKey run, string host, int max, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var released = await HashesAsync(new NpgsqlCommand(ReleaseSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId), Db.P(host), Db.P((long)max), Db.P(run.Freshness.TotalSeconds) },
        }, cancellationToken);
        var rows = released.Count == 0
            ? []
            : await ReadAsync(new NpgsqlCommand(ClaimsSql, connection, transaction)
            {
                Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(released.Select(Db.Bytes).ToArray()) },
            }, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return [.. rows.OrderByDescending(r => r.RemovalCheck).ThenBy(r => r.Depth).ThenBy(r => r.Url, StringComparer.Ordinal)];
    }

    public async Task<bool> TryTakeRequestAsync(CrawlRunKey run, string urlHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var take = new NpgsqlCommand(TakeSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(Db.Bytes(urlHash)), Db.P(run.SourceId) },
        })
        {
            if (await take.ExecuteScalarAsync(cancellationToken) is null)
            {
                return false;
            }
        }

        await using (var claim = new NpgsqlCommand(TakeClaimSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(Db.Bytes(urlHash)), Db.P(run.SourceId), Db.P(run.RunId) },
        })
        {
            if (await claim.ExecuteNonQueryAsync(cancellationToken) == 0)
            {
                // The claim is no longer this run's, or it was served meanwhile: the request is not taken.
                return false;
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return true;
    }

    public async Task<IReadOnlyList<OpenClaim>> OpenClaimsAsync(string classification, string urlHash, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OpenClaimsSql, connection) { Parameters = { Db.P(classification), Db.P(Db.Bytes(urlHash)) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var claims = new List<OpenClaim>();
        while (await reader.ReadAsync(cancellationToken))
        {
            claims.Add(new OpenClaim(reader.GetGuid(0), reader.GetGuid(1), reader.GetInt16(2), reader.GetBoolean(3), Db.String(reader, 4),
                reader.GetFieldValue<DateTimeOffset>(5), Db.Enum<FrontierState>(reader.GetString(6))));
        }

        return claims;
    }

    public async Task CompleteAsync(CrawlRunKey run, string urlHash, FrontierFacts? facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = facts is null
            ? new NpgsqlCommand(IdleSql, connection)
            {
                Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(Db.Bytes(urlHash)), Db.P(run.RunId) },
            }
            : new NpgsqlCommand(CompleteSql, connection)
            {
                Parameters =
                {
                    Db.P(run.Classification), Db.P(run.SourceId), Db.P(Db.Bytes(urlHash)), Db.P(run.RunId), Db.P(facts.FetchedAt.ToUniversalTime()),
                    Db.P(facts.LastStatus), Db.P(facts.ETag), Db.P(facts.LastModified), Db.P(facts.ContentHash is { } hash ? Db.Bytes(hash) : null),
                    Db.P(facts.RedirectTo),
                },
            };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task RecordTargetAsync(CrawlRunKey run, FrontierAdmission target, FrontierFacts facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(facts);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var row = new NpgsqlCommand(TargetSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(run.Classification), Db.P(Db.Bytes(target.UrlHash)), Db.P(target.Url), Db.P(target.Host), Db.P(facts.FetchedAt.ToUniversalTime()),
                Db.P(facts.LastStatus), Db.P(facts.ETag), Db.P(facts.LastModified), Db.P(facts.ContentHash is { } hash ? Db.Bytes(hash) : null),
            },
        })
        {
            await row.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var claim = new NpgsqlCommand(TargetClaimSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(run.Classification), Db.P(Db.Bytes(target.UrlHash)), Db.P(run.SourceId), Db.P(run.RunId), Db.P(target.Depth), Db.P(target.Leaf),
                Db.P(target.RemovalCheck), Db.P(_time.GetUtcNow().ToUniversalTime()),
            },
        })
        {
            await claim.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task StartAsync(CrawlRunRecord run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await ExecuteAsync(StartSql, cancellationToken, Db.P(run.RunId), Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.MaxPages), Db.P(run.MaxDepth));
    }

    public async Task<CrawlRunRecord?> GetAsync(Guid runId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(RunSql, connection) { Parameters = { Db.P(runId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new CrawlRunRecord
        {
            RunId = reader.GetGuid(0),
            Classification = reader.GetString(1),
            SourceId = reader.GetGuid(2),
            Admitted = reader.GetInt32(3),
            MaxPages = reader.GetInt32(4),
            MaxDepth = reader.GetInt32(5),
            LimitHit = reader.GetBoolean(6),
            Seeds = reader.GetInt32(7),
            SeedsFailed = reader.GetInt32(8),
            PausedHosts = Json<HostPause>(Db.String(reader, 9)),
            TrapStats = Json<TrapStat>(Db.String(reader, 10)),
            Complete = reader.GetBoolean(11),
            Incremental = reader.GetBoolean(12),
        };
    }

    public Task SeedFailedAsync(Guid runId, CancellationToken cancellationToken) => ExecuteAsync(SeedFailedSql, cancellationToken, Db.P(runId));

    public async Task<int> PauseHostAsync(Guid runId, string host, string reason, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(PauseSql, connection) { Parameters = { Db.P(runId), Db.P(host), Db.P(reason), Db.P(Db.Utc(until)) } };
        return await command.ExecuteScalarAsync(cancellationToken) is int count ? count : 0;
    }

    public async Task RecordTrapsAsync(Guid runId, IReadOnlyDictionary<string, TrapStat> traps, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(traps);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        string? current;
        await using (var select = new NpgsqlCommand(LockTrapsSql, connection, transaction) { Parameters = { Db.P(runId) } })
        {
            current = await select.ExecuteScalarAsync(cancellationToken) as string;
        }

        var stats = new Dictionary<string, TrapStat>(Json<TrapStat>(current), StringComparer.Ordinal);
        foreach (var (kind, stat) in traps)
        {
            stats[kind] = stats.TryGetValue(kind, out var existing) ? existing with { Count = existing.Count + stat.Count } : stat;
        }

        await using (var update = new NpgsqlCommand(TrapsSql, connection, transaction)
        {
            Parameters = { Db.P(runId), Db.P(JsonSerializer.Serialize(stats, JsonSerializerOptions.Web)) },
        })
        {
            await update.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public Task SetCompleteAsync(Guid runId, bool complete, CancellationToken cancellationToken) =>
        ExecuteAsync(CompleteRunSql, cancellationToken, Db.P(runId), Db.P(complete));

    public Task SetIncrementalAsync(Guid runId, bool incremental, CancellationToken cancellationToken) =>
        ExecuteAsync(IncrementalSql, cancellationToken, Db.P(runId), Db.P(incremental));

    private static Dictionary<string, T> Json<T>(string? json) =>
        json is null ? new(StringComparer.Ordinal) : new(JsonSerializer.Deserialize<Dictionary<string, T>>(json, JsonSerializerOptions.Web) ?? [], StringComparer.Ordinal);


    private static async Task<HashSet<string>> HashesAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var hashes = new HashSet<string>(StringComparer.Ordinal);
            while (await reader.ReadAsync(cancellationToken))
            {
                hashes.Add(Db.Hex(reader.GetFieldValue<byte[]>(0)));
            }

            return hashes;
        }
    }

    private static async Task<List<FrontierRow>> ReadAsync(NpgsqlCommand command, CancellationToken cancellationToken)
    {
        await using (command)
        {
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<FrontierRow>();
            while (await reader.ReadAsync(cancellationToken))
            {
                rows.Add(ReadRow(reader));
            }

            return rows;
        }
    }

    private static FrontierRow ReadRow(NpgsqlDataReader reader) => new()
    {
        Classification = reader.GetString(0),
        SourceId = reader.GetGuid(1),
        UrlHash = Db.Hex(reader.GetFieldValue<byte[]>(2)),
        Url = reader.GetString(3),
        Host = reader.GetString(4),
        State = Db.Enum<FrontierState>(reader.GetString(5)),
        Request = Db.Enum<FrontierState>(reader.GetString(6)),
        RunId = reader.GetGuid(7),
        Depth = reader.GetInt16(8),
        Leaf = reader.GetBoolean(9),
        Listed = reader.GetBoolean(10),
        ClaimedAt = reader.GetFieldValue<DateTimeOffset>(11),
        LastFetchedAt = Db.Nullable<DateTimeOffset>(reader, 12),
        LastStatus = Db.Nullable<short>(reader, 13),
        RedirectTo = Db.String(reader, 14),
        ETag = Db.String(reader, 15),
        LastModified = Db.String(reader, 16),
        ContentHash = reader.IsDBNull(17) ? null : Db.Hex(reader.GetFieldValue<byte[]>(17)),
        SitemapLastMod = Db.Nullable<DateTimeOffset>(reader, 18),
        RemovalCheck = reader.GetBoolean(19),
        FetchUrl = Db.String(reader, 20),
    };

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
