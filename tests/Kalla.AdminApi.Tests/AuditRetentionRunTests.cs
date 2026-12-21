using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Kalla.Domain.Entities;
using Kalla.TestKit;
using Kalla.AdminApi.Common;
using Kalla.AdminApi.Settings;

namespace Kalla.AdminApi.Tests;

/// <summary>
/// The audit step in the nightly run (data-model §8, #1601): <see cref="RetentionService"/> calls
/// <c>audit.rag_retention_audit_step</c> after the chat step, and a run that removed audit entries writes one
/// <c>audit."AuditLog"</c> entry as <c>system:retention</c> with the count; a run that removed none writes none.
/// </summary>
[Collection(AdminDatabaseGroup1.Name)]
public sealed class AuditRetentionRunTests(AdminDatabaseFixture database)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_run_that_removes_old_audit_entries_writes_one_system_retention_entry()
    {
        var marker = "retention-run-" + Guid.NewGuid().ToString("N");
        await using var db = TestPostgres.Context(database.Connection(RagDatabase.Migrator));
        var settings = await db.Settings.SingleOrDefaultAsync(Ct);
        if (settings is null)
        {
            settings = new PlatformSettings { UpdatedAt = DateTimeOffset.UtcNow };
            db.Settings.Add(settings);
        }

        var previous = settings.AuditRetentionDays;
        settings.AuditRetentionDays = 730;
        var since = DateTimeOffset.UtcNow;
        db.AuditLog.AddRange(
            new AuditLogEntry { Timestamp = since.AddDays(-1000), Actor = "system:test", Action = marker, EntityType = "Test", Service = AdminContext.ServiceName },
            new AuditLogEntry { Timestamp = since.AddDays(-1001), Actor = "system:test", Action = marker, EntityType = "Test", Service = AdminContext.ServiceName },
            new AuditLogEntry { Timestamp = since.AddDays(-100), Actor = "system:test", Action = marker, EntityType = "Test", Service = AdminContext.ServiceName });
        await db.SaveChangesAsync(Ct);
        try
        {
            await using var factory = database.HeaderFactory();
            var retention = new RetentionService(factory.Services.GetRequiredService<IServiceScopeFactory>(), Options.Create(new AdminOptions()),
                TimeProvider.System, NullLogger<RetentionService>.Instance);

            (await retention.RunOnceAsync(Ct)).ShouldBeGreaterThanOrEqualTo(2);
            (await db.AuditLog.AsNoTracking().Where(e => e.Action == marker).Select(e => e.Timestamp).ToListAsync(Ct))
                .ShouldHaveSingleItem().ShouldBe(since.AddDays(-100), TimeSpan.FromSeconds(1));

            var entries = await db.AuditLog.AsNoTracking()
                .Where(e => e.Actor == RetentionService.RetentionActor && e.EntityType == RetentionService.RetentionAuditEntityType && e.Timestamp >= since)
                .ToListAsync(Ct);
            var entry = entries.ShouldHaveSingleItem();
            entry.Action.ShouldBe(RetentionService.RetentionAuditAction);
            entry.Service.ShouldBe(AdminContext.ServiceName);
            using var details = JsonDocument.Parse(entry.Details!);
            details.RootElement.GetProperty("deleted").GetInt64().ShouldBeGreaterThanOrEqualTo(2);

            // Nothing older is left: the next run removes no audit entry and writes none.
            await retention.RunOnceAsync(Ct);
            (await db.AuditLog.AsNoTracking()
                .CountAsync(e => e.Actor == RetentionService.RetentionActor && e.EntityType == RetentionService.RetentionAuditEntityType && e.Timestamp >= since, Ct))
                .ShouldBe(1);
        }
        finally
        {
            await db.Settings.ExecuteUpdateAsync(u => u.SetProperty(x => x.AuditRetentionDays, previous), Ct);
        }
    }
}
