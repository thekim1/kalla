using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>
/// The raw files nothing uses (data-model §8, §9): <c>raw/{level}/{sha256}</c>, and the links of a crawled page beside it. The rest of the
/// worker tombstones what a document leaves; this finds what never became one: an e-mail's attachments that were infected, refused, nested too
/// deeply or never fetched, a file whose job ended between the store and its commit, and what was left before there was this step. No row has
/// their hash, so the store is listed, one level a night and each level once a week, a part of it at a time.
/// <para>
/// A content is used at a level while a document has it (a soft-deleted one too), a chunk set was made from it, or the shared frontier
/// has it as a page's last response, which a page without a document is revalidated with. What is not used is tombstoned, whether or not its
/// e-mail is still there: a reprocess that needs an attachment again parses the e-mail again (<see cref="ProcessingSegment"/>). A file stored
/// a moment ago is tombstoned too; the purge asks again after its delay, and the next listing takes the tombstone away.
/// </para>
/// Part of the nightly <c>MaintenanceService</c> (the host's), after the purge of documents and before the blob purge.
/// </summary>
public sealed class UnusedRaw(JobDatabase database, IBlobStore blobs, TimeProvider time)
{
    /// <summary>Files asked about in one statement: enough that the tables are read a few times for a large store.</summary>
    public const int BatchSize = 50_000;

    // The chunk sets and the frontier have no index on the hash: with a batch this large each is read once for it.
    private const string UsedSql = """
        SELECT h FROM unnest($2::bytea[]) h
         WHERE EXISTS (SELECT 1 FROM content."Documents" d WHERE d."ContentHash" = h AND d."Classification" = $1)
        UNION
        SELECT h FROM unnest($2::bytea[]) h JOIN content."ChunkSets" s ON s."ContentHash" = h AND s."Classification" = $1
        UNION
        SELECT h FROM unnest($2::bytea[]) h JOIN content."CrawlFrontier" f ON f."ContentHash" = h AND f."Classification" = $1
        """;

    /// <summary>Tonight's level, when it is a level's night; returns how many files were tombstoned.</summary>
    public async Task<long> RunAsync(CancellationToken cancellationToken)
    {
        var night = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).DayNumber % 7;
        return night < Classification.All.Count ? await OfLevelAsync(Classification.All[night], cancellationToken) : 0;
    }

    /// <summary>One level's files.</summary>
    internal async Task<long> OfLevelAsync(string level, CancellationToken cancellationToken)
    {
        long total = 0;
        var batch = new List<(string Key, byte[] Hash)>();
        await foreach (var blob in blobs.ListAsync(new BlobKey($"raw/{level}"), cancellationToken))
        {
            if (blob.Key.Value.Split('/') is [_, _, var file] && BlobPurgeSweep.Hash(file) is { } hash)
            {
                batch.Add((blob.Key.Value, hash));
                if (batch.Count == BatchSize)
                {
                    total += await MarkAsync(level, batch, cancellationToken);
                    batch.Clear();
                }
            }
        }

        return batch.Count == 0 ? total : total + await MarkAsync(level, batch, cancellationToken);
    }

    private async Task<long> MarkAsync(string level, List<(string Key, byte[] Hash)> files, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var used = new HashSet<string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(UsedSql, connection) { Parameters = { Db.P(level), Db.P(files.Select(f => f.Hash).ToArray()) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                used.Add(Convert.ToHexStringLower(reader.GetFieldValue<byte[]>(0)));
            }
        }

        var inUse = files.ToLookup(f => used.Contains(Convert.ToHexStringLower(f.Hash)), f => f.Key);
        return await UnusedUploads.MarkAsync(connection, inUse[true], inUse[false], LeftLevelSweep.UnusedReason, time.GetUtcNow(), cancellationToken);
    }
}
