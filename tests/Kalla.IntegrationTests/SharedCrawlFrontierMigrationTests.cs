using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// A-50's done-when (connectors design §6.1; data-model §2.2): the re-key migration applies on an empty database (every other
/// test) and on a seeded one, where the per-source frontier rows go (development data is re-crawled, no backward
/// compatibility before production) and the frontier is keyed (<c>Classification</c>, <c>UrlHash</c>) so two sources share
/// a row; its <c>Down</c> returns to the per-source key.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SharedCrawlFrontierMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261204231720_ParseObservationsByTime";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_re_key_applies_on_a_seeded_database_shares_one_row_between_sources_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);

        // P1: one frontier per source, so two sources hold two rows for one URL; one source's claim from B-100.
        var (one, two) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(Migrator), $"""
            INSERT INTO content."CrawlFrontier" ("Classification", "SourceId", "UrlHash", "Url", "Host", "State", "Depth", "Leaf", "RemovalCheck", "FetchUrl")
            VALUES ('public', '{one}', sha256('https://www.umea.se/'), 'https://www.umea.se/', 'www.umea.se', 'idle', 0, false, true, NULL),
                   ('public', '{two}', sha256('https://www.umea.se/'), 'https://www.umea.se/', 'www.umea.se', 'pending', 1, false, false, NULL);
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf")
            VALUES ('public', sha256('https://www.umea.se/'), '{one}', '{Guid.CreateVersion7()}', 0, false);
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        var superuser = database.Connection(null);
        (await Sql.ScalarAsync<long>(superuser, """SELECT count(*) FROM content."CrawlFrontier" """)).ShouldBe(0);
        (await Sql.ScalarAsync<long>(superuser, """SELECT count(*) FROM content."CrawlClaims" """)).ShouldBe(0);
        (await Sql.ScalarAsync<string>(superuser, """
            SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = 'content."CrawlFrontier"'::regclass AND contype = 'p'
            """)).ShouldBe("""PRIMARY KEY ("Classification", "UrlHash")""");

        // The upgrade crosses SourceLevelChange, which stops the worker (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        // One row per (level, URL) with each source's claim on it; a claim starts pending.
        var worker = database.Connection(Worker);
        await Sql.ExecuteAsync(worker, $"""
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State")
            VALUES ('public', sha256('https://www.umea.se/'), 'https://www.umea.se/', 'www.umea.se', 'pending');
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf", "RemovalCheck")
            VALUES ('public', sha256('https://www.umea.se/'), '{one}', '{Guid.CreateVersion7()}', 0, false, true),
                   ('public', sha256('https://www.umea.se/'), '{two}', '{Guid.CreateVersion7()}', 1, false, false);
            """);
        (await Sql.ScalarAsync<string>(worker, """
            SELECT string_agg("State" || ':' || "RemovalCheck"::text, ',' ORDER BY "Depth") FROM content."CrawlClaims" WHERE "UrlHash" = sha256('https://www.umea.se/')
            """)).ShouldBe("pending:true,pending:false");
        var duplicate = await Should.ThrowAsync<Npgsql.PostgresException>(() => Sql.ExecuteAsync(worker, """
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State")
            VALUES ('public', sha256('https://www.umea.se/'), 'https://www.umea.se/', 'www.umea.se', 'idle')
            """));
        duplicate.ConstraintName.ShouldBe("PK_CrawlFrontier");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), """
            SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = 'content."CrawlFrontier"'::regclass AND contype = 'p'
            """)).ShouldBe("""PRIMARY KEY ("Classification", "SourceId", "UrlHash")""");
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), """SELECT count(*) FROM content."CrawlFrontier" """)).ShouldBe(0);
    }
}
