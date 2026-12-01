using Microsoft.Extensions.Logging;
using Npgsql;
using Kalla.Infrastructure.Access;

namespace Kalla.Tools;

/// <summary>
/// kalla-api: the registry from the policy snapshot the config monitor keeps (tools design §4.1), rebuilt only when the
/// snapshot carries another tool catalog, so an unrelated config change keeps the version the pool's clients belong to.
/// </summary>
public sealed class PolicySnapshotToolRegistrySource(IPolicySnapshotSource snapshots) : IToolRegistrySource
{
    private ToolRegistrySnapshot _current = ToolRegistrySnapshot.Empty;

    public ValueTask<ToolRegistrySnapshot> GetAsync(CancellationToken cancellationToken)
    {
        var snapshot = snapshots.Current;
        var current = Volatile.Read(ref _current);
        if (!ReferenceEquals(current.Catalog, snapshot.ToolCatalog))
        {
            current = new ToolRegistrySnapshot(snapshot.Version, snapshot.ToolCatalog);
            Volatile.Write(ref _current, current);
        }

        return ValueTask.FromResult(current);
    }
}

/// <summary>
/// kalla-admin, which applies no outbox: the tool catalog read at the current config version, again whenever the version
/// moved (the admin's tool traffic, discovery, connection tests and drift polling, is rare enough to reconnect then).
/// </summary>
public sealed class DatabaseToolRegistrySource(NpgsqlDataSource dataSource, ILogger<DatabaseToolRegistrySource> logger) : IToolRegistrySource, IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private (long Version, ToolRegistrySnapshot Registry) _current = (-1, ToolRegistrySnapshot.Empty);

    public async ValueTask<ToolRegistrySnapshot> GetAsync(CancellationToken cancellationToken)
    {
        await using var connection = await dataSource.OpenConnectionAsync(cancellationToken);
        await using (var version = new NpgsqlCommand("""SELECT "Version" FROM config."ConfigVersion" WHERE "Id" = 1""", connection))
        {
            var current = (long)(await version.ExecuteScalarAsync(cancellationToken))!;
            if (current == _current.Version)
            {
                return _current.Registry;
            }
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, cancellationToken);
            long at;
            await using (var version = new NpgsqlCommand("""SELECT "Version" FROM config."ConfigVersion" WHERE "Id" = 1""", connection, transaction))
            {
                at = (long)(await version.ExecuteScalarAsync(cancellationToken))!;
            }

            if (at != _current.Version)
            {
                var catalog = await ToolCatalogReader.ReadAsync(connection, transaction, logger, cancellationToken);
                _current = (at, new ToolRegistrySnapshot(at, catalog));
            }

            await transaction.CommitAsync(cancellationToken);
            return _current.Registry;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();
}
