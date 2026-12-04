using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Kalla.Infrastructure.Persistence;
using Kalla.MigrationService;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The migration <c>AssistantTemplateClassification</c>: a template's preselected information class, and the seeded
/// templates of 0.13.0 renamed to English with their class, but only a row the seeder wrote and no one changed, and only
/// where the English name is free. It rolls back.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class AssistantTemplateClassificationSchemaTests(RagDatabaseFixture container)
{
    private const string Before = "20261203130827_SkillGate";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seeded_templates_are_renamed_unless_changed_or_taken_and_the_migration_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var connection = database.Connection(Migrator);
        // As 0.13.0's seeder left them; the platform team has edited Intern policy and added its own Case handling support.
        await Sql.ExecuteAsync(connection, """
            INSERT INTO config."AssistantTemplates" ("Id", "Name", "Description", "SystemPrompt", "NotFound", "QuerySteps", "IsActive", "UpdatedAt", "UpdatedBy")
            VALUES (gen_random_uuid(), 'Allmän rådgivning', 'Invånare.', 'p', '{}', '{}', true, now(), 'system:seed'),
                   (gen_random_uuid(), 'Intern policy', 'Egen.', 'p', '{}', '{}', true, now(), 'kim'),
                   (gen_random_uuid(), 'Handläggningsstöd', 'Handläggare.', 'p', '{}', '{}', true, now(), 'system:seed'),
                   (gen_random_uuid(), 'Case handling support', 'Own.', 'p', '{}', '{}', true, now(), 'kim');
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        var rows = await db.AssistantTemplates.AsNoTracking().OrderBy(t => t.Name).Select(t => new { t.Name, t.Description, t.Classification }).ToListAsync(Ct);
        rows.Select(r => (r.Name, r.Classification)).ShouldBe([
            ("Case handling support", null), (AssistantTemplateSeeder.GeneralAdvice, "public"), ("Handläggningsstöd", null), ("Intern policy", null)]);
        rows.Single(r => r.Name == AssistantTemplateSeeder.GeneralAdvice).Description.ShouldBe(AssistantTemplateSeeder.GeneralAdviceDescription);
        rows.Single(r => r.Name == "Case handling support").Description.ShouldBe("Own.");

        // Only the three classes.
        var refused = await Should.ThrowAsync<Npgsql.PostgresException>(() => Sql.ExecuteAsync(connection,
            """UPDATE config."AssistantTemplates" SET "Classification" = 'secret' WHERE "Name" = 'Intern policy'"""));
        refused.ConstraintName.ShouldBe("CK_AssistantTemplates_Classification");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(connection, """
            SELECT count(*) FROM information_schema.columns
            WHERE table_schema = 'config' AND table_name = 'AssistantTemplates' AND column_name = 'Classification'
            """)).ShouldBe(0);
    }
}
