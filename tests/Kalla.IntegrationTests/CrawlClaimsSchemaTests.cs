using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The shared crawl frontier's claims (B-100; connectors design §6.1, §6.2; data-model §1.2, §2.2): the defaults, the
/// §6.2 upsert, the checks and who reads and writes the table (the key, columns and run index are the EF model's). A-50 re-keys
/// <c>CrawlFrontier</c> to (<c>Classification</c>, <c>UrlHash</c>).
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class CrawlClaimsSchemaTests(RagDatabaseFixture database)
{
    [Fact]
    public async Task A_claim_defaults_to_listed_false_and_no_removal_check_and_the_upsert_admits_a_url_once_per_run()
    {
        var worker = database.Connection(Worker);
        var url = $"https://www.umea.se/{Guid.NewGuid():N}";
        var sourceId = Guid.CreateVersion7();
        var firstRun = Guid.CreateVersion7();

        (await UpsertAsync(worker, url, sourceId, firstRun)).ShouldBe(1);
        (await Sql.ScalarAsync<string>(worker, $"""
            SELECT "Listed"::text || ' ' || "RemovalCheck"::text || ' ' || ("ClaimedAt" IS NOT NULL)::text
            FROM content."CrawlClaims" WHERE "SourceId" = '{sourceId}'
            """)).ShouldBe("false false true");

        // The §6.2 upsert returns only claims new to this run: the same run gets nothing back, the next run the URL.
        (await UpsertAsync(worker, url, sourceId, firstRun)).ShouldBe(0);
        (await UpsertAsync(worker, url, sourceId, Guid.CreateVersion7())).ShouldBe(1);

        // Another source claims the same URL on its own row.
        (await UpsertAsync(worker, url, Guid.CreateVersion7(), firstRun)).ShouldBe(1);
        (await Sql.ScalarAsync<long>(worker, $"""SELECT count(*) FROM content."CrawlClaims" WHERE "UrlHash" = sha256('{url}')""")).ShouldBe(2);

        await Sql.ExecuteAsync(worker, $"""
            UPDATE content."CrawlClaims" SET "Listed" = false, "RemovalCheck" = true, "Depth" = 0 WHERE "SourceId" = '{sourceId}';
            DELETE FROM content."CrawlClaims" WHERE "SourceId" = '{sourceId}';
            """);
    }

    [Fact]
    public async Task A_duplicate_claim_a_negative_depth_and_an_unknown_level_are_refused()
    {
        var worker = database.Connection(Worker);
        var sourceId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(worker, Insert(sourceId, "public", 0));

        var duplicate = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker, Insert(sourceId, "public", 1)));
        duplicate.SqlState.ShouldBe(PostgresErrorCodes.UniqueViolation);
        duplicate.ConstraintName.ShouldBe("PK_CrawlClaims");

        // The same URL and source at another level is another claim.
        await Sql.ExecuteAsync(worker, Insert(sourceId, "internal", 0));

        var depth = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker, Insert(Guid.CreateVersion7(), "public", -1)));
        depth.ConstraintName.ShouldBe("CK_CrawlClaims_Depth");
        var level = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker, Insert(Guid.CreateVersion7(), "secret", 0)));
        level.ConstraintName.ShouldBe("CK_CrawlClaims_Classification");
    }

    [Fact]
    public async Task The_admin_reads_the_claims_and_the_api_has_no_access()
    {
        await Sql.ExecuteAsync(database.Connection(Admin), """SELECT count(*) FROM content."CrawlClaims" """);
        await Sql.ShouldBeDeniedAsync(database.Connection(Admin), Insert(Guid.CreateVersion7(), "public", 0));
        await Sql.ShouldBeDeniedAsync(database.Connection(Admin), """DELETE FROM content."CrawlClaims" """);
        await Sql.ShouldBeDeniedAsync(database.Connection(Api), """SELECT count(*) FROM content."CrawlClaims" """);
    }

    /// <summary>The claims upsert of connectors §6.2, step 1, for one URL; the count of claims new to the run.</summary>
    private static async Task<int> UpsertAsync(string connection, string url, Guid sourceId, Guid runId)
    {
        var admitted = await Sql.ListAsync(connection, $"""
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "ClaimedAt")
            VALUES ('public', sha256('{url}'), '{sourceId}', '{runId}', 1, false, now())
            ON CONFLICT ("Classification", "UrlHash", "SourceId") DO UPDATE
               SET "RunId" = EXCLUDED."RunId", "Depth" = EXCLUDED."Depth", "ClaimedAt" = now()
             WHERE content."CrawlClaims"."RunId" IS DISTINCT FROM EXCLUDED."RunId"
            RETURNING encode("UrlHash", 'hex')
            """);
        return admitted.Count;
    }

    private static string Insert(Guid sourceId, string level, int depth) => $"""
        INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf")
        VALUES ('{level}', sha256('claim'), '{sourceId}', '{Guid.CreateVersion7()}', {depth}, true)
        """;
}

/// <summary>
/// B-100's and A-50's done-when: the migrations apply on an empty database (every other test) and on one with data of the
/// release before them, and their <c>Down</c> returns to that release. A-50's re-key turns every per-source frontier row into
/// its source's claim and keeps one row per (level, URL), the most recently fetched one's facts.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class CrawlClaimsMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261130001558_SkillsAndTools";
    private const string BeforeShared = "20261203000541_SiteProfileLearning";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_applies_on_a_seeded_database_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);

        var sourceId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(Migrator), $"""
            INSERT INTO content."CrawlFrontier" ("Classification", "SourceId", "UrlHash", "Url", "Host", "State", "Depth", "Leaf", "RemovalCheck")
            VALUES ('public', '{sourceId}', sha256('https://www.umea.se/'), 'https://www.umea.se/', 'www.umea.se', 'pending', 0, false, true)
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        // The upgrade crosses HandbookKnowledgeBase, which stops the services (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        // The row became its source's claim (A-50 re-keys the frontier), and the worker writes claims.
        (await Sql.ScalarAsync<string>(database.Connection(Worker), $"""
            SELECT "RemovalCheck"::text || ' ' || "State" FROM content."CrawlClaims" WHERE "SourceId" = '{sourceId}'
            """)).ShouldBe("true pending");
        await Sql.ExecuteAsync(database.Connection(Worker), $"""
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf")
            VALUES ('public', sha256('https://www.umea.se/'), '{Guid.CreateVersion7()}', '{Guid.CreateVersion7()}', 0, false)
            """);

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), """SELECT to_regclass('content."CrawlClaims"')::text""")).ShouldBeNull();
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), $"""
            SELECT "RemovalCheck"::text || ' ' || "State" FROM content."CrawlFrontier" WHERE "SourceId" = '{sourceId}'
            """)).ShouldBe("true pending");
    }

    [Fact]
    public async Task The_re_key_keeps_one_row_per_url_with_the_latest_facts_and_a_claim_per_source_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(BeforeShared, Ct);

        var (first, second, run) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(Migrator), $"""
            INSERT INTO content."CrawlFrontier" ("Classification", "SourceId", "UrlHash", "Url", "Host", "State", "RunId", "Depth", "Leaf", "RemovalCheck",
                                                "LastFetchedAt", "LastStatus", "ETag", "SitemapLastMod", "FetchUrl")
            VALUES ('public', '{first}', sha256('https://www.umea.se/a'), 'https://www.umea.se/a', 'www.umea.se', 'idle', '{run}', 0, false, false,
                    '2026-11-01T00:00:00Z', 200, '"old"', '2026-10-01T00:00:00Z', 'https://www.umea.se/x/a'),
                   ('public', '{second}', sha256('https://www.umea.se/a'), 'https://www.umea.se/a', 'www.umea.se', 'released', '{run}', 2, true, false,
                    '2026-11-20T00:00:00Z', 200, '"new"', NULL, NULL),
                   ('internal', '{first}', sha256('https://www.umea.se/a'), 'https://www.umea.se/a', 'www.umea.se', 'pending', NULL, 1, false, false,
                    NULL, NULL, NULL, NULL, NULL);
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        (await Sql.ListAsync(database.Connection(Migrator), """
            SELECT "Classification" || ' ' || "State" || ' ' || coalesce("ETag", '-') FROM content."CrawlFrontier" ORDER BY "Classification"
            """)).ShouldBe(["internal idle -", "public idle \"new\""], "one row per (level, URL), the latest response's facts, idle");
        (await Sql.ListAsync(database.Connection(Migrator), $"""
            SELECT "Classification" || ' ' || ("SourceId" = '{first}')::text || ' ' || "State" || ' ' || "Depth" || ' ' || "Listed"::text || ' ' || coalesce("FetchUrl", '-')
            FROM content."CrawlClaims" ORDER BY 1
            """)).ShouldBe(["internal true pending 1 false -", "public false released 2 false -", "public true idle 0 true https://www.umea.se/x/a"]);

        await migrator.MigrateAsync(BeforeShared, Ct);
        (await Sql.ListAsync(database.Connection(Migrator), $"""
            SELECT "Classification" || ' ' || ("SourceId" = '{first}')::text || ' ' || "State" || ' ' || "Depth" || ' ' || coalesce("ETag", '-') || ' ' || coalesce("FetchUrl", '-')
            FROM content."CrawlFrontier" ORDER BY 1
            """)).ShouldBe(["internal true pending 1 - -", "public false released 2 \"new\" -", "public true idle 0 \"new\" https://www.umea.se/x/a"]);
    }
}
