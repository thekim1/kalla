using Npgsql;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// <c>config."CollectionAudiences"</c> (B-95; data-model §2.1, §5; knowledge design §4.2): which token callers may search a
/// collection over MCP. The admin writes it, the api reads it, the worker never; a row is a client, a department or a group
/// value, unique per collection; every change bumps the config version as security-relevant.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class CollectionAudiencesSchemaTests(RagDatabaseFixture database)
{
    [Fact]
    public async Task The_rows_are_checked_unique_and_bump_the_config_version()
    {
        var collection = await AddCollectionAsync();
        var admin = database.Connection(Admin);
        var client = Guid.NewGuid();

        await Sql.ExecuteAsync(admin, $"""
            INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "SubjectId") VALUES (gen_random_uuid(), '{collection}', 'client', '{client}');
            INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "GroupValue") VALUES (gen_random_uuid(), '{collection}', 'group', 'bygg');
            """);

        // The same client twice, a group without its value, a client with a group value, an unknown kind.
        await ShouldFailAsync(admin, $"""INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "SubjectId") VALUES (gen_random_uuid(), '{collection}', 'client', '{client}')""");
        await ShouldFailAsync(admin, $"""INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "SubjectId") VALUES (gen_random_uuid(), '{collection}', 'group', '{client}')""");
        await ShouldFailAsync(admin, $"""INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "GroupValue") VALUES (gen_random_uuid(), '{collection}', 'client', 'bygg')""");
        await ShouldFailAsync(admin, $"""INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "SubjectId") VALUES (gen_random_uuid(), '{collection}', 'user', '{client}')""");

        (await Sql.ListAsync(admin, $"""
            SELECT "Operation" || ':' || "SecurityRelevant" FROM config."ConfigOutbox" WHERE "EntityType" = 'CollectionAudiences' AND "EntityId" IN
              (SELECT "Id"::text FROM config."CollectionAudiences" WHERE "CollectionId" = '{collection}')
            """)).ShouldBe(["I:true", "I:true"]);

        // Deleting the collection takes its audiences with it.
        await Sql.ExecuteAsync(admin, $"""DELETE FROM config."Collections" WHERE "Id" = '{collection}'""");
        (await Sql.ListAsync(admin, $"""SELECT "Id"::text FROM config."CollectionAudiences" WHERE "CollectionId" = '{collection}'""")).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_api_reads_the_audiences_and_never_writes_them_and_the_worker_never_sees_them()
    {
        var collection = await AddCollectionAsync();
        await Sql.ExecuteAsync(database.Connection(Admin), $"""
            INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "GroupValue") VALUES (gen_random_uuid(), '{collection}', 'group', 'läsare')
            """);
        var api = database.Connection(Api);

        (await Sql.ListAsync(api, $"""SELECT "GroupValue" FROM config."CollectionAudiences" WHERE "CollectionId" = '{collection}'""")).ShouldBe(["läsare"]);
        await Sql.ShouldBeDeniedAsync(api, $"""INSERT INTO config."CollectionAudiences" ("Id", "CollectionId", "Kind", "GroupValue") VALUES (gen_random_uuid(), '{collection}', 'group', 'api')""");
        await Sql.ShouldBeDeniedAsync(api, $"""DELETE FROM config."CollectionAudiences" WHERE "CollectionId" = '{collection}'""");
        await Sql.ShouldBeDeniedAsync(database.Connection(Worker), """SELECT count(*) FROM config."CollectionAudiences" """);
    }

    private static async Task ShouldFailAsync(string connectionString, string sql) =>
        await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(connectionString, sql));

    private async Task<Guid> AddCollectionAsync()
    {
        var profile = Guid.CreateVersion7();
        var collection = Guid.CreateVersion7();
        var department = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(null), $"""
            INSERT INTO config."EmbeddingProfiles" ("Id", "Name", "GatewayModel", "Dimensions", "Distance", "MaxInputTokens", "IsDefault", "State", "MaxResidency", "UpdatedAt")
            VALUES ('{profile}', 'audiences-{profile:N}', 'bge-m3', 3, 'cosine', 10, false, 'active', 'Eu', now());
            INSERT INTO config."Departments" ("Id", "Name", "CostCenterCode", "MemberGroups", "IsActive", "SyncedAt")
            VALUES ('{department}', 'Ägare', 'cc-{department:N}', '{"{}"}', true, now());
            INSERT INTO config."Collections" ("Id", "Slug", "Name", "DepartmentId", "Classification", "EmbeddingProfileId", "RetrievalSettings", "UpdatedAt")
            VALUES ('{collection}', 'audiences-{collection:N}', 'Publik', '{department}', 'public', '{profile}', '{"{}"}', now());
            """);
        return collection;
    }
}
