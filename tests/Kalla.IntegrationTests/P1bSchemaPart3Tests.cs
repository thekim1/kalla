using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// P1b schema part 3 (P1b item 1): the parse-rule key in the chunk-set key and its outbox trigger (#134), the worker's
/// read of the model mirror (#129, #130), and the generated <c>DemoteRules</c> the api reads without <c>Settings</c>. The
/// columns themselves are the EF model's (<see cref="SchemaTests"/>); #114 is in <see cref="ServingSchemaTests"/>.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class P1bSchemaPart3Tests(RagDatabaseFixture database)
{
    [Fact]
    public async Task The_parse_rule_key_is_part_of_the_chunk_set_key_and_parse_profiles_feed_the_outbox()
    {
        var superuser = database.Connection(null);
        var index = await Sql.ScalarAsync<string>(superuser, "SELECT indexdef FROM pg_indexes WHERE indexname = 'IX_ChunkSets_Key'");
        index.ShouldContain("\"ContentHash\", \"ParseRuleKey\", \"Classification\")");
        index.ShouldContain("NULLS NOT DISTINCT");
        (await Sql.ScalarAsync<string>(superuser, """SELECT pg_get_triggerdef(oid) FROM pg_trigger WHERE tgname = 'TR_ParseProfiles_ConfigChanged'"""))
            .ShouldBe("""CREATE TRIGGER "TR_ParseProfiles_ConfigChanged" AFTER INSERT OR DELETE OR UPDATE ON content."ParseProfiles" FOR EACH ROW EXECUTE FUNCTION config.rag_config_changed('false')""");
    }

    [Fact]
    public async Task Demote_rules_are_generated_from_the_settings_and_the_api_reads_them_but_not_the_settings()
    {
        var superuser = database.Connection(null);
        (await Sql.ScalarAsync<string>(superuser, """
            SELECT is_generated || ':' || generation_expression FROM information_schema.columns
            WHERE table_schema = 'config' AND table_name = 'Sources' AND column_name = 'DemoteRules'
            """)).ShouldBe("""ALWAYS:("Settings" -> 'demote'::text)""");
        var api = database.Connection(Api);
        await Sql.ExecuteAsync(api, """SELECT "DemoteRules" FROM config."Sources" LIMIT 1""");
        await Sql.ShouldBeDeniedAsync(api, """SELECT "Settings" FROM config."Sources" LIMIT 1""");
    }

    [Fact]
    public async Task The_worker_reads_the_gateway_model_mirror_and_of_assistants_only_id_and_state()
    {
        var worker = database.Connection(Worker);
        await Sql.ExecuteAsync(worker, """SELECT count(*) FROM config."GatewayModels" """);
        // The index-health check skips archived assistants (knowledge design §6.4; Decisions "M-2 open design calls").
        await Sql.ExecuteAsync(worker, """SELECT "Id", "State" FROM config."Assistants" """);
        await Sql.ShouldBeDeniedAsync(worker, """SELECT * FROM config."Assistants" """);
        await Sql.ShouldBeDeniedAsync(worker, """SELECT "Name" FROM config."Assistants" """);
        await Sql.ShouldBeDeniedAsync(worker, """INSERT INTO config."GatewayModels" DEFAULT VALUES""");
    }
}
