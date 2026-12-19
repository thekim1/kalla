using System.Text.Json;
using Kalla.ServiceDefaults;
using Npgsql;
using NpgsqlTypes;

namespace Kalla.Infrastructure.Persistence;

/// <summary>
/// <c>config."ServiceInstances"</c> (K-1, the health page): each service upserts its own row. The heartbeat is the database's
/// clock, the one the page judges <i>silent</i> by. The row rule of the migration lets a role write only rows whose
/// <c>Role</c> is its own (<see cref="ServiceRoles"/>), so another role's instance id fails here rather than taking its row.
/// </summary>
public sealed class ServiceInstanceStore(NpgsqlDataSource dataSource) : IServiceInstanceStore
{
    private const string UpsertSql = """
        INSERT INTO config."ServiceInstances" ("InstanceId", "Role", "Slot", "BuildVersion", "StartedAt", "LastHeartbeatAt", "Checks")
        VALUES ($1, $2, $3, $4, $5, now(), $6)
        ON CONFLICT ("InstanceId") DO UPDATE SET "Slot" = excluded."Slot", "BuildVersion" = excluded."BuildVersion",
            "LastHeartbeatAt" = now(), "Checks" = excluded."Checks"
        """;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task WriteAsync(ServiceInstanceBeat beat, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(beat);
        await using var command = dataSource.CreateCommand(UpsertSql);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = beat.InstanceId });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = beat.Role });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = beat.Slot });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = beat.BuildVersion });
        command.Parameters.Add(new NpgsqlParameter<DateTimeOffset> { TypedValue = beat.StartedAt });
        command.Parameters.Add(new NpgsqlParameter<string> { TypedValue = JsonSerializer.Serialize(beat.Checks, Json), NpgsqlDbType = NpgsqlDbType.Jsonb });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
