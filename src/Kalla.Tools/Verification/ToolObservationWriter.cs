using Npgsql;
using NpgsqlTypes;

namespace Kalla.Tools.Verification;

/// <summary>
/// A row of <c>audit."ToolDefinitionObservations"</c> (data-model §2.4; tools design §4.4); its <c>ObservedAt</c> is the database's
/// clock, the one the admin's approvals are written with, and never before the tool's newest approval, as that clock can step back:
/// the drift check counts only what was observed after the approval (#1578).
/// </summary>
public sealed record ToolObservation(Guid ToolServerId, Guid? ToolId, string? ToolName, string Kind, byte[]? ObservedHash, string? Definition);

/// <summary>Where the verifier records what it saw; the database in the services, a list in tests.</summary>
public interface IToolObservationWriter
{
    Task WriteAsync(ToolObservation observation, CancellationToken cancellationToken);
}

/// <summary>Inserts the row with the process's own role (<c>kalla_api</c> or <c>kalla_admin</c> may insert, data-model §1.2).</summary>
public sealed class NpgsqlToolObservationWriter(NpgsqlDataSource dataSource) : IToolObservationWriter
{
    public async Task WriteAsync(ToolObservation observation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(observation);
        await using var command = dataSource.CreateCommand("""
            INSERT INTO audit."ToolDefinitionObservations" ("ToolServerId", "ToolId", "ToolName", "Kind", "ObservedHash", "Definition", "ObservedAt")
            VALUES ($1, $2, $3, $4, $5, $6, greatest(clock_timestamp(),
                (SELECT max(a."ApprovedAt") FROM config."ToolApprovals" a JOIN config."ToolDefinitions" d ON d."Id" = a."ToolDefinitionId"
                 WHERE d."ToolId" = $2) + interval '1 microsecond'))
            """);
        command.Parameters.Add(new NpgsqlParameter { Value = observation.ToolServerId });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)observation.ToolId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
        // A name over the MCP limit (128) is cut: the row is evidence, and a longer one would lose it.
        var name = observation.ToolName is { Length: > Domain.Entities.Tool.MaxName } longName ? longName[..Domain.Entities.Tool.MaxName] : observation.ToolName;
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)name ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        command.Parameters.Add(new NpgsqlParameter { Value = observation.Kind });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)observation.ObservedHash ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bytea });
        command.Parameters.Add(new NpgsqlParameter { Value = (object?)observation.Definition ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Jsonb });
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
