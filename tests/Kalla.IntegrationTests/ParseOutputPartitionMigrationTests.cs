using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The migration that names the closed source of a parse output (data-model §2.2) on a database with outputs: no row is written and the table is
/// not rewritten, so its lock is held for a moment however many there are, and what is there is no source's alone.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ParseOutputPartitionMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261225010530_ClosedSourcePartition";

    private const string RowsSql = """
        SELECT (SELECT string_agg(encode("CacheKey", 'hex') || xmin::text || ctid::text, ',' ORDER BY "CacheKey") FROM content."NodeOutputs")
            || (SELECT relfilenode::text FROM pg_class WHERE oid = 'content."NodeOutputs"'::regclass)
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_is_stored_stays_as_it_is_and_belongs_to_no_source()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        await db.GetService<IMigrator>().MigrateAsync(Before, Ct);
        var superuser = database.Connection(null);
        await Sql.ExecuteAsync(superuser, """
            INSERT INTO content."NodeOutputs" ("CacheKey", "Classification", "NodeType", "NodeVersion", "ParamsHash", "InputHash", "OutputHash", "BlobPath", "IsParseOutput", "CreatedAt", "LastUsedAt")
            SELECT sha256(g::text::bytea), 'internal', 'parse', 1, '\x00', '\x01', '\x02', 'parse/internal/' || g, true, now(), now() FROM generate_series(1, 5000) g;
            """);
        var before = await Sql.ScalarAsync<string>(superuser, RowsSql);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);

        (await Sql.ScalarAsync<string>(superuser, RowsSql)).ShouldBe(before, "no row is written and the table is not rewritten");
        (await Sql.ScalarAsync<long>(superuser, """SELECT count(*) FROM content."NodeOutputs" WHERE "Partition" IS NULL""")).ShouldBe(5000);
    }
}
