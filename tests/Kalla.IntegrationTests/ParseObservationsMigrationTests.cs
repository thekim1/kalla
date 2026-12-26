using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// <c>ParseObservations</c> with whole values, the parse rule and the parser's build (data-model §2.2): the migration keeps the
/// rows it finds, its columns and indexes serve the document page and the comparison of a path's parses in a table with many
/// rows, and its <c>Down</c> cuts the values to the narrower columns again.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ParseObservationsMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261221185544_AuditRetentionStep";
    private const string Docx = "application/vnd.openxmlformats-officedocument.wordprocessingml.document";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_columns_hold_whole_values_the_indexes_serve_their_queries_and_it_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var superuser = database.Connection(null);
        var document = Guid.CreateVersion7();
        await Sql.ExecuteAsync(superuser, $"""
            INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score", "ObservedAt")
            VALUES ('{Guid.CreateVersion7()}', 'public', '{document}', 'www.umea.se', '/*', left('{Docx}', 30), 'parse=auto[docling-docx]', 0.5, now() - interval '1 day')
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await Sql.ListAsync(superuser, """
            SELECT column_name || ' ' || data_type || '(' || character_maximum_length || ') ' || is_nullable FROM information_schema.columns
            WHERE table_schema = 'content' AND table_name = 'ParseObservations' AND column_name IN ('DocumentType', 'Strategy', 'ParseRule', 'ParserBuild')
            """)).ShouldBe(["DocumentType character varying(255) YES", "Strategy character varying(255) YES", "ParseRule character varying(200) YES",
                "ParserBuild character varying(100) YES"], ignoreOrder: true);
        (await Sql.ListAsync(superuser, """
            SELECT substring(indexdef FROM '\((.*)\)') FROM pg_indexes WHERE schemaname = 'content' AND tablename = 'ParseObservations' AND indexname NOT LIKE 'PK%'
            """)).ShouldBe(["\"ObservedAt\"", "\"Classification\", \"Domain\", \"ObservedAt\"", "\"Classification\", \"Domain\", \"PathPattern\", \"DocumentType\"",
                "\"DocumentId\", \"ObservedAt\""], ignoreOrder: true);

        // The upgrade crosses SourceLevelChange, which stops the worker (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        // The worker writes whole values beside the row from before, which stays as it was.
        await Sql.ExecuteAsync(database.Connection(Worker), $"""
            INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "ParseRule", "ParserBuild", "Score", "ObservedAt")
            VALUES ('{Guid.CreateVersion7()}', 'public', '{document}', 'www.umea.se', '/*', '{Docx}', repeat('s', 255), repeat('r', 200), repeat('b', 100), 0.5, now())
            """);
        (await Sql.ListAsync(superuser, $"""SELECT "DocumentType" FROM content."ParseObservations" WHERE "DocumentId" = '{document}' ORDER BY "ObservedAt" """))
            .ShouldBe([Docx[..30], Docx]);

        await Sql.ExecuteAsync(superuser, """
            INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score", "ObservedAt")
            SELECT gen_random_uuid(), 'public', md5((i % 5000)::text)::uuid, 'h' || i % 20 || '.example.se', '/kommun/' || i % 300 || '/*', 'text/html', 'html', 0.8,
                   now() - make_interval(mins => i)
            FROM generate_series(1, 30000) i
            """);
        await Sql.ExecuteAsync(superuser, """ANALYZE content."ParseObservations" """);
        var page = await PlanAsync(superuser, $"""
            SELECT "ObservedAt", "Strategy", "Metrics" FROM content."ParseObservations" WHERE "DocumentId" = '{document}' ORDER BY "ObservedAt" DESC, "Id" DESC LIMIT 5
            """);
        page.ShouldContain("IX_ParseObservations_DocumentId_ObservedAt");
        page.ShouldNotContain("Seq Scan");
        var path = await PlanAsync(superuser, """
            SELECT avg("Score") FROM content."ParseObservations"
            WHERE "Classification" = 'public' AND "Domain" = 'h1.example.se' AND "PathPattern" = '/kommun/1/*' AND "DocumentType" = 'text/html'
            """);
        path.ShouldContain("IX_ParseObservations_Path");
        path.ShouldNotContain("Seq Scan");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ListAsync(superuser, $"""SELECT "DocumentType" || ' ' || length("Strategy") FROM content."ParseObservations" WHERE "DocumentId" = '{document}' ORDER BY "ObservedAt" """))
            .ShouldBe([Docx[..30] + " 24", Docx[..30] + " 30"]);
        (await Sql.ListAsync(superuser, """
            SELECT indexname::text FROM pg_indexes WHERE schemaname = 'content' AND tablename = 'ParseObservations'
            """)).ShouldContain("IX_ParseObservations_Domain_PathPattern_DocumentType");
    }

    private static async Task<string> PlanAsync(string connection, string sql)
    {
        var plan = string.Join('\n', await Sql.ListAsync(connection, "EXPLAIN " + sql));
        TestContext.Current.TestOutputHelper?.WriteLine(plan);
        return plan;
    }
}
