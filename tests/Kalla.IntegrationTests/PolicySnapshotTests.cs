using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Access;
using Kalla.Domain.Entities;
using Kalla.Domain.Tools;
using Kalla.Infrastructure.Access;
using Kalla.Infrastructure.Config;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The api's access snapshot (identity design §4.2, knowledge §12.1) read with the api role's grants: published versions
/// only, the granted columns of Sources, and a reload only when a table it holds changed.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class PolicySnapshotTests(RagDatabaseFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private PolicySnapshotStore Store(NpgsqlDataSource dataSource) => new(dataSource,
        new ConfigVersionState(Options.Create(new ConfigOptions()), TimeProvider.System, new HostingEnvironment { EnvironmentName = "Development" },
            NullLoggerFactory.Instance),
        NullLogger<PolicySnapshotStore>.Instance);

    [Fact]
    public async Task The_snapshot_holds_published_versions_audiences_sources_and_levels_as_the_api_reads_them()
    {
        var seeded = await SeedAsync();
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));

        var snapshot = await Store(dataSource).LoadAsync(42, Ct);

        snapshot.Version.ShouldBe(42);
        snapshot.Clients[seeded.ClientId].ShouldBe(new ClientEntry(seeded.ClientId, "Open WebUI test", ClientKinds.OpenWebUi, Classification.Internal, true, true));
        var assistant = snapshot.Assistants[seeded.AssistantId];
        assistant.Published.ShouldNotBeNull();
        assistant.Published.Number.ShouldBe(1); // the newer draft never reaches the api
        assistant.Published.CollectionLinks.ShouldBe([new CollectionLink(seeded.CollectionId, ["bygglov", "strandskydd"])]); // with its topics
        assistant.Published.CollectionIds.ShouldBe([seeded.CollectionId]);
        assistant.Audiences.ShouldBe([new AudienceEntry(AssistantAudienceKinds.Client, seeded.ClientId, null)]);
        snapshot.Collections[seeded.CollectionId].IsLive.ShouldBeTrue();
        snapshot.Collections[seeded.UnpublishedCollectionId].IsLive.ShouldBeFalse();
        snapshot.CollectionsBySlug[snapshot.Collections[seeded.CollectionId].Slug].Id.ShouldBe(seeded.CollectionId);
        snapshot.SourcesByCollection[seeded.CollectionId].ShouldBe([new SourceEntry(seeded.SourceId)]);
        snapshot.DemoteRules[seeded.SourceId].ShouldContain("www.umea.se/arkiv/**"); // Sources.DemoteRules, read with the api's column grant
        snapshot.EmbeddingProfiles[seeded.ProfileId].MaxResidency.ShouldBe(Residency.Eu);
        Classification.All.ShouldBeSubsetOf(snapshot.LevelPolicies.Keys);

        // The policy decides on it: the client's own audience, at its level.
        var who = new RagPrincipal(SubjectKind.OwuiUser, "u", null, null, snapshot.Clients[seeded.ClientId], CredentialKind.SecretKey, null,
            new HashSet<string>(), MembershipFacts.None, snapshot.Version);
        new AccessPolicy(AccessPolicy.DefaultKnowledgeClientKinds).Decide(who, ResourceRef.Assistant(seeded.AssistantId), RagAction.Chat, snapshot, true)
            .Allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task The_snapshot_holds_collection_audiences_and_the_clients_oauth_ids_for_mcp()
    {
        // B-95 (knowledge design §4.2, identity §8): /mcp finds its client by azp and decides collections by their audiences.
        var seeded = await SeedAsync();
        Guid mcpClient;
        await using (var db = TestPostgres.Context(database.Connection(Admin)))
        {
            var client = new Client
            {
                Name = "VS Code " + Guid.NewGuid().ToString("N")[..6], Kind = ClientKinds.McpClient, OAuthClientId = "vscode-" + Guid.NewGuid().ToString("N"),
                ClassificationCeiling = Classification.Public, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Clients.Add(client);
            await db.SaveChangesAsync(Ct);
            mcpClient = client.Id;
            db.CollectionAudiences.AddRange(
                new CollectionAudience { CollectionId = seeded.CollectionId, Kind = CollectionAudienceKinds.Client, SubjectId = client.Id },
                new CollectionAudience { CollectionId = seeded.CollectionId, Kind = CollectionAudienceKinds.Group, GroupValue = "bygg-handläggare" });
            await db.SaveChangesAsync(Ct);
        }

        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
        var snapshot = await Store(dataSource).LoadAsync(43, Ct);

        snapshot.Clients[mcpClient].OAuthClientId.ShouldStartWith("vscode-");
        snapshot.Clients[seeded.ClientId].OAuthClientId.ShouldBeNull();
        snapshot.CollectionAudiences[seeded.CollectionId].ShouldBe(
            [new AudienceEntry(CollectionAudienceKinds.Client, mcpClient, null), new AudienceEntry(CollectionAudienceKinds.Group, null, "bygg-handläggare")], ignoreOrder: true);
        snapshot.CollectionAudiences.ShouldNotContainKey(seeded.UnpublishedCollectionId);
        var who = new RagPrincipal(SubjectKind.EntraUser, "u", null, null, snapshot.Clients[mcpClient], CredentialKind.AccessToken, null,
            new HashSet<string> { "Mcp.Use" }, MembershipFacts.None, snapshot.Version);
        new AccessPolicy(AccessPolicy.DefaultKnowledgeClientKinds).Decide(who, ResourceRef.Collection(seeded.CollectionId), RagAction.McpCall, snapshot, true)
            .Allowed.ShouldBeTrue();
    }

    [Fact]
    public async Task The_snapshot_carries_the_trusted_proxies_parsed()
    {
        await using var own = new RagDatabase(database); // its own: Settings is one row per database
        await own.InitializeAsync();
        await using (var db = TestPostgres.Context(own.Connection(Migrator)))
        {
            await Kalla.MigrationService.SettingsSeeder.SeedAsync(db, new Kalla.MigrationService.SettingsSeedOptions(), TimeProvider.System,
                NullLogger.Instance, Ct);
            await db.Settings.ExecuteUpdateAsync(s => s.SetProperty(x => x.TrustedProxies, ["192.0.2.0/24", "2001:db8::1", "not-an-address"]), Ct);
        }

        await using var dataSource = NpgsqlDataSource.Create(own.Connection(Api));

        var snapshot = await Store(dataSource).LoadAsync(1, Ct);

        snapshot.TrustedProxies.Select(n => n.ToString()).ShouldBe(["192.0.2.0/24", "2001:db8::1/128"]); // read with the api's grant; invalid skipped
    }

    [Fact]
    public void A_level_without_a_saved_row_gets_the_admins_defaults()
    {
        // data-model §2.1 seeds no DataProtectionPolicies rows; the admin shows the code defaults until a row is saved, so
        // the snapshot applies the same ones instead of refusing every assistant at step 9 (found in the item 15 live check).
        var levels = new Dictionary<string, LevelPolicyEntry>(StringComparer.Ordinal)
        {
            [Classification.Public] = new(Classification.Public, [HistoryModes.None], false),
        };

        PolicySnapshotStore.WithDefaults(levels);

        levels.Keys.ShouldBe(Classification.All, ignoreOrder: true);
        levels[Classification.Internal].ShouldBe(new LevelPolicyEntry(Classification.Internal, levels[Classification.Internal].AllowedHistoryModes, false));
        levels[Classification.Internal].AllowedHistoryModes.ShouldBe([HistoryModes.None]);
        levels[Classification.Sensitive].ClientsWithoutHistoryOnly.ShouldBeTrue(); // still refuses Open WebUI (it stores history)
        var admin = DataProtectionPolicy.DefaultFor(Classification.Sensitive);
        (admin.RetentionMaxDays, admin.EncryptionRequired, admin.BlobMasterKeyName).ShouldBe((30, true, "rag-blob-sensitive"));
        DataProtectionPolicy.DefaultFor(Classification.Public).BlobMasterKeyName.ShouldBeNull();
    }

    [Fact]
    public async Task A_change_to_a_table_it_does_not_hold_only_moves_the_version()
    {
        await SeedAsync();
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
        var store = Store(dataSource);
        await store.ApplyAsync(new ConfigChange(-1, 10, FullReload: true, new HashSet<string>(), true), Ct);
        var first = store.Current;

        await store.ApplyAsync(new ConfigChange(10, 11, false, new HashSet<string> { "Keys" }, true), Ct);
        store.Current.Version.ShouldBe(11);
        store.Current.Clients.ShouldBeSameAs(first.Clients);

        await store.ApplyAsync(new ConfigChange(11, 12, false, new HashSet<string> { "Collections" }, true), Ct);
        store.Current.Version.ShouldBe(12);
        store.Current.Clients.ShouldNotBeSameAs(first.Clients);
    }

    [Fact]
    public async Task Serving_or_rolling_back_a_skill_reaches_the_next_turn_after_the_outbox_without_a_republish()
    {
        // B-88 (tools design §3.5, §3.9): the assistant's published version names the skill, never a skill version; the snapshot
        // the api reloads from the outbox carries the served version, so its body is what the next turn includes.
        var seeded = await SeedAsync();
        var admin = database.Connection(Admin);
        var skillId = Guid.CreateVersion7();
        var first = Guid.CreateVersion7();
        var second = Guid.CreateVersion7();
        var links = $$"""[{"skillId":"{{skillId}}","excludedToolIds":[]}]""";
        await Sql.ExecuteAsync(admin, $"""
            INSERT INTO config."Skills" ("Id", "Slug", "Name", "Classification", "UpdatedAt") VALUES ('{skillId}', 'bygglov-{skillId:N}', 'Bygglov', 'public', now());
            INSERT INTO config."SkillVersions" ("Id", "SkillId", "Description", "Instructions", "Metadata", "Manifest", "TestQuestions", "State", "Version",
                "VersionMajor", "VersionMinor", "VersionPatch", "ContentHash", "CreatedAt", "UpdatedAt", "PublishedAt", "PublishedBy")
            VALUES ('{first}', '{skillId}', 'Bygglov', 'Version ett.', '{"{}"}', '{"{}"}', '{"{}"}', 'published', '1.0.0', 1, 0, 0, sha256('v1'), now(), now(), now(), 'editor'),
                   ('{second}', '{skillId}', 'Bygglov', 'Version två.', '{"{}"}', '{"{}"}', '{"{}"}', 'published', '2.0.0', 2, 0, 0, sha256('v2'), now(), now(), now(), 'editor');
            UPDATE config."Skills" SET "ServedVersionId" = '{first}' WHERE "Id" = '{skillId}';
            UPDATE config."AssistantVersions" SET "Skills" = '{links}'
                WHERE "Id" = (SELECT "PublishedVersionId" FROM config."Assistants" WHERE "Id" = '{seeded.AssistantId}');
            """);
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
        var store = Store(dataSource);
        var version = await ConfigVersionAsync();
        await store.ApplyAsync(new ConfigChange(-1, version, FullReload: true, new HashSet<string>(), true), Ct);
        string Body() => AssistantSkills.Served(store.Current.Assistants[seeded.AssistantId].Published, store.Current.ToolCatalog).ShouldHaveSingleItem().Body;
        Body().ShouldBe("Version ett.");
        store.Current.Assistants[seeded.AssistantId].Published!.Skills.Select(l => l.SkillId).ShouldBe([skillId]);
        var publishedVersion = await Sql.ScalarAsync<Guid>(admin, $"""SELECT "PublishedVersionId" FROM config."Assistants" WHERE "Id" = '{seeded.AssistantId}'""");

        // Serve 2.0.0 and then roll back to 1.0.0: each is one outbox change of Skills alone, applied as the config monitor does.
        foreach (var (served, body) in new[] { (second, "Version två."), (first, "Version ett.") })
        {
            await Sql.ExecuteAsync(admin, $"""UPDATE config."Skills" SET "ServedVersionId" = '{served}' WHERE "Id" = '{skillId}'""");
            var next = await ConfigVersionAsync();
            // The outbox rows of this skill and this assistant (other tests may write config meanwhile).
            var types = (await Sql.ListAsync(admin, $"""
                SELECT DISTINCT "EntityType" FROM config."ConfigOutbox" WHERE "Version" > {version} AND "Version" <= {next}
                    AND "EntityId" IN ('{skillId}', '{first}', '{second}', '{seeded.AssistantId}', '{publishedVersion}')
                """)).ToHashSet(StringComparer.Ordinal);
            types.ShouldBe(["Skills"]); // no assistant row changed: no republish
            await store.ApplyAsync(new ConfigChange(version, next, false, types, false), Ct);
            store.Current.Version.ShouldBe(next);
            Body().ShouldBe(body);
            version = next;
        }
    }

    [Fact]
    public async Task The_snapshot_carries_a_served_skills_description_and_file_list_and_the_api_reads_a_file()
    {
        // B-94 (tools design §3.3, §3.8): the catalogue's description and read_skill_file's paths come from the snapshot; the file's
        // content is read on demand by kalla_api with one primary-key SELECT.
        var seeded = await SeedAsync();
        var admin = database.Connection(Admin);
        var skillId = Guid.CreateVersion7();
        var versionId = Guid.CreateVersion7();
        var links = $$"""[{"skillId":"{{skillId}}","excludedToolIds":[]}]""";
        await Sql.ExecuteAsync(admin, $"""
            INSERT INTO config."Skills" ("Id", "Slug", "Name", "Classification", "UpdatedAt") VALUES ('{skillId}', 'avgifter-{skillId:N}', 'Avgifter', 'public', now());
            INSERT INTO config."SkillVersions" ("Id", "SkillId", "Description", "Instructions", "Metadata", "Manifest", "TestQuestions", "State", "Version",
                "VersionMajor", "VersionMinor", "VersionPatch", "ContentHash", "CreatedAt", "UpdatedAt", "PublishedAt", "PublishedBy")
            VALUES ('{versionId}', '{skillId}', 'Besvarar frågor om avgifter.', 'Använd taxan.', '{"{}"}', '{"{}"}', '{"{}"}', 'published', '1.0.0', 1, 0, 0,
                sha256('a'), now(), now(), now(), 'editor');
            INSERT INTO config."SkillVersionFiles" ("SkillVersionId", "Path", "MediaType", "Content", "Bytes", "Sha256")
            VALUES ('{versionId}', 'references/taxa.md', 'text/markdown', 'Timtaxa 1 400 kr.', 17, sha256('Timtaxa 1 400 kr.'::bytea)),
                   ('{versionId}', 'assets/mall.txt', 'text/plain', 'Mall.', 5, sha256('Mall.'::bytea));
            UPDATE config."Skills" SET "ServedVersionId" = '{versionId}' WHERE "Id" = '{skillId}';
            UPDATE config."AssistantVersions" SET "Skills" = '{links}'
                WHERE "Id" = (SELECT "PublishedVersionId" FROM config."Assistants" WHERE "Id" = '{seeded.AssistantId}');
            """);
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
        var store = Store(dataSource);
        await store.ApplyAsync(new ConfigChange(-1, await ConfigVersionAsync(), FullReload: true, new HashSet<string>(), true), Ct);

        var skill = AssistantSkills.Served(store.Current.Assistants[seeded.AssistantId].Published, store.Current.ToolCatalog).ShouldHaveSingleItem();
        skill.Description.ShouldBe("Besvarar frågor om avgifter.");
        skill.Files.Select(f => f.Path).ShouldBe(["assets/mall.txt", "references/taxa.md"]);
        var taxa = skill.Files[1];
        taxa.Sha256.ShouldBe(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData("Timtaxa 1 400 kr."u8.ToArray())));
        store.Current.ToolCatalog.SkillVersions[versionId].HasFiles.ShouldBeTrue();

        var reader = new Kalla.Infrastructure.Access.SkillFileReader(dataSource);
        (await reader.ReadAsync(versionId, taxa, Ct)).ShouldBe("Timtaxa 1 400 kr.");
        (await reader.ReadAsync(versionId, taxa with { Path = "references/saknas.md", Sha256 = "00" }, Ct)).ShouldBeNull();
    }

    [Fact]
    public async Task A_direct_tool_link_reaches_the_snapshot_and_makes_the_assistant_use_tools()
    {
        // B-105 (data-model §2.1 AssistantVersions.Tools; tools design §5.1 layer 2): the view carries the published version's
        // direct links, and the mode is derived from them with no skill linked.
        var seeded = await SeedAsync();
        var admin = database.Connection(Admin);
        var toolId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(admin, $$"""
            UPDATE config."AssistantVersions" SET "Tools" = '[{"toolId":"{{toolId}}"}]'
                WHERE "Id" = (SELECT "PublishedVersionId" FROM config."Assistants" WHERE "Id" = '{{seeded.AssistantId}}');
            """);
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
        var store = Store(dataSource);
        await store.ApplyAsync(new ConfigChange(-1, await ConfigVersionAsync(), FullReload: true, new HashSet<string>(), true), Ct);
        var published = store.Current.Assistants[seeded.AssistantId].Published.ShouldNotBeNull();
        published.ToolIds.ShouldBe([toolId]);
        published.Skills.ShouldBeEmpty();
        AssistantSkills.Mode(published, store.Current.ToolCatalog).ShouldBe(AssistantMode.Agent);
    }

    private Task<long> ConfigVersionAsync() => Sql.ScalarAsync<long>(database.Connection(Admin), """SELECT "Version" FROM config."ConfigVersion" WHERE "Id" = 1""");

    private sealed record Seeded(Guid ClientId, Guid AssistantId, Guid CollectionId, Guid UnpublishedCollectionId, Guid SourceId, Guid ProfileId);

    /// <summary>A client, a profile, a published and an unpublished collection, a source, and an assistant with v1 published and a v2 draft.</summary>
    private async Task<Seeded> SeedAsync()
    {
        await using var db = TestPostgres.Context(database.Connection(Admin));
        var now = DateTimeOffset.UtcNow;
        await db.Database.ExecuteSqlRawAsync("""
            INSERT INTO config."DataProtectionPolicies" ("Classification", "AllowedHistoryModes", "DefaultHistoryMode", "RetentionDefaultDays",
                "RetentionMaxDays", "EncryptionRequired", "ReviewSecondApprover", "ClientsWithoutHistoryOnly", "UpdatedAt")
            SELECT l, ARRAY['none']::varchar(20)[], 'none', 30, 90, l <> 'public', false, l = 'sensitive', now()
            FROM unnest(ARRAY['public', 'internal', 'sensitive']) AS l
            ON CONFLICT DO NOTHING
            """, Ct);
        var client = new Client { Name = "Open WebUI test", Kind = ClientKinds.OpenWebUi, ClassificationCeiling = Classification.Internal, StoresHistory = true, UpdatedAt = now };
        var profile = new EmbeddingProfile { Name = "p-" + Guid.NewGuid().ToString("N"), GatewayModel = "bge-m3", Dimensions = 3, MaxInputTokens = 10, MaxResidency = Residency.Eu, UpdatedAt = now };
        db.AddRange(client, profile);
        await db.SaveChangesAsync(Ct);
        var department = Guid.NewGuid();
        Collection NewCollection(DateTimeOffset? published) => new()
        {
            Slug = "c-" + Guid.NewGuid().ToString("N"), Name = "C", DepartmentId = department, Classification = Classification.Public,
            EmbeddingProfileId = profile.Id, PublishedAt = published, UpdatedAt = now,
        };
        var collection = NewCollection(now);
        var unpublished = NewCollection(null);
        var pipeline = new Pipeline { Name = "p-" + Guid.NewGuid().ToString("N"), TemplateId = "url-list", UpdatedAt = now };
        db.AddRange(collection, unpublished, pipeline);
        await db.SaveChangesAsync(Ct);
        var source = new Source
        {
            CollectionId = collection.Id, Type = SourceTypes.UrlList, Name = "S", Classification = Classification.Public, PipelineId = pipeline.Id, UpdatedAt = now,
            Settings = """{"urls": ["https://www.umea.se/a"], "demote": [{"pattern": "www.umea.se/arkiv/**", "factor": 0.5}]}""",
        };
        var assistant = new Assistant { Slug = "a-" + Guid.NewGuid().ToString("N"), Name = "A", DepartmentId = department, Classification = Classification.Internal, UpdatedAt = now };
        db.AddRange(source, assistant);
        await db.SaveChangesAsync(Ct);

        var v1 = new AssistantVersion
        {
            AssistantId = assistant.Id, Number = 1, GatewayModel = "fors/chat-eu", CollectionLinks = [new CollectionLink(collection.Id, ["bygglov", "strandskydd"])],
            CreatedAt = now, UpdatedAt = now,
        };
        db.AssistantVersions.Add(v1);
        await db.SaveChangesAsync(Ct);
        v1.State = AssistantVersionStates.Published;
        v1.PublishedAt = now;
        v1.PublishedBy = "test";
        assistant.PublishedVersionId = v1.Id;
        await db.SaveChangesAsync(Ct);
        var v2 = new AssistantVersion { AssistantId = assistant.Id, Number = 2, GatewayModel = "fors/chat-eu", CollectionLinks = [CollectionLink.Whole(unpublished.Id)], CreatedAt = now, UpdatedAt = now };
        db.AssistantVersions.Add(v2);
        db.AssistantAudiences.Add(new AssistantAudience { AssistantId = assistant.Id, Kind = AssistantAudienceKinds.Client, SubjectId = client.Id });
        await db.SaveChangesAsync(Ct);
        assistant.DraftVersionId = v2.Id;
        await db.SaveChangesAsync(Ct);
        return new Seeded(client.Id, assistant.Id, collection.Id, unpublished.Id, source.Id, profile.Id);
    }
}
