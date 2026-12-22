using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// #1636 (data-model §8, §9): a quarantined file's row is deleted once its <c>PurgeAfter</c> has passed, not before, and its
/// blob is tombstoned unless another row still has the file. The blob then waits out the blob purge delay, also when the
/// file was purged once before and its old tombstone is still there.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class QuarantinePurgeTests(RagDatabaseFixture database) : EngineTest(database.ResetAsync)
{
    [Fact]
    public async Task A_quarantined_file_is_removed_after_its_date_and_its_blob_tombstoned_unless_another_row_has_it()
    {
        var now = DateTimeOffset.UtcNow;
        var clock = new FakeTimeProvider(now);
        var source = Guid.CreateVersion7();
        var (single, twice, shared, later) = (NewHash(), NewHash(), NewHash(), NewHash());
        await FileAsync(source, single, now.AddDays(1));
        await FileAsync(source, twice, now.AddDays(1));
        await FileAsync(source, twice, now.AddDays(1));
        await FileAsync(source, shared, now.AddDays(1));
        await FileAsync(source, shared, now.AddDays(30));
        await FileAsync(source, later, now.AddDays(30));
        // The same bytes in another source are another file, with a blob of its own.
        var otherSource = Guid.CreateVersion7();
        await FileAsync(otherSource, single, now.AddDays(30));

        // The database is shared with other tests, whose rows a run may purge too: the rows are counted per source.
        await Purge(clock).RunAsync(Ct);
        (await RowsAsync(source)).ShouldBe(6, "no file's date has passed");

        clock.Advance(TimeSpan.FromDays(2));
        (await Purge(clock).RunAsync(Ct)).ShouldBeGreaterThanOrEqualTo(4);
        (await RowsAsync(source)).ShouldBe(2);
        (await RowsAsync(otherSource)).ShouldBe(1);
        (await ReasonAsync(source, single)).ShouldBe(QuarantinePurge.TombstoneReason);
        (await ReasonAsync(source, twice)).ShouldBe(QuarantinePurge.TombstoneReason);
        (await ReasonAsync(source, shared)).ShouldBeNull("a later row still has the file");
        (await ReasonAsync(source, later)).ShouldBeNull();
        (await ReasonAsync(otherSource, single)).ShouldBeNull();

        clock.Advance(TimeSpan.FromDays(30));
        await Purge(clock).RunAsync(Ct);
        (await RowsAsync(source)).ShouldBe(0);
        (await ReasonAsync(source, shared)).ShouldBe(QuarantinePurge.TombstoneReason);
    }

    [Fact]
    public async Task One_file_with_more_rows_than_a_batch_is_purged_whole_and_tombstoned_once()
    {
        var source = Guid.CreateVersion7();
        var hash = NewHash();
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."QuarantinedFiles" ("Id", "SourceId", "Classification", "Sha256", "Signature", "Origin", "Name", "DetectedAt", "PurgeAfter")
            SELECT gen_random_uuid(), $1, 'internal', $2, 'Test.Signature', 'upload', 'virus.pdf', now() - interval '31 days', now() - interval '1 day'
            FROM generate_series(1, $3)
            """, source, hash, QuarantinePurge.BatchSize + 1);

        await Purge(TimeProvider.System).RunAsync(Ct);

        (await RowsAsync(source)).ShouldBe(0);
        (await ReasonAsync(source, hash)).ShouldBe(QuarantinePurge.TombstoneReason);
    }

    [Fact]
    public async Task A_file_purged_before_and_found_again_keeps_its_blob_for_the_whole_delay()
    {
        var blobs = new FileSystemBlobStore(Options.Create(new BlobStoreOptions { Root = BlobRoot.FullName }), TimeProvider.System);
        var source = Guid.CreateVersion7();
        var hash = NewHash();
        var key = new BlobKey(Key(source, hash));
        using (var content = new MemoryStream([1, 2, 3]))
        {
            await blobs.PutAsync(key, content, 3, Ct);
        }

        await FileAsync(source, hash, DateTimeOffset.UtcNow.AddDays(-1));
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason") VALUES ($1, now() - interval '40 days', 'test')
            """, key.Value);

        await Purge(TimeProvider.System).RunAsync(Ct);
        (await RowsAsync(source)).ShouldBe(0);
        var settings = new EngineSettings(database.Database(RagDatabase.Worker), TimeProvider.System, NullLogger<EngineSettings>.Instance);
        var sweep = new BlobPurgeSweep(database.Database(RagDatabase.Worker), blobs, settings, NullLogger<BlobPurgeSweep>.Instance);
        await sweep.RunAsync(Ct);
        (await blobs.ExistsAsync(key, Ct)).ShouldBeTrue("the delay counts from the last purge, so a restored backup finds the blob");

        await Sql.ExecuteAsync(database.Connection(null), """
            UPDATE content."BlobTombstones" SET "DeletedAt" = now() - interval '40 days' WHERE "Key" = $1
            """, key.Value);
        await sweep.RunAsync(Ct);
        (await blobs.ExistsAsync(key, Ct)).ShouldBeFalse();
    }

    [Fact]
    public async Task The_nightly_maintenance_removes_quarantined_files_past_their_date()
    {
        var source = Guid.CreateVersion7();
        await FileAsync(source, NewHash(), DateTimeOffset.UtcNow.AddDays(-1));
        await FileAsync(source, NewHash(), DateTimeOffset.UtcNow.AddDays(1));

        await using var worker = await WorkerHost.StartAsync(database);
        await worker.Services.GetRequiredService<MaintenanceService>().RunAsync(Ct);

        (await RowsAsync(source)).ShouldBe(1);
    }

    private QuarantinePurge Purge(TimeProvider clock) => new(database.Database(RagDatabase.Worker), clock);

    private static byte[] NewHash()
    {
        var hash = new byte[32];
        Random.Shared.NextBytes(hash);
        return hash;
    }

    private static string Key(Guid source, byte[] hash) => $"quarantine/{source:D}/{Convert.ToHexStringLower(hash)}";

    private Task FileAsync(Guid source, byte[] hash, DateTimeOffset purgeAfter) =>
        Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."QuarantinedFiles" ("Id", "SourceId", "Classification", "Sha256", "Signature", "Origin", "Name", "DetectedAt", "PurgeAfter")
            VALUES (gen_random_uuid(), $1, 'internal', $2, 'Test.Signature', 'upload', 'virus.pdf', now(), $3)
            """, source, hash, purgeAfter.ToUniversalTime());

    private Task<long> RowsAsync(Guid source) =>
        Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."QuarantinedFiles" WHERE "SourceId" = $1""", source);

    private Task<string?> ReasonAsync(Guid source, byte[] hash) =>
        Sql.ScalarAsync<string?>(database.Connection(null), """SELECT max("Reason") FROM content."BlobTombstones" WHERE "Key" = $1""", Key(source, hash));
}
