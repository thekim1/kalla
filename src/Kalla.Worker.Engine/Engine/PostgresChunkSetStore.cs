using System.Text.Json;
using Npgsql;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Processing;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Persistence;
using static Kalla.Worker.Processing.Persistence.Vectors;

namespace Kalla.Worker.Engine;

/// <summary>
/// <see cref="IChunkSetStore"/> over <c>content."ChunkSets"</c>, <c>"Chunks"</c> and the clearance columns of
/// <c>"Documents"</c>, for the personal-data lifecycle's clear and sweep paths (processing design §9.5–§9.6). The engine's
/// own write and fenced swap are <see cref="IndexWriter"/>'s; this store's <see cref="SwapAsync"/> is the unfenced
/// state change those paths need.
/// </summary>
internal sealed class PostgresChunkSetStore(JobDatabase database) : IChunkSetStore
{
    private const string SetColumns = """
        "Id", "DocumentId", "PipelineVersionId", "SiteProfileVersionId", "EmbeddingProfileId", "ContentHash", "Classification", "CollectionId",
        "InputHash", "StageKeys"::text, "State", "PiiFlagged", "PiiCounts"::text, "ChunkCount", "CreatedAt", "LiveAt", "SupersededAt", "PiiFlaggedAt",
        "ParseRuleKey"
        """;

    public async Task InsertWritingAsync(ChunkSetRecord set, IReadOnlyList<ChunkRecord> chunks, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(set);
        ArgumentNullException.ThrowIfNull(chunks);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var insert = IndexWriter.InsertSet(set, connection, transaction))
        {
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }

        foreach (var batch in chunks.Chunk(IndexWriter.BatchSize))
        {
            await using var command = IndexWriter.InsertChunks(batch, connection, transaction);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<ChunkSetRecord?> GetAsync(Guid chunkSetId, CancellationToken cancellationToken) =>
        First(await SetsAsync($"""SELECT {SetColumns} FROM content."ChunkSets" WHERE "Id" = $1""", cancellationToken, Db.P(chunkSetId)));

    public async Task<ChunkSetRecord?> GetCurrentAsync(Guid documentId, CancellationToken cancellationToken) =>
        First(await SetsAsync($"""
            SELECT {SetColumns} FROM content."ChunkSets"
            WHERE "Id" = (SELECT "LiveChunkSetId" FROM content."Documents" WHERE "Id" = $1)
            """, cancellationToken, Db.P(documentId)));

    public async Task SwapAsync(Guid chunkSetId, string state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var documentId = await ScalarAsync<Guid>("""SELECT "DocumentId" FROM content."ChunkSets" WHERE "Id" = $1""", connection, transaction, cancellationToken, Db.P(chunkSetId));
        await IndexWriter.SwapInAsync(connection, transaction, documentId, chunkSetId, state, pipelineVersionId: null, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetStateAsync(Guid chunkSetId, string state, DateTimeOffset now, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await IndexWriter.SetStateAsync(connection, transaction, chunkSetId, state, now, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task UpdatePiiAsync(Guid chunkSetId, PiiCounts counts, bool flagged, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE content."ChunkSets" SET "PiiCounts" = $2::jsonb, "PiiFlagged" = $3 WHERE "Id" = $1
            """, connection)
        {
            Parameters = { Db.P(chunkSetId), Db.P(ContractJson.Serialize(counts)), Db.P(flagged) },
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task MarkFlaggedAsync(Guid chunkSetId, DateTimeOffset at, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await IndexWriter.MarkPiiFlaggedAsync(connection, transaction, chunkSetId, at, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<PiiClearance?> GetClearanceAsync(Guid documentId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT "PiiClearedAt", "PiiClearedBy", "PiiClearedCounts"::text FROM content."Documents" WHERE "Id" = $1 AND "PiiClearedAt" IS NOT NULL
            """, connection)
        {
            Parameters = { Db.P(documentId) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
        {
            return null;
        }

        return new PiiClearance(reader.GetFieldValue<DateTimeOffset>(0), Db.String(reader, 1) ?? string.Empty, Counts(Db.String(reader, 2)) ?? new PiiCounts());
    }

    public async Task SetClearanceAsync(Guid documentId, PiiClearance clearance, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(clearance);
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            UPDATE content."Documents" SET "PiiClearedAt" = $2, "PiiClearedBy" = $3, "PiiClearedCounts" = $4::jsonb WHERE "Id" = $1
            """, connection)
        {
            Parameters = { Db.P(documentId), Db.P(clearance.ClearedAt.ToUniversalTime()), Db.P(clearance.ClearedBy), Db.P(ContractJson.Serialize(clearance.Counts)) },
        };
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public async Task<bool> IsRejectedAsync(Guid documentId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(IndexWriter.PiiRejectedSql, connection) { Parameters = { Db.P(documentId) } };
        return await command.ExecuteScalarAsync(cancellationToken) is true;
    }

    public Task<IReadOnlyList<ChunkSetRecord>> PendingNerAsync(int limit, CancellationToken cancellationToken) =>
        SetsAsync($"""
            SELECT {SetColumns} FROM content."ChunkSets" s
            WHERE s."State" IN ('live', 'held') AND s."PiiCounts" ->> 'ner' = 'pending'
              AND EXISTS (SELECT 1 FROM content."Documents" d WHERE d."LiveChunkSetId" = s."Id")
            ORDER BY s."CreatedAt" LIMIT $1
            """, cancellationToken, Db.P(limit));

    public async Task<IReadOnlyList<ChunkRecord>> ChunksAsync(Guid chunkSetId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("""
            SELECT "Id", "ChunkSetId", "DocumentId", "CollectionId", "Classification", "Ordinal", "HeadingPath", "Page", "PageEnd", "Text", "SearchText",
                   "OverlapChars", "TextHash", "TokenCount", "Tags", "DocumentType", "SourceModifiedAt", "EmbeddingProfileId", "Embedding"::real[],
                   "Kind", "DeletedAt", "ContentKind", "LargeTable", "Metadata"::text
            FROM content."Chunks" WHERE "ChunkSetId" = $1 ORDER BY "Ordinal"
            """, connection)
        {
            Parameters = { Db.P(chunkSetId) },
        };
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var chunks = new List<ChunkRecord>();
        while (await reader.ReadAsync(cancellationToken))
        {
            var heading = Db.String(reader, 6) ?? string.Empty;
            var draft = new ChunkDraft
            {
                Ordinal = reader.GetInt32(5),
                Prefix = heading,
                HeadingPath = heading,
                Page = Db.Nullable<int>(reader, 7),
                PageEnd = Db.Nullable<int>(reader, 8),
                Text = reader.GetString(9),
                SearchText = reader.GetString(10),
                OverlapChars = reader.GetInt16(11),
                TextHash = Db.Hex(reader.GetFieldValue<byte[]>(12)),
                TokenCount = reader.GetInt32(13),
                Tags = reader.IsDBNull(14) ? [] : reader.GetFieldValue<string[]>(14),
                DocumentType = Db.String(reader, 15) ?? string.Empty,
                SourceModifiedAt = Db.Nullable<DateTimeOffset>(reader, 16) is { } modified ? DateOnly.FromDateTime(modified.UtcDateTime) : null,
                IsTable = reader.GetString(21) == Domain.Entities.ChunkContentKinds.Table,
                ContentKind = reader.GetString(21),
                LargeTable = reader.GetBoolean(22),
                Metadata = ChunkMetadata.Parse(Db.String(reader, 23)),
            };
            chunks.Add(new ChunkRecord(reader.GetGuid(0), reader.GetGuid(1), reader.GetGuid(2), reader.GetGuid(3), reader.GetString(4), draft.Ordinal, draft,
                Db.Nullable<Guid>(reader, 17) ?? Guid.Empty, reader.IsDBNull(18) ? [] : reader.GetFieldValue<float[]>(18))
            {
                Kind = reader.GetString(19),
                DeletedAt = Db.Nullable<DateTimeOffset>(reader, 20),
            });
        }

        return chunks;
    }

    internal static PiiCounts? Counts(string? json)
    {
        if (json is null)
        {
            return null;
        }

        using var document = JsonDocument.Parse(json);
        return ContractJson.Deserialize<PiiCounts>(document.RootElement);
    }

    private async Task<IReadOnlyList<ChunkSetRecord>> SetsAsync(string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        command.Parameters.AddRange(parameters);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var sets = new List<ChunkSetRecord>();
        var salt = reader.GetOrdinal("ParseRuleKey");
        while (await reader.ReadAsync(cancellationToken))
        {
            var key = new ChunkSetKey(reader.GetGuid(1), reader.GetGuid(2), Db.Nullable<Guid>(reader, 3), reader.GetGuid(4), reader.GetFieldValue<byte[]>(5),
                Db.String(reader, salt));
            sets.Add(new ChunkSetRecord(reader.GetGuid(0), key, reader.GetString(6), reader.GetGuid(7), reader.GetFieldValue<byte[]>(8))
            {
                StageKeys = Db.String(reader, 9),
                State = reader.GetString(10),
                PiiFlagged = reader.GetBoolean(11),
                PiiCounts = Counts(Db.String(reader, 12)),
                ChunkCount = reader.GetInt32(13),
                CreatedAt = reader.GetFieldValue<DateTimeOffset>(14),
                LiveAt = Db.Nullable<DateTimeOffset>(reader, 15),
                SupersededAt = Db.Nullable<DateTimeOffset>(reader, 16),
                PiiFlaggedAt = Db.Nullable<DateTimeOffset>(reader, reader.GetOrdinal("PiiFlaggedAt")),
            });
        }

        return sets;
    }

    private static async Task<T> ScalarAsync<T>(string sql, NpgsqlConnection connection, NpgsqlTransaction transaction, CancellationToken cancellationToken,
        params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteScalarAsync(cancellationToken) is T value ? value : throw new InvalidOperationException("Unknown chunk set.");
    }
}
