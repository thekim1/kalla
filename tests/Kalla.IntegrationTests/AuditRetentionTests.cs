using Npgsql;
using Kalla.Domain.Entities;
using Kalla.TestKit;

namespace Kalla.IntegrationTests;

/// <summary>
/// Data-model §8 (#1601): <c>audit.rag_retention_audit_step</c>, run as <c>kalla_admin</c>, removes entries of
/// <c>audit."AuditLog"</c>, <c>"ToolCallEvents"</c> and <c>"ToolDefinitionObservations"</c> older than
/// <c>Settings.AuditRetentionDays</c> and keeps newer ones; while the setting is null it removes nothing; and it keeps
/// 90 days whatever the settings row says.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class AuditRetentionTests(RagDatabaseFixture container)
{
    private const string Step = "SELECT audit.rag_retention_audit_step(1000)";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_audit_step_removes_entries_older_than_the_setting_none_while_it_is_null_and_never_younger_than_90_days()
    {
        await using var database = new RagDatabase(container); // its own: the step looks at every entry
        await database.InitializeAsync();
        await using (var db = TestPostgres.Context(database.Connection(RagDatabase.Migrator)))
        {
            db.Settings.Add(new PlatformSettings { UpdatedAt = DateTimeOffset.UtcNow, AuditRetentionDays = null });
            await db.SaveChangesAsync(Ct);
        }

        var owner = database.Connection(RagDatabase.Migrator);
        var admin = database.Connection(RagDatabase.Admin);
        await InsertAsync(owner, 1000);
        await InsertAsync(owner, 100);

        // Null keeps every entry for ever.
        (await Sql.ScalarAsync<long>(admin, Step)).ShouldBe(0);
        (await AgesAsync(owner)).ShouldBe([100, 100, 100, 1000, 1000, 1000]);

        // 730 days: the entries of 1,000 days go from each table, those of 100 stay.
        await Sql.ExecuteAsync(owner, """UPDATE config."Settings" SET "AuditRetentionDays" = 730""");
        (await Sql.ScalarAsync<long>(admin, Step)).ShouldBe(3);
        (await Sql.ScalarAsync<long>(admin, Step)).ShouldBe(0);
        (await AgesAsync(owner)).ShouldBe([100, 100, 100]);

        // The minimum holds inside the function: with the check constraint gone and 30 days stored, an entry of 60 days stays
        // and those of 100 days go.
        await InsertAsync(owner, 60);
        await Sql.ExecuteAsync(owner, """
            ALTER TABLE config."Settings" DROP CONSTRAINT "CK_Settings_AuditRetention";
            UPDATE config."Settings" SET "AuditRetentionDays" = 30;
            """);
        (await Sql.ScalarAsync<long>(admin, Step)).ShouldBe(3);
        (await AgesAsync(owner)).ShouldBe([60, 60, 60]);

        // Batches are bounded, as the other steps'.
        var refused = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(admin, "SELECT audit.rag_retention_audit_step(0)"));
        refused.SqlState.ShouldBe(PostgresErrorCodes.RaiseException);
    }

    /// <summary>One entry <paramref name="days"/> old in each of the three tables.</summary>
    private static Task InsertAsync(string owner, int days) => Sql.ExecuteAsync(owner, $"""
        INSERT INTO audit."AuditLog" ("Timestamp", "Actor", "Action", "EntityType", "Service")
        VALUES (now() - interval '{days} days', 'system:test', 'retention-test', 'Test', 'kalla-admin');
        INSERT INTO audit."ToolCallEvents" ("Timestamp", "AssistantId", "ToolServerId", "ToolId", "DefinitionId", "SubjectId", "ClientId", "RunId",
            "CallIndex", "Classification", "DurationMs", "Outcome", "Truncated", "ArgumentsBytes")
        VALUES (now() - interval '{days} days', gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), 'retention-test',
            gen_random_uuid(), gen_random_uuid(), 0, 'internal', 5, 'ok', false, 10);
        INSERT INTO audit."ToolDefinitionObservations" ("ToolServerId", "ToolName", "Kind", "ObservedAt")
        VALUES (gen_random_uuid(), 'retention-test', 'added', now() - interval '{days} days');
        """);

    /// <summary>The age in whole days of the test's entries left in the three tables, sorted.</summary>
    private static async Task<List<int>> AgesAsync(string owner) =>
        [.. (await Sql.ListAsync(owner, """
            SELECT extract(day FROM now() - t)::int::text FROM (
                SELECT "Timestamp" AS t FROM audit."AuditLog" WHERE "Action" = 'retention-test'
                UNION ALL SELECT "Timestamp" FROM audit."ToolCallEvents" WHERE "SubjectId" = 'retention-test'
                UNION ALL SELECT "ObservedAt" FROM audit."ToolDefinitionObservations" WHERE "ToolName" = 'retention-test') x
            """)).Select(int.Parse).Order()];
}
