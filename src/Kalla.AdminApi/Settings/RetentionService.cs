using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.AdminApi.Common;

namespace Kalla.AdminApi.Settings;

/// <summary>
/// The nightly retention of the config schema (adapted from the gateway's <c>RetentionService</c>; data-model §8): calls
/// <c>config.rag_retention_config_step</c> (expired admin sessions and admin assistant conversations, outbox rows older than 30 days) until a batch comes back
/// smaller than the batch size. It also purges deleted assistants after 30 days and deleted sources and knowledge bases once their content is gone (B-51, B-53). Each batch is one statement under <c>pg_try_advisory_xact_lock</c>, so several instances
/// share or skip the work (repo-and-deployment §3, <c>Admin:Retention</c>). Then <c>config.rag_release_reserved_hosts</c> frees the hosts of closed sources that nothing is left of. The chat step (<c>chat.rag_retention_chat_step</c>) runs after it under its own lock,
/// then the audit step (<c>audit.rag_retention_audit_step</c>: entries older than <c>Settings.AuditRetentionDays</c>, at least 90
/// days, none while the setting is null) under a lock of its own; a run whose audit step removed rows writes one
/// <c>audit."AuditLog"</c> entry as <see cref="RetentionActor"/>.
/// </summary>
public sealed partial class RetentionService(IServiceScopeFactory scopes, IOptions<AdminOptions> options, TimeProvider time, ILogger<RetentionService> logger)
    : BackgroundService
{
    /// <summary>Rows per step and table; each call is its own short transaction.</summary>
    public const int BatchSize = 5000;

    /// <summary>Advisory lock key of the config step ("RAG0" + 0x13; #624: 0x11 is the model sync's).</summary>
    /// <remarks>
    /// The advisory lock keys in use, each held by one job only: 0x01 job reaper, 0x02 content cleanup, 0x03 content
    /// retention, 0x04 the upload slots' seed (<c>UploadSlotLock</c>), 0x10 organisation sync, 0x11 model sync, 0x12 chat
    /// retention step, 0x13 this step, 0x14 handbook sync, 0x15 the drift leader's per-server seed, 0x16 the audit
    /// retention step, 0x17 the drift leader's writes, 0x21 feedback import. <c>AdvisoryLockKeyTests</c> checks that no two are equal (#1613).
    /// </remarks>
    public const long ConfigStepLockKey = 0x5241_4730_0013;

    /// <summary>The chat step's advisory lock (chat design §13.1).</summary>
    public const long ChatStepLockKey = 0x5241_4730_0012;

    /// <summary>The audit step's advisory lock (data-model §8).</summary>
    public const long AuditStepLockKey = 0x5241_4730_0016;

    /// <summary>The audit actor of retention runs (data-model §8), as the worker's content retention.</summary>
    public const string RetentionActor = "system:retention";

    /// <summary>The action and entity type of the audit step's entry.</summary>
    public const string RetentionAuditAction = "retention";

    public const string RetentionAuditEntityType = "audit";

    /// <summary>After the worker's content maintenance (02:00), as the gateway's nightly run.</summary>
    public static readonly TimeOnly RunAt = new(3, 0);

    private int _running;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Retention)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            var now = time.GetUtcNow();
            await Task.Delay(NextRunAt(now) - now, time, stoppingToken);
            await RunOnceAsync(stoppingToken);
        }
    }

    /// <summary>
    /// The next 03:00 in Stockholm after <paramref name="now"/>; on the spring DST day a missing hour moves it one hour on.
    /// Copied from the worker's <c>MaintenanceService.NextRunAt</c>.
    /// </summary>
    public static DateTimeOffset NextRunAt(DateTimeOffset now) => NextRunAt(now, RunAt);

    /// <summary>The next <paramref name="runAt"/> in Stockholm after <paramref name="now"/>, as <see cref="NextRunAt(DateTimeOffset)"/>.</summary>
    public static DateTimeOffset NextRunAt(DateTimeOffset now, TimeOnly runAt)
    {
        var local = TimeZoneInfo.ConvertTime(now, StockholmTime.Zone);
        for (var day = 0; day <= 2; day++)
        {
            var candidate = DateOnly.FromDateTime(local.DateTime).AddDays(day).ToDateTime(runAt);
            if (StockholmTime.Zone.IsInvalidTime(candidate))
            {
                candidate = candidate.AddHours(1);
            }

            var at = new DateTimeOffset(candidate, StockholmTime.Zone.GetUtcOffset(candidate));
            if (at > now)
            {
                return at.ToUniversalTime();
            }
        }

        return now.AddDays(1);
    }

    /// <summary>
    /// One complete run; never throws except on shutdown. Returns the rows removed, or -1 when another instance held the
    /// lock (it does the rest).
    /// </summary>
    public async Task<long> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _running, 1) == 1)
        {
            return 0;
        }

        long removed = 0;
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
            long step;
            do
            {
                // -1: another instance holds this step's lock right now.
                step = await db.Database.SqlQuery<long>(
                    $"""SELECT CASE WHEN pg_try_advisory_xact_lock({ConfigStepLockKey}) THEN config.rag_retention_config_step({BatchSize}) ELSE -1 END AS "Value" """)
                    .SingleAsync(cancellationToken);
                removed += Math.Max(step, 0);
            }
            while (step >= BatchSize);

            var skipped = step < 0;

            // The hosts of closed sources that nothing is left of, once this run has removed the sources whose documents are purged.
            await db.Database.SqlQuery<int>(
                $"""SELECT CASE WHEN pg_try_advisory_xact_lock({ConfigStepLockKey}) THEN config.rag_release_reserved_hosts({time.GetUtcNow()}) ELSE -1 END AS "Value" """)
                .SingleAsync(cancellationToken);

            // Chat metadata (chat design §13.1: expired messages, then empty expired conversations, totals after 3 years).
            do
            {
                step = await db.Database.SqlQuery<long>(
                    $"""SELECT CASE WHEN pg_try_advisory_xact_lock({ChatStepLockKey}) THEN chat.rag_retention_chat_step({BatchSize}) ELSE -1 END AS "Value" """)
                    .SingleAsync(cancellationToken);
                removed += Math.Max(step, 0);
            }
            while (step >= BatchSize);

            skipped &= step < 0;

            // The audit log and the tool audit (data-model §8): the age and its minimum live in the function. Each batch commits
            // on its own, so the run's entry is written whatever ends the loop: a failed batch or a stop still records what went.
            long audit = 0;
            var complete = false;
            try
            {
                do
                {
                    step = await db.Database.SqlQuery<long>(
                        $"""SELECT CASE WHEN pg_try_advisory_xact_lock({AuditStepLockKey}) THEN audit.rag_retention_audit_step({BatchSize}) ELSE -1 END AS "Value" """)
                        .SingleAsync(cancellationToken);
                    audit += Math.Max(step, 0);
                }
                while (step >= BatchSize);

                complete = true;
            }
            finally
            {
                removed += audit;
                if (audit > 0)
                {
                    await RecordAuditRunAsync(audit, complete);
                }
            }

            skipped &= step < 0;
            LogRun(logger, removed, skipped);
            return skipped && removed == 0 ? -1 : removed;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogRunFailed(logger, ex is DbException { SqlState: { } state } ? $"{ex.GetType().Name} (SQL state {state})" : ex.GetType().Name, removed);
            return removed;
        }
        finally
        {
            Volatile.Write(ref _running, 0);
        }
    }

    /// <summary>
    /// The audit step's entry (data-model §8): one per run that removed audit rows, with the count and whether the run got to
    /// its end. Written in a scope of its own and without the run's token, after a failure or a stop too; a failure of this
    /// write is logged and never hides the run's own outcome.
    /// </summary>
    private async Task RecordAuditRunAsync(long deleted, bool complete)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<RagDbContext>();
            db.AuditLog.Add(new AuditLogEntry
            {
                Timestamp = time.GetUtcNow(), Actor = RetentionActor, Action = RetentionAuditAction, EntityType = RetentionAuditEntityType,
                Service = AdminContext.ServiceName, Details = JsonSerializer.Serialize(new { deleted, batchSize = BatchSize, complete }),
            });
            await db.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex)
        {
            LogAuditEntryFailed(logger, ex is DbException { SqlState: { } state } ? $"{ex.GetType().Name} (SQL state {state})" : ex.GetType().Name, deleted);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The audit retention's entry could not be written ({Error}); it removed {Deleted} audit rows")]
    private static partial void LogAuditEntryFailed(ILogger logger, string error, long deleted);

    [LoggerMessage(Level = LogLevel.Information, Message = "Config retention removed {Removed} rows (another instance held the lock: {Skipped})")]
    private static partial void LogRun(ILogger logger, long removed, bool skipped);

    [LoggerMessage(Level = LogLevel.Error, Message = "Config retention failed ({Error}) after removing {Removed} rows; the next run continues")]
    private static partial void LogRunFailed(ILogger logger, string error, long removed);
}
