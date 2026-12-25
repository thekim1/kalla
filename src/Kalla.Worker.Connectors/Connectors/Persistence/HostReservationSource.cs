using Npgsql;
using Kalla.Infrastructure.Config;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Egress;

namespace Kalla.Worker.Connectors.Persistence;

/// <summary>
/// The closed sources' hosts (connectors design §7), read once per config version: a change is announced to every worker at its commit and
/// polled for every 2 seconds besides (<see cref="ConfigVersionMonitor"/>), so that is how old a reading can be while the database answers. A
/// reading that fails leaves the version unconfirmed, and without a confirmed version no job starts. An approval's end needs no reading. A page
/// that was being fetched when its host was approved for another source is stored as it was asked for: its source may still ask then.
/// </summary>
public sealed class HostReservationSource(JobDatabase database) : IHostReservationSource, IConfigChangeHandler
{
    private const string ReadSql = """
        SELECT "Id", "Settings"::text, "Readers", "ApprovedHosts", "ApprovedMethod", "ApprovedReaders", "ApprovedUntil", "ReservedHosts", "DeletedAt" IS NOT NULL,
               "ClosedAt", "WithheldAt"
        FROM config."Sources" WHERE "Closed"
        """;

    private volatile HostReservations? _current;

    public HostReservations Current => _current ?? throw new InvalidOperationException("The reserved hosts have not been read yet.");

    public async Task ApplyAsync(ConfigChange change, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (_current is not null && !change.Affects("Sources"))
        {
            return;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        _current = await ReadAsync(connection, null, cancellationToken);
    }

    /// <summary>The rows as they are now, in <paramref name="transaction"/> when given: for a pass that decides on many sources.</summary>
    public static async Task<HostReservations> ReadAsync(NpgsqlConnection connection, NpgsqlTransaction? transaction, CancellationToken cancellationToken)
    {
        var rows = new List<ClosedSourceRow>();
        await using var command = new NpgsqlCommand(ReadSql, connection, transaction);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ClosedSourceRow(reader.GetGuid(0), reader.GetString(1), Db.String(reader, 2),
                new SourceApproval(reader.GetFieldValue<string[]>(3), Db.String(reader, 4), Db.String(reader, 5), Db.Nullable<DateTimeOffset>(reader, 6),
                    Db.Nullable<DateTimeOffset>(reader, 9), Db.Nullable<DateTimeOffset>(reader, 10)),
                reader.GetFieldValue<string[]>(7), reader.GetBoolean(8)));
        }

        return new HostReservations(rows);
    }
}
