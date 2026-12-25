using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The migration that gives a closed source its own part of the raw content (data-model §2.2, §9) on a database with documents, claims and a
/// frontier: no row is written and no table rewritten, so its lock is held for a moment however much there is, and every document
/// there was stays in the shared part.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ClosedSourcePartitionMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261224232617_SourceApprovals";

    private const string RowsSql = """
        SELECT (SELECT string_agg("Id"::text || xmin::text || ctid::text, ',' ORDER BY "Id") FROM content."Documents")
            || (SELECT string_agg(encode("UrlHash", 'hex') || xmin::text || ctid::text, ',' ORDER BY "UrlHash") FROM content."CrawlFrontier")
            || (SELECT string_agg(encode("UrlHash", 'hex') || xmin::text || ctid::text, ',' ORDER BY "UrlHash") FROM content."CrawlClaims")
            || (SELECT string_agg(relfilenode::text, ',' ORDER BY relname) FROM pg_class WHERE relnamespace = 'content'::regnamespace AND relname IN ('Documents', 'CrawlFrontier', 'CrawlClaims'))
            || (SELECT string_agg(pg_get_indexdef(indexrelid), ',' ORDER BY indexrelid) FROM pg_index WHERE indrelid IN ('content."CrawlFrontier"'::regclass, 'content."CrawlClaims"'::regclass))
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_is_stored_stays_as_and_where_it_is()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var superuser = database.Connection(null);
        await Sql.ExecuteAsync(superuser, """
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            SELECT gen_random_uuid(), gen_random_uuid(), 'internal', 'url', 'https://site.example/' || g, sha256(convert_to('https://site.example/' || g, 'UTF8')), sha256(g::text::bytea), 1, now(), now()
              FROM generate_series(1, 5000) g;
            INSERT INTO content."CrawlFrontier" ("Classification", "UrlHash", "Url", "Host", "State") SELECT 'internal', "IdentityHash", "CanonicalIdentity", 'site.example', 'idle' FROM content."Documents";
            INSERT INTO content."CrawlClaims" ("Classification", "UrlHash", "SourceId", "RunId", "Depth", "Leaf") SELECT 'internal', "IdentityHash", "SourceId", gen_random_uuid(), 0, false FROM content."Documents";
            """);
        var before = await Sql.ScalarAsync<string>(superuser, RowsSql);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);

        (await Sql.ScalarAsync<string>(superuser, RowsSql)).ShouldBe(before, "no row is written, no table rewritten and no key of the frontier changed");
        (await Sql.ScalarAsync<long>(superuser, """SELECT count(*) FROM content."Documents" WHERE NOT "Partitioned" """)).ShouldBe(5000);

        await migrator.MigrateAsync(Before, Ct);
        await Should.ThrowAsync<PostgresException>(() => Sql.ScalarAsync<long>(superuser, """SELECT count(*) FROM content."Documents" WHERE "Partitioned" """));
    }
}
