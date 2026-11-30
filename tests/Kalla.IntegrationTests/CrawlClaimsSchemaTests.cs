using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The shared crawl frontier's claims (B-100; connectors design §6.1, §6.2; data-model §1.2, §2.2): the key, the
/// defaults, the checks, the run index and who reads and writes the table. <c>CrawlFrontier</c> keeps its per-source key
/// until A-50.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class CrawlClaimsSchemaTests(RagDatabaseFixture database)
{
    [Fact]
    public async Task The_table_has_its_key_and_the_run_index()
    {
        var superuser = database.Connection(null);
        (await Sql.ListAsync(superuser, """
            SELECT a.attname::text FROM pg_index i JOIN pg_attribute a ON a.attrelid = i.indrelid AND a.attnum = ANY (i.indkey)
            WHERE i.indrelid = 'content."CrawlClaims"'::regclass AND i.indisprimary ORDER BY array_position(i.indkey, a.attnum)
            """)).ShouldBe(["Classification", "UrlHash", "SourceId"]);
        (await Sql.ScalarAsync<string>(superuser, """
            SELECT indexdef FROM pg_indexes WHERE schemaname = 'content' AND indexname = 'IX_CrawlClaims_RunId'
            """)).ShouldEndWith("(\"RunId\")");
        (await Sql.ListAsync(superuser, """
            SELECT column_name || ' ' || data_type || ' ' || is_nullable FROM information_schema.columns
            WHERE table_schema = 'content' AND table_name = 'CrawlClaims' ORDER BY ordinal_position
            """)).ShouldBe(
        [
            "Classification character varying NO", "UrlHash bytea NO", "SourceId uuid NO", "RunId uuid NO", "Depth smallint NO",
            "Leaf boolean NO", "Listed boolean NO", "RemovalCheck boolean NO", "ClaimedAt timestamp with time zone NO",
        ]);
    }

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
/// B-100's done-when: the migration applies on an empty database (every other test) and on one with data of the release
/// before it, and its <c>Down</c> returns to that release.
/// </summary>
public sealed class CrawlClaimsMigrationTests
{
    private const string Before = "20261130001558_SkillsAndTools";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_applies_on_a_seeded_database_and_rolls_back()
    {
        await using var database = new RagDatabase();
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
        // The frontier is untouched (A-50 re-keys it) and the worker writes claims.
        (await Sql.ScalarAsync<bool>(database.Connection(Worker), $"""
            SELECT "RemovalCheck" FROM content."CrawlFrontier" WHERE "SourceId" = '{sourceId}'
            """)).ShouldBeTrue();
        await Sql.ExecuteAsync(database.Connection(Worker), $"""
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf")
            VALUES ('public', sha256('https://www.umea.se/'), '{sourceId}', '{Guid.CreateVersion7()}', 0, false)
            """);

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), """SELECT to_regclass('content."CrawlClaims"')::text""")).ShouldBeNull();
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), $"""
            SELECT count(*) FROM content."CrawlFrontier" WHERE "SourceId" = '{sourceId}'
            """)).ShouldBe(1);
    }
}
