using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// B-105 (data-model §2.1 <c>AssistantVersions.Tools</c>; tools design §5.1 layer 2): the published view carries a version's
/// direct tool links to the api and never to the worker, a 21st is refused by the column's check, and the migration applies
/// on an empty database (every other test) and on one with data of the release before it, and rolls back.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class AssistantDirectToolsSchemaTests(RagDatabaseFixture container)
{
    private const string Before = "20261201131142_CollectionAudiences";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_published_view_carries_the_direct_tools_and_refuses_a_twenty_first()
    {
        var admin = container.Connection(Admin);
        var (assistantId, versionId) = await PublishedAsync(admin);
        var toolId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(admin, $$"""UPDATE config."AssistantVersions" SET "Tools" = '[{"toolId":"{{toolId}}"}]' WHERE "Id" = '{{versionId}}'""");

        (await Sql.ScalarAsync<string>(container.Connection(Api), $"""
            SELECT "Tools" -> 0 ->> 'toolId' FROM config."PublishedAssistantVersions" WHERE "AssistantId" = '{assistantId}'
            """)).ShouldBe(toolId.ToString());
        await Sql.ShouldBeDeniedAsync(container.Connection(Worker), """SELECT "Tools" FROM config."PublishedAssistantVersions" """);

        var tooMany = "[" + string.Join(",", Enumerable.Range(0, 21).Select(_ => $$"""{"toolId":"{{Guid.NewGuid()}}"}""")) + "]";
        var error = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(admin, $"""
            UPDATE config."AssistantVersions" SET "Tools" = '{tooMany}' WHERE "Id" = '{versionId}'
            """));
        error.ConstraintName.ShouldBe("CK_AssistantVersions_Tools");
    }

    [Fact]
    public async Task The_migration_applies_on_a_seeded_database_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var (assistantId, _) = await PublishedAsync(database.Connection(Migrator));

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        // The upgrade crosses HandbookKnowledgeBase, which stops the services (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Api);
        (await Sql.ScalarAsync<string>(database.Connection(Api), $"""
            SELECT "Tools"::text FROM config."PublishedAssistantVersions" WHERE "AssistantId" = '{assistantId}'
            """)).ShouldBe("[]");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), """
            SELECT count(*) FROM information_schema.columns WHERE table_schema = 'config' AND table_name = 'AssistantVersions' AND column_name = 'Tools'
            """)).ShouldBe(0);
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), $"""
            SELECT "Skills"::text FROM config."PublishedAssistantVersions" WHERE "AssistantId" = '{assistantId}'
            """)).ShouldBe("[]");
    }

    /// <summary>An assistant with version 1 published and no links.</summary>
    private static async Task<(Guid Assistant, Guid Version)> PublishedAsync(string connection)
    {
        var assistantId = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(connection, $"""
            BEGIN;
            INSERT INTO config."Assistants" ("Id", "Slug", "Name", "DepartmentId", "Classification", "HistoryMode", "RetentionDays", "AllowedOrigins", "State", "UpdatedAt")
            VALUES ('{assistantId}', 'tools-{assistantId:N}', 'Tools', '{Guid.NewGuid()}', 'public', 'none', 90, '{"{}"}', 'active', now());
            INSERT INTO config."AssistantVersions" ("Id", "AssistantId", "Number", "State", "GatewayModel", "SystemPrompt", "QuerySteps", "NotFound", "CreatedAt", "UpdatedAt", "PublishedBy", "PublishedAt")
            VALUES ('{versionId}', '{assistantId}', 1, 'published', 'gpt-test', 'p', '{"{}"}', '{"{}"}', now(), now(), 'test', now());
            UPDATE config."Assistants" SET "PublishedVersionId" = '{versionId}' WHERE "Id" = '{assistantId}';
            COMMIT;
            """);
        return (assistantId, versionId);
    }
}
