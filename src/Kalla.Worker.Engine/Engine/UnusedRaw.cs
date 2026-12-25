using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Connectors.Persistence;

namespace Kalla.Worker.Engine;

/// <summary>
/// The raw files nothing uses (data-model §8, §9): the contents of <see cref="RawPlace"/>, and the links of a crawled page beside them. The rest of the
/// worker tombstones what a document leaves; this finds what never became one: an e-mail's attachments that were infected, refused, nested too
/// deeply or never fetched, a file whose job ended between the store and its commit, and what was left before there was this step. No row has
/// their hash, so the store is listed, one level a night and each level once a week, a part of it at a time.
/// <para>
/// A content is used at a level while a document has it (a soft-deleted one too) or a chunk set was made from it, and a closed source's own part
/// (<see cref="RawPlace.Partition"/>) while a document of that source does: neither keeps the other's file. What the frontier has
/// as the last response of a page that a live source has claimed is not tombstoned here either: the links beside it stand in when a page without
/// a document can't be read. But the frontier keeps the hash of a page that is gone, so a tombstone that such a page's document left stays.
/// The rest is tombstoned, whether or not its e-mail is still there: a reprocess that needs an attachment again parses the e-mail again (<see cref="ProcessingSegment"/>). A file stored
/// a moment ago is tombstoned too; the purge asks again after its delay, and the next listing takes the tombstone away.
/// </para>
/// Part of the nightly <c>MaintenanceService</c> (the host's), after the purge of documents and before the blob purge.
/// </summary>
public sealed partial class UnusedRaw(JobDatabase database, IBlobStore blobs, TimeProvider time, ILogger<UnusedRaw> logger)
{
    /// <summary>Files asked about in one statement: enough that the tables are read a few times for a large store.</summary>
    public const int BatchSize = 50_000;

    internal int Batch { get; init; } = BatchSize;

    // Of one part ($3), as BlobPurgeSweep.RawSql asks for one file. The frontier has no index on the hash: with a batch this large it is read once for it.
    internal const string UsedSql = $"""
        SELECT h, true FROM unnest($2::bytea[]) h
         WHERE EXISTS (SELECT 1 FROM content."Documents" d WHERE d."ContentHash" = h AND d."Classification" = $1
                          AND {BlobPurgeSweep.PartitionOfDocument} IS NOT DISTINCT FROM $3::uuid)
        UNION
        SELECT h, true FROM unnest($2::bytea[]) h
         WHERE EXISTS (SELECT 1 FROM content."ChunkSets" s JOIN content."Documents" d ON d."Id" = s."DocumentId" WHERE s."ContentHash" = h AND s."Classification" = $1
                          AND {BlobPurgeSweep.PartitionOfDocument} IS NOT DISTINCT FROM $3::uuid)
        UNION
        SELECT h, false FROM unnest($2::bytea[]) h JOIN content."CrawlFrontier" f ON f."ContentHash" = h AND f."Classification" = $1
         WHERE EXISTS (SELECT 1 FROM content."CrawlClaims" c JOIN config."Sources" s ON s."Id" = c."SourceId" AND s."DeletedAt" IS NULL
                        WHERE c."Classification" = f."Classification" AND c."UrlHash" = f."UrlHash"
                          AND CASE WHEN {CrawlSql.IsPartitioned} THEN c."SourceId" END IS NOT DISTINCT FROM $3::uuid)
        """;

    private enum Use
    {
        None,
        Held,
        Used,
    }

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
        var batches = new Dictionary<RawPlace, List<(string Key, byte[] Hash)>>();
        await foreach (var blob in blobs.ListAsync(RawPlace.Of(level), cancellationToken))
        {
            if (RawPlace.Parse(blob.Key.Value) is not { } raw)
            {
                continue;
            }

            if (!batches.TryGetValue(raw.Place, out var batch))
            {
                batches[raw.Place] = batch = [];
            }

            batch.Add((blob.Key.Value, raw.ContentHash));
            if (batch.Count == Batch)
            {
                total += await TryMarkAsync(raw.Place, batch, cancellationToken);
                batch.Clear();
            }
        }

        foreach (var (place, batch) in batches.Where(b => b.Value.Count > 0))
        {
            total += await TryMarkAsync(place, batch, cancellationToken);
        }

        return total;
    }

    /// <summary>One batch; one that fails is logged and left to the next week, and holds up none of the others.</summary>
    private async Task<long> TryMarkAsync(RawPlace place, List<(string Key, byte[] Hash)> files, CancellationToken cancellationToken)
    {
        try
        {
            return await MarkAsync(place, files, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, ex, files.Count, place.Level);
            return 0;
        }
    }

    private async Task<long> MarkAsync(RawPlace place, List<(string Key, byte[] Hash)> files, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var (used, held) = (new HashSet<string>(StringComparer.Ordinal), new HashSet<string>(StringComparer.Ordinal));
        await using (var command = new NpgsqlCommand(UsedSql, connection) { Parameters = { Db.P(place.Level), Db.P(files.Select(f => f.Hash).ToArray()), Db.P(place.Partition) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                (reader.GetBoolean(1) ? used : held).Add(Convert.ToHexStringLower(reader.GetFieldValue<byte[]>(0)));
            }
        }

        var byUse = files.ToLookup(f => Convert.ToHexStringLower(f.Hash) is var hash && used.Contains(hash) ? Use.Used : held.Contains(hash) ? Use.Held : Use.None, f => f.Key);
        return await UnusedUploads.MarkAsync(connection, byUse[Use.Used], byUse[Use.None], LeftLevelSweep.UnusedReason, time.GetUtcNow(), cancellationToken);
    }

    [LoggerMessage(LogLevel.Error, "{Count} raw files at {Level} could not be looked through; they are tried again on the level's next night")]
    private static partial void LogFailed(ILogger logger, Exception exception, int count, string level);
}
