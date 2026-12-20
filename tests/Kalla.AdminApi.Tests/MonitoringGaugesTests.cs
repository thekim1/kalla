using System.Diagnostics.Metrics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.Metrics.Testing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Home;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The gauges kalla-admin emits for monitoring (Decisions "Monitoring"): <c>rag.jobs.queued</c> and <c>rag.jobs.age</c> by class
/// from the queue as <c>kalla_admin</c> reads it (the ready jobs, the longest wait since one became ready, every class reported),
/// and, where <c>Backup:StatusFile</c> is set, the backup's gauges from <c>backup.prom</c> by Home's rules: a fresh status's
/// ages, a stale status's own age alone, no WAL age at -1, nothing without a status or the setting. The class owns the queued
/// jobs of its collection's database: it cancels them before each queue test.
/// </summary>
[Collection(AdminDatabaseGroup5.Name)]
public sealed class MonitoringGaugesTests(AdminDatabaseFixture database) : IDisposable
{
    private static readonly string Meter = Microsoft.Extensions.Hosting.Extensions.TelemetryName;
    private static readonly DateTimeOffset Now = new(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
    private readonly List<ServiceProvider> _services = [];
    private readonly List<string> _files = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The gauges on a meter factory of their own (<see cref="Meters"/>), so no other instance's instruments are collected.</summary>
    private MonitoringGauges Gauges(NpgsqlDataSource dataSource, TimeProvider time, string? statusFile = null)
    {
        var services = new ServiceCollection().AddMetrics().BuildServiceProvider();
        _services.Add(services);
        return new(dataSource, new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [BackupStatus.StatusFileKey] = statusFile }).Build(),
            time, services.GetRequiredService<IMeterFactory>(), NullLogger<MonitoringGauges>.Instance);
    }

    /// <summary>The meter factory of the last <see cref="Gauges"/>.</summary>
    private IMeterFactory Meters => _services[^1].GetRequiredService<IMeterFactory>();

    [Fact]
    public async Task The_queue_gauges_count_the_ready_jobs_and_their_longest_wait_by_class()
    {
        await using var owner = NpgsqlDataSource.Create(database.Connection(null));
        await ExecuteAsync(owner, """UPDATE content."Jobs" SET "State" = 'cancelled', "CompletedAt" = now() WHERE "State" = 'queued'""");
        // fetch: three ready (the oldest ready for five minutes, though enqueued an hour ago), one waiting out its back-off, one
        // running; embed: one ready for 30 s; parse: one dead. The other classes have none.
        await ExecuteAsync(owner, """
            INSERT INTO content."Jobs" ("Id", "Class", "Classification", "Payload", "State", "MaxAttempts", "EnqueuedAt", "AvailableAt") VALUES
              (gen_random_uuid(), 'fetch', 'public', '{}', 'queued', 3, now() - interval '1 hour', now() - interval '5 minutes'),
              (gen_random_uuid(), 'fetch', 'public', '{}', 'queued', 3, now(), now() - interval '2 minutes'),
              (gen_random_uuid(), 'fetch', 'public', '{}', 'queued', 3, now(), now() - interval '1 minute'),
              (gen_random_uuid(), 'fetch', 'public', '{}', 'queued', 3, now() - interval '2 hours', now() + interval '10 minutes'),
              (gen_random_uuid(), 'fetch', 'public', '{}', 'running', 3, now() - interval '3 hours', now() - interval '3 hours'),
              (gen_random_uuid(), 'embed', 'public', '{}', 'queued', 3, now(), now() - interval '30 seconds'),
              (gen_random_uuid(), 'parse', 'public', '{}', 'dead', 3, now() - interval '3 hours', now() - interval '3 hours')
            """);
        await using var admin = NpgsqlDataSource.Create(database.Connection(RagDatabase.Admin));
        var time = new FakeTimeProvider(Now);
        var gauges = Gauges(admin, time);
        using var queued = new MetricCollector<long>(Meters, Meter, "rag.jobs.queued");
        using var age = new MetricCollector<double>(Meters, Meter, "rag.jobs.age");

        queued.RecordObservableInstruments();
        age.RecordObservableInstruments();

        var counts = ByClass(queued.GetMeasurementSnapshot());
        counts.Keys.ShouldBe(JobClasses.All, ignoreOrder: true);
        counts[JobClasses.Fetch].ShouldBe(3);
        counts[JobClasses.Embed].ShouldBe(1);
        counts.Where(c => c.Key is not (JobClasses.Fetch or JobClasses.Embed)).ShouldAllBe(c => c.Value == 0);
        var waits = ByClass(age.GetMeasurementSnapshot());
        waits.Keys.ShouldBe(JobClasses.All, ignoreOrder: true);
        // Since it became ready, not since it was enqueued; a little more than the inserts' age by the time it is read.
        waits[JobClasses.Fetch].ShouldBeInRange(300, 360);
        waits[JobClasses.Embed].ShouldBeInRange(30, 90);
        waits[JobClasses.Parse].ShouldBe(0);
        gauges.Queue().ShouldNotBeEmpty();

        // One read serves a collection's instruments; the next collection reads again.
        await ExecuteAsync(owner, """
            INSERT INTO content."Jobs" ("Id", "Class", "Classification", "Payload", "State", "MaxAttempts", "AvailableAt")
            VALUES (gen_random_uuid(), 'parse', 'public', '{}', 'queued', 3, now())
            """);
        gauges.Queue().Single(c => c.Class == JobClasses.Parse).Ready.ShouldBe(0);
        time.Advance(MonitoringGauges.Reuse);
        gauges.Queue().Single(c => c.Class == JobClasses.Parse).Ready.ShouldBe(1);
    }

    [Fact]
    public async Task Kalla_admin_starts_the_gauges_on_its_meter()
    {
        // The service as kalla-admin registers it: resolved by the host, on its database as kalla_admin, on the meter it exports.
        await using var factory = database.Factory([typeof(MonitoringGauges)]);
        factory.Services.GetServices<IHostedService>().OfType<MonitoringGauges>().ShouldHaveSingleItem();
        using var queued = new MetricCollector<long>(factory.Services.GetRequiredService<IMeterFactory>(), Meter, "rag.jobs.queued");

        queued.RecordObservableInstruments();

        queued.GetMeasurementSnapshot().Select(m => (string)m.Tags["class"]!).ShouldBe(JobClasses.All, ignoreOrder: true);
    }

    [Fact]
    public void A_queue_that_cannot_be_read_gives_no_gauge()
    {
        using var unreachable = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Timeout=2;Pooling=false");
        var gauges = Gauges(unreachable, new FakeTimeProvider(Now));
        using var queued = new MetricCollector<long>(Meters, Meter, "rag.jobs.queued");

        queued.RecordObservableInstruments();

        queued.GetMeasurementSnapshot().ShouldBeEmpty();
        gauges.Queue().ShouldBeEmpty();
    }

    [Fact]
    public void A_fresh_status_gives_the_backup_and_wal_ages_plus_the_status_age()
    {
        // Read two minutes ago, with the newest backup an hour old then and the WAL 40 s behind.
        var collected = Collect(BackupStatusTests.Prom(TimeSpan.FromMinutes(2), walAge: 40, age: 3600, now: Now));

        collected["rag.backup.status_age"].ShouldBe([120]);
        collected["rag.backup.age"].ShouldBe([3720]);
        collected["rag.backup.wal_archive_age"].ShouldBe([160]);
    }

    [Fact]
    public void A_stale_status_gives_its_own_age_alone()
    {
        var collected = Collect(BackupStatusTests.Prom(TimeSpan.FromMinutes(10), walAge: 40, age: 3600, now: Now));

        collected["rag.backup.status_age"].ShouldBe([600]);
        collected["rag.backup.age"].ShouldBeEmpty();
        collected["rag.backup.wal_archive_age"].ShouldBeEmpty();

        // Trusted until ten minutes, as Home's items.
        var fresh = Collect(BackupStatusTests.Prom(TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59), age: 60, now: Now));
        fresh["rag.backup.status_age"].ShouldBe([599]);
        fresh["rag.backup.age"].ShouldBe([659]);
    }

    [Fact]
    public void A_wal_age_of_minus_one_is_not_emitted()
    {
        var collected = Collect(BackupStatusTests.Prom(TimeSpan.FromMinutes(1), walAge: -1, age: 100, now: Now));

        collected["rag.backup.wal_archive_age"].ShouldBeEmpty();
        collected["rag.backup.age"].ShouldBe([160]);
        collected["rag.backup.status_age"].ShouldBe([60]);
    }

    [Fact]
    public void Without_a_status_or_the_setting_there_is_no_backup_gauge()
    {
        // A file that is missing, or holds no status the script wrote.
        Collect(null).Values.ShouldAllBe(v => v.Length == 0);
        Collect("# not a status\nsomething else 1\n").Values.ShouldAllBe(v => v.Length == 0);

        // No Backup:StatusFile: the deployment takes no backups (the Portainer stack).
        using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1");
        var gauges = Gauges(dataSource, new FakeTimeProvider(Now), statusFile: null);
        using var status = new MetricCollector<long>(Meters, Meter, "rag.backup.status_age");
        status.RecordObservableInstruments();
        status.GetMeasurementSnapshot().ShouldBeEmpty();
        gauges.Backup().ShouldBeNull();
    }

    [Fact]
    public void A_status_is_read_again_after_the_reuse_window()
    {
        var path = StatusFile(BackupStatusTests.Prom(TimeSpan.FromMinutes(1), now: Now));
        using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1");
        var time = new FakeTimeProvider(Now);
        var gauges = Gauges(dataSource, time, path);
        gauges.Backup()!.StatusAge.ShouldBe(60);

        File.WriteAllText(path, BackupStatusTests.Prom(TimeSpan.Zero, now: Now + MonitoringGauges.Reuse));
        time.Advance(TimeSpan.FromSeconds(5));
        gauges.Backup()!.StatusAge.ShouldBe(60, "within the window the first read serves");
        time.Advance(MonitoringGauges.Reuse);
        gauges.Backup()!.StatusAge.ShouldBe(5);
    }

    /// <summary>The backup's three gauges for a status file holding <paramref name="prom"/> (null: no file), collected at <see cref="Now"/>.</summary>
    private Dictionary<string, long[]> Collect(string? prom)
    {
        var path = prom is null ? Path.Combine(Path.GetTempPath(), "kalla-no-status-" + Guid.NewGuid().ToString("N")) : StatusFile(prom);
        using var dataSource = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1");
        _ = Gauges(dataSource, new FakeTimeProvider(Now), path);
        Dictionary<string, long[]> collected = new(StringComparer.Ordinal);
        foreach (var name in new[] { "rag.backup.status_age", "rag.backup.age", "rag.backup.wal_archive_age" })
        {
            using var collector = new MetricCollector<long>(Meters, Meter, name);
            collector.RecordObservableInstruments();
            collected[name] = [.. collector.GetMeasurementSnapshot().Select(m => m.Value)];
        }

        return collected;
    }

    private string StatusFile(string prom)
    {
        var path = Path.Combine(Path.GetTempPath(), "kalla-backup-" + Guid.NewGuid().ToString("N") + ".prom");
        File.WriteAllText(path, prom);
        _files.Add(path);
        return path;
    }

    private static Dictionary<string, T> ByClass<T>(IReadOnlyList<CollectedMeasurement<T>> measurements) where T : struct =>
        measurements.ToDictionary(m => (string)m.Tags["class"]!, m => m.Value, StringComparer.Ordinal);

    private static async Task ExecuteAsync(NpgsqlDataSource dataSource, string sql)
    {
        await using var command = dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(Ct);
    }

    public void Dispose()
    {
        foreach (var file in _files)
        {
            File.Delete(file);
        }

        foreach (var services in _services)
        {
            services.Dispose();
        }
    }
}
