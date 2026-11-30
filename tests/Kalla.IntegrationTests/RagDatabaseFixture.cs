using Npgsql;
using Kalla.TestKit;

namespace Kalla.IntegrationTests;

/// <summary>
/// One ragdb with the production roles for every test class of the collection, and the one container of the classes that
/// need a database of their own (<c>new RagDatabase(container)</c>, <see cref="FreshRagDatabaseFixture"/>).
/// </summary>
public sealed class RagDatabaseFixture() : RagDatabase(templates: true), IAsyncLifetime;

/// <summary>A migrated database of the test class's own on the collection's container, for a class that looks at whole tables.</summary>
public sealed class FreshRagDatabaseFixture(RagDatabaseFixture container) : RagDatabase(container), IAsyncLifetime;

[CollectionDefinition(Name)]
public sealed class RagDatabaseGroup : ICollectionFixture<RagDatabaseFixture>
{
    public const string Name = "ragdb";
}

/// <summary>Small ADO.NET helpers: each call opens its own connection, as a separate service request would.</summary>
internal static class Sql
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }

    public static async Task<T> ScalarAsync<T>(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        var value = await command.ExecuteScalarAsync(Ct);
        return value is DBNull or null ? default! : (T)value;
    }

    public static async Task<List<string>> ListAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var values = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            values.Add(reader.GetString(0));
        }

        return values;
    }

    public static async Task ShouldBeDeniedAsync(string connectionString, string sql)
    {
        var error = await Should.ThrowAsync<PostgresException>(() => ExecuteAsync(connectionString, sql));
        error.SqlState.ShouldBe(PostgresErrorCodes.InsufficientPrivilege);
    }
}
