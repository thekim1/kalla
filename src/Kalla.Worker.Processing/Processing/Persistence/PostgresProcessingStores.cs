using Npgsql;
using Pgvector;
using Kalla.Domain;
using Kalla.Infrastructure.Jobs;
using static Kalla.Worker.Processing.Persistence.Vectors;

namespace Kalla.Worker.Processing.Persistence;

/// <summary>
/// Vectors go to Postgres in pgvector's binary form, as a <c>vector[]</c> parameter (<see cref="Pgvector.Vector"/>; the
/// data source maps the type, <c>AddRagDatabase</c>): the <c>vector</c> columns are not in the EF model. As text
/// (<c>'[1,2,3]'::vector</c>) 1,000 vectors of 1,024 floats took 178 ms and 111 MB of strings; binary takes 20 ms (#764).
/// They are read back as <c>real[]</c>.
/// </summary>
public static class Vectors
{
    /// <summary>The first row of a read, or null.</summary>
    public static T? First<T>(IReadOnlyList<T> rows) where T : class => rows.Count > 0 ? rows[0] : null;

    /// <summary><paramref name="vector"/> as the parameter value; the floats are not copied when it is an array.</summary>
    public static Vector Of(IReadOnlyList<float> vector) => new(vector as float[] ?? [.. vector]);
}

/// <summary><see cref="INodeOutputStore"/> over <c>content."NodeOutputs"</c> (engine design §8).</summary>
public sealed class PostgresNodeOutputStore(JobDatabase database) : INodeOutputStore
{
    private const string FindSql = """
        SELECT "CacheKey", "Classification", "NodeType", "NodeVersion", "ParamsHash", "InputHash", "OutputHash", "BlobPath", "IsParseOutput",
               "CreatedAt", "LastUsedAt"
        FROM content."NodeOutputs" WHERE "CacheKey" = $1
        """;

    private const string AddSql = """
        INSERT INTO content."NodeOutputs" ("CacheKey", "Classification", "NodeType", "NodeVersion", "ParamsHash", "InputHash", "OutputHash",
                                          "BlobPath", "IsParseOutput", "CreatedAt", "LastUsedAt")
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
        ON CONFLICT ("CacheKey") DO NOTHING
        """;

    private const string TouchSql = """
        UPDATE content."NodeOutputs" SET "LastUsedAt" = $2 WHERE "CacheKey" = $1 AND "LastUsedAt" < $2 - interval '1 day'
        """;

    public async Task<NodeOutputRecord?> FindAsync(byte[] cacheKey, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(FindSql, connection) { Parameters = { Db.P(cacheKey) } };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new NodeOutputRecord(reader.GetFieldValue<byte[]>(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3),
            reader.GetFieldValue<byte[]>(4), reader.GetFieldValue<byte[]>(5), reader.GetFieldValue<byte[]>(6), reader.GetString(7), reader.GetBoolean(8),
            reader.GetFieldValue<DateTimeOffset>(9), reader.GetFieldValue<DateTimeOffset>(10));
    }

    public async Task<bool> TryAddAsync(NodeOutputRecord output, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(output);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = Add(output, connection, null);
        return await command.ExecuteNonQueryAsync(cancellationToken) == 1;
    }

    public async Task TouchAsync(byte[] cacheKey, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(TouchSql, connection) { Parameters = { Db.P(cacheKey), Db.P(now.ToUniversalTime()) } };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>The insert as a command on the caller's connection, so the engine writes the rows in its segment commit.</summary>
    public static NpgsqlCommand Add(NodeOutputRecord output, NpgsqlConnection connection, NpgsqlTransaction? transaction) =>
        new(AddSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(output.CacheKey), Db.P(output.Classification), Db.P(output.NodeType), Db.P(output.NodeVersion), Db.P(output.ParamsHash),
                Db.P(output.InputHash), Db.P(output.OutputHash), Db.P(output.BlobPath), Db.P(output.IsParseOutput),
                Db.P(output.CreatedAt.ToUniversalTime()), Db.P(output.LastUsedAt.ToUniversalTime()),
            },
        };
}

/// <summary><see cref="IEmbeddingProfileStore"/> over <c>config."EmbeddingProfiles"</c>; the canary vector is read as <c>real[]</c>.</summary>
public sealed class PostgresEmbeddingProfileStore(JobDatabase database) : IEmbeddingProfileStore
{
    private const string Columns = """
        "Id", "Name", "GatewayModel", "Dimensions", "MaxInputTokens", "MaxResidency", "Distance", "CanaryText", "CanaryEmbedding"::real[],
        "IsDefault", "State", "RequestDimensions", "CanaryCheckedAt", "CanarySimilarity"
        """;

    public async Task<EmbeddingProfileRecord?> GetAsync(Guid profileId, CancellationToken cancellationToken) =>
        First(await ReadAsync($"""SELECT {Columns} FROM config."EmbeddingProfiles" WHERE "Id" = $1""", profileId, cancellationToken));

    public Task<IReadOnlyList<EmbeddingProfileRecord>> ActiveAsync(CancellationToken cancellationToken) =>
        ReadAsync($"""SELECT {Columns} FROM config."EmbeddingProfiles" WHERE "State" = 'active' ORDER BY "Name" """, null, cancellationToken);

    private async Task<IReadOnlyList<EmbeddingProfileRecord>> ReadAsync(string sql, Guid? id, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        if (id is { } value)
        {
            command.Parameters.Add(Db.P(value));
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var profiles = new List<EmbeddingProfileRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            if (!ResidencyCeiling.TryParse(reader.GetString(5), out var residency))
            {
                continue;
            }

            profiles.Add(new EmbeddingProfileRecord(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetInt32(4), residency)
            {
                Distance = reader.GetString(6),
                CanaryText = Db.String(reader, 7),
                CanaryEmbedding = reader.IsDBNull(8) ? null : reader.GetFieldValue<float[]>(8),
                IsDefault = reader.GetBoolean(9),
                State = reader.GetString(10),
                RequestDimensions = reader.GetBoolean(11),
                CanaryCheckedAt = reader.IsDBNull(12) ? null : reader.GetFieldValue<DateTimeOffset>(12),
                CanarySimilarity = reader.IsDBNull(13) ? null : reader.GetFloat(13),
            });
        }

        return profiles;
    }
}

/// <summary><see cref="IEmbeddingCache"/> over <c>content."EmbeddingCache"</c> (processing design §11); hashes are hex here, <c>bytea</c> there.</summary>
public sealed class PostgresEmbeddingCache(JobDatabase database) : IEmbeddingCache
{
    private const string GetSql = """
        SELECT "TextHash", "Embedding"::real[] FROM content."EmbeddingCache"
        WHERE "Classification" = $1 AND "EmbeddingProfileId" = $2 AND "TextHash" = ANY($3)
        """;

    private const string PutSql = """
        INSERT INTO content."EmbeddingCache" ("Classification", "EmbeddingProfileId", "TextHash", "Embedding", "LastUsedAt")
        SELECT $1, $2, u.h, u.e, $5 FROM unnest($3::bytea[], $4::vector[]) AS u(h, e)
        ON CONFLICT ("Classification", "EmbeddingProfileId", "TextHash") DO NOTHING
        """;

    private const string TouchSql = """
        UPDATE content."EmbeddingCache" SET "LastUsedAt" = $4
        WHERE "Classification" = $1 AND "EmbeddingProfileId" = $2 AND "TextHash" = ANY($3) AND "LastUsedAt" < $4 - interval '1 day'
        """;

    public async Task<IReadOnlyDictionary<string, float[]>> GetAsync(string classification, Guid profileId, IReadOnlyCollection<string> textHashes,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(textHashes);
        var vectors = new Dictionary<string, float[]>(StringComparer.Ordinal);
        if (textHashes.Count == 0)
        {
            return vectors;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(GetSql, connection)
        {
            Parameters = { Db.P(classification), Db.P(profileId), Db.P(textHashes.Select(Db.Bytes).ToArray()) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            vectors[Db.Hex(reader.GetFieldValue<byte[]>(0))] = reader.GetFieldValue<float[]>(1);
        }

        return vectors;
    }

    /// <summary>
    /// The guard <c>content.rag_lock_profile_if_unchanged</c> and the insert in one transaction: the profile row is held FOR SHARE
    /// until the rows commit, so an admin save (FOR UPDATE, then <c>content.rag_reset_profile</c>, which deletes the profile's
    /// cache) either waits and deletes them, or commits first and nothing is written here. The cache is keyed by profile id,
    /// not model, so a vector cached after the change would come back on the retry under the new model (#559 review).
    /// </summary>
    public async Task PutAsync(string classification, EmbeddingProfileRecord embeddedWith, IReadOnlyDictionary<string, float[]> vectors, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(embeddedWith);
        ArgumentNullException.ThrowIfNull(vectors);
        if (vectors.Count == 0)
        {
            return;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var guard = new NpgsqlCommand("SELECT content.rag_lock_profile_if_unchanged($1, $2, $3, $4)", connection, transaction)
        {
            Parameters = { Db.P(embeddedWith.Id), Db.P(embeddedWith.GatewayModel), Db.P(embeddedWith.Dimensions), Db.P(embeddedWith.RequestDimensions) },
        })
        {
            if (await guard.ExecuteScalarAsync(cancellationToken) is not true)
            {
                await transaction.RollbackAsync(cancellationToken);
                return;
            }
        }

        await using (var command = new NpgsqlCommand(PutSql, connection, transaction)
        {
            Parameters =
            {
                Db.P(classification), Db.P(embeddedWith.Id), Db.P(vectors.Keys.Select(Db.Bytes).ToArray()),
                Db.P(vectors.Values.Select(v => Of(v)).ToArray()), Db.P(now.ToUniversalTime()),
            },
        })
        {
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task TouchAsync(string classification, Guid profileId, IReadOnlyCollection<string> textHashes, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(textHashes);
        if (textHashes.Count == 0)
        {
            return;
        }

        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(TouchSql, connection)
        {
            Parameters = { Db.P(classification), Db.P(profileId), Db.P(textHashes.Select(Db.Bytes).ToArray()), Db.P(now.ToUniversalTime()) },
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}

/// <summary><see cref="IParseObservationStore"/> over <c>content."ParseObservations"</c>.</summary>
public sealed class PostgresParseObservationStore(JobDatabase database) : IParseObservationStore
{
    private const string AddSql = """
        INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score",
                                                "Metrics", "ObservedAt")
        VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9::jsonb, $10)
        ON CONFLICT ("Id") DO NOTHING
        """;

    public async Task AddAsync(ParseObservationRecord observation, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(observation);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(AddSql, connection)
        {
            Parameters =
            {
                Db.P(observation.Id), Db.P(observation.Classification), Db.P(observation.DocumentId), Db.P(observation.Domain),
                Db.P(observation.PathPattern), Db.P(observation.DocumentType), Db.P(observation.Strategy), Db.P(observation.Score),
                Db.P(observation.Metrics), Db.P(observation.ObservedAt.ToUniversalTime()),
            },
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
