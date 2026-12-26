using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>
/// The stage outputs without a row (engine design §8; data-model §9). A stage writes its file before the commit that writes its
/// <c>NodeOutputs</c> row, and that commit may never come: the execution was superseded, a later stage failed until its job was given up, or
/// the worker stopped and the page had changed before the next try. <see cref="LeftLevelSweep"/> goes by the rows, so the store is listed,
/// <c>parse/{level}/</c> and <c>stages/{level}/</c>, one level a night and each level once a week, on other nights than <see cref="UnusedRaw"/>.
/// <para>
/// A file whose key has no row at its level is tombstoned, for a parse output its prefix, with everything below it. That may be one stored a
/// moment ago, whose commit is on its way: the purge asks for the row again after its delay, and the next listing takes the tombstone away. One
/// that waits already keeps its day.
/// </para>
/// Part of the nightly <c>MaintenanceService</c> (the host's), before the blob purge.
/// </summary>
public sealed partial class UnusedOutputs(JobDatabase database, IBlobStore blobs, TimeProvider time, ILogger<UnusedOutputs> logger)
{
    /// <summary>Outputs asked about in one statement.</summary>
    public const int BatchSize = 10_000;

    /// <summary>The areas of the store whose files have a <c>NodeOutputs</c> row.</summary>
    private static readonly string[] Areas = ["parse", "stages"];

    internal int Batch { get; init; } = BatchSize;

    private const string UsedSql = """SELECT "CacheKey" FROM content."NodeOutputs" WHERE "CacheKey" = ANY($2) AND "Classification" = $1""";

    /// <summary>Tonight's level, when it is a level's night; returns how many outputs were tombstoned.</summary>
    public async Task<long> RunAsync(CancellationToken cancellationToken)
    {
        var night = (DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime).DayNumber % 7) - Classification.All.Count;
        return night >= 0 && night < Classification.All.Count ? await OfLevelAsync(Classification.All[night], cancellationToken) : 0;
    }

    /// <summary>One level's outputs.</summary>
    internal async Task<long> OfLevelAsync(string level, CancellationToken cancellationToken)
    {
        long total = 0;
        foreach (var area in Areas)
        {
            // By the tombstone's key: a parse output has several files.
            var batch = new Dictionary<string, byte[]>(StringComparer.Ordinal);
            await foreach (var blob in blobs.ListAsync(new BlobKey($"{area}/{level}"), cancellationToken))
            {
                if (OutputOf(blob.Key.Value) is not { } output)
                {
                    continue;
                }

                batch.TryAdd(output.Key, output.CacheKey);
                if (batch.Count == Batch)
                {
                    total += await TryMarkAsync(level, batch, cancellationToken);
                    batch.Clear();
                }
            }

            if (batch.Count > 0)
            {
                total += await TryMarkAsync(level, batch, cancellationToken);
            }
        }

        return total;
    }

    /// <summary>
    /// The output a file is of, as <see cref="StageOutputs"/> names it: <c>stages/{level}/{stage}/{key}.json.gz</c> itself, or the prefix
    /// <c>parse/{level}/{key}</c>. Null: no name of an output, which the purge could not ask about either.
    /// </summary>
    private static (string Key, byte[] CacheKey)? OutputOf(string key) => key.Split('/') switch
    {
        ["parse", var level, var output, _, ..] when BlobPurgeSweep.Hash(output) is { } cacheKey => ($"parse/{level}/{output}", cacheKey),
        ["stages", _, _, var output] when BlobPurgeSweep.Hash(output) is { } cacheKey => (key, cacheKey),
        _ => null,
    };

    /// <summary>One batch; one that fails is logged and left to the next week, and holds up none of the others.</summary>
    private async Task<long> TryMarkAsync(string level, Dictionary<string, byte[]> outputs, CancellationToken cancellationToken)
    {
        try
        {
            return await MarkAsync(level, outputs, cancellationToken);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogFailed(logger, ex, outputs.Count, level);
            return 0;
        }
    }

    private async Task<long> MarkAsync(string level, Dictionary<string, byte[]> outputs, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken);
        var used = new HashSet<string>(StringComparer.Ordinal);
        await using (var command = new NpgsqlCommand(UsedSql, connection) { Parameters = { Db.P(level), Db.P(outputs.Values.ToArray()) } })
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                used.Add(Convert.ToHexStringLower(reader.GetFieldValue<byte[]>(0)));
            }
        }

        var byUse = outputs.ToLookup(o => used.Contains(Convert.ToHexStringLower(o.Value)), o => o.Key);
        return await UnusedUploads.MarkAsync(connection, byUse[true], byUse[false], LeftLevelSweep.UnusedReason, time.GetUtcNow(), cancellationToken);
    }

    [LoggerMessage(LogLevel.Error, "{Count} stage outputs at {Level} could not be looked through; they are tried again on the level's next night")]
    private static partial void LogFailed(ILogger logger, Exception exception, int count, string level);
}
