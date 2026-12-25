using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Sources;
using Kalla.Worker.Connectors.Persistence;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Engine;

/// <summary>A source as the scheduler sees it.</summary>
internal sealed record ScheduledSource(Guid SourceId, string Type, string Classification, Guid? DepartmentId, string? Schedule, DateTimeOffset CreatedAt,
    DateTimeOffset? LastScheduledFor, bool Running);

/// <summary>
/// The scheduler of engine design §9.6: every <c>Worker:SchedulerSeconds</c> (60 s) the instance holding the advisory lock
/// evaluates each active source's cron (<c>Sources.Schedule</c>, else <c>Settings.DefaultSchedules</c> by type; uploads
/// never) in Europe/Stockholm with Cronos. The next occurrence after the last scheduled run (else after the source's
/// <c>CreatedAt</c>, never its <c>UpdatedAt</c>, which every edit moves) plus a deterministic per-source jitter
/// (<c>hash(sourceId) mod Settings.ScheduleJitterMinutes</c>) is due once it has passed and no run of the source is running; it enqueues one <c>sync</c> with <c>ScheduledFor</c> = the occurrence
/// (dedup <c>sync:{sourceId}</c>), so missed occurrences after an outage collapse into one run. DST gaps run once at the
/// next valid time, overlaps once (Cronos). In the same pass a run whose source has another level now ends (engine design §15), and an idle source whose settings changed in scope, identity or level
/// since its newest <c>sync</c> run gets a <c>config-change</c> sync now (connectors design §12.4, <see cref="SettingsEffects"/>).
/// A closed source whose approval is not in force gets neither, and its run that is going ends (<see cref="ApprovalGate"/>).
/// </summary>
internal sealed partial class SyncScheduler(
    JobDatabase database,
    IJobQueue queue,
    EngineSettings settings,
    RunStore runs,
    IOptions<WorkerOptions> options,
    TimeProvider time,
    ILogger<SyncScheduler> logger) : BackgroundService
{

    private const long LockKey = 0x5241_4731_0002;

    private const string SourcesSql = """
        SELECT s."Id", s."Type", s."Classification", c."DepartmentId", s."Schedule", s."CreatedAt",
               (SELECT max(r."ScheduledFor") FROM content."Runs" r WHERE r."SourceId" = s."Id" AND r."Trigger" = 'schedule'),
               EXISTS (SELECT 1 FROM content."Runs" r WHERE r."SourceId" = s."Id" AND r."State" = 'running')
        FROM config."Sources" s JOIN config."Collections" c ON c."Id" = s."CollectionId"
        WHERE s."State" = 'active' AND s."DeletedAt" IS NULL AND c."DeletedAt" IS NULL
        """;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.SchedulerSeconds), time);
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await TickAsync(stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogFailed(logger, ex);
            }
        }
    }

    /// <summary>One pass under the advisory lock; returns the syncs enqueued.</summary>
    public async Task<int> TickAsync(CancellationToken cancellationToken)
    {
        var values = await settings.GetAsync(cancellationToken);
        var now = time.GetUtcNow();
        await using var connection = await database.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var lockCommand = new NpgsqlCommand("SELECT pg_try_advisory_xact_lock($1)", connection, transaction) { Parameters = { Db.P(LockKey) } })
        {
            if (await lockCommand.ExecuteScalarAsync(cancellationToken) is not true)
            {
                return 0;
            }
        }

        await SettingsEffects.EndStaleRunsAsync(transaction, runs, logger, cancellationToken);
        var reservations = await HostReservationSource.ReadAsync(connection, transaction, cancellationToken);
        await ApprovalGate.EndRunsAsync(transaction, runs, reservations, now, logger, cancellationToken);
        var sources = new List<ScheduledSource>();
        await using (var command = new NpgsqlCommand(SourcesSql, connection, transaction))
        await using (var reader = await command.ExecuteReaderAsync(cancellationToken))
        {
            while (await reader.ReadAsync(cancellationToken))
            {
                sources.Add(new ScheduledSource(reader.GetGuid(0), reader.GetString(1), reader.GetString(2), Db.Nullable<Guid>(reader, 3), Db.String(reader, 4),
                    reader.GetFieldValue<DateTimeOffset>(5), Db.Nullable<DateTimeOffset>(reader, 6), reader.GetBoolean(7)));
            }
        }

        var jobs = new List<JobRequest>();
        // A closed source without an approval in force gets no sync: neither its schedule's nor one for changed settings.
        var scheduled = sources.Select(s => s.SourceId).Where(id => !reservations.MayFetch(id, now)).ToHashSet();
        foreach (var source in sources.Where(s => !scheduled.Contains(s.SourceId)).ToList())
        {
            if (Due(source, values, now) is not { } due)
            {
                continue;
            }

            var payload = new SyncPayload { SourceId = source.SourceId, Kind = SyncKind.Sync, Trigger = RunTrigger.Schedule, ScheduledFor = due.Occurrence };
            jobs.Add(new JobRequest(JobClasses.Sync, source.DepartmentId, source.Classification, ContractJson.Serialize(payload))
            {
                DedupKey = JobDedupKeys.Sync(source.SourceId),
            });
            scheduled.Add(source.SourceId);
            LogDue(logger, source.SourceId, due.Occurrence, (now - due.At).TotalSeconds);
        }

        jobs.AddRange(await SettingsEffects.ChangedAsync(transaction, scheduled, logger, cancellationToken));
        var enqueued = jobs.Count == 0 ? 0 : (await queue.EnqueueAsync(jobs, transaction, cancellationToken)).Count;
        await transaction.CommitAsync(cancellationToken);
        return enqueued;
    }

    /// <summary>
    /// The occurrence due now and when it became due (occurrence + jitter), or null: not while a run of the source is
    /// running, and by the shared rule otherwise (<see cref="SourceSchedules"/>, which the admin's next-run row uses too).
    /// </summary>
    public static (DateTimeOffset Occurrence, DateTimeOffset At)? Due(ScheduledSource source, EngineSettingsValues values, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(values);
        if (source.Running)
        {
            return null;
        }

        var schedule = SourceSchedules.InForce(source.Type, source.Schedule, values.DefaultSchedules);
        return SourceSchedules.Next(schedule, source.SourceId, values.ScheduleJitterMinutes, source.CreatedAt, source.LastScheduledFor, now) is { } run
            && run.At <= now
            ? (run.Occurrence, run.At)
            : null;
    }

    [LoggerMessage(LogLevel.Information, "Source {SourceId}: scheduled sync for {ScheduledFor} enqueued ({LagSeconds:F0} s after due)")]
    private static partial void LogDue(ILogger logger, Guid sourceId, DateTimeOffset scheduledFor, double lagSeconds);

    [LoggerMessage(LogLevel.Warning, "The scheduler pass failed; it runs again at the next tick")]
    private static partial void LogFailed(ILogger logger, Exception exception);
}
