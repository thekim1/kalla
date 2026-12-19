using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Kalla.Domain.Admin;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using Kalla.AdminApi.Health;
using Kalla.AdminApi.Home;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// <c>GET /api/platform/health</c> (Platform → Health, K-1) on the migrated database: platform admins only, the rows the
/// services wrote judged by the database's clock, Postgres's last migration, and Home's item for a platform admin only.
/// The class owns <c>config."ServiceInstances"</c> of its collection's database and empties it before each test.
/// </summary>
[Collection(AdminDatabaseGroup7.Name)]
public sealed class PlatformHealthEndpointTests(AdminDatabaseFixture database, AdminHost host) : IClassFixture<AdminHost>, IAsyncLifetime
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => await ExecuteAsync("""DELETE FROM config."ServiceInstances" """);

    public ValueTask DisposeAsync() => default;

    private async Task ExecuteAsync(string sql, params object[] values)
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = value });
        }

        await command.ExecuteNonQueryAsync(Ct);
    }

    /// <summary>A row as a service writes it, its heartbeat <paramref name="secondsAgo"/> before the database's now.</summary>
    private Task<Guid> BeatAsync(string role, string slot, string version, int secondsAgo, string checks = """[{"name":"config","status":"healthy","description":null}]""") =>
        BeatAsync(Guid.CreateVersion7(), role, slot, version, secondsAgo, checks);

    private async Task<Guid> BeatAsync(Guid id, string role, string slot, string version, int secondsAgo, string checks)
    {
        await ExecuteAsync("""
            INSERT INTO config."ServiceInstances" ("InstanceId", "Role", "Slot", "BuildVersion", "StartedAt", "LastHeartbeatAt", "Checks")
            VALUES ($1, $2, $3, $4, now() - interval '1 hour', now() - make_interval(secs => $5), $6::jsonb)
            """, id, role, slot, version, (double)secondsAgo, checks);
        return id;
    }

    private static async Task<JsonElement> PartAsync(HttpClient client, string id)
    {
        var health = await client.GetFromJsonAsync<JsonElement>("/api/platform/health", Ct);
        return health.GetProperty("parts").EnumerateArray().Single(p => p.GetProperty("id").GetString() == id);
    }

    [Fact]
    public async Task A_department_admin_and_the_other_roles_get_403()
    {
        foreach (var role in RagRoles.All.Where(r => r != RagRoles.PlatformAdmin))
        {
            using var user = await AdminDatabaseFixture.UserAsync(host.Factory, role, "1000");
            using var response = await user.GetAsync("/api/platform/health", Ct);
            response.StatusCode.ShouldBe(HttpStatusCode.Forbidden, role);
        }
    }

    [Fact]
    public async Task A_platform_admin_sees_each_service_its_state_and_version_and_the_database()
    {
        await BeatAsync(ServiceRoles.Api, "kalla-api", "1.0.0+aaa", 10);
        await BeatAsync(ServiceRoles.Api, "kalla-api-b", "1.1.0+bbb", 10);
        var worker = await BeatAsync(ServiceRoles.Worker, "kalla-worker", "1.1.0+bbb", 5,
            """[{"name":"config","status":"healthy","description":null},{"name":"clamav","status":"unhealthy","description":"ClamAV does not answer."}]""");
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);

        var api = await PartAsync(admin, "kalla_api:kalla-api");
        api.GetProperty("state").GetString().ShouldBe(HealthStates.Healthy);
        api.GetProperty("version").GetString().ShouldBe("1.0.0+aaa");
        api.GetProperty("versionMismatch").GetBoolean().ShouldBeTrue();
        (await PartAsync(admin, "kalla_api:kalla-api-b")).GetProperty("versionMismatch").GetBoolean().ShouldBeTrue();
        var workerPart = await PartAsync(admin, $"kalla_worker:{worker}");
        workerPart.GetProperty("state").GetString().ShouldBe(HealthStates.Healthy);
        workerPart.GetProperty("instances")[0].GetProperty("checks").GetArrayLength().ShouldBe(2);
        var clamav = await PartAsync(admin, "dependency:clamav");
        clamav.GetProperty("state").GetString().ShouldBe(HealthStates.Unhealthy);
        clamav.GetProperty("checks")[0].GetProperty("description").GetString().ShouldBe("ClamAV does not answer.");

        await using var db = TestPostgres.Context(database.Connection(null));
        var last = (await db.Database.GetAppliedMigrationsAsync(Ct)).Last();
        var postgres = await PartAsync(admin, "database:postgres");
        postgres.GetProperty("version").GetString().ShouldBe(last);
        postgres.GetProperty("details").GetProperty("pending").GetString().ShouldBe("0");
        postgres.GetProperty("details").GetProperty("serverVersion").GetString().ShouldNotBeNullOrEmpty();
        (await PartAsync(admin, "gateway:gateway")).GetProperty("kind").GetString().ShouldBe(HealthPartKinds.Gateway);
    }

    [Fact]
    public async Task A_service_without_a_heartbeat_for_two_minutes_is_silent_by_the_databases_clock()
    {
        var live = await BeatAsync(ServiceRoles.Worker, "worker-live", "1.0.0", 115);
        var gone = await BeatAsync(ServiceRoles.Worker, "worker-gone", "1.0.0", 125);
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);

        (await PartAsync(admin, $"kalla_worker:{live}")).GetProperty("state").GetString().ShouldBe(HealthStates.Healthy);
        var silent = await PartAsync(admin, $"kalla_worker:{gone}");
        silent.GetProperty("state").GetString().ShouldBe(HealthStates.Silent);
        silent.GetProperty("attention").GetBoolean().ShouldBeTrue();
    }

    [Fact]
    public async Task Home_raises_a_silent_part_for_a_platform_admin_and_not_for_a_department_admin()
    {
        await BeatAsync(ServiceRoles.Worker, "kalla-worker", "1.0.0", 600);
        using var admin = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.PlatformAdmin);
        using var department = await AdminDatabaseFixture.UserAsync(host.Factory, RagRoles.DepartmentAdmin, "1000");

        static async Task<List<JsonElement>> ItemsAsync(HttpClient client) =>
        [
            .. (await client.GetFromJsonAsync<JsonElement>("/api/overview", Ct)).GetProperty("attention").EnumerateArray()
                .Where(i => i.GetProperty("kind").GetString() == AttentionKinds.PlatformHealth),
        ];

        var item = (await ItemsAsync(admin)).Single();
        item.GetProperty("objectType").GetString().ShouldBe(AttentionObjects.Health);
        item.GetProperty("objectName").GetString().ShouldBe("kalla-worker");
        item.GetProperty("details").GetProperty("state").GetString().ShouldBe(HealthStates.Silent);
        (await ItemsAsync(department)).ShouldBeEmpty();

        // A newer worker replaced it: the gone one stays on the page, silent, and Home no longer names it (the test host has no
        // gateway, whose part is unhealthy and may still raise the item).
        await BeatAsync(ServiceRoles.Worker, "kalla-worker", "1.0.1", 0);
        await ExecuteAsync("""UPDATE config."ServiceInstances" SET "StartedAt" = now() WHERE "BuildVersion" = '1.0.1'""");
        (await ItemsAsync(admin)).ShouldAllBe(i => !i.GetProperty("details").GetProperty("names").GetString()!.Contains("kalla-worker"));
    }
}
