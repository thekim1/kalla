using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// An e-mail's attachments as child documents (B-103; data-model §2.2 <c>Documents</c>; connectors design §10): the
/// <c>attachment</c> kind, <c>ParentDocumentId</c> with its cascade, <c>AttachmentOrdinal</c>, <c>Depth</c> and the check
/// that the three are set together and only for an attachment.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ChildDocumentsSchemaTests(RagDatabaseFixture database)
{
    [Fact]
    public async Task Purging_an_e_mail_purges_its_attachments_and_theirs()
    {
        var worker = database.Connection(Worker);
        var sourceId = Guid.CreateVersion7();
        var mail = Guid.CreateVersion7();
        var attached = Guid.CreateVersion7();
        var nested = Guid.CreateVersion7();
        var pdf = Guid.CreateVersion7();
        await Sql.ExecuteAsync(worker, Insert(mail, sourceId, "upload", "upload:slot", null, null, 0) + ";" +
            Insert(pdf, sourceId, "attachment", "upload:slot#att/0", mail, 0, 1) + ";" +
            Insert(attached, sourceId, "attachment", "upload:slot#att/1", mail, 1, 1) + ";" +
            Insert(nested, sourceId, "attachment", "upload:slot#att/1#att/0", attached, 0, 2) + ";" +
            $"""
            INSERT INTO content."ChunkSets" ("Id", "DocumentId", "Classification", "CollectionId", "PipelineVersionId", "EmbeddingProfileId", "ContentHash", "InputHash", "State", "PiiFlagged", "ChunkCount")
            VALUES ('{Guid.CreateVersion7()}', '{nested}', 'public', '{Guid.NewGuid()}', '{Guid.NewGuid()}', '{Guid.NewGuid()}', '\x01', '\x02', 'live', false, 0)
            """);
        (await Sql.ScalarAsync<string>(worker, $"""
            SELECT string_agg("Depth"::text || ':' || coalesce("AttachmentOrdinal"::text, '-'), ',' ORDER BY "Depth", "AttachmentOrdinal")
            FROM content."Documents" WHERE "SourceId" = '{sourceId}'
            """)).ShouldBe("0:-,1:0,1:1,2:0");

        await Sql.ExecuteAsync(worker, $"""DELETE FROM content."Documents" WHERE "Id" = '{mail}'""");

        (await Sql.ScalarAsync<long>(worker, $"""SELECT count(*) FROM content."Documents" WHERE "SourceId" = '{sourceId}'""")).ShouldBe(0);
        (await Sql.ScalarAsync<long>(worker, $"""SELECT count(*) FROM content."ChunkSets" WHERE "DocumentId" = '{nested}'""")).ShouldBe(0);
    }

    [Theory]
    [InlineData("attachment", false, true, 1)] // no parent
    [InlineData("attachment", true, false, 1)] // no ordinal
    [InlineData("attachment", true, true, 0)] // depth 0
    [InlineData("attachment", true, true, 3)] // deeper than the attachments of an attached e-mail
    [InlineData("upload", true, true, 1)] // a parent on another kind
    [InlineData("url", false, true, 0)] // an ordinal on another kind
    [InlineData("url", false, false, 1)] // a depth on another kind
    public async Task The_check_refuses_a_half_set_child(string kind, bool parent, bool ordinal, short depth)
    {
        var worker = database.Connection(Worker);
        var sourceId = Guid.CreateVersion7();
        var mail = Guid.CreateVersion7();
        await Sql.ExecuteAsync(worker, Insert(mail, sourceId, "url", "https://www.umea.se/post.eml", null, null, 0));

        var error = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker,
            Insert(Guid.CreateVersion7(), sourceId, kind, "https://www.umea.se/post.eml#att/0", parent ? mail : null, ordinal ? (short)0 : null, depth)));

        error.SqlState.ShouldBe(PostgresErrorCodes.CheckViolation);
        error.ConstraintName.ShouldBe("CK_Documents_Attachment");
        await Sql.ExecuteAsync(worker, $"""DELETE FROM content."Documents" WHERE "Id" = '{mail}'""");
    }

    [Fact]
    public async Task A_parent_that_does_not_exist_is_refused_and_a_document_defaults_to_depth_0()
    {
        var worker = database.Connection(Worker);
        var sourceId = Guid.CreateVersion7();
        var error = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(worker,
            Insert(Guid.CreateVersion7(), sourceId, "attachment", "upload:x#att/0", Guid.CreateVersion7(), 0, 1)));
        error.SqlState.ShouldBe(PostgresErrorCodes.ForeignKeyViolation);

        var id = Guid.CreateVersion7();
        await Sql.ExecuteAsync(worker, $"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            VALUES ('{id}', '{sourceId}', 'public', 'url', 'https://www.umea.se/', sha256('{id}'), 1, now(), now())
            """);
        (await Sql.ScalarAsync<short>(worker, $"""SELECT "Depth" FROM content."Documents" WHERE "Id" = '{id}'""")).ShouldBe((short)0);
        await Sql.ExecuteAsync(worker, $"""DELETE FROM content."Documents" WHERE "Id" = '{id}'""");
    }

    internal static string Insert(Guid id, Guid sourceId, string kind, string identity, Guid? parent, short? ordinal, short depth) => $"""
        INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion",
            "ParentDocumentId", "AttachmentOrdinal", "Depth", "FirstSeenAt", "LastSeenAt")
        VALUES ('{id}', '{sourceId}', 'public', '{kind}', '{identity}', sha256('{id}'), 1,
            {(parent is { } p ? $"'{p}'" : "NULL")}, {(ordinal is { } o ? o.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL")},
            {depth.ToString(System.Globalization.CultureInfo.InvariantCulture)}, now(), now())
        """;
}

/// <summary>
/// B-103's done-when: the migration applies on an empty database (every other test) and on one with documents of the
/// release before it, which keep depth 0 and no parent, and its <c>Down</c> returns to that release.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ChildDocumentsMigrationTests(RagDatabaseFixture container)
{
    private const string Before = "20261130011130_CrawlClaims";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_applies_on_a_seeded_database_and_rolls_back()
    {
        await using var database = new RagDatabase(container);
        await database.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(database.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);

        var page = Guid.CreateVersion7();
        var upload = Guid.CreateVersion7();
        var sourceId = Guid.CreateVersion7();
        await Sql.ExecuteAsync(database.Connection(Migrator), $"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            VALUES ('{page}', '{sourceId}', 'public', 'url', 'https://www.umea.se/', sha256('{page}'), 1, now(), now()),
                   ('{upload}', '{sourceId}', 'internal', 'upload', 'upload:slot', sha256('{upload}'), 1, now(), now())
            """);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await db.Database.GetPendingMigrationsAsync(Ct)).ShouldBeEmpty();
        // The upgrade crosses HandbookKnowledgeBase, which stops the services (data-model §10): out until the current build is admitted.
        await ServiceFences.AdmitCurrentBuildAsync(database, Worker);
        (await Sql.ScalarAsync<long>(database.Connection(Worker), $"""
            SELECT count(*) FROM content."Documents"
            WHERE "SourceId" = '{sourceId}' AND "Depth" = 0 AND "ParentDocumentId" IS NULL AND "AttachmentOrdinal" IS NULL
            """)).ShouldBe(2);
        // The worker writes an attachment of the seeded upload.
        await Sql.ExecuteAsync(database.Connection(Worker),
            ChildDocumentsSchemaTests.Insert(Guid.CreateVersion7(), sourceId, "attachment", "upload:slot#att/0", upload, 0, 1).Replace("'public'", "'internal'", StringComparison.Ordinal));

        await Sql.ExecuteAsync(database.Connection(Migrator), $"""DELETE FROM content."Documents" WHERE "IdentityKind" = 'attachment'""");
        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), """
            SELECT count(*) FROM information_schema.columns WHERE table_schema = 'content' AND table_name = 'Documents' AND column_name = 'Depth'
            """)).ShouldBe(0);
        (await Sql.ScalarAsync<long>(database.Connection(Migrator), $"""SELECT count(*) FROM content."Documents" WHERE "SourceId" = '{sourceId}'""")).ShouldBe(2);
    }
}
