using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The skills and tools schema (B-86; data-model §1.2, §2.1, §2.4, §5; tools design §3.3, §4.4, §4.5, §9.1): who reads and
/// writes the tables, the clearance check, the outbox triggers and the published view's skill links.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SkillsAndToolsSchemaTests(RagDatabaseFixture database)
{
    private static readonly string[] ConfigTables =
        ["Skills", "SkillVersions", "SkillVersionFiles", "SkillVersionLinks", "SkillShares", "ToolServers", "Tools", "ToolDefinitions", "ToolApprovals", "ToolDepartmentGrants"];

    private static readonly string[] AuditTables = ["ToolCallEvents", "ToolDefinitionObservations"];

    [Fact]
    public async Task The_api_appends_the_tool_audit_and_reads_but_never_writes_the_skill_and_tool_tables()
    {
        var (serverId, toolId, definitionId) = await AddToolAsync(database.Connection(null));
        var api = database.Connection(Api);

        await Sql.ExecuteAsync(api, ToolCallEventInsert(serverId, toolId, definitionId));
        await Sql.ExecuteAsync(api, $"""
            INSERT INTO audit."ToolDefinitionObservations" ("ToolServerId", "ToolId", "ToolName", "Kind", "ObservedHash", "Definition")
            VALUES ('{serverId}', '{toolId}', 'calculate_fee', 'changed', sha256('x'), '{"{}"}')
            """);
        foreach (var table in AuditTables)
        {
            await Sql.ShouldBeDeniedAsync(api, $"""SELECT count(*) FROM audit."{table}" """);
        }

        foreach (var table in ConfigTables)
        {
            await Sql.ExecuteAsync(api, $"""SELECT count(*) FROM config."{table}" """);
            await Sql.ShouldBeDeniedAsync(api, $"""DELETE FROM config."{table}" """);
        }

        await Sql.ShouldBeDeniedAsync(api, $"""UPDATE config."Tools" SET "IsAllowed" = true WHERE "Id" = '{toolId}'""");
        await Sql.ShouldBeDeniedAsync(api, $"""UPDATE config."ToolServers" SET "State" = 'disabled' WHERE "Id" = '{serverId}'""");
        await Sql.ShouldBeDeniedAsync(api, $"""
            INSERT INTO config."ToolApprovals" ("ToolDefinitionId", "ApproverKind", "Approver", "ApprovedAt") VALUES ('{definitionId}', 'system-owner', 'api', now())
            """);
        await Sql.ShouldBeDeniedAsync(api, """
            INSERT INTO config."Skills" ("Id", "Slug", "Name", "Classification", "UpdatedAt") VALUES (gen_random_uuid(), 'api-skill', 'Api', 'public', now())
            """);
    }

    [Fact]
    public async Task The_admin_reads_and_writes_the_skill_and_tool_tables_and_reads_the_tool_audit()
    {
        var (serverId, toolId, definitionId) = await AddToolAsync(database.Connection(Admin));
        var admin = database.Connection(Admin);
        foreach (var table in ConfigTables)
        {
            await Sql.ExecuteAsync(admin, $"""SELECT count(*) FROM config."{table}" """);
        }

        await Sql.ExecuteAsync(admin, ToolCallEventInsert(serverId, toolId, definitionId));
        (await Sql.ScalarAsync<long>(admin, $"""SELECT count(*) FROM audit."ToolCallEvents" WHERE "ToolId" = '{toolId}'""")).ShouldBe(1);
        await Sql.ExecuteAsync(admin, $"""
            INSERT INTO audit."ToolDefinitionObservations" ("ToolServerId", "Kind", "ObservedHash") VALUES ('{serverId}', 'instructions-changed', sha256('i'))
            """);
        (await Sql.ScalarAsync<long>(admin, $"""SELECT count(*) FROM audit."ToolDefinitionObservations" WHERE "ToolServerId" = '{serverId}'""")).ShouldBe(1);
        foreach (var table in AuditTables)
        {
            await Sql.ShouldBeDeniedAsync(admin, $"""DELETE FROM audit."{table}" """);
        }
    }

    [Fact]
    public async Task The_worker_reads_none_of_the_skill_and_tool_tables()
    {
        var worker = database.Connection(Worker);
        foreach (var table in ConfigTables)
        {
            await Sql.ShouldBeDeniedAsync(worker, $"""SELECT count(*) FROM config."{table}" """);
        }

        foreach (var table in AuditTables)
        {
            await Sql.ShouldBeDeniedAsync(worker, $"""SELECT count(*) FROM audit."{table}" """);
        }

        await Sql.ShouldBeDeniedAsync(worker, ToolCallEventInsert(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()));
        // Its column grant on the published view stays the links of collections, never the skills.
        await Sql.ShouldBeDeniedAsync(worker, """SELECT "Skills" FROM config."PublishedAssistantVersions" """);
    }

    [Fact]
    public async Task The_clearance_check_is_the_domain_rule_for_every_level_and_residency()
    {
        // CK_ToolServers_Clearance and ToolLevels.ResidencyAllowed (tools design §5.3) agree on every pair.
        var admin = database.Connection(Admin);
        foreach (var clearance in new[] { Kalla.Domain.Classification.Public, Kalla.Domain.Classification.Internal, Kalla.Domain.Classification.Sensitive })
        {
            foreach (var residency in Enum.GetValues<Kalla.Domain.Residency>())
            {
                // A random id: the slug is its first 12 hex digits, which version-7 ids made in one millisecond share.
                var insert = ServerInsert(Guid.NewGuid(), clearance, residency.ToString());
                if (Kalla.Domain.Tools.ToolLevels.ResidencyAllowed(clearance, residency))
                {
                    await Sql.ExecuteAsync(admin, insert);
                    continue;
                }

                var error = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(admin, insert));
                (error.SqlState, error.ConstraintName).ShouldBe((PostgresErrorCodes.CheckViolation, "CK_ToolServers_Clearance"), $"{clearance} {residency}");
            }
        }
    }

    [Fact]
    public async Task A_draft_skill_version_leaves_the_config_version_alone_and_publishing_it_moves_it()
    {
        var admin = database.Connection(Admin);
        var skillId = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(admin, $"""
            INSERT INTO config."Skills" ("Id", "Slug", "Name", "Classification", "UpdatedAt") VALUES ('{skillId}', 'bygglov-{skillId:N}', 'Bygglov', 'public', now())
            """);

        var before = await ConfigVersionAsync();
        await Sql.ExecuteAsync(admin, $"""
            INSERT INTO config."SkillVersions" ("Id", "SkillId", "Description", "Instructions", "Metadata", "Manifest", "TestQuestions", "State", "CreatedAt", "UpdatedAt")
            VALUES ('{versionId}', '{skillId}', 'Bygglov', 'Svara om bygglov.', '{"{}"}', '{"{}"}', '{"{}"}', 'draft', now(), now());
            UPDATE config."SkillVersions" SET "Instructions" = 'Svara kort om bygglov.' WHERE "Id" = '{versionId}';
            """);
        (await ConfigVersionAsync()).ShouldBe(before);

        await Sql.ExecuteAsync(admin, $"""
            UPDATE config."SkillVersions" SET "State" = 'published', "Version" = '1.0.0', "VersionMajor" = 1, "VersionMinor" = 0, "VersionPatch" = 0,
                "ContentHash" = sha256('v1'), "PublishedAt" = now(), "PublishedBy" = 'editor' WHERE "Id" = '{versionId}';
            UPDATE config."Skills" SET "ServedVersionId" = '{versionId}' WHERE "Id" = '{skillId}';
            """);
        (await ConfigVersionAsync()).ShouldBeGreaterThan(before);
        (await Sql.ListAsync(admin, $"""
            SELECT "EntityType" FROM config."ConfigOutbox" WHERE "Version" > {before} AND "EntityId" IN ('{skillId}', '{versionId}') ORDER BY "Id"
            """)).ShouldBe(["SkillVersions", "Skills"]);

        // A published version has its label, which is its three numbers.
        var error = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(admin, $"""
            UPDATE config."SkillVersions" SET "Version" = '1.0.1' WHERE "Id" = '{versionId}'
            """));
        error.ConstraintName.ShouldBe("CK_SkillVersions_Label");
    }

    [Fact]
    public async Task The_published_view_carries_the_skill_links_and_refuses_a_twenty_first()
    {
        var admin = database.Connection(Admin);
        var assistantId = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        var skillId = Guid.CreateVersion7();
        var excluded = Guid.CreateVersion7();
        var links = $$"""[{"skillId":"{{skillId}}","excludedToolIds":["{{excluded}}"]}]""";
        await Sql.ExecuteAsync(admin, $"""
            BEGIN;
            INSERT INTO config."Assistants" ("Id", "Slug", "Name", "DepartmentId", "Classification", "HistoryMode", "RetentionDays", "AllowedOrigins", "State", "UpdatedAt")
            VALUES ('{assistantId}', 'skills-{assistantId:N}', 'Skills', '{Guid.NewGuid()}', 'public', 'none', 90, '{"{}"}', 'active', now());
            INSERT INTO config."AssistantVersions" ("Id", "AssistantId", "Number", "State", "GatewayModel", "SystemPrompt", "QuerySteps", "NotFound", "Skills", "CreatedAt", "UpdatedAt", "PublishedBy", "PublishedAt")
            VALUES ('{versionId}', '{assistantId}', 1, 'published', 'gpt-test', 'p', '{"{}"}', '{"{}"}', '{links}', now(), now(), 'test', now());
            UPDATE config."Assistants" SET "PublishedVersionId" = '{versionId}' WHERE "Id" = '{assistantId}';
            COMMIT;
            """);

        (await Sql.ScalarAsync<string>(database.Connection(Api), $"""
            SELECT "Skills" -> 0 ->> 'skillId' FROM config."PublishedAssistantVersions" WHERE "AssistantId" = '{assistantId}'
            """)).ShouldBe(skillId.ToString());

        var tooMany = "[" + string.Join(",", Enumerable.Range(0, 21).Select(_ => $$"""{"skillId":"{{Guid.NewGuid()}}","excludedToolIds":[]}""")) + "]";
        var error = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(admin, $"""
            UPDATE config."AssistantVersions" SET "Skills" = '{tooMany}' WHERE "Id" = '{versionId}'
            """));
        error.ConstraintName.ShouldBe("CK_AssistantVersions_Skills");
    }

    private Task<long> ConfigVersionAsync() =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT "Version" FROM config."ConfigVersion" WHERE "Id" = 1""");

    private static string ServerInsert(Guid id, string clearance, string residency) => $"""
        INSERT INTO config."ToolServers" ("Id", "Name", "Slug", "Url", "Hosting", "AuthMode", "AuthSettings", "Clearance", "ResultClassification",
            "Residency", "OwnerDepartmentId", "SystemOwnerSubjects", "State", "UpdatedAt")
        VALUES ('{id}', 'server-{id:N}', 's{id.ToString("N")[..12]}', 'http://mcp-kommun:8080/mcp', 'hosted', 'client-credentials', '{"{}"}', '{clearance}', 'public',
            '{residency}', '{Guid.NewGuid()}', '{"{}"}', 'pending-approval', now())
        """;

    private static string ToolCallEventInsert(Guid serverId, Guid toolId, Guid definitionId) => $"""
        INSERT INTO audit."ToolCallEvents" ("Timestamp", "AssistantId", "ToolServerId", "ToolId", "DefinitionId", "SubjectId", "ClientId", "RunId",
            "CallIndex", "Classification", "ResultLevel", "DurationMs", "Outcome", "Truncated", "ArgumentsBytes", "ResultBytes", "ArgumentsHmac")
        VALUES (now(), '{Guid.NewGuid()}', '{serverId}', '{toolId}', '{definitionId}', 'user-1', '{Guid.NewGuid()}', '{Guid.NewGuid()}',
            0, 'public', 'public', 12, 'ok', false, 20, 300, sha256('args'))
        """;

    /// <summary>A server with one tool and its definition, pinned.</summary>
    private static async Task<(Guid Server, Guid Tool, Guid Definition)> AddToolAsync(string connection)
    {
        var serverId = Guid.CreateVersion7();
        var toolId = Guid.CreateVersion7();
        var definitionId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(connection, $"""
            BEGIN;
            {ServerInsert(serverId, "public", "OnPrem")};
            INSERT INTO config."Tools" ("Id", "ToolServerId", "Name", "RiskLevel", "IsAllowed", "RunsWithoutConfirmation", "AllDepartments", "State")
            VALUES ('{toolId}', '{serverId}', 'calculate_fee', 'read', false, false, false, 'pending-approval');
            INSERT INTO config."ToolDefinitions" ("Id", "ToolId", "DefinitionHash", "InputSchema", "PreRegistered", "CapturedAt")
            VALUES ('{definitionId}', '{toolId}', sha256('definition'), '{"{}"}', false, now());
            UPDATE config."Tools" SET "PinnedDefinitionId" = '{definitionId}' WHERE "Id" = '{toolId}';
            COMMIT;
            """);
        return (serverId, toolId, definitionId);
    }
}

/// <summary>
/// B-86's done-when: the migration applies on an empty database (every other test) and on one with data of the release
/// before it, and its <c>Down</c> returns to that release.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SkillsAndToolsMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261125065304_AssistantUnusedKeptUntil";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_applies_on_a_seeded_database_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);

        var assistantId = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(Migrator), $"""
            BEGIN;
            INSERT INTO config."Assistants" ("Id", "Slug", "Name", "DepartmentId", "Classification", "HistoryMode", "RetentionDays", "AllowedOrigins", "State", "UpdatedAt")
            VALUES ('{assistantId}', 'seeded', 'Seeded', '{Guid.NewGuid()}', 'public', 'none', 90, '{"{}"}', 'active', now());
            INSERT INTO config."AssistantVersions" ("Id", "AssistantId", "Number", "State", "GatewayModel", "SystemPrompt", "QuerySteps", "NotFound", "CollectionLinks", "CreatedAt", "UpdatedAt", "PublishedBy", "PublishedAt")
            VALUES ('{versionId}', '{assistantId}', 1, 'published', 'gpt-test', 'p', '{"{}"}', '{"{}"}', '[]', now(), now(), 'test', now());
            UPDATE config."Assistants" SET "PublishedVersionId" = '{versionId}' WHERE "Id" = '{assistantId}';
            COMMIT;
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        // The upgrade crosses HandbookKnowledgeBase, which stops the services (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Api);
        (await Sql.ScalarAsync<string>(database.Connection(Api), $"""
            SELECT "Skills"::text FROM config."PublishedAssistantVersions" WHERE "AssistantId" = '{assistantId}'
            """)).ShouldBe("[]");

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), """
            SELECT count(*) FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE (n.nspname, c.relname) IN (('config', 'Skills'), ('config', 'ToolServers'), ('audit', 'ToolCallEvents'))
            """)).ShouldBe(0);
        (await Sql.ScalarAsync<string>(database.Connection(Migrator), $"""
            SELECT "SystemPrompt" FROM config."PublishedAssistantVersions" WHERE "AssistantId" = '{assistantId}'
            """)).ShouldBe("p");
    }
}
