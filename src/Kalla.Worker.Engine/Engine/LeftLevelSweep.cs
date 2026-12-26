using Npgsql;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Definitions;
using Kalla.Worker.Connectors.Persistence;

namespace Kalla.Worker.Engine;

/// <summary>What one sweep removed.</summary>
/// <param name="Claims">Claims on addresses at a level their source no longer has, or in a part of the frontier it has left.</param>
/// <param name="Files">Quarantined files stored again at their source's level.</param>
/// <param name="Outputs">Stage outputs of contents no document of their level has.</param>
public sealed record LeftLevelResult(long Claims, long Files, long Outputs);

/// <summary>
/// What sources leave at a level they no longer have (engine design §15), besides what each document's own commit takes with it:
/// <list type="bullet">
/// <item>their claims on addresses, and the shared frontier rows no other source of that level claims, once the page itself has left the
/// level and no fetch of the address is left (<see cref="ClaimsAsync"/>, also at the end of each sync of the source); likewise the claims in
/// the shared frontier of a source that was marked closed since, and every claim of a closed source that is deleted;</item>
/// <item>their quarantined files, written again at the source's level, the old blob tombstoned;</item>
/// <item>the stage outputs of a content that neither a document nor a kept chunk set of the level has any more: the rows go, and their
/// blobs, with the content's raw blob and links, are tombstoned. A later stage's output goes when no output of the stage before it
/// leads there. It takes the outputs of replaced and purged contents too: nothing else at the level uses them either. A web page that was
/// parsed for a closed source alone (<see cref="Domain.Entities.NodeOutput.Partition"/>) goes when that source has the content no more, whoever else has it.</item>
/// </list>
/// Part of the nightly <c>MaintenanceService</c> (the host's), before the blob purge.
/// </summary>
public sealed class LeftLevelSweep(JobDatabase database, IBlobStore blobs, TimeProvider time)
{
    public const int BatchSize = 1000;

    /// <summary>The tombstone reason of an output and a raw blob that nothing of their level uses.</summary>
    public const string UnusedReason = "content.unused";

    // A claim whose URL has a fetch job is served by it, or ended by it (its run is over): it goes when the job is done, so while there
    // is a claim something may still be on its way to the level (config.rag_source_fetched_below asks for it). A page that is still there
    // keeps its claim with it: how deep the page lies, and the form of its address, are known from nowhere else. The levels are named, so
    // that the index on them and the source answers for one source. A closed source leaves the shared part of the frontier as it leaves a level,
    // once its pages are fetched into its own, and all of it when it is deleted: nothing of it is shared with a source that would keep it.
    private const string Partitioned = $"""
        (SELECT {CrawlSql.IsPartitioned} FROM content."CrawlFrontier" f WHERE f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash")
        """;

    private const string LeftClaims = $"""
        c."Classification" IN ('public', 'internal', 'sensitive')
          AND coalesce((SELECT s."Classification" <> c."Classification" OR (s."Closed" AND (s."DeletedAt" IS NOT NULL OR NOT {Partitioned}))
                          FROM config."Sources" s WHERE s."Id" = c."SourceId"), {Partitioned})
          AND NOT EXISTS (SELECT 1 FROM content."Documents" d WHERE d."SourceId" = c."SourceId" AND d."IdentityKind" = 'url' AND d."Classification" = c."Classification"
                             AND d."DeletedAt" IS NULL AND d."Partitioned" = {Partitioned}
                             AND d."IdentityHash" = (SELECT {CrawlSql.Identity} FROM content."CrawlFrontier" f WHERE f."Classification" = c."Classification" AND f."UrlHash" = c."UrlHash"))
          AND NOT EXISTS (SELECT 1 FROM content."Runs" r WHERE r."Id" = c."RunId" AND r."State" = 'running')
          AND NOT EXISTS (SELECT 1 FROM content."Jobs" j
                           WHERE j."DedupKey" = 'fetch:' || c."Classification" || ':' || encode(c."UrlHash", 'hex') AND j."State" IN ('queued', 'running'))
        """;

    private const string ClaimsSql = $"""
        SELECT c."Classification", c."UrlHash" FROM content."CrawlClaims" c
         WHERE ($1::uuid IS NULL OR c."SourceId" = $1) AND {LeftClaims}
         ORDER BY c."Classification", c."UrlHash" LIMIT $2
        """;

    // The frontier rows first, in hash order, and in a statement of their own: admission locks them so before it writes its claims, so a
    // source that claims the address meanwhile is seen by the delete below, or finds the row gone and writes a new one.
    private const string LockFrontierSql = """
        SELECT 1 FROM content."CrawlFrontier" WHERE "Classification" = $1 AND "UrlHash" = ANY($2) ORDER BY "UrlHash" FOR UPDATE
        """;

    private const string DeleteClaimsSql = $"""
        DELETE FROM content."CrawlClaims" c WHERE c."Classification" = $2 AND c."UrlHash" = ANY($3) AND ($1::uuid IS NULL OR c."SourceId" = $1) AND {LeftClaims}
        """;

    private const string DeleteFrontierSql = """
        DELETE FROM content."CrawlFrontier" f WHERE f."Classification" = $1 AND f."UrlHash" = ANY($2)
           AND NOT EXISTS (SELECT 1 FROM content."CrawlClaims" c WHERE c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash")
        """;

    private const string FilesSql = """
        SELECT q."SourceId", q."Sha256", q."Classification", s."Classification" FROM content."QuarantinedFiles" q JOIN config."Sources" s ON s."Id" = q."SourceId"
         WHERE q."Classification" <> s."Classification"
         GROUP BY 1, 2, 3, 4 ORDER BY 1, 2 LIMIT $1
        """;

    private const string MoveFileSql = """
        UPDATE content."QuarantinedFiles" SET "Classification" = $4 WHERE "SourceId" = $1 AND "Sha256" = $2 AND "Classification" = $3
        """;

    private const string ContentsSql = """
        SELECT DISTINCT n."Classification", n."InputHash" FROM content."NodeOutputs" n
         WHERE n."NodeType" = 'detect'
           AND NOT EXISTS (SELECT 1 FROM content."Documents" d WHERE d."ContentHash" = n."InputHash" AND d."Classification" = n."Classification")
           AND NOT EXISTS (SELECT 1 FROM content."ChunkSets" s WHERE s."ContentHash" = n."InputHash" AND s."Classification" = n."Classification")
        """;

    // Asked again as the rows go: a content fetched again meanwhile has its document before it has outputs.
    private const string DeleteContentSql = """
        DELETE FROM content."NodeOutputs" n
         WHERE n."Classification" = $1 AND n."InputHash" = ANY($2) AND n."NodeType" IN ('detect', 'parse')
           AND NOT EXISTS (SELECT 1 FROM content."Documents" d WHERE d."ContentHash" = n."InputHash" AND d."Classification" = n."Classification")
        RETURNING n."NodeType", n."InputHash", n."OutputHash", n."BlobPath"
        """;

    // A closed source's web page is parsed for it alone, since a content hash leaves out noise: another source with the same hash may have
    // another text, and neither reads nor keeps this one. A set counts as in the raw content's part (BlobPurgeSweep.RawSql).
    private const string LeftPart = $"""
        n."Partition" IS NOT NULL
          AND NOT EXISTS (SELECT 1 FROM content."Documents" d
                           WHERE d."ContentHash" = n."InputHash" AND d."Classification" = n."Classification" AND {BlobPurgeSweep.PartitionOfDocument} = n."Partition")
          AND NOT EXISTS (SELECT 1 FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId"
                           WHERE s."ContentHash" = n."InputHash" AND s."Classification" = n."Classification" AND {BlobPurgeSweep.PartitionOfDocument} = n."Partition")
        """;

    private const string PartsSql = $"""SELECT n."Classification", n."CacheKey" FROM content."NodeOutputs" n WHERE {LeftPart}""";

    // Asked again as the rows go, as above.
    private const string DeletePartSql = $"""
        DELETE FROM content."NodeOutputs" n WHERE n."Classification" = $1 AND n."CacheKey" = ANY($2) AND {LeftPart}
        RETURNING n."NodeType", n."InputHash", n."OutputHash", n."BlobPath"
        """;

    private const string DeleteNextSql = """
        DELETE FROM content."NodeOutputs" n
         WHERE n."Classification" = $1 AND n."InputHash" = ANY($2) AND n."NodeType" = $3
           AND NOT EXISTS (SELECT 1 FROM content."NodeOutputs" p WHERE p."OutputHash" = n."InputHash" AND p."Classification" = n."Classification" AND p."NodeType" = $4)
        RETURNING n."NodeType", n."InputHash", n."OutputHash", n."BlobPath"
        """;

    /// <summary>The stages whose output is cached, after <c>detect</c>: each reads the one before it (engine design §8).</summary>
    private static readonly string[] Chain = [StageNames.Parse, StageNames.Clean, StageNames.Chunk, StageNames.PersonalData];

    public async Task<LeftLevelResult> RunAsync(CancellationToken cancellationToken)
    {
        var claims = await ClaimsAsync(null, cancellationToken);
        var outputs = await OutputsAsync(cancellationToken);
        return new LeftLevelResult(claims, await FilesAsync(cancellationToken), outputs);
    }

    /// <summary>The claims left at another level than the source's, or in the shared part by a closed one, of <paramref name="sourceId"/> or of every source.</summary>
    public async Task<long> ClaimsAsync(Guid? sourceId, CancellationToken cancellationToken)
    {
        long total = 0;
        while (true)
        {
            await using var connection = await database.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            var found = new List<(string Level, byte[] UrlHash)>();
            await using (var command = new NpgsqlCommand(ClaimsSql, connection, transaction) { Parameters = { Db.P(sourceId), Db.P((long)BatchSize) } })
            await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
            {
                while (await reader.ReadAsync(cancellationToken))
                {
                    found.Add((reader.GetString(0), reader.GetFieldValue<byte[]>(1)));
                }
            }

            long deleted = 0;
            foreach (var level in found.GroupBy(c => c.Level))
            {
                byte[][] hashes = [.. level.Select(c => c.UrlHash)];
                await ExecuteAsync(connection, transaction, LockFrontierSql, cancellationToken, Db.P(level.Key), Db.P(hashes));
                deleted += await ExecuteAsync(connection, transaction, DeleteClaimsSql, cancellationToken, Db.P(sourceId), Db.P(level.Key), Db.P(hashes));
                await ExecuteAsync(connection, transaction, DeleteFrontierSql, cancellationToken, Db.P(level.Key), Db.P(hashes));
            }

            await transaction.CommitAsync(cancellationToken);
            total += deleted;
            if (found.Count < BatchSize || deleted == 0)
            {
                return total;
            }
        }
    }

    private async Task<long> FilesAsync(CancellationToken cancellationToken)
    {
        var files = new List<(Guid SourceId, byte[] Sha256, string From, string To)>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(FilesSql, connection) { Parameters = { Db.P((long)BatchSize) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                files.Add((reader.GetGuid(0), reader.GetFieldValue<byte[]>(1), reader.GetString(2), reader.GetString(3)));
            }
        }

        foreach (var (sourceId, hash, from, to) in files)
        {
            var sha = Convert.ToHexStringLower(hash);
            var plain = new BlobKey($"quarantine/{sourceId:D}/{sha}");
            var named = LevelBlobKeys.At(plain, from);
            var stored = await blobs.ExistsAsync(named, cancellationToken) ? named : plain;
            await using (var stream = await blobs.ForLevel(from).OpenReadAsync(stored, null, cancellationToken))
            {
                if (stream is not null)
                {
                    using var buffer = new MemoryStream();
                    await stream.CopyToAsync(buffer, cancellationToken);
                    buffer.Position = 0;
                    await blobs.PutAsync(LevelBlobKeys.Quarantine(sourceId, sha, to), buffer, buffer.Length, cancellationToken);
                }
            }

            await using var connection = await database.OpenAsync(cancellationToken);
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await ExecuteAsync(connection, transaction, MoveFileSql, cancellationToken, Db.P(sourceId), Db.P(hash), Db.P(from), Db.P(to));
            await SourceLevels.TombstoneAsync(connection, transaction, [stored.Value], SourceLevels.Reclassified, time.GetUtcNow(), cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }

        return files.Count;
    }

    /// <summary>The outputs of contents that nothing of their level has, and the web pages parsed for a closed source that has them no more.</summary>
    private async Task<long> OutputsAsync(CancellationToken cancellationToken) =>
        await OutputsAsync(ContentsSql, DeleteContentSql, cancellationToken) + await OutputsAsync(PartsSql, DeletePartSql, cancellationToken);

    /// <summary>Deletes with <paramref name="deleteSql"/> what <paramref name="findSql"/> names (a level and a hash), and the later stages' outputs that nothing leads to any more.</summary>
    private async Task<long> OutputsAsync(string findSql, string deleteSql, CancellationToken cancellationToken)
    {
        var found = new List<(string Level, byte[] Hash)>();
        await using (var connection = await database.OpenAsync(cancellationToken))
        await using (var command = new NpgsqlCommand(findSql, connection))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                found.Add((reader.GetString(0), reader.GetFieldValue<byte[]>(1)));
            }
        }

        long total = 0;
        foreach (var level in found.GroupBy(c => c.Level))
        {
            foreach (var batch in level.Select(c => c.Hash).Chunk(BatchSize))
            {
                await using var connection = await database.OpenAsync(cancellationToken);
                await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
                var gone = await DeleteAsync(connection, transaction, deleteSql, cancellationToken, Db.P(level.Key), Db.P(batch));
                // The raw content in the shared part; a closed source's own is found by its files (UnusedRaw).
                var keys = gone.Select(o => o.BlobPath).ToHashSet(StringComparer.Ordinal);
                keys.UnionWith(gone.Where(o => o.Stage == StageNames.Detect).SelectMany(o => new RawPlace(level.Key, null).Keys(o.InputHash)));
                total += gone.Count;
                for (var i = 1; i < Chain.Length; i++)
                {
                    byte[][] outputs = [.. gone.Where(o => o.Stage == Chain[i - 1]).Select(o => o.OutputHash)];
                    if (outputs.Length == 0)
                    {
                        break;
                    }

                    gone = await DeleteAsync(connection, transaction, DeleteNextSql, cancellationToken, Db.P(level.Key), Db.P(outputs), Db.P(Chain[i]), Db.P(Chain[i - 1]));
                    keys.UnionWith(gone.Select(o => o.BlobPath));
                    total += gone.Count;
                }

                await SourceLevels.TombstoneAsync(connection, transaction, keys, UnusedReason, time.GetUtcNow(), cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
        }

        return total;
    }

    private static async Task<List<(string Stage, byte[] InputHash, byte[] OutputHash, string BlobPath)>> DeleteAsync(NpgsqlConnection connection,
        NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken, params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        var rows = new List<(string, byte[], byte[], string)>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add((reader.GetString(0), reader.GetFieldValue<byte[]>(1), reader.GetFieldValue<byte[]>(2), reader.GetString(3)));
        }

        return rows;
    }

    private static async Task<int> ExecuteAsync(NpgsqlConnection connection, NpgsqlTransaction transaction, string sql, CancellationToken cancellationToken,
        params NpgsqlParameter[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        command.Parameters.AddRange(parameters);
        return await command.ExecuteNonQueryAsync(cancellationToken);
    }
}
