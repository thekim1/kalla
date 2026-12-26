using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The site-profile learning columns (A-45, A-46; connectors design §5.6; data-model §2.2): <c>SiteProfiles.LastLearnedAt</c>
/// and <c>NextLearnAfter</c>, <c>SiteProfileVersions.LearnedFromRunId</c> and <c>Sample jsonb</c>, the origin <c>learned</c>
/// and the states <c>proposed</c> and <c>rejected</c>, and the open-proposal index.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SiteProfileLearningSchemaTests(RagDatabaseFixture database)
{
    [Fact]
    public async Task The_worker_writes_a_learned_applied_version_and_a_proposed_one_with_their_samples()
    {
        var worker = database.Connection(Worker);
        var profileId = Guid.CreateVersion7();
        var host = $"learn-{Guid.NewGuid():N}.example.org";
        await Sql.ExecuteAsync(worker, $"""
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt", "LastLearnedAt", "NextLearnAfter")
            VALUES ('{profileId}', 'public', '{host}', now(), now(), now() + interval '7 days')
            """);
        await Sql.ExecuteAsync(worker, Version(profileId, 1, "learned", "applied"));
        await Sql.ExecuteAsync(worker, Version(profileId, 2, "learned", "proposed"));
        await Sql.ExecuteAsync(worker, Version(profileId, 3, "learned", "rejected"));

        (await Sql.ScalarAsync<string>(worker, $"""
            SELECT string_agg("Origin" || ':' || "State" || ':' || ("Sample" ->> 'count') || ':' || ("LearnedFromRunId" IS NOT NULL)::text, ',' ORDER BY "Number")
            FROM content."SiteProfileVersions" WHERE "SiteProfileId" = '{profileId}'
            """)).ShouldBe("learned:applied:30:true,learned:proposed:30:true,learned:rejected:30:true");
        (await Sql.ScalarAsync<bool>(worker, $"""
            SELECT "NextLearnAfter" > "LastLearnedAt" FROM content."SiteProfiles" WHERE "Id" = '{profileId}'
            """)).ShouldBeTrue();

        // The admin reads the proposal through the open-proposal index's predicate.
        (await Sql.ScalarAsync<long>(database.Connection(Admin), $"""
            SELECT count(*) FROM content."SiteProfileVersions" WHERE "State" = 'proposed' AND "SiteProfileId" = '{profileId}'
            """)).ShouldBe(1);
        await Sql.ExecuteAsync(worker, $"""DELETE FROM content."SiteProfiles" WHERE "Id" = '{profileId}'""");
    }

    [Fact]
    public async Task An_unknown_origin_or_state_is_refused()
    {
        var worker = database.Connection(Worker);
        var profileId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(worker, $"""
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "UpdatedAt") VALUES ('{profileId}', 'public', 'refused-{Guid.NewGuid():N}.example.org', now())
            """);

        var origin = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker, Version(profileId, 1, "guessed", "applied")));
        origin.ConstraintName.ShouldBe("CK_SiteProfileVersions_Origin");
        var state = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker, Version(profileId, 1, "learned", "pending")));
        state.ConstraintName.ShouldBe("CK_SiteProfileVersions_State");
        await Sql.ExecuteAsync(worker, $"""DELETE FROM content."SiteProfiles" WHERE "Id" = '{profileId}'""");
    }

    [Fact]
    public async Task The_open_proposal_index_covers_proposed_versions_only()
    {
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), """
            SELECT indexdef FROM pg_indexes WHERE schemaname = 'content' AND indexname = 'IX_SiteProfileVersions_State'
            """)).ShouldEndWith("WHERE ((\"State\")::text = 'proposed'::text)");
    }

    private static string Version(Guid profileId, int number, string origin, string state) => $"""
        INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "LearnedFromRunId", "Sample")
        VALUES ('{Guid.CreateVersion7()}', '{profileId}', {number}, '{"{"}"mainRoot":"main"{"}"}', '{origin}', '{state}', 'system:worker', now(), '{Guid.CreateVersion7()}',
                '{"{"}"count":30{"}"}')
        """;
}

/// <summary>The migration applies on a database with profiles of the release before it, and its <c>Down</c> returns to that release.</summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SiteProfileLearningMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261202114651_HandbookSearchDays";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_applies_on_a_seeded_database_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);

        var profileId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(Migrator), $"""
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "PresetId", "UpdatedAt") VALUES ('{profileId}', 'public', 'www.umea.se', 'sitevision', now());
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt")
            VALUES ('{Guid.CreateVersion7()}', '{profileId}', 1, '{"{"}"mainRoot":"main"{"}"}', 'manual', 'applied', 'system:worker', now());
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        // The upgrade crosses SourceLevelChange, which stops the worker (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        // The manual version is kept, without a sample; the host has not been learned.
        (await Sql.ScalarAsync<string>(database.Connection(Worker), $"""
            SELECT v."Origin" || ':' || v."State" || ':' || (v."Sample" IS NULL)::text || ':' || (p."LastLearnedAt" IS NULL)::text
            FROM content."SiteProfileVersions" v JOIN content."SiteProfiles" p ON p."Id" = v."SiteProfileId" WHERE p."Id" = '{profileId}'
            """)).ShouldBe("manual:applied:true:true");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), """
            SELECT count(*) FROM information_schema.columns WHERE table_schema = 'content' AND column_name IN ('LastLearnedAt', 'NextLearnAfter', 'LearnedFromRunId', 'Sample')
              AND table_name IN ('SiteProfiles', 'SiteProfileVersions')
            """)).ShouldBe(0);
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), $"""
            SELECT count(*) FROM content."SiteProfileVersions" WHERE "SiteProfileId" = '{profileId}'
            """)).ShouldBe(1);
    }
}
