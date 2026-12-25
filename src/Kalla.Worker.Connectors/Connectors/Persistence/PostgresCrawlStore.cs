using System.Text.Json;
using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors.Crawl;

namespace Kalla.Worker.Connectors.Persistence;

/// <summary>
/// <see cref="ICrawlFrontierStore"/> and <see cref="ICrawlRunStore"/> over the shared <c>content."CrawlFrontier"</c> (PK
/// (<c>Classification</c>, <c>UrlHash</c>)), each source's <c>content."CrawlClaims"</c> (PK (<c>Classification</c>,
/// <c>UrlHash</c>, <c>SourceId</c>)) and <c>content."CrawlRuns"</c> (connectors design §6.1, §6.2). <c>UrlHash</c> is
/// <see cref="FrontierKey"/>'s, a closed source's never another's, so no statement here tells the two apart. Admission locks the
/// run's <c>CrawlRuns</c> row, so concurrent fetch jobs of one run count <c>Admitted</c> exactly and never pass
/// <c>MaxPages</c>; the claims upsert's <c>RunId IS DISTINCT FROM</c> condition makes a repeated admission (a resumed
/// listing, a link on many pages) a no-op and returns only claims new to the run.
/// </summary>
internal sealed class PostgresCrawlStore(JobDatabase database, TimeProvider time) : ICrawlFrontierStore, ICrawlRunStore
{
    // The source's live document for a claim (c) on a frontier row (f): its identity is the URL's redirect target when it redirected. Only
    // one at the claim's level and in its part of the frontier: a document that the source's new level has not reached (engine design §15), or
    // that was fetched before its source was closed, has nothing stored there, so its page is fetched in full, without validators and never
    // skipped by lastmod.
    private const string SourceDocument = $"""
        d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url' AND d."DeletedAt" IS NULL AND d."Classification" = c."Classification"
        AND d."IdentityHash" = sha256(convert_to(coalesce(f."RedirectTo", f."Url"), 'UTF8')) AND d."Partitioned" = {CrawlSql.IsPartitioned}
        """;

    // A claim (c) with its frontier row (f) and the content hash of the source's own document; ReadRow reads them in this order.
    private const string RowColumns = $"""
        c."Classification", c."SourceId", c."UrlHash", f."Url", f."Host", c."State", c."RunId", c."Depth", c."Leaf", f."LastFetchedAt", f."LastStatus",
        f."RedirectTo", f."ETag", f."LastModified", f."ContentHash", f."SitemapLastMod", c."RemovalCheck", c."FetchUrl", c."ClaimedAt", f."LastRunId", c."Listed",
        (SELECT d."ContentHash" FROM content."Documents" d WHERE {SourceDocument} LIMIT 1)
        """;

    private const string JoinFrontier = """JOIN content."CrawlFrontier" f ON f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash" """;

    private const string LockRunSql = """SELECT "Admitted", "MaxPages" FROM content."CrawlRuns" WHERE "RunId" = $1 FOR UPDATE""";

    private const string OfRunSql = """
        SELECT "UrlHash" FROM content."CrawlClaims"
        WHERE "Classification" = $1 AND "SourceId" = $2 AND "RunId" = $3 AND "UrlHash" = ANY($4)
        """;

    // The frontier row of every URL to admit: inserted pending when absent, its sitemap lastmod refreshed when given.
    private const string FrontierUpsertSql = """
        INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State", "SitemapLastMod")
        SELECT $1, u.h, u.url, u.host, 'pending', u.lastmod
        FROM unnest($2::bytea[], $3::text[], $4::text[], $5::timestamptz[]) AS u(h, url, host, lastmod)
        ON CONFLICT ("Classification", "UrlHash") DO UPDATE
           SET "SitemapLastMod" = coalesce(EXCLUDED."SitemapLastMod", content."CrawlFrontier"."SitemapLastMod")
         WHERE EXCLUDED."SitemapLastMod" IS NOT NULL
        """;

    // The claims upsert of §6.2 step 1: only claims new to the run come back. FetchUrl: the latest path form found wins; an
    // admission without one keeps the stored one (#228). Listed: a sitemap entry with a lastmod lists the URL for the source; a
    // removal check (the URL left the source's sitemap) clears it in this upsert, so no later write of the claims alone
    // meets the releaser's (#1545).
    private const string AdmitSql = $"""
        WITH c AS (
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "Listed", "RemovalCheck", "FetchUrl",
                                              "State", "SharedRunId", "ClaimedAt")
            SELECT $1, u.h, $2, $3, u.depth, u.leaf, u.listed, u.removal, u.fetch_url, 'pending', NULL, $9
            FROM unnest($4::bytea[], $5::smallint[], $6::boolean[], $7::boolean[], $8::text[], $10::boolean[])
                 AS u(h, depth, leaf, removal, fetch_url, listed)
            ON CONFLICT ("Classification", "UrlHash", "SourceId") DO UPDATE
               SET "RunId" = EXCLUDED."RunId", "Depth" = EXCLUDED."Depth", "Leaf" = EXCLUDED."Leaf", "RemovalCheck" = EXCLUDED."RemovalCheck",
                   "Listed" = CASE WHEN EXCLUDED."RemovalCheck" THEN false ELSE content."CrawlClaims"."Listed" OR EXCLUDED."Listed" END, "State" = 'pending', "SharedRunId" = NULL, "ClaimedAt" = EXCLUDED."ClaimedAt",
                   "FetchUrl" = coalesce(EXCLUDED."FetchUrl", content."CrawlClaims"."FetchUrl")
             WHERE content."CrawlClaims"."RunId" IS DISTINCT FROM EXCLUDED."RunId"
            RETURNING *)
        SELECT {RowColumns} FROM c {JoinFrontier}
        """;

    // A claim new to a run makes its frontier row wait for a request (§6.2 step 2); a request in flight stays in flight.
    private const string PendingSql = """
        UPDATE content."CrawlFrontier" SET "State" = 'pending' WHERE "Classification" = $1 AND "UrlHash" = ANY($2) AND "State" = 'idle'
        """;

    private const string CountSql = """
        UPDATE content."CrawlRuns" SET "Admitted" = "Admitted" + $2, "Seeds" = "Seeds" + $3, "LimitHit" = "LimitHit" OR $4 WHERE "RunId" = $1
        """;

    // An incremental run's unchanged seeds: listed for the run without a fetch (connectors design §5.4), the source's claim
    // listed again (§6.2 Removal checks) and the URL's sitemap lastmod refreshed. Only when the source's own document holds the
    // frontier's last content: another source's fetch says nothing about this source's document.
    private const string MarkListedSql = $"""
        WITH m AS (
            UPDATE content."CrawlClaims" c
               SET "RunId" = $3, "RemovalCheck" = false, "Listed" = c."Listed" OR u.lastmod IS NOT NULL, "FetchUrl" = coalesce(u.fetch_url, c."FetchUrl")
            FROM unnest($4::bytea[], $5::timestamptz[], $6::text[]) AS u(h, lastmod, fetch_url), content."CrawlFrontier" f
            WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."UrlHash" = u.h AND c."State" = 'idle' AND c."RunId" IS DISTINCT FROM $3
              AND f."Classification" = $1 AND f."UrlHash" = u.h AND f."LastFetchedAt" IS NOT NULL
              AND (u.lastmod IS NULL OR u.lastmod <= f."LastFetchedAt")
              AND EXISTS (SELECT 1 FROM content."Documents" d WHERE {SourceDocument} AND d."ContentHash" = f."ContentHash")
            RETURNING c."UrlHash", u.lastmod),
        f AS (
            UPDATE content."CrawlFrontier" f SET "SitemapLastMod" = m.lastmod
            FROM m WHERE f."Classification" = $1 AND f."UrlHash" = m."UrlHash" AND m.lastmod IS NOT NULL)
        SELECT "UrlHash" FROM m
        """;

    // The listed URLs' frontier rows, locked first and in hash order, as admission upserts them: MarkListedSql then writes their
    // claims (and the dated ones' frontier rows), so it holds each URL's frontier row before its claim, as every transaction that
    // writes a claim does (#1545).
    private const string LockListedFrontierSql = """
        SELECT 1 FROM content."CrawlFrontier" WHERE "Classification" = $1 AND "UrlHash" = ANY($2) ORDER BY "UrlHash" FOR UPDATE
        """;

    private const string LeftSitemapSql = $"""
        SELECT {RowColumns} FROM content."CrawlClaims" c {JoinFrontier}
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."State" = 'idle' AND c."RunId" IS DISTINCT FROM $3 AND c."Listed"
        ORDER BY f."Url"
        """;

    // With whether the last response was fetched for another source that is closed now: in the shared part, so before it was marked. One whose
    // row is gone may have been.
    private const string GetSql = $"""
        SELECT {RowColumns},
               EXISTS (SELECT 1 FROM content."Runs" r LEFT JOIN config."Sources" s ON s."Id" = r."SourceId"
                        WHERE r."Id" = f."LastRunId" AND r."SourceId" <> c."SourceId" AND coalesce(s."Closed", true))
        FROM content."CrawlClaims" c {JoinFrontier}
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."UrlHash" = $3
        """;

    private const string LoadSql = $"""
        SELECT f."Host", count(*) FILTER (WHERE c."State" = 'pending'), count(*) FILTER (WHERE c."State" = 'released')
        FROM content."CrawlClaims" c {JoinFrontier}
        WHERE c."Classification" = $1 AND c."SourceId" = $2 AND c."RunId" = $3 AND c."State" <> 'idle'
        GROUP BY f."Host"
        """;

    // The releaser's view (connectors design §6.3): open claims by run and host, of every level. From the crawl runs, so a run that
    // ended (its claims left pending: cancelled, or hosts it gave up) is passed over by IX_CrawlClaims_RunId without reading them.
    private const string OpenLoadSql = $"""
        SELECT c."RunId", f."Host", count(*) FILTER (WHERE c."State" = 'pending'), count(*) FILTER (WHERE c."State" = 'released')
        FROM content."CrawlRuns" cr
        JOIN content."CrawlClaims" c ON c."RunId" = cr."RunId" {JoinFrontier}
        WHERE c."State" <> 'idle'
          AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = cr."RunId" AND r."State" <> 'running')
        GROUP BY c."RunId", f."Host"
        """;

    // Each host's URLs released and not finished: one fetch job each, whichever runs' claims it serves; and those whose job is
    // still queued (not yet running, so not yet holding a slot).
    private const string ReleasedUrlsSql = $"""
        SELECT f."Host", count(DISTINCT (c."Classification", c."UrlHash")),
               count(DISTINCT (c."Classification", c."UrlHash")) FILTER (WHERE EXISTS (
                   SELECT 1 FROM content."Jobs" j
                   WHERE j."DedupKey" = 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex') AND j."State" = 'queued'))
        FROM content."CrawlRuns" cr
        JOIN content."CrawlClaims" c ON c."RunId" = cr."RunId" {JoinFrontier}
        WHERE c."State" = 'released'
          AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = cr."RunId" AND r."State" <> 'running')
        GROUP BY f."Host"
        """;

    // Released claims of running runs whose URL has no fetch job queued or running (the key is JobDedupKeys.FetchUrl's), each
    // with whether a fetch job of the URL ended failed or dead for a run that holds a released claim of it now: that fetch
    // failed for good. (A job is the release's: its RunId is the run whose claim it was released on; an earlier run's job of
    // the URL never is. No clock is compared: ClaimedAt is the worker's, EnqueuedAt the database's.)
    private const string OrphanedSql = $"""
        WITH orphans AS MATERIALIZED (
            -- First the orphans alone (a released claim of a running run with no live job), so the lookup of failed jobs below
            -- runs for them only, not for every released claim on every tick.
            SELECT c."Classification", c."UrlHash", c."SourceId", c."RunId", c."Depth", c."ClaimedAt"
            FROM content."CrawlRuns" cr
            JOIN content."CrawlClaims" c ON c."RunId" = cr."RunId"
            WHERE c."State" = 'released'
              AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = cr."RunId" AND r."State" <> 'running')
              AND NOT EXISTS (SELECT 1 FROM content."Jobs" j
                              WHERE j."DedupKey" = 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex')
                                AND j."State" IN ('queued', 'running')))
        SELECT c."Classification", c."UrlHash", c."SourceId", c."RunId", d.failed, d.gave_up
        FROM orphans c
        -- The URL's fetch failed for good (a job of it ended failed or dead under a running run that still holds a released claim
        -- of it; a cancelled run's claim stays released, and its old job says nothing about the running runs'), and whether that
        -- job was itself one that gave the claims up (FetchPayload.GiveUp).
        CROSS JOIN LATERAL (
            SELECT count(*) > 0 AS failed, coalesce(bool_or(j."Payload" ->> 'giveUp' IS NOT NULL), false) AS gave_up
            FROM content."Jobs" j
            WHERE {CrawlSql.FetchFailedForGood}) d
        ORDER BY c."Classification", c."UrlHash", c."Depth", c."ClaimedAt"
        """;

    // The releaser's order (§6.3) by URL: removal checks, then manual runs, then lowest depth, then ClaimedAt, over the claims of the
    // eligible runs ($2); every pending claim of a chosen URL of a run to serve ($4) is released with it. The claim's own state is
    // checked again under the UPDATE's row lock, so a claim a fetch completed meanwhile stays idle.
    private const string ReleaseHostSql = $"""
        WITH urls AS (
            SELECT c."Classification" AS cl, c."UrlHash" AS h, bool_or(c."RemovalCheck") AS removal, bool_or(c."RunId" = ANY($3)) AS manual,
                   min(c."Depth") AS depth, min(c."ClaimedAt") AS claimed
            FROM content."CrawlClaims" c {JoinFrontier}
            WHERE f."Host" = $1 AND c."State" = 'pending' AND c."RunId" = ANY($2)
              -- One job per URL in flight: a claim that comes while the URL's job is queued or running waits for it to end (the
              -- freshness window then serves it); the queue would drop a second job of the same key. A released claim of a running
              -- run counts too (its job may not be enqueued yet); one of a cancelled run does not, since nothing serves it.
              AND NOT EXISTS (SELECT 1 FROM content."Jobs" j
                              WHERE j."DedupKey" = 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex')
                                AND j."State" IN ('queued', 'running'))
              AND NOT EXISTS (SELECT 1 FROM content."CrawlClaims" r
                              WHERE r."Classification" = c."Classification" AND r."UrlHash" = c."UrlHash" AND r."State" = 'released'
                                AND NOT EXISTS (SELECT 1 FROM content."Runs" e WHERE e."Id" = r."RunId" AND e."State" <> 'running'))
            GROUP BY c."Classification", c."UrlHash"
            ORDER BY removal DESC, manual DESC, depth, claimed
            LIMIT $5)
        UPDATE content."CrawlClaims" c SET "State" = 'released'
        FROM urls WHERE c."Classification" = urls.cl AND c."UrlHash" = urls.h AND c."State" = 'pending' AND c."RunId" = ANY($4)
        RETURNING c."Classification", c."UrlHash", c."SourceId", c."RunId", c."Depth", c."ClaimedAt", urls.removal, urls.manual, urls.depth, urls.claimed
        """;

    // The URL's shared frontier row, locked before the claim in a completion (CompleteAsync): admission and a redirect target
    // upsert the frontier row before the claim, so every transaction that writes both takes them in that order (#1545).
    private const string LockFrontierSql = """
        SELECT 1 FROM content."CrawlFrontier" WHERE "Classification" = $1 AND "UrlHash" = $2 FOR UPDATE
        """;

    // A claim done for its run without a response: the frontier stops waiting when no claim is open any more. Only the
    // claim of that run, as in the engine's commit: the source's next run may have admitted the URL again since (the
    // releaser's give-up).
    private const string IdleSql = """
        WITH c AS (
            UPDATE content."CrawlClaims" SET "State" = 'idle'
             WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3 AND "RunId" = $4
            RETURNING "UrlHash")
        UPDATE content."CrawlFrontier" f SET "State" = 'idle'
        FROM c WHERE f."Classification" = $1 AND f."UrlHash" = c."UrlHash" AND f."State" = 'pending'
          AND NOT EXISTS (SELECT 1 FROM content."CrawlClaims" o
                          WHERE o."Classification" = $1 AND o."UrlHash" = $3 AND o."SourceId" <> $2 AND o."State" <> 'idle')
        """;

    // A response: the claim is served, the frontier row takes the facts with the requesting run and its request lease
    // ends. Only the claim of that run, as in IdleSql: a claim the source's next run admitted since stays open, and so
    // does the frontier row.
    private const string CompleteSql = """
        WITH c AS (
            UPDATE content."CrawlClaims" SET "State" = 'idle'
             WHERE "Classification" = $1 AND "SourceId" = $2 AND "UrlHash" = $3 AND "RunId" = $10
            RETURNING "UrlHash")
        UPDATE content."CrawlFrontier" f
           SET "State" = CASE WHEN f."State" = 'released' AND f."LeaseRunId" IS DISTINCT FROM $10 THEN 'released' ELSE 'idle' END,
               "NextFetchAt" = CASE WHEN f."State" = 'released' AND f."LeaseRunId" IS DISTINCT FROM $10 THEN f."NextFetchAt" END,
               "LeaseRunId" = CASE WHEN f."State" = 'released' AND f."LeaseRunId" IS DISTINCT FROM $10 THEN f."LeaseRunId" END, "LastFetchedAt" = $4, "LastStatus" = $5, "ETag" = $6, "LastModified" = $7, "ContentHash" = $8,
               "RedirectTo" = $9, "LastRunId" = $10
        FROM c WHERE f."Classification" = $1 AND f."UrlHash" = c."UrlHash"
        """;

    private const string TargetFrontierSql = """
        INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State", "LastFetchedAt", "LastStatus", "ETag", "LastModified",
                                            "ContentHash", "RedirectTo", "LastRunId")
        VALUES ($1, $2, $3, $4, 'idle', $5, $6, $7, $8, $9, NULL, $10)
        ON CONFLICT ("Classification", "UrlHash") DO UPDATE
           SET "State" = CASE WHEN content."CrawlFrontier"."State" = 'released' THEN 'released' ELSE 'idle' END,
               "LastFetchedAt" = EXCLUDED."LastFetchedAt", "LastStatus" = EXCLUDED."LastStatus", "ETag" = EXCLUDED."ETag",
               "LastModified" = EXCLUDED."LastModified", "ContentHash" = EXCLUDED."ContentHash", "RedirectTo" = NULL, "LastRunId" = EXCLUDED."LastRunId"
        """;

    private const string TargetClaimSql = """
        INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "RemovalCheck", "State", "ClaimedAt")
        VALUES ($1, $2, $3, $4, $5, $6, $7, 'idle', $8)
        ON CONFLICT ("Classification", "UrlHash", "SourceId") DO UPDATE
           SET "RunId" = EXCLUDED."RunId", "Depth" = EXCLUDED."Depth", "Leaf" = EXCLUDED."Leaf", "RemovalCheck" = EXCLUDED."RemovalCheck",
               "State" = 'idle', "SharedRunId" = NULL, "ClaimedAt" = EXCLUDED."ClaimedAt"
        """;

    // Open claims of running runs: a claim left released by a run that ended is no one's question any more.
    private const string OpenClaimsSql = """
        SELECT c."SourceId", c."RunId", c."RemovalCheck" FROM content."CrawlClaims" c
        JOIN content."Runs" r ON r."Id" = c."RunId" AND r."State" = 'running'
        WHERE c."Classification" = $1 AND c."UrlHash" = $2 AND c."State" <> 'idle'
        """;

    // The request lease (§6.2: one request for every source): taken when no other fetch holds it, or its lease ended, and the
    // frontier got no response since the claim was admitted.
    private const string AcquireSql = """
        UPDATE content."CrawlFrontier" f SET "State" = 'released', "NextFetchAt" = $5, "LeaseRunId" = $4
        FROM content."CrawlClaims" c
        WHERE f."Classification" = $1 AND f."UrlHash" = $2 AND c."Classification" = $1 AND c."UrlHash" = $2 AND c."SourceId" = $3 AND c."RunId" = $4 AND c."State" = 'released'
          AND (f."State" <> 'released' OR f."NextFetchAt" IS NULL OR f."NextFetchAt" < $6 OR f."LeaseRunId" = $4)
          AND ($7 OR f."LastFetchedAt" IS NULL OR f."LastFetchedAt" < c."ClaimedAt")
        RETURNING 1
        """;

    // The document the last response produced: the requesting run's source's, by the unique (SourceId, IdentityKind, IdentityHash).
    // Still at the frontier's level: the raw content is stored there for as long as that document is. With that source's settings: a response serves another source only when it was fetched the way that source fetches,
    // and never when that source is closed.
    private const string ResponseSql = """
        SELECT d."MediaType", d."ContentHashVersion", d."CanonicalHint", d."FetchMode", s."Settings"::text
        FROM content."Runs" r
        JOIN content."Documents" d ON d."SourceId" = r."SourceId" AND d."IdentityKind" = 'url' AND d."IdentityHash" = $2
        JOIN config."Sources" s ON s."Id" = r."SourceId"
        WHERE r."Id" = $1 AND d."ContentHash" = $3 AND d."Classification" = $4 AND d."MediaType" IS NOT NULL AND d."DeletedAt" IS NULL
          AND (NOT s."Closed" OR s."Id" = $5)
        """;

    private const string ReleaseRequestSql = """
        UPDATE content."CrawlFrontier" f
           SET "NextFetchAt" = NULL, "LeaseRunId" = NULL,
               "State" = CASE WHEN EXISTS (SELECT 1 FROM content."CrawlClaims" c WHERE c."Classification" = $1 AND c."UrlHash" = $2 AND c."State" <> 'idle')
                              THEN 'pending' ELSE 'idle' END
         WHERE f."Classification" = $1 AND f."UrlHash" = $2 AND f."State" = 'released' AND f."LeaseRunId" = $3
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

        var known = new HashSet<string>(StringComparer.Ordinal);
        await using (var ofRun = new NpgsqlCommand(OfRunSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId), Db.P(distinct.Select(u => Db.Bytes(run.KeyOf(u.Url))).ToArray()) },
        })
        await using (var reader = await ofRun.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                known.Add(Db.Hex(reader.GetFieldValue<byte[]>(0)));
            }
        }

        var fresh = distinct.Where(u => !known.Contains(run.KeyOf(u.Url))).ToList();
        var room = Math.Max(0, maxPages - admitted);
        var take = fresh.Take(room).ToList();
        var limitHit = fresh.Count > take.Count;
        var rows = new List<FrontierRow>();
        if (take.Count > 0)
        {
            var hashes = take.Select(u => Db.Bytes(run.KeyOf(u.Url))).ToArray();
            // In hash order: two sources admitting overlapping links lock the shared rows in one order, so they never deadlock.
            var ordered = take.OrderBy(u => run.KeyOf(u.Url), StringComparer.Ordinal).ToList();
            await using (var upsert = new NpgsqlCommand(FrontierUpsertSql, connection, transaction)
            {
                Parameters =
                {
                    Db.P(run.Classification), Db.P(ordered.Select(u => Db.Bytes(run.KeyOf(u.Url))).ToArray()), Db.P(ordered.Select(u => u.Url).ToArray()),
                    Db.P(ordered.Select(u => u.Host).ToArray()), Db.P(ordered.Select(u => Db.Utc(u.SitemapLastMod)).ToArray()),
                },
            })
            {
                await upsert.ExecuteNonQueryAsync(cancellationToken);
            }

            await using (var admit = new NpgsqlCommand(AdmitSql, connection, transaction)
            {
                Parameters =
                {
                    Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId), Db.P(hashes), Db.P(take.Select(u => u.Depth).ToArray()),
                    Db.P(take.Select(u => u.Leaf).ToArray()), Db.P(take.Select(u => u.RemovalCheck).ToArray()), Db.P(take.Select(u => u.StoredFetchUrl).ToArray()),
                    Db.P(time.GetUtcNow().ToUniversalTime()), Db.P(take.Select(u => u.SitemapLastMod is not null && !u.RemovalCheck).ToArray()),
                },
            })
            await using (var reader = await admit.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    rows.Add(ReadRow(reader));
                }
            }

            if (rows.Count > 0)
            {
                await using var pending = new NpgsqlCommand(PendingSql, connection, transaction)
                {
                    Parameters = { Db.P(run.Classification), Db.P(rows.Select(r => Db.Bytes(r.UrlHash)).ToArray()) },
                };
                await pending.ExecuteNonQueryAsync(cancellationToken);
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
        var distinct = FrontierAdmission.OnePerIdentity(seeds);
        var listed = new HashSet<string>(StringComparer.Ordinal);
        if (distinct.Count == 0)
        {
            return listed;
        }

        var hashes = distinct.Select(u => Db.Bytes(run.KeyOf(u.Url))).ToArray();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var frontier = new NpgsqlCommand(LockListedFrontierSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(hashes) },
        })
        {
            await frontier.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = new NpgsqlCommand(MarkListedSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId),
                Db.P(hashes), Db.P(distinct.Select(u => Db.Utc(u.SitemapLastMod)).ToArray()),
                Db.P(distinct.Select(u => u.StoredFetchUrl).ToArray()),
            },
        };
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                listed.Add(Db.Hex(reader.GetFieldValue<byte[]>(0)));
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return listed;
    }

    public async Task<IReadOnlyList<FrontierRow>> LeftSitemapAsync(CrawlRunKey run, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(LeftSitemapSql, connection) { Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(run.RunId) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<FrontierRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(ReadRow(reader));
        }

        return rows;
    }

    public async Task<FrontierRow?> GetAsync(Guid sourceId, string classification, string urlHash, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(GetSql, connection) { Parameters = { Db.P(classification), Db.P(sourceId), Db.P(Db.Bytes(urlHash)) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        var row = ReadRow(reader);
        return reader.GetBoolean(22)
            ? row with { LastFetchedAt = null, LastStatus = null, RedirectTo = null, ETag = null, LastModified = null, ContentHash = null, LastRunId = null, AnsweredForClosed = true }
            : row;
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

    public async Task<IReadOnlyList<OrphanedClaim>> OrphanedAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OrphanedSql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var claims = new List<OrphanedClaim>();
        while (await reader.ReadAsync(cancellationToken))
        {
            claims.Add(new OrphanedClaim(new ReleasedClaim(reader.GetString(0), reader.GetGuid(2), reader.GetGuid(3), Db.Hex(reader.GetFieldValue<byte[]>(1))),
                reader.GetBoolean(4), reader.GetBoolean(5)));
        }

        return claims;
    }

    public async Task<ReleaserLoad> OpenLoadAsync(CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var loads = new List<RunHostLoad>();
        await using (var command = new NpgsqlCommand(OpenLoadSql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                loads.Add(new RunHostLoad(reader.GetGuid(0), reader.GetString(1), (int)reader.GetInt64(2), (int)reader.GetInt64(3)));
            }
        }

        var released = new Dictionary<string, int>(StringComparer.Ordinal);
        var queued = new Dictionary<string, int>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(ReleasedUrlsSql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                released[reader.GetString(0)] = (int)reader.GetInt64(1);
                queued[reader.GetString(0)] = (int)reader.GetInt64(2);
            }
        }

        return new ReleaserLoad(loads, released, queued);
    }

    public async Task<IReadOnlyList<ReleasedClaim>> ReleaseHostAsync(string host, IReadOnlyList<Guid> eligible, IReadOnlyList<Guid> serve,
        IReadOnlySet<Guid> manual, int max, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(eligible);
        ArgumentNullException.ThrowIfNull(serve);
        ArgumentNullException.ThrowIfNull(manual);
        if (eligible.Count == 0 || max <= 0)
        {
            return [];
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ReleaseHostSql, connection)
        {
            Parameters = { Db.P(host), Db.P(eligible.ToArray()), Db.P(manual.ToArray()), Db.P(serve.Union(eligible).ToArray()), Db.P((long)max) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<ReleasedRow>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ReleasedRow(reader.GetString(0), Db.Hex(reader.GetFieldValue<byte[]>(1)), reader.GetGuid(2), reader.GetGuid(3), reader.GetInt16(4),
                reader.GetFieldValue<DateTimeOffset>(5), reader.GetBoolean(6), reader.GetBoolean(7), reader.GetInt16(8), reader.GetFieldValue<DateTimeOffset>(9)));
        }

        return ReleasedRow.Leads(rows, eligible.ToHashSet(), manual);
    }

    public async Task<IReadOnlyList<OpenClaim>> OpenClaimsAsync(string classification, string urlHash, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OpenClaimsSql, connection) { Parameters = { Db.P(classification), Db.P(Db.Bytes(urlHash)) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var claims = new List<OpenClaim>();
        while (await reader.ReadAsync(cancellationToken))
        {
            claims.Add(new OpenClaim(reader.GetGuid(0), reader.GetGuid(1), reader.GetBoolean(2)));
        }

        return claims;
    }

    public async Task<RequestLeaseResult> AcquireRequestAsync(CrawlRunKey run, string urlHash, TimeSpan lease, bool evenIfAnswered, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        var now = time.GetUtcNow().ToUniversalTime();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(AcquireSql, connection)
        {
            Parameters = { Db.P(run.Classification), Db.P(Db.Bytes(urlHash)), Db.P(run.SourceId), Db.P(run.RunId), Db.P(now + lease), Db.P(now), Db.P(evenIfAnswered) },
        })
        {
            if (await command.ExecuteScalarAsync(cancellationToken) is not null)
            {
                return RequestLeaseResult.Acquired;
            }
        }

        return await GetAsync(run.SourceId, run.Classification, urlHash, cancellationToken) is { AnsweredSinceClaim: true }
            ? RequestLeaseResult.Answered
            : RequestLeaseResult.Busy;
    }

    public async Task<StoredResponse?> ResponseOfAsync(FrontierRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row is not { LastRunId: { } runId, ContentHash: { } contentHash })
        {
            return null;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(ResponseSql, connection)
        {
            Parameters = { Db.P(runId), Db.P(Urls.UrlCanonicalizer.IdentityHash(row.RedirectTo ?? row.Url)), Db.P(Db.Bytes(contentHash)), Db.P(row.Classification), Db.P(row.SourceId) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        return await reader.ReadAsync(cancellationToken)
            ? new StoredResponse(reader.GetString(0), reader.GetInt16(1), Db.String(reader, 2), reader.GetString(3)) { SourceSettings = reader.GetString(4) }
            : null;
    }

    public Task ReleaseRequestAsync(CrawlRunKey run, string urlHash, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        return ExecuteAsync(ReleaseRequestSql, cancellationToken, Db.P(run.Classification), Db.P(Db.Bytes(urlHash)), Db.P(run.RunId));
    }

    public async Task CompleteAsync(CrawlRunKey run, string urlHash, FrontierFacts? facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var frontier = new NpgsqlCommand(LockFrontierSql, connection, transaction)
        {
            Parameters = { Db.P(run.Classification), Db.P(Db.Bytes(urlHash)) },
        })
        {
            await frontier.ExecuteNonQueryAsync(cancellationToken);
        }

        await using var command = facts is null
            ? new NpgsqlCommand(IdleSql, connection, transaction)
            {
                Parameters = { Db.P(run.Classification), Db.P(run.SourceId), Db.P(Db.Bytes(urlHash)), Db.P(run.RunId) },
            }
            : new NpgsqlCommand(CompleteSql, connection, transaction)
            {
                Parameters =
                {
                    Db.P(run.Classification), Db.P(run.SourceId), Db.P(Db.Bytes(urlHash)), Db.P(facts.FetchedAt.ToUniversalTime()), Db.P(facts.LastStatus),
                    Db.P(facts.ETag), Db.P(facts.LastModified), Db.P(facts.ContentHash is { } hash ? Db.Bytes(hash) : null), Db.P(facts.RedirectTo),
                    Db.P(run.RunId),
                },
            };
        await command.ExecuteNonQueryAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task RecordTargetAsync(CrawlRunKey run, FrontierAdmission target, FrontierFacts facts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(facts);
        var hash = Db.Bytes(run.KeyOf(target.Url));
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var frontier = new NpgsqlCommand(TargetFrontierSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(run.Classification), Db.P(hash), Db.P(target.Url), Db.P(target.Host), Db.P(facts.FetchedAt.ToUniversalTime()), Db.P(facts.LastStatus),
                Db.P(facts.ETag), Db.P(facts.LastModified), Db.P(facts.ContentHash is { } content ? Db.Bytes(content) : null), Db.P(run.RunId),
            },
        })
        {
            await frontier.ExecuteNonQueryAsync(cancellationToken);
        }

        await using (var claim = new NpgsqlCommand(TargetClaimSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(run.Classification), Db.P(hash), Db.P(run.SourceId), Db.P(run.RunId), Db.P(target.Depth), Db.P(target.Leaf), Db.P(target.RemovalCheck),
                Db.P(time.GetUtcNow().ToUniversalTime()),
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

    private static FrontierRow ReadRow(NpgsqlDataReader reader) => new()
    {
        Classification = reader.GetString(0),
        SourceId = reader.GetGuid(1),
        UrlHash = Db.Hex(reader.GetFieldValue<byte[]>(2)),
        Url = reader.GetString(3),
        Host = reader.GetString(4),
        State = Db.Enum<FrontierState>(reader.GetString(5)),
        RunId = Db.Nullable<Guid>(reader, 6),
        Depth = reader.GetInt16(7),
        Leaf = reader.GetBoolean(8),
        LastFetchedAt = Db.Nullable<DateTimeOffset>(reader, 9),
        LastStatus = Db.Nullable<short>(reader, 10),
        RedirectTo = Db.String(reader, 11),
        ETag = Db.String(reader, 12),
        LastModified = Db.String(reader, 13),
        ContentHash = reader.IsDBNull(14) ? null : Db.Hex(reader.GetFieldValue<byte[]>(14)),
        SitemapLastMod = Db.Nullable<DateTimeOffset>(reader, 15),
        RemovalCheck = reader.GetBoolean(16),
        FetchUrl = Db.String(reader, 17),
        ClaimedAt = Db.Nullable<DateTimeOffset>(reader, 18),
        LastRunId = Db.Nullable<Guid>(reader, 19),
        Listed = reader.GetBoolean(20),
        SourceContentHash = reader.IsDBNull(21) ? null : Db.Hex(reader.GetFieldValue<byte[]>(21)),
    };

    private async Task ExecuteAsync(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>A claim released with its URL, and the URL's place in the releaser's order.</summary>
    private sealed record ReleasedRow(string Classification, string UrlHash, Guid SourceId, Guid RunId, short Depth, DateTimeOffset ClaimedAt, bool UrlRemoval,
        bool UrlManual, short UrlDepth, DateTimeOffset UrlClaimed)
    {
        /// <summary>
        /// One per URL in the releaser's order, each with the claim it serves first: its request goes out, so a claim of a run that may
        /// fetch now (a run outside its window is only served), a manual run's first, then the lowest depth and the earliest <c>ClaimedAt</c>.
        /// </summary>
        public static IReadOnlyList<ReleasedClaim> Leads(IEnumerable<ReleasedRow> rows, HashSet<Guid> eligible, IReadOnlySet<Guid> manual) =>
            [.. rows.GroupBy(r => (r.Classification, r.UrlHash))
                .Select(g => g.OrderByDescending(r => eligible.Contains(r.RunId)).ThenByDescending(r => manual.Contains(r.RunId))
                    .ThenBy(r => r.Depth).ThenBy(r => r.ClaimedAt).First())
                .OrderByDescending(r => r.UrlRemoval).ThenByDescending(r => r.UrlManual).ThenBy(r => r.UrlDepth).ThenBy(r => r.UrlClaimed)
                .Select(r => new ReleasedClaim(r.Classification, r.SourceId, r.RunId, r.UrlHash))];
    }
}
