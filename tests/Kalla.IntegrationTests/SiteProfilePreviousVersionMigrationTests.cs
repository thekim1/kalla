using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// <c>SiteProfiles.PreviousVersionId</c> (data-model §2.2): the migration leaves it empty on the profiles it finds, whose earlier
/// versions do not say which was applied before the current one; the worker writes it and the admin reads it; <c>Down</c> drops it
/// and keeps the profile and its versions.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SiteProfilePreviousVersionMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261222030127_ParseObservationsComplete";

    /// <summary>What the migration adds to the content retention step's definition.</summary>
    private static readonly string[] Added =
    [
        "AND NOT EXISTS (SELECT 1 FROM content.\"SiteProfiles\" p",
        "WHERE p.\"Id\" = v.\"SiteProfileId\" AND v.\"Id\" IN (p.\"AppliedVersionId\", p.\"PreviousVersionId\"))",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_retention_step_gains_one_condition_and_keeps_its_owner_search_path_and_grants_both_ways()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        // Every migration, then the roles' grants, as a deployment has them.
        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        var after = await FunctionAsync();
        after.Properties.ShouldContain("kalla_worker=X");
        after.Properties.ShouldContain("definer=true|search_path=pg_catalog, pg_temp");

        await migrator.MigrateAsync(Before, Ct);
        var before = await FunctionAsync();
        before.Properties.ShouldBe(after.Properties);
        after.Lines.Except(before.Lines).ShouldBe(Added);
        after.Lines.Where(l => !Added.Contains(l)).ShouldBe(before.Lines, "nothing else changed");

        // As an upgrade runs it: over the granted function, without the roles' script after it.
        await migrator.MigrateAsync(cancellationToken: Ct);
        var again = await FunctionAsync();
        again.Properties.ShouldBe(after.Properties);
        again.Lines.ShouldBe(after.Lines);

        async Task<(string Properties, List<string> Lines)> FunctionAsync()
        {
            const string Of = "FROM pg_proc WHERE oid = 'content.rag_retention_content_step(integer)'::regprocedure";
            var superuser = database.Connection(null);
            var definition = await Sql.ScalarAsync<string>(superuser, $"SELECT pg_get_functiondef(oid) {Of}");
            return (await Sql.ScalarAsync<string>(superuser, $"""
                SELECT proowner::regrole || '|definer=' || prosecdef::text || '|' || array_to_string(proconfig, ',') || '|' || array_to_string(proacl, ',') {Of}
                """), [.. definition.Split('\n').Select(l => l.Trim())]);
        }
    }

    [Fact]
    public async Task A_profile_from_before_has_no_previous_version_and_the_migration_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var superuser = database.Connection(null);
        var (profile, first, second) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(superuser, $$"""
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt", "AppliedVersionId") VALUES ('{{profile}}', 'public', 'www.umea.se', now(), '{{second}}');
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt")
            VALUES ('{{first}}', '{{profile}}', 1, '{"mainRoot":"main"}', 'learned', 'superseded', 'system:worker', now(), now()),
                   ('{{second}}', '{{profile}}', 2, '{"mainRoot":"main"}', 'manual', 'applied', 'admin', now(), now());
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await Sql.ScalarAsync<bool>(database.Connection(Admin), $"""
            SELECT "PreviousVersionId" IS NULL AND "AppliedVersionId" = '{second}' FROM content."SiteProfiles" WHERE "Id" = '{profile}'
            """)).ShouldBeTrue();
        // The upgrade crosses SourceLevelChange, which stops the worker (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        await Sql.ExecuteAsync(database.Connection(Worker), $"""UPDATE content."SiteProfiles" SET "PreviousVersionId" = '{first}' WHERE "Id" = '{profile}'""");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(superuser, """
            SELECT count(*) FROM information_schema.columns WHERE table_schema = 'content' AND table_name = 'SiteProfiles' AND column_name = 'PreviousVersionId'
            """)).ShouldBe(0);
        (await Sql.ScalarAsync<string>(superuser, $"""
            SELECT string_agg(v."Number" || ':' || (v."Id" = p."AppliedVersionId")::text, ',' ORDER BY v."Number")
            FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" WHERE p."Id" = '{profile}'
            """)).ShouldBe("1:false,2:true");
    }
}
