using Npgsql;

namespace Kalla.Infrastructure.Jobs;

/// <summary>
/// The lock between the admin's commit of uploaded files and the worker's blob purge (data-model §9). A commit finds a slot's bytes in the
/// store (an earlier version put back, a deleted file restored) and leaves them there for its sync, and the purge asks whether anything uses
/// a slot's bytes and removes them. The commit holds its slots from before it looks in the store until its sync job is written; the purge
/// takes the slots of its batch before it asks. So the purge sees the job, or the commit sees that the bytes are gone. Advisory locks of the
/// transaction, one per slot, taken in one order.
/// </summary>
public static class UploadSlotLock
{
    /// <summary>The seed of the slots' lock keys.</summary>
    public const long LockKey = 0x5241_4730_0004;

    private const string HoldSql = """SELECT pg_advisory_xact_lock_shared(hashtextextended(s, $2)) FROM unnest($1::text[]) AS s""";

    private const string TakeSql = """SELECT pg_advisory_xact_lock(hashtextextended(s, $2)) FROM unnest($1::text[]) AS s""";

    /// <summary>Holds the slots until the result is disposed: for a commit whose job is written on another connection.</summary>
    public static async Task<IAsyncDisposable> HoldAsync(JobDatabase database, IEnumerable<Guid> slots, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(database);
        var connection = await database.OpenAsync(cancellationToken);
        try
        {
            await HoldAsync(connection, await connection.BeginTransactionAsync(cancellationToken), slots, cancellationToken);
            // Disposing the connection rolls the transaction back, and with it the locks.
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>Holds the slots to the end of the caller's transaction.</summary>
    public static Task HoldAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IEnumerable<Guid> slots, CancellationToken cancellationToken) =>
        LockAsync(HoldSql, connection, transaction, slots, cancellationToken);

    /// <summary>Takes the slots from every commit, to the end of the caller's transaction: the purge.</summary>
    public static Task TakeAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, IEnumerable<Guid> slots, CancellationToken cancellationToken) =>
        LockAsync(TakeSql, connection, transaction, slots, cancellationToken);

    private static async Task LockAsync(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, IEnumerable<Guid> slots, CancellationToken cancellationToken)
    {
        string[] ids = [.. slots.Select(s => s.ToString("D")).Distinct().Order(StringComparer.Ordinal)];
        if (ids.Length == 0)
        {
            return;
        }

        await using var command = new NpgsqlCommand(sql, connection, transaction) { Parameters = { JobDatabase.Parameter(ids), JobDatabase.Parameter(LockKey) } };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
