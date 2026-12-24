using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Access;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// Closed sources in the database (Decisions "Sources that need a sign-in"): what holds whoever writes the row. The mark stays, neither
/// level is lowered and neither is <c>public</c>, with two writers at once too; the collection is closed until the last document of its
/// last closed source is purged; and the api's snapshot, read with the api's grants, takes an audience saved before the mark away.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ClosedSourceSchemaTests(RagDatabaseFixture database)
{
    private const string Before = "20261222124847_SiteProfilePreviousVersion";
    private const string Answers =
        "\"Closed\" = true, \"Readers\" = 'everyone', \"ClosedAt\" = now(), \"ClosedBy\" = 'admin', \"OwnerAgreedBy\" = 'Site owner', \"OwnerAgreedOn\" = current_date";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string AdminRole => database.Connection(Admin);

    private sealed record Seed(Guid Collection, Guid Source, Guid Pipeline);

    private async Task<Seed> SeedAsync(string level = Classification.Internal, string type = SourceTypes.Crawl)
    {
        await using var db = TestPostgres.Context(AdminRole);
        var now = DateTimeOffset.UtcNow;
        var code = Guid.NewGuid().ToString("N")[..10];
        var department = new Department { Id = Guid.CreateVersion7(), Name = "Closed " + code, CostCenterCode = code, SyncedAt = now };
        var profile = new EmbeddingProfile
        {
            Name = "closed-" + code, GatewayModel = "bge-m3", Dimensions = 3, MaxInputTokens = 8192, MaxResidency = Residency.Eu, UpdatedAt = now, UpdatedBy = "test",
        };
        var pipeline = new Pipeline { Name = "closed-" + code, TemplateId = "website", UpdatedAt = now };
        var collection = new Collection
        {
            Slug = "closed-" + code, Name = "Closed " + code, DepartmentId = department.Id, Classification = level, EmbeddingProfileId = profile.Id,
            PublishedAt = now, UpdatedAt = now,
        };
        var source = new Source { CollectionId = collection.Id, Type = type, Name = "Staff site", Classification = level, PipelineId = pipeline.Id, UpdatedAt = now };
        db.AddRange(department, profile, pipeline, collection, source);
        await db.SaveChangesAsync(Ct);
        return new Seed(collection.Id, source.Id, pipeline.Id);
    }

    private Task CloseAsync(Guid source) => Sql.ExecuteAsync(AdminRole, $"""UPDATE config."Sources" SET {Answers} WHERE "Id" = '{source}'""");

    private async Task RefusedAsync(string sql, string constraint)
    {
        var refused = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(AdminRole, sql), sql);
        (refused.SqlState, refused.ConstraintName).ShouldBe((PostgresErrorCodes.CheckViolation, constraint), sql);
    }

    [Fact]
    public async Task The_mark_its_collection_and_both_levels_hold_whoever_writes_the_rows()
    {
        var seed = await SeedAsync(Classification.Sensitive);
        var open = await SeedAsync(Classification.Public);
        await CloseAsync(seed.Source);
        string Source(string set) => $"""UPDATE config."Sources" SET {set} WHERE "Id" = '{seed.Source}'""";
        string Collection(string set) => $"""UPDATE config."Collections" SET {set} WHERE "Id" = '{seed.Collection}'""";

        await RefusedAsync(Source("""
            "Closed" = false, "Readers" = NULL, "ClosedAt" = NULL, "ClosedBy" = NULL, "OwnerAgreedBy" = NULL, "OwnerAgreedOn" = NULL
            """), "closed_source_stays");
        await RefusedAsync(Source($""" "CollectionId" = '{open.Collection}' """), "closed_source_stays");
        await RefusedAsync(Source(""" "Classification" = 'internal' """), "closed_level");
        await RefusedAsync(Source(""" "Classification" = 'public' """), "closed_level");
        await RefusedAsync(Collection(""" "Classification" = 'internal' """), "closed_level");
        await RefusedAsync(Collection(""" "Classification" = 'public' """), "closed_level");
        // The rest of the rows is written as before.
        await Sql.ExecuteAsync(AdminRole, Source(""" "State" = 'paused', "Settings" = '{"startUrls":["https://staff.example/"]}' """));
        await Sql.ExecuteAsync(AdminRole, Collection(""" "Name" = 'Renamed' """));
        (await Sql.ScalarAsync<bool>(AdminRole, $"""SELECT "Closed" FROM config."Sources" WHERE "Id" = '{seed.Source}'""")).ShouldBeTrue();
    }

    [Fact]
    public async Task A_public_an_upload_or_an_unanswered_source_is_not_marked_nor_one_in_a_public_collection()
    {
        var open = await SeedAsync(Classification.Public);
        var upload = await SeedAsync(type: SourceTypes.Upload);
        var website = await SeedAsync();
        string Close(Guid id, string set) => $"""UPDATE config."Sources" SET {set} WHERE "Id" = '{id}'""";

        await RefusedAsync(Close(open.Source, Answers), "closed_level"); // the collection's level, before the row's own
        await RefusedAsync(Close(open.Source, Answers + ", \"Classification\" = 'internal'"), "closed_level");
        await RefusedAsync(Close(website.Source, Answers + ", \"Classification\" = 'public'"), "CK_Sources_Closed");
        await RefusedAsync(Close(upload.Source, Answers), "CK_Sources_Closed");
        await RefusedAsync(Close(website.Source, "\"Closed\" = true"), "CK_Sources_Closed");
        await RefusedAsync(Close(website.Source, Answers.Replace("'everyone'", "'some'", StringComparison.Ordinal)), "CK_Sources_Readers");
        await RefusedAsync($"""
            INSERT INTO config."Sources" ("Id", "CollectionId", "Type", "Name", "Classification", "Settings", "PipelineId", "State", "UpdatedAt",
                "Closed", "Readers", "ClosedAt", "ClosedBy", "OwnerAgreedBy", "OwnerAgreedOn")
            VALUES (gen_random_uuid(), '{open.Collection}', 'crawl', 'Copy', 'internal', '{"{}"}', '{open.Pipeline}', 'active', now(), true, 'everyone', now(), 'a', 'b', current_date)
            """, "closed_level");
    }

    [Fact]
    public async Task A_source_with_a_document_at_a_lower_level_is_not_marked_whatever_its_level_is_now()
    {
        var seed = await SeedAsync(Classification.Public);
        await AddDocumentAsync(seed.Source, Classification.Public);
        await Sql.ExecuteAsync(AdminRole, $"""
            UPDATE config."Collections" SET "Classification" = 'internal' WHERE "Id" = '{seed.Collection}';
            UPDATE config."Sources" SET "Classification" = 'internal' WHERE "Id" = '{seed.Source}';
            """);
        await RefusedAsync($"""UPDATE config."Sources" SET {Answers} WHERE "Id" = '{seed.Source}'""", "closed_fetched_lower");

        // Nor while a run at the lower level is going; an ended one is no obstacle, since nothing it left can be written there.
        await Sql.ExecuteAsync(database.Connection(null), $"""
            UPDATE content."Documents" SET "Classification" = 'internal' WHERE "SourceId" = '{seed.Source}';
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "State", "StartedAt")
            VALUES (gen_random_uuid(), '{seed.Source}', 'public', 'sync', 'manual', 'running', now());
            """);
        await RefusedAsync($"""UPDATE config."Sources" SET {Answers} WHERE "Id" = '{seed.Source}'""", "closed_fetched_lower");
        await Sql.ExecuteAsync(database.Connection(null), $"""UPDATE content."Runs" SET "State" = 'cancelled' WHERE "SourceId" = '{seed.Source}'""");
        await CloseAsync(seed.Source);

        // One fetched at the level it has is marked, and stays marked when its level is raised later.
        var other = await SeedAsync();
        await AddDocumentAsync(other.Source, Classification.Internal);
        await CloseAsync(other.Source);
        await Sql.ExecuteAsync(AdminRole, $"""
            UPDATE config."Collections" SET "Classification" = 'sensitive' WHERE "Id" = '{other.Collection}';
            UPDATE config."Sources" SET "Classification" = 'sensitive' WHERE "Id" = '{other.Source}';
            """);
    }

    [Fact]
    public async Task The_admins_role_deletes_a_closed_sources_row_only_after_its_last_document_and_run()
    {
        var seed = await SeedAsync();
        await CloseAsync(seed.Source);
        var document = await AddDocumentAsync(seed.Source, Classification.Internal);
        var superuser = database.Connection(null);
        var delete = $"""DELETE FROM config."Sources" WHERE "Id" = '{seed.Source}'""";

        await RefusedAsync(delete, "closed_source_stays");
        await Sql.ExecuteAsync(superuser, $"""UPDATE content."Documents" SET "DeletedAt" = now(), "PurgeAfter" = now() + interval '14 days' WHERE "Id" = '{document}'""");
        await RefusedAsync(delete, "closed_source_stays");
        var run = Guid.NewGuid();
        await Sql.ExecuteAsync(superuser, $"""
            DELETE FROM content."Documents" WHERE "Id" = '{document}';
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "State", "StartedAt")
            VALUES ('{run}', '{seed.Source}', 'internal', 'sync', 'manual', 'running', now());
            """);
        await RefusedAsync(delete, "closed_source_stays");
        await Sql.ExecuteAsync(superuser, $"""UPDATE content."Runs" SET "State" = 'succeeded', "FinishedAt" = now() WHERE "Id" = '{run}'""");
        await Sql.ExecuteAsync(AdminRole, delete);

        // An open source's row is deleted as before.
        var open = await SeedAsync();
        await AddDocumentAsync(open.Source, Classification.Internal);
        await Sql.ExecuteAsync(AdminRole, $"""DELETE FROM config."Sources" WHERE "Id" = '{open.Source}'""");
    }

    private async Task<Guid> AddDocumentAsync(Guid source, string level)
    {
        var (id, identity) = (Guid.CreateVersion7(), Convert.ToHexStringLower(Guid.NewGuid().ToByteArray()));
        await Sql.ExecuteAsync(database.Connection(null), $"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash",
                "ContentHashVersion", "ConsecutiveFailures", "FirstSeenAt", "LastSeenAt")
            VALUES ('{id}', '{source}', '{level}', 'url', 'https://staff.example/{identity}', '\x{identity}', 1, 0, now(), now());
            """);
        return id;
    }

    /// <summary>
    /// The admin's writes take one lock, so this can't happen there; the guard is for a writer that doesn't. Each order is made to happen:
    /// the first writer's change is made and not committed when the second one starts, which then waits for it.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_mark_and_a_lowered_level_at_the_same_time_never_both_succeed(bool markFirst)
    {
        var seed = await SeedAsync();
        var mark = $"""UPDATE config."Sources" SET {Answers} WHERE "Id" = '{seed.Source}'""";
        var lower = $"""UPDATE config."Collections" SET "Classification" = 'public' WHERE "Id" = '{seed.Collection}'""";
        await using var first = new NpgsqlConnection(AdminRole);
        await using var second = new NpgsqlConnection(AdminRole);
        await first.OpenAsync(Ct);
        await second.OpenAsync(Ct);
        await using var transaction = await first.BeginTransactionAsync(Ct);
        await ExecuteAsync(first, markFirst ? mark : lower);

        var waiting = ExecuteAsync(second, markFirst ? lower : mark);
        await WaitsAsync(second.ProcessID);
        await transaction.CommitAsync(Ct);

        var refused = await Should.ThrowAsync<PostgresException>(() => waiting);
        refused.ConstraintName.ShouldBe("closed_level");
        (await Sql.ScalarAsync<long>(AdminRole, $"""
            SELECT count(*) FROM config."Sources" s JOIN config."Collections" c ON c."Id" = s."CollectionId"
            WHERE s."Closed" AND (s."Classification" = 'public' OR c."Classification" = 'public')
            """)).ShouldBe(0);
    }

    private static async Task ExecuteAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    private async Task WaitsAsync(int process)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        limit.CancelAfter(TimeSpan.FromSeconds(30));
        while (!await Sql.ScalarAsync<bool>(database.Connection(null), $"SELECT cardinality(pg_blocking_pids({process})) > 0"))
        {
            await Task.Delay(50, limit.Token);
        }
    }

    [Fact]
    public async Task A_collection_is_closed_until_the_last_document_of_its_last_closed_source_is_purged_and_no_run_of_it_goes_on()
    {
        var seed = await SeedAsync();
        await CloseAsync(seed.Source);
        var superuser = database.Connection(null);
        var document = Guid.CreateVersion7();
        var identity = Convert.ToHexStringLower(Guid.NewGuid().ToByteArray());
        await Sql.ExecuteAsync(superuser, $"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash",
                "ContentHashVersion", "ConsecutiveFailures", "FirstSeenAt", "LastSeenAt")
            VALUES ('{document}', '{seed.Source}', 'internal', 'url', 'https://staff.example/{identity}', '\x{identity}', 1, 0, now(), now());
            INSERT INTO content."Runs" ("Id", "SourceId", "Classification", "Kind", "Trigger", "State", "StartedAt")
            VALUES (gen_random_uuid(), '{seed.Source}', 'internal', 'sync', 'manual', 'running', now());
            """);
        var lower = $"""UPDATE config."Collections" SET "Classification" = 'public' WHERE "Id" = '{seed.Collection}'""";
        Task StepAsync() => Sql.ExecuteAsync(AdminRole, "SELECT config.rag_retention_config_step(1000)");
        async Task ClosedAsync(string when)
        {
            await StepAsync();
            await RefusedAsync(lower, "closed_level");
            await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
            (await Store(dataSource).LoadAsync(1, Ct)).Collections[seed.Collection].Closed.ShouldBeTrue(when);
        }

        await ClosedAsync("the source is there");
        await Sql.ExecuteAsync(AdminRole, $"""UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = '{seed.Source}'""");
        await ClosedAsync("deleted, the worker has not taken the document out of the index yet");
        await Sql.ExecuteAsync(superuser, $"""UPDATE content."Documents" SET "DeletedAt" = now(), "PurgeAfter" = now() + interval '14 days' WHERE "Id" = '{document}'""");
        await ClosedAsync("out of the index, in the 14 days before the purge");
        await Sql.ExecuteAsync(superuser, $"""DELETE FROM content."Documents" WHERE "Id" = '{document}'""");
        await ClosedAsync("purged, but a run that could store another document still goes on");

        await Sql.ExecuteAsync(superuser, $"""UPDATE content."Runs" SET "State" = 'cancelled', "FinishedAt" = now() WHERE "SourceId" = '{seed.Source}'""");
        await StepAsync();
        (await Sql.ScalarAsync<long>(AdminRole, $"""SELECT count(*) FROM config."Sources" WHERE "Id" = '{seed.Source}'""")).ShouldBe(0);
        await using (var after = NpgsqlDataSource.Create(database.Connection(Api)))
        {
            (await Store(after).LoadAsync(2, Ct)).Collections[seed.Collection].Closed.ShouldBeFalse();
        }

        await Sql.ExecuteAsync(AdminRole, lower);
    }

    private static PolicySnapshotStore Store(NpgsqlDataSource dataSource) => new(dataSource,
        new ConfigVersionState(Options.Create(new ConfigOptions()), TimeProvider.System, new HostingEnvironment { EnvironmentName = "Development" }, NullLoggerFactory.Instance),
        NullLogger<PolicySnapshotStore>.Instance);

    [Fact]
    public async Task An_api_that_holds_a_snapshot_from_before_the_mark_takes_the_audiences_away_with_the_outbox_change_of_the_source_alone()
    {
        var seed = await SeedAsync();
        Guid client;
        await using (var db = TestPostgres.Context(AdminRole))
        {
            var mcp = new Client
            {
                Name = "MCP " + Guid.NewGuid().ToString("N")[..6], Kind = ClientKinds.McpClient, OAuthClientId = "mcp-" + Guid.NewGuid().ToString("N"),
                ClassificationCeiling = Classification.Internal, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Clients.Add(mcp);
            db.CollectionAudiences.Add(new CollectionAudience { CollectionId = seed.Collection, Kind = CollectionAudienceKinds.Client, SubjectId = mcp.Id });
            await db.SaveChangesAsync(Ct);
            client = mcp.Id;
        }

        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api)); // the api's own grants
        var store = Store(dataSource);
        var version = await VersionAsync();
        await store.ApplyAsync(new ConfigChange(-1, version, FullReload: true, new HashSet<string>(), true), Ct);
        AccessDecision Decide() => new AccessPolicy(AccessPolicy.DefaultKnowledgeClientKinds).Decide(
            new RagPrincipal(SubjectKind.EntraUser, "u", null, null, store.Current.Clients[client], CredentialKind.AccessToken, null, new HashSet<string> { "Mcp.Use" },
                MembershipFacts.None, store.Current.Version), ResourceRef.Collection(seed.Collection), RagAction.McpCall, store.Current, true);
        Decide().Allowed.ShouldBeTrue();

        await CloseAsync(seed.Source);
        await ApplyOutboxAsync("Sources", seed.Source);
        (Decide().Allowed, Decide().Reason).ShouldBe((false, DenyReasons.ClosedCollection));

        await Sql.ExecuteAsync(AdminRole, $"""UPDATE config."Collections" SET "McpAllowedAt" = now(), "McpAllowedBy" = 'platform' WHERE "Id" = '{seed.Collection}'""");
        await ApplyOutboxAsync("Collections", seed.Collection);
        Decide().Allowed.ShouldBeTrue();

        Task<long> VersionAsync() => Sql.ScalarAsync<long>(AdminRole, """SELECT "Version" FROM config."ConfigVersion" """);

        async Task ApplyOutboxAsync(string type, Guid id)
        {
            var next = await VersionAsync();
            (await Sql.ScalarAsync<bool>(AdminRole, $"""
                SELECT bool_and("SecurityRelevant") FROM config."ConfigOutbox" WHERE "Version" > {version} AND "EntityType" = '{type}' AND "EntityId" = '{id}'
                """)).ShouldBeTrue();
            await store.ApplyAsync(new ConfigChange(version, next, false, new HashSet<string> { type }, true), Ct);
            version = next;
        }
    }

    [Fact]
    public async Task The_migration_leaves_the_sources_that_exist_open_and_rolls_back()
    {
        await using var own = new RagDatabase(database);
        await own.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(own.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var superuser = own.Connection(null);
        var (department, profile, pipeline, collection, source) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Sql.ExecuteAsync(superuser, $$"""
            INSERT INTO config."Departments" ("Id", "Name", "CostCenterCode", "MemberGroups", "IsActive", "SyncedAt") VALUES ('{{department}}', 'D', 'D1', '{}', true, now());
            INSERT INTO config."EmbeddingProfiles" ("Id", "Name", "GatewayModel", "Dimensions", "Distance", "MaxInputTokens", "MaxResidency", "State", "IsDefault", "UpdatedAt")
            VALUES ('{{profile}}', 'p', 'bge-m3', 3, 'cosine', 8192, 'Eu', 'active', true, now());
            INSERT INTO config."Pipelines" ("Id", "Name", "TemplateId", "UpdatedAt") VALUES ('{{pipeline}}', 'website', 'website', now());
            INSERT INTO config."Collections" ("Id", "Slug", "Name", "DepartmentId", "Classification", "EmbeddingProfileId", "RetrievalSettings", "UpdatedAt")
            VALUES ('{{collection}}', 'web', 'Web', '{{department}}', 'public', '{{profile}}', '{}', now());
            INSERT INTO config."Sources" ("Id", "CollectionId", "Type", "Name", "Classification", "Settings", "PipelineId", "State", "UpdatedAt")
            VALUES ('{{source}}', '{{collection}}', 'crawl', 'Web', 'public', '{"startUrls":["https://www.example/"]}', '{{pipeline}}', 'active', now());
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await Sql.ScalarAsync<bool>(own.Connection(Admin), $"""
            SELECT NOT s."Closed" AND s."Readers" IS NULL AND s."ClosedAt" IS NULL AND c."McpAllowedAt" IS NULL AND s."Classification" = 'public'
            FROM config."Sources" s JOIN config."Collections" c ON c."Id" = s."CollectionId" WHERE s."Id" = '{source}'
            """)).ShouldBeTrue();
        // An open source and its collection are changed as before, down to public and back.
        await Sql.ExecuteAsync(own.Connection(Admin), $"""
            UPDATE config."Collections" SET "Classification" = 'internal' WHERE "Id" = '{collection}';
            UPDATE config."Collections" SET "Classification" = 'public' WHERE "Id" = '{collection}';
            """);
        (await Sql.ScalarAsync<bool>(own.Connection(Api), $"""SELECT "Closed" FROM config."Sources" WHERE "Id" = '{source}'""")).ShouldBeFalse();

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(superuser, """
            SELECT count(*) FROM information_schema.columns WHERE table_schema = 'config' AND column_name IN ('Closed', 'Readers', 'McpAllowedAt')
            """)).ShouldBe(0);
        (await Sql.ScalarAsync<long>(superuser, "SELECT count(*) FROM pg_proc WHERE proname IN ('rag_closed_source_guard', 'rag_closed_collection_guard', 'rag_level_rank', 'rag_source_fetched_below')")).ShouldBe(0);
        (await Sql.ScalarAsync<string>(superuser, "SELECT pg_get_functiondef('config.rag_retention_config_step(integer)'::regprocedure)")).ShouldNotContain("\"Runs\"");
    }
}
