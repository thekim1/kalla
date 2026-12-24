using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Access;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The approval of a closed source's connection in the database (Decisions "Sources that need a sign-in"): it is whole or absent, only a
/// closed source has one, and none lasts more than a year, whoever writes the row; its hosts are reserved until nothing covers them and
/// nothing of them is left; and the sources that are closed when the migration runs wait, with their content where it was.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class SourceApprovalSchemaTests(RagDatabaseFixture database)
{
    private const string Before = "20261224143422_ChunkSetsByContent";
    private const string Closed =
        "\"Closed\" = true, \"Readers\" = 'everyone', \"ClosedAt\" = now(), \"ClosedBy\" = 'admin', \"OwnerAgreedBy\" = 'Site owner', \"OwnerAgreedOn\" = current_date";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string AdminRole => database.Connection(Admin);

    private static string Approved(string until = "now() + interval '1 year'", string hosts = "staff.example") =>
        $"\"ApprovedAt\" = now(), \"ApprovedBy\" = 'platform', \"ApprovedMethod\" = 'server-address', \"ApprovedReaders\" = 'everyone', \"ApprovedUntil\" = {until}, "
        + $"\"ApprovedHosts\" = '{{{hosts}}}', \"ReservedHosts\" = '{{{hosts}}}'";

    private async Task<Guid> SeedAsync(string connection, bool closed = true)
    {
        var (department, profile, pipeline, collection, source) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        await Sql.ExecuteAsync(connection, $$"""
            INSERT INTO config."Departments" ("Id", "Name", "CostCenterCode", "MemberGroups", "IsActive", "SyncedAt") VALUES ('{{department}}', 'D {{department}}', 'D{{department.ToString("N")[..10]}}', '{}', true, now());
            INSERT INTO config."EmbeddingProfiles" ("Id", "Name", "GatewayModel", "Dimensions", "Distance", "MaxInputTokens", "MaxResidency", "State", "IsDefault", "UpdatedAt")
            VALUES ('{{profile}}', 'p{{profile:N}}', 'bge-m3', 3, 'cosine', 8192, 'Eu', 'active', false, now());
            INSERT INTO config."Pipelines" ("Id", "Name", "TemplateId", "UpdatedAt") VALUES ('{{pipeline}}', 'w{{pipeline:N}}', 'website', now());
            INSERT INTO config."Collections" ("Id", "Slug", "Name", "DepartmentId", "Classification", "EmbeddingProfileId", "RetrievalSettings", "UpdatedAt")
            VALUES ('{{collection}}', 's{{collection:N}}', 'Staff', '{{department}}', 'internal', '{{profile}}', '{}', now());
            INSERT INTO config."Sources" ("Id", "CollectionId", "Type", "Name", "Classification", "Settings", "PipelineId", "State", "UpdatedAt")
            VALUES ('{{source}}', '{{collection}}', 'crawl', 'Staff', 'internal', '{"startUrls":["https://staff.example/"]}', '{{pipeline}}', 'active', now());
            """);
        if (closed)
        {
            await Sql.ExecuteAsync(connection, Set(source, Closed));
        }

        return source;
    }

    private static string Set(Guid source, string set) => $"""UPDATE config."Sources" SET {set} WHERE "Id" = '{source}'""";

    private async Task RefusedAsync(Guid source, string set, string constraint)
    {
        var refused = await Should.ThrowAsync<PostgresException>(() => Sql.ExecuteAsync(AdminRole, Set(source, set)), set);
        (refused.SqlState, refused.ConstraintName).ShouldBe((PostgresErrorCodes.CheckViolation, constraint), set);
    }

    [Fact]
    public async Task An_approval_is_whole_only_a_closed_sources_and_never_longer_than_a_year()
    {
        var open = await SeedAsync(AdminRole, closed: false);
        await RefusedAsync(open, Approved(), "CK_Sources_Approval");
        await RefusedAsync(open, "\"ReservedHosts\" = '{staff.example}'", "CK_Sources_ReservedHosts");

        var source = await SeedAsync(AdminRole);
        await RefusedAsync(source, "\"ApprovedUntil\" = now()", "CK_Sources_Approval");
        await RefusedAsync(source, "\"ApprovedHosts\" = '{staff.example}', \"ReservedHosts\" = '{staff.example}'", "CK_Sources_Approval");
        await RefusedAsync(source, Approved("now() + interval '368 days'"), "CK_Sources_Approval");
        await RefusedAsync(source, Approved("'infinity'"), "CK_Sources_Approval");
        await RefusedAsync(source, "\"ApprovalEndedAt\" = now(), \"ApprovalEndedBy\" = 'platform'", "CK_Sources_Approval");
        await Sql.ExecuteAsync(AdminRole, Set(source, Approved()));

        await RefusedAsync(source, "\"ReservedHosts\" = '{}'", "CK_Sources_ReservedHosts"); // an approved host is reserved
        await RefusedAsync(source, "\"ApprovedBy\" = NULL", "CK_Sources_Approval");
        await RefusedAsync(source, "\"ApprovalEndedAt\" = now()", "CK_Sources_Approval");
        await RefusedAsync(source, "\"ApprovalEndedAt\" = now(), \"ApprovalEndedBy\" = 'platform'", "CK_Sources_Approval"); // ended, but its term goes on
        await Sql.ExecuteAsync(AdminRole, Set(source, "\"ApprovedUntil\" = now(), \"ApprovalEndedAt\" = now(), \"ApprovalEndedBy\" = 'platform'"));
    }

    [Fact]
    public async Task Content_is_taken_out_by_a_named_admin_without_an_approval_in_force_and_comes_back_with_a_new_approval_alone()
    {
        const string takeOut = "\"WithheldAt\" = now(), \"WithheldBy\" = 'platform'";
        await RefusedAsync(await SeedAsync(AdminRole, closed: false), takeOut, "CK_Sources_Withheld");
        var source = await SeedAsync(AdminRole);
        await RefusedAsync(source, "\"WithheldAt\" = now()", "CK_Sources_Withheld");
        await Sql.ExecuteAsync(AdminRole, Set(source, Approved()));
        await RefusedAsync(source, takeOut, "CK_Sources_Withheld"); // the approval is in force
        await Sql.ExecuteAsync(AdminRole, Set(source, "\"ApprovedUntil\" = now(), \"ApprovalEndedAt\" = now(), \"ApprovalEndedBy\" = 'platform', " + takeOut));

        foreach (var back in new[] { "\"WithheldAt\" = NULL, \"WithheldBy\" = NULL", "\"WithheldAt\" = now() + interval '1 year'", "\"WithheldAt\" = NULL, \"WithheldBy\" = NULL, \"ApprovedAt\" = now() - interval '10 days'",
            "\"WithheldAt\" = NULL, \"WithheldBy\" = NULL, " + Approved("now()") })
        {
            await RefusedAsync(source, back, "withheld_until_approved");
        }

        // The rest of the row is written as before; an approval that forgets the content is refused, and one that brings it back is not.
        await Sql.ExecuteAsync(AdminRole, Set(source, "\"State\" = 'paused'"));
        var renewed = Approved() + ", \"ApprovalEndedAt\" = NULL, \"ApprovalEndedBy\" = NULL";
        await RefusedAsync(source, renewed, "CK_Sources_Withheld");
        await Sql.ExecuteAsync(AdminRole, Set(source, renewed + ", \"WithheldAt\" = NULL, \"WithheldBy\" = NULL"));

        // Never approved: taken out as well.
        await Sql.ExecuteAsync(AdminRole, Set(await SeedAsync(AdminRole), takeOut));
    }

    [Theory]
    [InlineData("https://staff.example/a", true)]
    [InlineData("https://www.staff.example/a", true)]
    [InlineData("http://staff.example:8443?x", true)]
    [InlineData("https://old.staff.example/a", false)]
    [InlineData("https://other.example/?u=https://staff.example/", false)]
    public async Task A_host_is_reserved_while_an_approval_covers_it_or_something_of_it_is_left(string address, bool held)
    {
        var superuser = database.Connection(null);
        var source = await SeedAsync(AdminRole);
        async Task<string> ReleaseAsync(string at = "now()")
        {
            await Sql.ExecuteAsync(AdminRole, $"SELECT config.rag_release_reserved_hosts({at})");
            return await Sql.ScalarAsync<string>(AdminRole, $"""SELECT array_to_string("ReservedHosts", ',') || '|' || array_to_string("ApprovedHosts", ',') FROM config."Sources" WHERE "Id" = '{source}'""");
        }

        await Sql.ExecuteAsync(AdminRole, Set(source, Approved()));
        (await ReleaseAsync()).ShouldBe("staff.example|staff.example");

        var document = Guid.CreateVersion7();
        await Sql.ExecuteAsync(superuser, $"""
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "Url", "IdentityHash", "ContentHashVersion", "ConsecutiveFailures", "FirstSeenAt", "LastSeenAt")
            VALUES ('{document}', '{source}', 'internal', 'url', '{address}', '{address}', '\x{Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(address)))}', 1, 0, now(), now())
            """);
        var left = held ? "staff.example|staff.example" : "|";
        // Past its end; a deleted document counts until it is purged.
        (await ReleaseAsync("now() + interval '3 years'")).ShouldBe(left);
        await Sql.ExecuteAsync(superuser, $"""UPDATE content."Documents" SET "DeletedAt" = now(), "PurgeAfter" = now() + interval '14 days' WHERE "Id" = '{document}'""");
        (await ReleaseAsync("now() + interval '3 years'")).ShouldBe(left);
        await Sql.ExecuteAsync(superuser, $"""DELETE FROM content."Documents" WHERE "Id" = '{document}'""");

        // Approved still, but the source is deleted: nobody's fetch is covered by it, and nothing of it is left.
        await Sql.ExecuteAsync(AdminRole, Set(source, Approved()));
        await Sql.ExecuteAsync(AdminRole, Set(source, "\"DeletedAt\" = now()"));
        (await ReleaseAsync()).ShouldBe("|");
    }

    [Fact]
    public async Task A_release_waits_for_an_approval_that_is_being_given_and_then_leaves_its_hosts()
    {
        var source = await SeedAsync(AdminRole);
        await Sql.ExecuteAsync(AdminRole, Set(source, Approved("now()")));
        await using var approving = new NpgsqlConnection(AdminRole);
        await approving.OpenAsync(Ct);
        await using var transaction = await approving.BeginTransactionAsync(Ct);
        await using (var renew = new NpgsqlCommand(Set(source, Approved()), approving, transaction))
        {
            await renew.ExecuteNonQueryAsync(Ct);
        }

        var releasing = Sql.ExecuteAsync(AdminRole, "SELECT config.rag_release_reserved_hosts(now())");
        (await Task.WhenAny(releasing, Task.Delay(TimeSpan.FromMilliseconds(500), Ct))).ShouldNotBe(releasing);
        await transaction.CommitAsync(Ct);
        await releasing;
        (await Sql.ScalarAsync<string>(AdminRole, $"""SELECT array_to_string("ReservedHosts", ',') FROM config."Sources" WHERE "Id" = '{source}'""")).ShouldBe("staff.example");
    }

    [Fact]
    public async Task Only_the_admin_releases_hosts()
    {
        foreach (var role in new[] { Api, Worker })
        {
            await Sql.ShouldBeDeniedAsync(database.Connection(role), "SELECT config.rag_release_reserved_hosts(now())");
        }

        await Sql.ShouldBeDeniedAsync(database.Connection(Worker), """UPDATE config."Sources" SET "ApprovedUntil" = now()""");
    }

    [Fact]
    public async Task The_apis_snapshot_takes_the_sources_content_out_ninety_days_after_the_end_and_back_with_a_renewal()
    {
        var source = await SeedAsync(AdminRole);
        var never = await SeedAsync(AdminRole);
        await Sql.ExecuteAsync(AdminRole, Set(source, Approved("'2026-12-01T00:00:00Z'", "a.example")));
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(Api));
        var store = new PolicySnapshotStore(dataSource,
            new ConfigVersionState(Options.Create(new ConfigOptions()), TimeProvider.System, new HostingEnvironment { EnvironmentName = "Development" }, NullLoggerFactory.Instance),
            NullLogger<PolicySnapshotStore>.Instance);
        var day = new DateTimeOffset(2027, 3, 1, 0, 0, 0, TimeSpan.Zero);
        async Task<(bool Searched, bool Withheld)> AtAsync(Guid id, DateTimeOffset now)
        {
            var snapshot = await store.LoadAsync(1, Ct);
            var collection = snapshot.SourcesByCollection.Single(c => c.Value.Any(s => s.Id == id)).Key;
            return (snapshot.SourcesOf(collection, now).Contains(id), snapshot.WithheldOf(collection, now).Contains(id));
        }

        (await AtAsync(source, day.AddTicks(-1))).ShouldBe((true, false));
        (await AtAsync(source, day)).ShouldBe((false, true));
        // Never approved: ninety days after the mark.
        await Sql.ExecuteAsync(AdminRole, Set(never, "\"ClosedAt\" = '2026-12-01T00:00:00Z'"));
        (await AtAsync(never, day.AddTicks(-1))).ShouldBe((true, false));
        (await AtAsync(never, day)).ShouldBe((false, true));
        // Taken out: from that moment.
        await Sql.ExecuteAsync(AdminRole, Set(never, "\"WithheldAt\" = '2026-12-05T00:00:00Z', \"WithheldBy\" = 'platform'"));
        (await AtAsync(never, day.AddDays(-86).AddTicks(-1))).ShouldBe((true, false));
        (await AtAsync(never, day.AddDays(-86))).ShouldBe((false, true));
        await Sql.ExecuteAsync(AdminRole, Set(source, Approved("now() + interval '1 year'", "a.example")));
        (await AtAsync(source, day)).ShouldBe((true, false));
    }

    [Fact]
    public async Task The_migration_leaves_a_closed_source_waiting_with_its_content_and_rolls_back()
    {
        await using var own = new RagDatabase(database);
        await own.StartWithoutMigrationsAsync();
        await using var db = TestPostgres.Context(own.Connection(Migrator));
        var migrator = db.GetService<IMigrator>();
        await migrator.MigrateAsync(Before, Ct);
        var superuser = own.Connection(null);
        var source = await SeedAsync(superuser);

        await RagDatabaseMigrator.MigrateAsync(db, RolesSqlPath, Ct);
        (await Sql.ScalarAsync<bool>(own.Connection(Admin), $"""
            SELECT "Closed" AND "ApprovedAt" IS NULL AND "ApprovedUntil" IS NULL AND "WithheldAt" IS NULL AND "ApprovedHosts" = '{"{}"}' AND "ReservedHosts" = '{"{}"}' AND "State" = 'active' FROM config."Sources" WHERE "Id" = '{source}'
            """)).ShouldBeTrue();
        await Sql.ExecuteAsync(own.Connection(Admin), Set(source, Approved()));

        await migrator.MigrateAsync(Before, Ct);
        (await Sql.ScalarAsync<long>(superuser, """
            SELECT (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'config' AND column_name IN ('ApprovedUntil', 'ReservedHosts', 'WithheldAt'))
                 + (SELECT count(*) FROM pg_proc WHERE proname IN ('rag_release_reserved_hosts', 'rag_withheld_guard'))
            """)).ShouldBe(0);
    }
}
