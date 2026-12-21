using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Kalla.Domain.Entities;
using Kalla.Infrastructure.Persistence;
using Kalla.TestKit;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Settings;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The audit step in the nightly run (data-model §8, #1601): <see cref="RetentionService"/> calls
/// <c>audit.rag_retention_audit_step</c> after the chat step, and a run that removed audit entries writes one
/// <c>audit."AuditLog"</c> entry as <c>system:retention</c> with the count, also when a later batch fails; a run that
/// removed none writes none. The collection's database is shared with classes that write no audit entries this old; each
/// test puts the settings row back as it found it and leaves none of its rows behind.
/// </summary>
[Collection(AdminDatabaseGroup1.Name)]
public sealed class AuditRetentionRunTests(AdminDatabaseFixture database)
{
    private const string Old = "retention-old";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_that_removes_old_audit_entries_writes_one_system_retention_entry()
    {
        var since = DateTimeOffset.UtcNow;
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Migrator));
        var restore = await KeepAuditFor730DaysAsync(db);
        try
        {
            db.AuditLog.AddRange(
                Entry(since.AddDays(-1000), Old), Entry(since.AddDays(-1001), Old), Entry(since.AddDays(-100), "retention-kept"));
            await db.SaveChangesAsync(Ct);
            var retention = Retention();

            (await retention.RunOnceAsync(Ct)).ShouldBeGreaterThanOrEqualTo(2);
            (await db.AuditLog.AsNoTracking().Where(e => e.Action.StartsWith("retention-")).Select(e => e.Action).ToListAsync(Ct)).ShouldBe(["retention-kept"]);
            var entry = (await RunEntriesAsync(db, since)).ShouldHaveSingleItem();
            entry.Action.ShouldBe(RetentionService.RetentionAuditAction);
            entry.Service.ShouldBe(AdminContext.ServiceName);
            using (var details = JsonDocument.Parse(entry.Details!))
            {
                details.RootElement.GetProperty("deleted").GetInt64().ShouldBe(2);
                details.RootElement.GetProperty("complete").GetBoolean().ShouldBeTrue();
            }

            // Nothing older is left: the next run removes no audit entry and writes none.
            await retention.RunOnceAsync(Ct);
            (await RunEntriesAsync(db, since)).Count.ShouldBe(1);
        }
        finally
        {
            await DeleteTestRowsAsync(db, since);
            await restore();
        }
    }

    [Fact]
    public async Task A_run_whose_later_batch_fails_still_records_what_its_earlier_batches_removed()
    {
        var since = DateTimeOffset.UtcNow;
        var owner = database.Connection(RagDatabase.Migrator);
        await using var db = TestPostgres.Context(owner);
        var restore = await KeepAuditFor730DaysAsync(db);
        try
        {
            await RunPoisonedAsync(owner, since, db);
        }
        finally
        {
            await ExecuteAsync(owner, """
                DROP TRIGGER IF EXISTS test_refuse_poison ON audit."AuditLog";
                DROP FUNCTION IF EXISTS audit.test_refuse_poison();
                """, CancellationToken.None);
            await DeleteTestRowsAsync(db, since);
            await restore();
        }
    }

    private async Task RunPoisonedAsync(string owner, DateTimeOffset since, RagDbContext db)
    {
        // A full first batch of old entries, then one younger entry whose delete fails: the second batch throws.
        await ExecuteAsync(owner, $"""
            INSERT INTO audit."AuditLog" ("Timestamp", "Actor", "Action", "EntityType", "Service")
            SELECT now() - interval '1000 days' - g * interval '1 minute', 'system:test', '{Old}', 'Test', 'kalla-admin'
            FROM generate_series(1, {RetentionService.BatchSize}) g;
            INSERT INTO audit."AuditLog" ("Timestamp", "Actor", "Action", "EntityType", "Service")
            VALUES (now() - interval '900 days', 'system:test', 'retention-poison', 'Test', 'kalla-admin');
            CREATE FUNCTION audit.test_refuse_poison() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                IF OLD."Action" = 'retention-poison' THEN RAISE EXCEPTION 'poisoned batch'; END IF;
                RETURN OLD;
            END $$;
            CREATE TRIGGER test_refuse_poison BEFORE DELETE ON audit."AuditLog" FOR EACH ROW EXECUTE FUNCTION audit.test_refuse_poison();
            """);

        (await Retention().RunOnceAsync(Ct)).ShouldBeGreaterThanOrEqualTo(RetentionService.BatchSize);

        (await db.AuditLog.AsNoTracking().CountAsync(e => e.Action == Old, Ct)).ShouldBe(0);
        (await db.AuditLog.AsNoTracking().CountAsync(e => e.Action == "retention-poison", Ct)).ShouldBe(1);
        var entry = (await RunEntriesAsync(db, since)).ShouldHaveSingleItem();
        using var details = JsonDocument.Parse(entry.Details!);
        details.RootElement.GetProperty("deleted").GetInt64().ShouldBe(RetentionService.BatchSize);
        details.RootElement.GetProperty("complete").GetBoolean().ShouldBeFalse();
    }

    /// <summary>
    /// Sets <c>Settings.AuditRetentionDays</c> to 730, making the row when there is none, and returns what puts it back as it
    /// was: the value before, or no row.
    /// </summary>
    private static async Task<Func<Task>> KeepAuditFor730DaysAsync(RagDbContext db)
    {
        var row = await db.Settings.SingleOrDefaultAsync(Ct);
        var made = row is null;
        if (row is null)
        {
            row = new PlatformSettings { UpdatedAt = DateTimeOffset.UtcNow };
            db.Settings.Add(row);
        }

        var previous = row.AuditRetentionDays;
        row.AuditRetentionDays = 730;
        await db.SaveChangesAsync(Ct);
        db.ChangeTracker.Clear();
        return made
            ? () => db.Settings.ExecuteDeleteAsync(CancellationToken.None)
            : () => db.Settings.ExecuteUpdateAsync(u => u.SetProperty(x => x.AuditRetentionDays, previous), CancellationToken.None);
    }

    /// <summary>The test's entries and the runs' own entries since <paramref name="since"/>.</summary>
    private static Task<int> DeleteTestRowsAsync(RagDbContext db, DateTimeOffset since) => db.AuditLog
        .Where(e => e.Action.StartsWith("retention-")
            || (e.Actor == RetentionService.RetentionActor && e.EntityType == RetentionService.RetentionAuditEntityType && e.Timestamp >= since))
        .ExecuteDeleteAsync(CancellationToken.None);

    /// <summary>The retention service on the collection's database as <c>kalla_admin</c>, as kalla-admin runs it.</summary>
    private RetentionService Retention()
    {
        var services = new ServiceCollection()
            .AddScoped<RagDbContext>(_ => TestPostgres.Context(database.Connection(RagDatabase.Admin)))
            .BuildServiceProvider();
        return new RetentionService(services.GetRequiredService<IServiceScopeFactory>(), Options.Create(new AdminOptions()), TimeProvider.System,
            NullLogger<RetentionService>.Instance);
    }

    private static AuditLogEntry Entry(DateTimeOffset at, string action) =>
        new() { Timestamp = at, Actor = "system:test", Action = action, EntityType = "Test", Service = AdminContext.ServiceName };

    /// <summary>The audit retention's entries written since <paramref name="since"/>.</summary>
    private static Task<List<AuditLogEntry>> RunEntriesAsync(RagDbContext db, DateTimeOffset since) => db.AuditLog.AsNoTracking()
        .Where(e => e.Actor == RetentionService.RetentionActor && e.EntityType == RetentionService.RetentionAuditEntityType && e.Timestamp >= since)
        .ToListAsync(Ct);

    private static async Task ExecuteAsync(string connectionString, string sql, CancellationToken? cancellationToken = null)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken ?? Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken ?? Ct);
    }
}
