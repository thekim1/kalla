using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Kalla.Infrastructure.Persistence;
using Kalla.ServiceDefaults;
using static Kalla.TestKit.RagDatabase;

namespace Kalla.IntegrationTests;

/// <summary>
/// The health page's heartbeats (K-1; proposal health-page, *The design* 1 and 4) against the production roles: the writer
/// puts this service's readiness checks in its own row of <c>config."ServiceInstances"</c> and refreshes it, without
/// exception text; a role writes only rows of its own role and kalla-admin reads them all; the config retention step removes
/// rows silent for more than 24 hours and keeps the others.
/// </summary>
[Collection(RagDatabaseGroup.Name)]
public sealed class ServiceInstancesTests(RagDatabaseFixture database)
{
    private const string Secret = "Host=10.1.2.3;Password=hunter2";

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_heartbeat_writes_and_refreshes_its_row_with_the_checks_and_no_exception_text()
    {
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddHealthChecks()
            .AddCheck("config", () => HealthCheckResult.Healthy())
            .AddCheck("clamav", () => HealthCheckResult.Degraded("ClamAV signatures are older than 48 hours."))
            .AddCheck("broken", () => throw new InvalidOperationException(Secret))
            .Services.BuildServiceProvider();
        await using var worker = NpgsqlDataSource.Create(database.Connection(Worker));
        var identity = new ServiceInstanceIdentity(ServiceRoles.Worker, "kalla-worker", "1.2.3+abc", DateTimeOffset.UtcNow.AddMinutes(-1));
        var heartbeat = new ServiceInstanceHeartbeat(services.GetRequiredService<HealthCheckService>(), new ServiceInstanceStore(worker), identity,
            TimeProvider.System, NullLogger<ServiceInstanceHeartbeat>.Instance);

        await heartbeat.WriteOnceAsync(Ct);
        var first = await RowAsync(identity.InstanceId);
        first.Role.ShouldBe(ServiceRoles.Worker);
        first.Slot.ShouldBe("kalla-worker");
        first.BuildVersion.ShouldBe("1.2.3+abc");
        first.StartedAt.ShouldBe(identity.StartedAt, TimeSpan.FromMilliseconds(1));
        first.LastHeartbeatAt.ShouldBeGreaterThan(DateTimeOffset.UtcNow.AddMinutes(-1));
        var checks = JsonSerializer.Deserialize<List<ServiceCheck>>(first.Checks, Json)!;
        checks.ShouldBe(
        [
            new("broken", "unhealthy", "The check failed (InvalidOperationException)."),
            new("clamav", "degraded", "ClamAV signatures are older than 48 hours."),
            new("config", "healthy", null),
        ]);
        first.Checks.ShouldNotContain("hunter2");
        first.Checks.ShouldNotContain("10.1.2.3");

        await Task.Delay(20, Ct);
        await heartbeat.WriteOnceAsync(Ct);
        var second = await RowAsync(identity.InstanceId);
        second.LastHeartbeatAt.ShouldBeGreaterThan(first.LastHeartbeatAt);
        second.StartedAt.ShouldBe(first.StartedAt);
        (await Sql.ScalarAsync<long>(database.Connection(null),
            $"""SELECT count(*) FROM config."ServiceInstances" WHERE "InstanceId" = '{identity.InstanceId}'""")).ShouldBe(1);
    }

    [Fact]
    public void A_description_is_kept_on_one_line_and_cut_short_and_the_slot_names_the_deployments_instance()
    {
        var report = new HealthReport(new Dictionary<string, HealthReportEntry>
        {
            ["long"] = new(HealthStatus.Degraded, new string('a', 298) + "😀 and more", TimeSpan.Zero, null, null),
            ["lines"] = new(HealthStatus.Healthy, "first\nsecond\u001b[31m", TimeSpan.Zero, null, null),
            ["slow"] = new(HealthStatus.Unhealthy, "A timeout occurred while running check.", TimeSpan.Zero, new OperationCanceledException(Secret), null),
        }, TimeSpan.Zero);

        var checks = ServiceInstanceHeartbeat.ChecksOf(report).ToDictionary(c => c.Name);

        checks["long"].Description.ShouldBe(new string('a', 298) + "…"); // not half of the surrogate pair
        checks["lines"].Description.ShouldBe("first second [31m");
        checks["slow"].ShouldBe(new ServiceCheck("slow", "unhealthy", "The check timed out."));

        ServiceInstanceIdentity.SlotFrom(Configuration(("OTEL_SERVICE_INSTANCE_ID", "kalla-api-b"), ("OTEL_SERVICE_NAME", "kalla-api"))).ShouldBe("kalla-api-b");
        ServiceInstanceIdentity.SlotFrom(Configuration(("OTEL_SERVICE_INSTANCE_ID", " "), ("OTEL_SERVICE_NAME", "kalla-api"))).ShouldBe("kalla-api");
        ServiceInstanceIdentity.SlotFrom(Configuration()).ShouldBe(Environment.MachineName);

        static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
            new ConfigurationBuilder()
                .AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();
    }

    [Fact]
    public async Task A_role_writes_only_its_own_rows_and_only_the_admin_reads_them_all()
    {
        var (api, admin, worker) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await WriteAsync(Api, api, ServiceRoles.Api);
        await WriteAsync(Admin, admin, ServiceRoles.Admin);
        await WriteAsync(Worker, worker, ServiceRoles.Worker);

        // Another role's name in a new row, or another role's instance id, is refused (the row rule's WITH CHECK and USING).
        await Should.ThrowAsync<PostgresException>(() => WriteAsync(Api, Guid.CreateVersion7(), ServiceRoles.Worker));
        await Should.ThrowAsync<PostgresException>(() => WriteAsync(Worker, Guid.CreateVersion7(), ServiceRoles.Admin));
        await Should.ThrowAsync<PostgresException>(() => WriteAsync(Admin, Guid.CreateVersion7(), ServiceRoles.Api));
        await Should.ThrowAsync<PostgresException>(() => WriteAsync(Api, worker, ServiceRoles.Api));
        await Should.ThrowAsync<PostgresException>(() => WriteAsync(Admin, worker, ServiceRoles.Admin));

        // An UPDATE does not see the other role's row, and none of them can rename its own row into another role's.
        var ids = $"'{api}', '{admin}', '{worker}'";
        await Sql.ExecuteAsync(database.Connection(Api), $"""UPDATE config."ServiceInstances" SET "Slot" = 'taken' WHERE "InstanceId" IN ({ids})""");
        await Sql.ExecuteAsync(database.Connection(Admin), $"""UPDATE config."ServiceInstances" SET "Slot" = 'taken' WHERE "InstanceId" IN ({ids}) AND "Role" <> 'kalla_admin'""");
        (await Sql.ListAsync(database.Connection(null), $"""SELECT "Slot" FROM config."ServiceInstances" WHERE "InstanceId" IN ('{admin}', '{worker}') ORDER BY 1"""))
            .ShouldBe(["slot", "slot"]);
        (await Sql.ScalarAsync<string>(database.Connection(null), $"""SELECT "Slot" FROM config."ServiceInstances" WHERE "InstanceId" = '{api}'""")).ShouldBe("taken");
        await Sql.ShouldBeDeniedAsync(database.Connection(Worker), $"""UPDATE config."ServiceInstances" SET "Role" = 'kalla_api' WHERE "InstanceId" = '{worker}'""");

        // No role deletes, not even its own row: the retention step does.
        foreach (var role in new[] { Api, Admin, Worker })
        {
            await Sql.ShouldBeDeniedAsync(database.Connection(role), """DELETE FROM config."ServiceInstances" """);
        }

        (await Sql.ListAsync(database.Connection(Api), $"""SELECT "Role" FROM config."ServiceInstances" WHERE "InstanceId" IN ({ids})""")).ShouldBe([ServiceRoles.Api]);
        (await Sql.ListAsync(database.Connection(Worker), $"""SELECT "Role" FROM config."ServiceInstances" WHERE "InstanceId" IN ({ids})""")).ShouldBe([ServiceRoles.Worker]);
        (await Sql.ListAsync(database.Connection(Admin), $"""SELECT "Role" FROM config."ServiceInstances" WHERE "InstanceId" IN ({ids}) ORDER BY 1"""))
            .ShouldBe([ServiceRoles.Admin, ServiceRoles.Api, ServiceRoles.Worker]);
    }

    [Fact]
    public async Task The_retention_step_removes_rows_silent_for_more_than_24_hours_and_keeps_the_others()
    {
        var (gone, quiet, live) = (Guid.CreateVersion7(), Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(null), $"""
            INSERT INTO config."ServiceInstances" ("InstanceId", "Role", "Slot", "BuildVersion", "StartedAt", "LastHeartbeatAt", "Checks")
            VALUES ('{gone}', 'kalla_api', 'kalla-api-b', '1', now() - interval '3 days', now() - interval '24 hours 1 minute', '[]'),
                   ('{quiet}', 'kalla_api', 'kalla-api', '1', now() - interval '3 days', now() - interval '23 hours 59 minutes', '[]'),
                   ('{live}', 'kalla_worker', 'kalla-worker', '1', now() - interval '3 days', now(), '[]')
            """);

        await Sql.ExecuteAsync(database.Connection(Admin), "SELECT config.rag_retention_config_step(1000)");

        (await Sql.ListAsync(database.Connection(null), $"""
            SELECT "InstanceId"::text FROM config."ServiceInstances" WHERE "InstanceId" IN ('{gone}', '{quiet}', '{live}')
            """)).ShouldBe([quiet.ToString(), live.ToString()], ignoreOrder: true); // v7 ids of one millisecond sort at random
    }

    private async Task WriteAsync(string role, Guid instanceId, string rowRole)
    {
        await using var dataSource = NpgsqlDataSource.Create(database.Connection(role));
        await new ServiceInstanceStore(dataSource).WriteAsync(
            new ServiceInstanceBeat(instanceId, rowRole, "slot", "1.0.0", DateTimeOffset.UtcNow, [new ServiceCheck("config", "healthy", null)]), Ct);
    }

    private async Task<Row> RowAsync(Guid instanceId)
    {
        await using var connection = new NpgsqlConnection(database.Connection(Admin));
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand("""
            SELECT "Role", "Slot", "BuildVersion", "StartedAt", "LastHeartbeatAt", "Checks"::text FROM config."ServiceInstances" WHERE "InstanceId" = $1
            """, connection) { Parameters = { new NpgsqlParameter<Guid> { TypedValue = instanceId } } };
        await using var reader = await command.ExecuteReaderAsync(Ct);
        (await reader.ReadAsync(Ct)).ShouldBeTrue();
        return new Row(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetFieldValue<DateTimeOffset>(3),
            reader.GetFieldValue<DateTimeOffset>(4), reader.GetString(5));
    }

    private sealed record Row(string Role, string Slot, string BuildVersion, DateTimeOffset StartedAt, DateTimeOffset LastHeartbeatAt, string Checks);
}
