using System.Diagnostics.Metrics;
using Npgsql;
using Kalla.Domain.Entities;

namespace Kalla.AdminApi.Home;

/// <summary>
/// The gauges kalla-admin emits for monitoring (Decisions "Monitoring"; repo-and-deployment §9), read when the metrics are
/// collected, once per export interval, and never without an OTLP endpoint (nothing collects them then):
/// <list type="bullet">
/// <item><c>rag.jobs.queued</c> and <c>rag.jobs.age</c> by <c>class</c>: the jobs ready now (queued, <c>AvailableAt</c> passed)
/// and the longest wait since one of them became ready, by the database's clock, from <c>IX_Jobs_Ready</c>; every class is
/// reported, 0 when it has none. A job that waits out its back-off is not ready, so the age says "ready work is not moving".</item>
/// <item>Where <see cref="BackupStatus.StatusFileKey"/> is set, the backup's gauges from <c>backup.prom</c> by Home's rules
/// (<see cref="BackupStatus.Gauges"/>): <c>rag.backup.status_age</c>, and while the status is trusted <c>rag.backup.age</c> and
/// <c>rag.backup.wal_archive_age</c>. No status, nothing.</item>
/// </list>
/// Each instance of a rolling update reports the same values; alert on the maximum (docs/runbook.md, <i>Alerting</i>). A read
/// serves every gauge of one collection: one that is younger than <see cref="Reuse"/> is not repeated.
/// </summary>
public sealed partial class MonitoringGauges : IHostedService
{
    /// <summary>The ready jobs and the longest wait by class (data-model §4.1's <c>IX_Jobs_Ready</c>; measured, to-verify row 198).</summary>
    internal const string QueueSql = """
        SELECT "Class", count(*) AS "Ready", extract(epoch FROM now() - min("AvailableAt"))::float8 AS "AgeSeconds"
        FROM content."Jobs" WHERE "State" = 'queued' AND "AvailableAt" <= now() GROUP BY "Class"
        """;

    /// <summary>How long one read serves the gauges: the instruments of one collection are observed one after the other.</summary>
    public static readonly TimeSpan Reuse = TimeSpan.FromSeconds(10);

    /// <summary>The queue query's limit: the export runs on its own thread, and a slow database must not hold it.</summary>
    public const int QueueTimeoutSeconds = 10;

    private readonly NpgsqlDataSource _dataSource;
    private readonly IConfiguration _configuration;
    private readonly TimeProvider _time;
    private readonly ILogger<MonitoringGauges> _logger;
    private readonly Lock _gate = new();
    private (DateTimeOffset At, IReadOnlyList<QueueClass> Classes)? _queue;
    private (DateTimeOffset At, BackupGauges? Gauges)? _backup;

    public MonitoringGauges(NpgsqlDataSource dataSource, IConfiguration configuration, TimeProvider time, IMeterFactory meters,
        ILogger<MonitoringGauges> logger)
    {
        ArgumentNullException.ThrowIfNull(meters);
        _dataSource = dataSource;
        _configuration = configuration;
        _time = time;
        _logger = logger;
        var meter = meters.Create(Microsoft.Extensions.Hosting.Extensions.TelemetryName);
        // Named callbacks: scripts/handbook/generate.py reads each instrument's arguments, which a lambda's => would confuse.
        meter.CreateObservableGauge<long>("rag.jobs.queued", ObserveQueued, description: "Jobs ready now by class (queued, available).");
        meter.CreateObservableGauge<double>("rag.jobs.age", ObserveAge, unit: "s",
            description: "Longest wait of a ready job by class, since it became ready; 0 for a class with none.");
        meter.CreateObservableGauge<long>("rag.backup.status_age", ObserveStatusAge, unit: "s",
            description: "Age of the backup status (backup.prom); from 600 on it is not trusted and the backup's ages are not emitted.");
        meter.CreateObservableGauge<long>("rag.backup.age", ObserveBackupAge, unit: "s",
            description: "Since the end of the newest backup of any type, while the backup status is trusted.");
        meter.CreateObservableGauge<long>("rag.backup.wal_archive_age", ObserveWalArchiveAge, unit: "s",
            description: "Since the newest archived WAL while unarchived WAL exists; not emitted while nothing was archived.");
    }

    private IEnumerable<Measurement<long>> ObserveQueued() => Queue().Select(c => new Measurement<long>(c.Ready, Class(c.Class)));

    private IEnumerable<Measurement<double>> ObserveAge() => Queue().Select(c => new Measurement<double>(c.AgeSeconds, Class(c.Class)));

    private IEnumerable<Measurement<long>> ObserveStatusAge() => Backup() is { } b ? [new(b.StatusAge)] : [];

    private IEnumerable<Measurement<long>> ObserveBackupAge() => Backup() is { Age: { } age } ? [new(age)] : [];

    private IEnumerable<Measurement<long>> ObserveWalArchiveAge() => Backup() is { WalArchiveAge: { } wal } ? [new(wal)] : [];

    /// <summary>One class's ready jobs and its longest wait in seconds (0 with none).</summary>
    public sealed record QueueClass(string Class, long Ready, double AgeSeconds);

    /// <summary>The queue's gauges by class, every class of <see cref="JobClasses.All"/> included; none when the read failed.</summary>
    public IReadOnlyList<QueueClass> Queue()
    {
        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_queue is { } cached && now - cached.At < Reuse)
            {
                return cached.Classes;
            }
        }

        IReadOnlyList<QueueClass> classes;
        try
        {
            classes = ReadQueue();
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or TimeoutException)
        {
            QueueReadFailed(e);
            classes = [];
        }

        lock (_gate)
        {
            _queue = (now, classes);
        }

        return classes;
    }

    /// <summary>The backup's gauges from the status file; null without a status file setting or a status.</summary>
    public BackupGauges? Backup()
    {
        var path = _configuration[BackupStatus.StatusFileKey];
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var now = _time.GetUtcNow();
        lock (_gate)
        {
            if (_backup is { } cached && now - cached.At < Reuse)
            {
                return cached.Gauges;
            }
        }

        string? text;
        try
        {
            text = File.ReadAllText(path.Trim());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            text = null;
        }

        var gauges = BackupStatus.Gauges(text, now);
        lock (_gate)
        {
            _backup = (now, gauges);
        }

        return gauges;
    }

    private List<QueueClass> ReadQueue()
    {
        Dictionary<string, QueueClass> read = new(StringComparer.Ordinal);
        using (var connection = _dataSource.OpenConnection())
        using (var command = new NpgsqlCommand(QueueSql, connection) { CommandTimeout = QueueTimeoutSeconds })
        using (var reader = command.ExecuteReader())
        {
            while (reader.Read())
            {
                var name = reader.GetString(0);
                read[name] = new QueueClass(name, reader.GetInt64(1), Math.Max(0, reader.GetDouble(2)));
            }
        }

        return [.. JobClasses.All.Select(c => read.GetValueOrDefault(c) ?? new QueueClass(c, 0, 0)),
            .. read.Values.Where(c => !JobClasses.All.Contains(c.Class))];
    }

    private static KeyValuePair<string, object?> Class(string name) => new("class", name);

    // The instruments exist from the host's start: constructing this service creates them.
    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    [LoggerMessage(Level = LogLevel.Warning, Message = "The queue gauges could not be read; none are emitted this time")]
    private partial void QueueReadFailed(Exception exception);
}
