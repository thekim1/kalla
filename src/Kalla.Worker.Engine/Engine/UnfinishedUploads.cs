using Kalla.Domain.Ports;

namespace Kalla.Worker.Engine;

/// <summary>What one sweep did.</summary>
/// <param name="Closed">Batches that take no more files and no commit.</param>
/// <param name="Removed">Batches whose files were removed.</param>
public sealed record UnfinishedUploadsResult(int Closed, int Removed);

/// <summary>
/// The upload batches nobody finished (data-model §8, §9): the admin stages a batch's files under <c>tmp/upload-batches/{batchId}/</c> until it is
/// committed or dropped, and a closed browser does neither. A committed one is there too, without its files, for a repeat of the commit whose
/// answer was lost. Both go once nothing was written in them for <see cref="Lifetime"/>, by the store's own time of the newest file: a batch being
/// filled gets newer ones, and the time in <c>batch.json</c> says only when it was started.
/// <para>
/// In two nights, because a commit may have started just before: the first removes <c>batch.json</c>, without which the admin answers every request
/// for the batch that it is not there, and the next the rest, long after the last commit that saw it has ended. <c>closed.json</c>, written before
/// <c>batch.json</c> goes, dates the closing by the store's own clock, so another pass of the same night, by another worker, removes nothing.
/// </para>
/// Deleted directly, as all scratch is. Part of the nightly <c>MaintenanceService</c> (the host's).
/// </summary>
public sealed partial class UnfinishedUploads(IBlobStore blobs, TimeProvider time, ILogger<UnfinishedUploads> logger)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

    /// <summary>A closed batch waits this long: until the next night, also when that night's pass comes to it a little earlier.</summary>
    public static readonly TimeSpan Closing = TimeSpan.FromHours(12);

    private const string Prefix = "tmp/upload-batches";

    public async Task<UnfinishedUploadsResult> RunAsync(CancellationToken cancellationToken)
    {
        var batches = new Dictionary<string, (DateTimeOffset Newest, DateTimeOffset Closed, bool Open)>(StringComparer.Ordinal);
        await foreach (var blob in blobs.ListAsync(new BlobKey(Prefix), cancellationToken))
        {
            var parts = blob.Key.Value.Split('/');
            var seen = batches.GetValueOrDefault(parts[2]);
            batches[parts[2]] = parts is [_, _, _, "closed.json"]
                ? seen with { Closed = blob.LastModified }
                : (seen.Newest > blob.LastModified ? seen.Newest : blob.LastModified, seen.Closed, seen.Open || parts is [_, _, _, "batch.json"]);
        }

        var now = time.GetUtcNow();
        int closed = 0, removed = 0;
        foreach (var (batch, (_, _, open)) in batches.Where(b => b.Value.Open
            ? b.Value.Newest < now - Lifetime
            : b.Value.Newest < now - Closing && b.Value.Closed < now - Closing))
        {
            try
            {
                if (open)
                {
                    await blobs.PutAsync(new BlobKey($"{Prefix}/{batch}/closed.json"), new MemoryStream("{}"u8.ToArray()), 2, cancellationToken);
                    await blobs.DeleteAsync(new BlobKey($"{Prefix}/{batch}/batch.json"), cancellationToken);
                    closed++;
                }
                else
                {
                    await blobs.DeletePrefixAsync(new BlobKey($"{Prefix}/{batch}"), cancellationToken);
                    removed++;
                }
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogFailed(logger, ex, batch);
            }
        }

        return new UnfinishedUploadsResult(closed, removed);
    }

    [LoggerMessage(LogLevel.Error, "The upload batch {BatchId} could not be removed; it is tried again tomorrow")]
    private static partial void LogFailed(ILogger logger, Exception exception, string batchId);
}
