using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The migration that puts the level in the keys of the chunk sets and the stage outputs runs while the services answer: whatever takes long
/// comes before the first statement that locks a table's readers out, and what it leaves is the model's schema, both ways.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SourceLevelChangeMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261223172848_ClosedSources";
    private const string Change = "20261223232616_SourceLevelChange";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_index_is_built_before_a_drop_locks_the_readers_out()
    {
        await using var db = TestPostgres.Context(new RagDatabase(container).Connection(Migrator));
        var script = db.GetService<IMigrator>().GenerateScript(Before, Change);

        var built = new[] { "CREATE INDEX", "CREATE UNIQUE INDEX" }.Max(s => script.LastIndexOf(s, StringComparison.Ordinal));
        built.ShouldBeGreaterThan(0);
        foreach (var locking in new[] { "DROP INDEX", "DROP CONSTRAINT", "ADD CONSTRAINT" })
        {
            script.IndexOf(locking, StringComparison.Ordinal).ShouldBeGreaterThan(built, locking);
        }
    }

    [Fact]
    public async Task The_worker_of_the_release_before_it_is_held_out_and_the_api_and_the_admin_run_on()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        await db.GetService<IMigrator>().MigrateAsync(Before, Ct);

        (await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct)).ShouldBe([new ServiceFence(Worker, Change)]);
        foreach (var role in new[] { Api, Admin })
        {
            await Sql.ExecuteAsync(database.Connection(role), """SELECT count(*) FROM config."Settings" """);
        }

        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        // Why: the worker of 0.15.1 stores a stage output naming the key this migration replaces, and Postgres refuses the statement.
        var refused = await Should.ThrowAsync<PostgresException>(() => StoreOutputAsync("""("CacheKey")"""));
        refused.SqlState.ShouldBe(PostgresErrorCodes.InvalidColumnReference);
        await StoreOutputAsync("""("CacheKey", "Classification")""");

        Task StoreOutputAsync(string key) => Sql.ExecuteAsync(database.Connection(Worker), $"""
            INSERT INTO content."NodeOutputs" ("CacheKey", "Classification", "NodeType", "NodeVersion", "ParamsHash", "InputHash", "OutputHash",
                                              "BlobPath", "IsParseOutput", "CreatedAt", "LastUsedAt")
            VALUES (sha256('key'), 'internal', 'chunk', '1', sha256('params'), sha256('input'), sha256('output'), 'nodes/output', false, now(), now())
            ON CONFLICT {key} DO NOTHING
            """);
    }

    [Fact]
    public async Task The_indexes_are_the_models_after_it_and_after_a_rollback_and_a_second_upgrade()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var before = await IndexesAsync();
        await migrator.MigrateAsync(Change, Ct);
        var after = await IndexesAsync();

        after.Except(before).ShouldBe(
        [
            """ChunkSets: CREATE UNIQUE INDEX "IX_ChunkSets_Key" ON content."ChunkSets" USING btree ("DocumentId", "PipelineVersionId", "SiteProfileVersionId", "EmbeddingProfileId", "ContentHash", "ParseRuleKey", "Classification") NULLS NOT DISTINCT""",
            """Documents: CREATE INDEX "IX_Documents_ContentHash_Classification" ON content."Documents" USING btree ("ContentHash", "Classification")""",
            """Documents: CREATE INDEX "IX_Documents_SourceId_Live" ON content."Documents" USING btree ("SourceId", "Classification") WHERE ("DeletedAt" IS NULL)""",
            """NodeOutputs: CREATE INDEX "IX_NodeOutputs_InputHash" ON content."NodeOutputs" USING btree ("InputHash")""",
            """NodeOutputs: CREATE INDEX "IX_NodeOutputs_OutputHash" ON content."NodeOutputs" USING btree ("OutputHash")""",
            """NodeOutputs: CREATE UNIQUE INDEX "PK_NodeOutputs" ON content."NodeOutputs" USING btree ("CacheKey", "Classification")""",
        ]);
        (await Sql.ScalarAsync<string>(database.Connection(null), """
            SELECT pg_get_constraintdef(oid) FROM pg_constraint WHERE conrelid = 'content."NodeOutputs"'::regclass AND contype = 'p'
            """)).ShouldBe("""PRIMARY KEY ("CacheKey", "Classification")""");

        await migrator.MigrateAsync(Before, Ct);
        (await IndexesAsync()).ShouldBe(before);
        await migrator.MigrateAsync(Change, Ct);
        (await IndexesAsync()).ShouldBe(after);

        Task<string[]> IndexesAsync() => Sql.ScalarAsync<string[]>(database.Connection(null), """
            SELECT array_agg(tablename || ': ' || indexdef ORDER BY tablename, indexname) FROM pg_indexes WHERE schemaname = 'content'
            """);
    }
}
