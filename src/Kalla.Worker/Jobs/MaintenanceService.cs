using Microsoft.Extensions.Options;
using Kalla.Infrastructure.Jobs;
using Kalla.Worker.Engine;

namespace Kalla.Worker.Jobs;

/// <summary>
/// The nightly content maintenance at 02:00 Europe/Stockholm on the instance with <c>Worker:Maintenance=true</c>
/// (repo-and-deployment §3, data-model §4.4, §8): run-item partitions, then terminal jobs older than 7 days in batches of
/// 1,000. Rows still in <c>RunItems_default</c> afterwards mean maintenance lagged: a warning and the
/// <c>rag.partitions.default_rows</c> gauge. Then the engine's sweeps: chunk sets never swapped or past the rollback window
/// (<see cref="IndexWriter.SweepOrphansAsync"/>), soft-deleted documents past their grace, of a live source or a deleted one
/// (<see cref="DocumentPurge"/>, which tombstones their raw blobs), quarantined files past their retention
/// (<see cref="QuarantinePurge"/>, which tombstones theirs), what sources left at a level they no longer have and the stage outputs
/// nothing uses (<see cref="LeftLevelSweep"/>), the uploaded files nothing uses (<see cref="UnusedUploads"/>), the raw
/// files nothing uses (<see cref="UnusedRaw"/>), the stage outputs whose commit never came (<see cref="UnusedOutputs"/>), the upload batches nobody finished (<see cref="UnfinishedUploads"/>), a sync for each upload source
/// with files its level has not reached (<see cref="LevelCatchUp"/>) and the
/// blob-tombstone purge (<see cref="BlobPurgeSweep"/>). The nightly
/// drift sweep runs at 01:30 on the same instance (<see cref="DriftSweepService"/>, registered with the engine). Then every
/// collection's keyword statistics are checked (<see cref="KeywordStatistics.CheckAllAsync"/>, knowledge design §6.2), and the
/// content retention step removes the rows without blobs past their age (<see cref="ContentMaintenance.DeleteExpiredContentAsync"/>,
/// data-model §8).
/// </summary>
public sealed partial class MaintenanceService(
    ContentMaintenance maintenance,
    IndexWriter index,
    BlobPurgeSweep purge,
    JobMetrics metrics,
    IOptions<WorkerOptions> options,
    TimeProvider time,
    ILogger<MaintenanceService> logger,
    KeywordStatistics? keywords = null,
    DocumentPurge? documentPurge = null,
    QuarantinePurge? quarantinePurge = null,
    LeftLevelSweep? leftLevels = null,
    LevelCatchUp? catchUp = null,
    UnusedUploads? unusedUploads = null,
    UnusedRaw? unusedRaw = null,
    UnusedOutputs? unusedOutputs = null,
    UnfinishedUploads? unfinishedUploads = null) : BackgroundService
{
    public static readonly TimeOnly RunAt = new(2, 0);

    /// <summary>The <c>table</c> tag of <c>rag.retention.deleted</c> for the content step, whose count spans its tables.</summary>
    public const string ContentRetentionMetricTable = "content-step";

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Maintenance)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = time.GetUtcNow();
            await Task.Delay(NextRunAt(now) - now, time, stoppingToken);
            await RunAsync(stoppingToken);
        }
    }

    /// <summary>One maintenance run; each step logs its own failure, so one failing step does not skip the next.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var partitions = await maintenance.MaintainPartitionsAsync(cancellationToken);
            metrics.DefaultRows(partitions.DefaultRows);
            if (partitions.DefaultRows > 0)
            {
                LogDefaultRows(logger, partitions.DefaultRows);
            }

            LogPartitions(logger, partitions.Created, partitions.Dropped);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStepFailed(logger, ex, "partitions");
        }

        try
        {
            var deleted = await maintenance.DeleteTerminalJobsAsync(ContentMaintenance.TerminalJobRetention, cancellationToken);
            metrics.RetentionDeleted("Jobs", deleted);
            LogJobsDeleted(logger, deleted);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStepFailed(logger, ex, "terminal jobs");
        }

        try
        {
            LogOrphansSwept(logger, await index.SweepOrphansAsync(time.GetUtcNow(), cancellationToken));
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStepFailed(logger, ex, "orphan chunk sets");
        }

        if (documentPurge is not null)
        {
            try
            {
                var outcome = await documentPurge.RunAsync(cancellationToken);
                LogDocumentsPurged(logger, outcome.Queued, outcome.Purged);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "deleted documents");
            }
        }

        if (quarantinePurge is not null)
        {
            try
            {
                var files = await quarantinePurge.RunAsync(cancellationToken);
                metrics.RetentionDeleted("QuarantinedFiles", files);
                LogQuarantinePurged(logger, files);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "quarantined files");
            }
        }

        if (leftLevels is not null)
        {
            try
            {
                var left = await leftLevels.RunAsync(cancellationToken);
                LogLeftLevels(logger, left.Claims, left.Files, left.Outputs);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "left levels");
            }
        }

        if (unusedUploads is not null)
        {
            try
            {
                LogUnusedUploads(logger, await unusedUploads.RunAsync(cancellationToken));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "unused uploaded files");
            }
        }

        if (unusedRaw is not null)
        {
            try
            {
                LogUnusedRaw(logger, await unusedRaw.RunAsync(cancellationToken));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "unused raw files");
            }
        }

        if (unusedOutputs is not null)
        {
            try
            {
                LogUnusedOutputs(logger, await unusedOutputs.RunAsync(cancellationToken));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "unused stage outputs");
            }
        }

        if (unfinishedUploads is not null)
        {
            try
            {
                var batches = await unfinishedUploads.RunAsync(cancellationToken);
                LogUnfinishedUploads(logger, batches.Closed, batches.Removed);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "unfinished uploads");
            }
        }

        if (catchUp is not null)
        {
            try
            {
                LogCatchUp(logger, await catchUp.RunAsync(cancellationToken));
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "files behind their source's level");
            }
        }

        try
        {
            var result = await purge.RunAsync(cancellationToken);
            LogPurged(logger, result.Purged, result.Kept, result.Left);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStepFailed(logger, ex, "blob purge");
        }

        if (keywords is not null)
        {
            try
            {
                await keywords.CheckAllAsync(cancellationToken);
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                LogStepFailed(logger, ex, "keyword statistics");
            }
        }

        try
        {
            var retention = await maintenance.DeleteExpiredContentAsync(cancellationToken);
            metrics.RetentionDeleted(ContentRetentionMetricTable, retention.Deleted);
            LogContentRetention(logger, retention.Deleted, retention.Skipped);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogStepFailed(logger, ex, "content retention");
        }
    }

    /// <summary>
    /// The next 02:00 in Stockholm after <paramref name="now"/>. On the spring DST day 02:00 does not exist and the run is at
    /// 03:00; on the autumn day it exists twice and the run is once, at the standard-time 02:00.
    /// </summary>
    public static DateTimeOffset NextRunAt(DateTimeOffset now) => DailyRun.Next(now, RunAt);

    [LoggerMessage(LogLevel.Information, "Run-item partitions: {Created} created, {Dropped} dropped")]
    private static partial void LogPartitions(ILogger logger, int created, int dropped);

    [LoggerMessage(LogLevel.Warning, "{Rows} run items are in RunItems_default: partition maintenance lagged")]
    private static partial void LogDefaultRows(ILogger logger, long rows);

    [LoggerMessage(LogLevel.Information, "Deleted {Count} terminal jobs older than 7 days")]
    private static partial void LogJobsDeleted(ILogger logger, long count);

    [LoggerMessage(LogLevel.Information, "Removed {Count} chunk sets never swapped or past the rollback window")]
    private static partial void LogOrphansSwept(ILogger logger, long count);

    [LoggerMessage(LogLevel.Information, "Document purge: {Queued} delete-source commands queued for deleted sources' content left live, {Purged} documents purged past their grace")]
    private static partial void LogDocumentsPurged(ILogger logger, int queued, long purged);

    [LoggerMessage(LogLevel.Information, "Removed {Count} quarantined files past their retention")]
    private static partial void LogQuarantinePurged(ILogger logger, long count);

    [LoggerMessage(LogLevel.Information, "Removed {Claims} claims at levels their sources no longer have and {Outputs} stage outputs nothing uses; {Files} quarantined files stored at their source's level")]
    private static partial void LogLeftLevels(ILogger logger, long claims, long files, long outputs);

    [LoggerMessage(LogLevel.Information, "Tombstoned {Count} uploaded files nothing uses any more")]
    private static partial void LogUnusedUploads(ILogger logger, long count);

    [LoggerMessage(LogLevel.Information, "Tombstoned {Count} raw files nothing uses")]
    private static partial void LogUnusedRaw(ILogger logger, long count);

    [LoggerMessage(LogLevel.Information, "Tombstoned {Count} stage outputs without a row")]
    private static partial void LogUnusedOutputs(ILogger logger, long count);

    [LoggerMessage(LogLevel.Information, "Upload batches untouched for a day: {Closed} closed, {Removed} closed earlier removed")]
    private static partial void LogUnfinishedUploads(ILogger logger, int closed, int removed);

    [LoggerMessage(LogLevel.Information, "Queued a sync for {Count} upload sources with files their level has not reached")]
    private static partial void LogCatchUp(ILogger logger, int count);

    [LoggerMessage(LogLevel.Information, "Blob purge: {Purged} blobs purged, {Kept} tombstones dropped for keys referenced again, {Left} left for the next night")]
    private static partial void LogPurged(ILogger logger, long purged, long kept, long left);

    [LoggerMessage(LogLevel.Information, "Content retention removed {Count} rows (another instance held the lock: {Skipped})")]
    private static partial void LogContentRetention(ILogger logger, long count, bool skipped);

    [LoggerMessage(LogLevel.Error, "Maintenance step {Step} failed; it runs again tomorrow")]
    private static partial void LogStepFailed(ILogger logger, Exception exception, string step);
}
