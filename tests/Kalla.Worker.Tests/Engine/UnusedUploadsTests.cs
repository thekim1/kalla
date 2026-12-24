using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Npgsql;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Infrastructure.Jobs;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.TestKit;
using Kalla.Worker.Connectors.Uploads;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Embedding;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.CommandJobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The uploaded files nothing uses (data-model §8, §9; <see cref="UploadUse"/>): replaced, refused, infected, failed, deleted, restored, put
/// back, stored at two levels, never a document, an e-mail with its attachments, and what was left before the step was there. Each test reads
/// the files of the store itself, night by night: what must be there until then, and what is gone after. A night is the whole maintenance
/// with everything of the source a day older.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class UnusedUploadsTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");
    private static readonly byte[] NoPdf = [0, 1, 2, 3, 4, 5, 6, 7];

    /// <summary>The nights until a file whose 14 days are over has a tombstone, and the delay after it.</summary>
    private const int Kept = 14;
    private const int Delay = 35;

    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];
    private readonly Dictionary<string, string> _names = [];
    private readonly Refusals _refuse = new();
    private readonly MailConverter _parser = new();

    [Theory]
    [InlineData("answers")]
    [InlineData("refused")]
    [InlineData("infected")]
    [InlineData("fails")]
    public async Task An_earlier_version_stays_while_it_answers_or_can_be_swapped_back_and_goes_after_the_delay(string second)
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var slot = Slot("a");
            await CommitAsync(seed, (UploadOperation.Add, slot, "a.md", File("first")));
            _refuse.Text = second == "fails" ? "fails" : null;
            await CommitAsync(seed, second switch
            {
                "refused" => (UploadOperation.Replace, slot, "a.pdf", Named("refused", NoPdf)),
                "infected" => (UploadOperation.Replace, slot, "a.txt", Named("infected", Eicar)),
                _ => (UploadOperation.Replace, slot, "a.md", File(second)),
            });
            _refuse.Text = null;
            var answers = second == "answers";
            (await AnsweringAsync(seed)).ShouldBe([answers ? "a/answers" : "a/first"]);

            await NightsAsync(worker, seed, Kept - 1);
            (await StoredAsync(seed)).ShouldBe(["a/first", $"a/{second}"], ignoreOrder: true);
            (await WaitingAsync(seed)).ShouldBeEmpty(answers ? "the kept set can be swapped back" : "it answers");
            if (!answers)
            {
                await NightsAsync(worker, seed, Kept + Delay + 7);
                (await StoredAsync(seed)).ShouldBe(["a/first", $"a/{second}"], ignoreOrder: true, "for as long as it answers");
                (await WaitingAsync(seed)).ShouldBeEmpty();
                (await AnsweringAsync(seed)).ShouldBe(["a/first"]);

                await CommitAsync(seed, (UploadOperation.Replace, slot, "a.md", File("third")));
                (await AnsweringAsync(seed)).ShouldBe(["a/third"]);
                await NightsAsync(worker, seed, Kept - 1);
                (await StoredAsync(seed)).ShouldContain("a/first", "it can be swapped back");
            }

            await NightsAsync(worker, seed, 2);
            (await WaitingAsync(seed)).ShouldBe(answers ? ["a/first"] : ["a/first", $"a/{second}"], ignoreOrder: true);
            await NightsAsync(worker, seed, Delay - 2);
            (await StoredAsync(seed)).Length.ShouldBe(answers ? 2 : 3, "the backups need it");
            await NightsAsync(worker, seed, 4);
            (await StoredAsync(seed)).ShouldBe([answers ? "a/answers" : "a/third"]);
            (await WaitingAsync(seed)).ShouldBeEmpty();
            (await AnsweringAsync(seed)).ShouldBe([answers ? "a/answers" : "a/third"]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_deleted_file_can_be_restored_for_14_days_and_is_gone_after_the_delay_unless_it_is_restored_or_uploaded_again()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (gone, restored, again, refused) = (Slot("gone"), Slot("restored"), Slot("again"), Slot("refused"));
            await CommitAsync(seed, (UploadOperation.Add, gone, "a.md", File("one")), (UploadOperation.Add, restored, "b.md", File("two")),
                (UploadOperation.Add, again, "c.md", File("three")), (UploadOperation.Add, refused, "d.pdf", Named("four", NoPdf)));
            await CommitAsync(seed, (UploadOperation.Delete, gone, null, null), (UploadOperation.Delete, restored, null, null), (UploadOperation.Delete, again, null, null),
                (UploadOperation.Delete, refused, null, null));
            (await AnsweringAsync(seed)).ShouldBeEmpty();

            // The same file uploaded again is another slot's, with bytes of its own.
            await NightsAsync(worker, seed, 3);
            await CommitAsync(seed, (UploadOperation.Add, Slot("new"), "c.md", File("three")));
            await NightsAsync(worker, seed, Kept - 4);
            string[] all = ["gone/one", "restored/two", "again/three", "refused/four", "new/three"];
            (await StoredAsync(seed)).ShouldBe(all, ignoreOrder: true, "each deleted file can still be restored");
            (await WaitingAsync(seed)).ShouldBeEmpty();

            await CommitAsync(seed, (UploadOperation.Add, restored, "b.md", File("two")));
            await NightsAsync(worker, seed, 3);
            (await WaitingAsync(seed)).ShouldBe(["gone/one", "again/three", "refused/four"], ignoreOrder: true, "the slot that never had a document too");
            await NightsAsync(worker, seed, Delay - 3);
            (await StoredAsync(seed)).ShouldBe(all, ignoreOrder: true, "the backups need them");
            await NightsAsync(worker, seed, 4);

            (await StoredAsync(seed)).ShouldBe(["restored/two", "new/three"], ignoreOrder: true);
            (await AnsweringAsync(seed)).ShouldBe(["new/three", "restored/two"], ignoreOrder: true);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_replaced_file_put_back_while_it_waits_is_kept_and_its_delay_counts_from_its_last_use()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var slot = Slot("a");
            await CommitAsync(seed, (UploadOperation.Add, slot, "a.md", File("first")));
            await CommitAsync(seed, (UploadOperation.Replace, slot, "a.md", File("second")));
            await NightsAsync(worker, seed, Kept + 16);
            (await WaitingAsync(seed)).ShouldBe(["a/first"]);

            await CommitAsync(seed, (UploadOperation.Replace, slot, "a.md", File("first")));
            (await AnsweringAsync(seed)).ShouldBe(["a/first"]);
            await NightsAsync(worker, seed, Kept + 2);
            (await WaitingAsync(seed)).ShouldBe(["a/second"], "and not the first any more");
            await CommitAsync(seed, (UploadOperation.Replace, slot, "a.md", File("third")));
            await NightsAsync(worker, seed, Delay - 3);
            (await StoredAsync(seed)).ShouldBe(["a/first", "a/second", "a/third"], ignoreOrder: true, "two months after the first tombstone");

            await NightsAsync(worker, seed, 5);
            (await StoredAsync(seed)).ShouldBe(["a/first", "a/third"], ignoreOrder: true);
            await NightsAsync(worker, seed, Kept);
            (await StoredAsync(seed)).ShouldBe(["a/third"]);
            (await AnsweringAsync(seed)).ShouldBe(["a/third"]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Every_copy_of_a_file_goes_and_a_deleted_one_can_be_restored_from_the_only_copy_there_is()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await LevelAsync(await SeedAsync(), Classification.Public);
        try
        {
            var (kept, deleted, restored) = (Slot("kept"), Slot("deleted"), Slot("restored"));
            await CommitAsync(seed, (UploadOperation.Add, kept, "a.md", File("one")), (UploadOperation.Add, deleted, "b.md", File("two")),
                (UploadOperation.Add, restored, "c.md", File("three")));
            seed = await LevelAsync(seed, Classification.Internal);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));
            (await StoredAsync(seed)).ShouldBe(["kept/one", "kept/one.internal", "deleted/two", "deleted/two.internal", "restored/three", "restored/three.internal"], ignoreOrder: true);

            await CommitAsync(seed, (UploadOperation.Delete, deleted, null, null));
            await NightsAsync(worker, seed, Kept - 1);
            (await StoredAsync(seed)).ShouldContain("deleted/two.internal", "it can be restored");
            await NightsAsync(worker, seed, 4 + Delay);
            (await StoredAsync(seed)).ShouldBe(["kept/one.internal", "restored/three.internal"], ignoreOrder: true);

            // Deleted, and then the source goes back to the first level, where the store has nothing of the file.
            await CommitAsync(seed, (UploadOperation.Delete, restored, null, null));
            seed = await LevelAsync(seed, Classification.Public);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));
            await TombstoneAllAsync(seed);
            await NightsAsync(worker, seed, Kept - 1);
            (await StoredAsync(seed)).ShouldContain("restored/three.internal", "the purge asks whether it can be restored");
            await RestoreAsync(seed, restored, "c.md", File("three"));
            (await AnsweringAsync(seed)).ShouldBe(["kept/one", "restored/three"], ignoreOrder: true);
            await NightsAsync(worker, seed, Delay + 9);
            (await StoredAsync(seed)).ShouldBe(["kept/one.public", "restored/three.public"], ignoreOrder: true);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_email_goes_with_its_attachments_but_for_one_that_another_email_has()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (deleted, kept) = (Slot("deleted"), Slot("kept"));
            var (own, shared) = (Pdf("own"), Pdf("shared"));
            var forwarded = Named("forwarded", _parser.Mail($"Vidarebefordrat {_tag}", "Ett brev i ett brev.", [("inner.pdf", "file", Pdf("inner"))]));
            await CommitAsync(seed,
                (UploadOperation.Add, deleted, "a.eml", Named("mail", _parser.Mail($"Ett {_tag}", "Med bilagor.",
                    [("own.pdf", "file", own), ("shared.pdf", "file", shared), ("e.eml", "message", forwarded)]))),
                (UploadOperation.Add, kept, "b.eml", Named("other", _parser.Mail($"Två {_tag}", "Med en bilaga.", [("shared.pdf", "file", shared)]))));
            string[] all = ["own", "shared", "forwarded", "inner"];
            Attachments().ShouldBe(all, ignoreOrder: true);

            await CommitAsync(seed, (UploadOperation.Delete, deleted, null, null));
            await NightsAsync(worker, seed, Kept + Delay - 1);
            Attachments().ShouldBe(all, ignoreOrder: true);
            (await StoredAsync(seed)).ShouldBe(["deleted/mail", "kept/other"], ignoreOrder: true);
            await NightsAsync(worker, seed, 4);

            Attachments().ShouldBe(["shared"]);
            (await StoredAsync(seed)).ShouldBe(["kept/other"]);
            (await AnsweringAsync(seed)).ShouldBe(["kept/other", "kept/shared"], ignoreOrder: true);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }

        string[] Attachments() => [.. BlobRoot.EnumerateFiles("*", SearchOption.AllDirectories)
            .Where(f => f.FullName.Contains($"{Path.DirectorySeparatorChar}raw{Path.DirectorySeparatorChar}", StringComparison.Ordinal)).Select(f => _names[f.Name])];
    }

    /// <summary>
    /// Everything at once in one source, night after night, with a change in many of them: what answers answers, what was deleted in the last
    /// 14 days is there to be restored, and at the end the store holds the files that something uses and nothing else. A second source has the
    /// same bytes and loses none.
    /// </summary>
    [Fact]
    public async Task After_many_nights_with_everything_at_once_the_store_holds_what_is_used_and_nothing_else()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await LevelAsync(await SeedAsync(weekly: true), Classification.Public);
        var other = await SeedAsync();
        try
        {
            string[] slots = ["plain", "weekly", "refused", "infected", "deleted", "restored", "back", "mail", "never"];
            await CommitAsync(seed, [.. slots.Select(s => s switch
            {
                "mail" => (UploadOperation.Add, Slot(s), "mail.eml", Named("mail1", _parser.Mail($"Ett {_tag}", "Bilaga.", [("a.pdf", "file", Pdf("part1"))]))),
                "never" => (UploadOperation.Add, Slot(s), "never.pdf", Named("never", NoPdf)),
                _ => (UploadOperation.Add, Slot(s), s + ".md", (byte[]?)File(s + "1")),
            })]);
            await CommitAsync(other, (UploadOperation.Add, Slot("other-deleted"), "a.md", File("deleted1")), (UploadOperation.Add, Slot("other-weekly"), "b.md", File("weekly1")));
            await CommitAsync(seed, (UploadOperation.Replace, Slot("refused"), "r.pdf", Named("refused2", [1, 2, 3, 4, 5, 6, 7, 8])),
                (UploadOperation.Replace, Slot("infected"), "i.txt", Named("infected2", Eicar)));
            var answering = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["plain"] = "plain1", ["weekly"] = "weekly1", ["refused"] = "refused1", ["infected"] = "infected1", ["deleted"] = "deleted1", ["restored"] = "restored1",
                ["back"] = "back1", ["mail"] = "mail1",
            };
            var restorable = new Dictionary<string, int>(StringComparer.Ordinal);

            for (var night = 1; night <= 110; night++)
            {
                switch (night)
                {
                    // A file that is replaced more often than its earlier versions are kept.
                    case < 60 when night % 7 == 0:
                        await CommitAsync(seed, (UploadOperation.Replace, Slot("weekly"), "weekly.md", File(answering["weekly"] = $"weekly{night}")));
                        break;
                    case 2:
                        await CommitAsync(seed, (UploadOperation.Delete, Slot("deleted"), null, null), (UploadOperation.Delete, Slot("restored"), null, null),
                            (UploadOperation.Delete, Slot("never"), null, null));
                        answering.Remove("deleted");
                        answering.Remove("restored");
                        restorable["deleted/deleted1"] = restorable["restored/restored1"] = restorable["never/never"] = night;
                        break;
                    case 3:
                        await CommitAsync(seed, (UploadOperation.Replace, Slot("back"), "back.md", File(answering["back"] = "back2")));
                        // Uploaded twice: the second one gets no slot.
                        await CommitAsync(seed, (UploadOperation.Add, Slot("twice"), "plain.md", File("plain1")));
                        break;
                    case 12:
                        await RestoreAsync(seed, Slot("restored"), "restored.md", File("restored1"));
                        answering["restored"] = "restored1";
                        break;
                    case 15:
                        seed = await LevelAsync(seed, Classification.Internal);
                        await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));
                        break;
                    case 20:
                        await CommitAsync(seed, (UploadOperation.Replace, Slot("mail"), "mail.eml",
                            Named(answering["mail"] = "mail2", _parser.Mail($"Två {_tag}", "Annan bilaga.", [("a.pdf", "file", Pdf("part2"))]))));
                        break;
                    case 25:
                        await CommitAsync(seed, (UploadOperation.Replace, Slot("back"), "back.md", File(answering["back"] = "back1")));
                        break;
                    case 40:
                        await CommitAsync(seed, (UploadOperation.Replace, Slot("refused"), "refused.md", File(answering["refused"] = "refused3")));
                        break;
                }

                await NightsAsync(worker, seed, 1, other);
                (await AnsweringAsync(seed)).Where(a => !a.Contains("/part", StringComparison.Ordinal)).ShouldBe(answering.Select(a => $"{a.Key}/{a.Value}"), ignoreOrder: true, $"night {night}");
                var stored = await StoredAsync(seed);
                foreach (var file in answering.Select(a => $"{a.Key}/{a.Value}").Concat(restorable.Where(r => night < r.Value + Kept).Select(r => r.Key)))
                {
                    stored.ShouldContain(f => f == file || f == file + ".internal", $"night {night}: {file} answers or can be restored");
                }
            }

            (await StoredAsync(seed)).ShouldBe([.. answering.Select(a => $"{a.Key}/{a.Value}" + (a.Key is "weekly" or "mail" or "refused" ? "" : ".internal")), "infected/infected2.internal"],
                ignoreOrder: true, "each file once: those uploaded before the change of level as the copy at the new one");
            (await WaitingAsync(seed)).ShouldBeEmpty();
            (await StoredAsync(other)).ShouldBe(["other-deleted/deleted1", "other-weekly/weekly1"], ignoreOrder: true);
            (await AnsweringAsync(other)).ShouldBe(["other-deleted/deleted1", "other-weekly/weekly1"], ignoreOrder: true);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await EngineKit.PauseAsync(database, other);
        }
    }

    [Fact]
    public async Task What_was_left_before_is_found_on_the_sources_night_of_the_week_and_tombstoned_once()
    {
        // Slots of 100 days ago: a live file and its replaced version, a deleted one, and bytes that never got a slot. The same in a deleted
        // source, and in one whose row is gone already.
        var (live, deleted, gone) = (await SeedAsync(), await SeedAsync(), await SeedAsync());
        foreach (var (seed, name) in new[] { (live, "live"), (deleted, "deleted"), (gone, "gone") })
        {
            await SlotRowAsync(seed, Slot(name + "-replaced"), File("now"), replaced: 100);
            await StoreAsync(seed, Slot(name + "-replaced"), File("now"));
            await StoreAsync(seed, Slot(name + "-replaced"), File("before"));
            await SlotRowAsync(seed, Slot(name + "-deleted"), File("old"), deleted: 100);
            await StoreAsync(seed, Slot(name + "-deleted"), File("old"));
            await StoreAsync(seed, Slot(name + "-twice"), File("twice"));
            await Blobs().PutAsync(UploadConnector.ManifestKey(seed.SourceId, Guid.NewGuid()), new MemoryStream("{}"u8.ToArray()), 2, Ct);
        }

        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() - interval '100 days' WHERE "Id" = $1""", deleted.SourceId);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Uploads" SET "DeletedAt" = now() - interval '100 days' WHERE "SourceId" = ANY($1)""",
            (object)new[] { deleted.SourceId, gone.SourceId });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM config."Sources" WHERE "Id" = $1""", gone.SourceId);

        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var listed = new List<string>();
        var step = Step(new HookedBlobs(Blobs()) { Listing = listed.Add }, clock);
        for (var night = 0; night < 7; night++)
        {
            await step.RunAsync(Ct);
            clock.Advance(TimeSpan.FromDays(1));
        }

        foreach (var seed in new[] { live, deleted, gone })
        {
            listed.Count(l => l == $"uploads/{seed.SourceId:D}").ShouldBe(1, "a source with nothing new is listed one night a week");
        }

        (await WaitingAsync(live)).ShouldBe(["live-replaced/before", "live-deleted/old", "live-twice/twice"], ignoreOrder: true);
        (await WaitingAsync(deleted)).ShouldBe(["deleted-replaced/now", "deleted-replaced/before", "deleted-deleted/old", "deleted-twice/twice", "batches"], ignoreOrder: true);
        (await WaitingAsync(gone)).ShouldBe(["gone-replaced/now", "gone-replaced/before", "gone-deleted/old", "gone-twice/twice", "batches"], ignoreOrder: true);

        // The next week finds them waiting, and leaves their dates.
        await AgeAsync(Delay + 8, live, deleted, gone);
        var tombstones = await Sql.ScalarAsync<string>(database.Connection(null), """SELECT string_agg("Key" || "DeletedAt", ',' ORDER BY "Key") FROM content."BlobTombstones" """);
        for (var night = 0; night < 7; night++)
        {
            await step.RunAsync(Ct);
            clock.Advance(TimeSpan.FromDays(1));
        }

        (await Sql.ScalarAsync<string>(database.Connection(null), """SELECT string_agg("Key" || "DeletedAt", ',' ORDER BY "Key") FROM content."BlobTombstones" """)).ShouldBe(tombstones);
        await Purge().RunAsync(Ct);
        (await StoredAsync(live)).ShouldBe(["live-replaced/now"]);
        Directory.EnumerateFiles(Path.Combine(BlobRoot.FullName, "uploads", live.SourceId.ToString("D"), "batches")).Count().ShouldBe(1, "a live source's manifest stays");
        foreach (var seed in new[] { deleted, gone })
        {
            (await StoredAsync(seed)).ShouldBeEmpty();
            Directory.EnumerateFiles(Path.Combine(BlobRoot.FullName, "uploads", seed.SourceId.ToString("D")), "*", SearchOption.AllDirectories).ShouldBeEmpty();
        }
    }

    [Fact]
    public async Task A_source_deleted_before_its_first_sync_leaves_no_file()
    {
        var seed = await SeedAsync();
        await StoreAsync(seed, Slot("a"), File("one"));
        await Blobs().PutAsync(UploadConnector.ManifestKey(seed.SourceId, Guid.NewGuid()), new MemoryStream("{}"u8.ToArray()), 2, Ct);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = $1""", seed.SourceId);
        await using var runner = new CommandRunner(database, s => s.AddSingleton<IBlobStore>(Blobs()));

        (await runner.RunAsync(new DeleteSourceCommand { SourceId = seed.SourceId }, seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();

        // Before the night: the source's own row waits for these.
        (await WaitingAsync(seed)).ShouldBe(["a/one", "batches"], ignoreOrder: true);
        await TombstoneAllAsync(seed);
        await Purge().RunAsync(Ct);
        (await StoredAsync(seed)).ShouldBeEmpty();
    }

    [Fact]
    public async Task The_purge_takes_nothing_that_is_used_however_old_its_tombstone_is()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (kept, answers, deleted) = (Slot("kept"), Slot("answers"), Slot("deleted"));
            await CommitAsync(seed, (UploadOperation.Add, kept, "a.md", File("one")), (UploadOperation.Add, answers, "b.md", File("two")),
                (UploadOperation.Add, deleted, "c.pdf", Named("three", NoPdf)));
            await CommitAsync(seed, (UploadOperation.Replace, kept, "a.md", File("four")), (UploadOperation.Replace, answers, "b.pdf", Named("five", NoPdf[1..])),
                (UploadOperation.Delete, deleted, null, null));
            var all = await StoredAsync(seed);
            all.Length.ShouldBe(5);
            await TombstoneAllAsync(seed);

            (await worker.Services.GetRequiredService<BlobPurgeSweep>().RunAsync(Ct)).Kept.ShouldBeGreaterThanOrEqualTo(5);

            (await StoredAsync(seed)).ShouldBe(all);
            (await WaitingAsync(seed)).ShouldBeEmpty();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task The_purge_waits_for_a_commit_that_puts_the_same_bytes_back_and_leaves_them_until_its_sync_has_run()
    {
        var seed = await SeedAsync();
        var slot = Slot("a");
        await SlotRowAsync(seed, slot, File("now"), replaced: 100);
        await StoreAsync(seed, slot, File("now"));
        await StoreAsync(seed, slot, File("before"));
        await TombstoneAllAsync(seed);

        // The commit has looked in the store and has not written its job.
        Task<PurgeResult> purge;
        await using (var connection = await database.Database(RagDatabase.Admin).OpenAsync(Ct))
        {
            await UploadSlotLock.HoldAsync(connection, await connection.BeginTransactionAsync(Ct), [slot], Ct);
            purge = Purge().RunAsync(Ct);
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (await Sql.ScalarAsync<long>(database.Connection(null), """
                    SELECT count(*) FROM pg_locks WHERE locktype = 'advisory' AND NOT granted
                       AND database = (SELECT oid FROM pg_database WHERE datname = current_database())
                    """) == 0)
            {
                purge.IsCompleted.ShouldBeFalse("the purge waits for the commit");
                waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
                await Task.Delay(20, Ct);
            }

            await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Replace, slot, "a.md", File("before")));
        }

        await purge;
        (await StoredAsync(seed)).ShouldBe(["a/before", "a/now"], ignoreOrder: true);

        // Without a commit on its way the same tombstone takes it, the next night and not after another delay.
        (await WaitingAsync(seed)).ShouldBe(["a/before"]);
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" """);
        await Purge().RunAsync(Ct);
        (await StoredAsync(seed)).ShouldBe(["a/now"]);
    }

    [Fact]
    public async Task An_unrelated_upload_that_waits_holds_a_due_file_for_the_night_and_not_for_another_delay()
    {
        var seed = await SeedAsync();
        await SlotRowAsync(seed, Slot("a"), File("now"), replaced: 100);
        await StoreAsync(seed, Slot("a"), File("before"));
        await TombstoneAllAsync(seed);
        var date = await DateAsync();
        await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Add, Slot("other"), "b.md", File("other")));

        for (var night = 0; night < 3; night++)
        {
            (await Purge().RunAsync(Ct)).Left.ShouldBe(1);
            (await StoredAsync(seed)).ShouldContain("a/before");
            (await DateAsync()).ShouldBe(date);
        }

        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" """);
        await Purge().RunAsync(Ct);
        (await StoredAsync(seed)).ShouldBe(["other/other"]);

        Task<DateTime> DateAsync() => Sql.ScalarAsync<DateTime>(database.Connection(null), """
            SELECT "DeletedAt" FROM content."BlobTombstones" WHERE "Key" = $1
            """, UploadConnector.BlobKeyOf(seed.SourceId, Slot("a"), Hash(File("before"))).Value);
    }

    [Fact]
    public async Task A_source_that_cannot_be_listed_holds_up_no_other_and_is_named_in_the_log()
    {
        SourceSeed[] seeds = [.. new[] { await SeedAsync(), await SeedAsync(), await SeedAsync() }.OrderBy(s => s.SourceId.ToString("D"), StringComparer.Ordinal)];
        foreach (var seed in seeds)
        {
            var slot = Slot("a" + seed.SourceId);
            await SlotRowAsync(seed, slot, File("old"), deleted: 15);
            await StoreAsync(seed, slot, File("old"));
        }

        var fails = true;
        var logs = new FakeLogCollector();
        var step = Step(new HookedBlobs(Blobs())
        {
            Listing = prefix =>
            {
                if (fails && prefix == $"uploads/{seeds[0].SourceId:D}")
                {
                    throw new IOException("Input/output error");
                }
            },
        }, TimeProvider.System, logs);

        await step.RunAsync(Ct);

        (await WaitingAsync(seeds[0])).ShouldBeEmpty();
        (await WaitingAsync(seeds[1])).ShouldHaveSingleItem();
        (await WaitingAsync(seeds[2])).ShouldHaveSingleItem();
        logs.GetSnapshot().Where(l => l.Level == LogLevel.Error).ShouldHaveSingleItem().Message.ShouldContain(seeds[0].SourceId.ToString("D"));

        fails = false;
        await step.RunAsync(Ct);
        (await WaitingAsync(seeds[0])).ShouldHaveSingleItem();
    }

    [Fact]
    public async Task Files_that_cannot_be_removed_hold_up_no_other_and_are_tried_once_a_night()
    {
        // More than a batch of them, and older than the one that can be removed.
        const int Stuck = BlobPurgeSweep.BatchSize + 20;
        var (stuck, free) = (await SeedAsync(), await SeedAsync());
        for (var i = 0; i < Stuck; i++)
        {
            await StoreAsync(stuck, Slot("stuck" + i), File("same"));
        }

        await TombstoneAllAsync(stuck);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '5 days'""");
        await StoreAsync(free, Slot("free"), File("same"));
        await TombstoneAllAsync(free);
        var fails = true;
        var tried = new List<string>();
        var logs = new FakeLogCollector();
        var purge = Purge(new HookedBlobs(Blobs())
        {
            Deleting = key =>
            {
                tried.Add(key);
                return fails && key.Contains(stuck.SourceId.ToString("D"), StringComparison.Ordinal) ? throw new IOException("Input/output error") : Task.CompletedTask;
            },
        }, logs);

        (await purge.RunAsync(Ct)).Left.ShouldBe(Stuck);

        (await StoredAsync(free)).ShouldBeEmpty();
        (await WaitingAsync(stuck)).Length.ShouldBe(Stuck);
        tried.Count.ShouldBe(Stuck + 1);
        var errors = logs.GetSnapshot().Where(l => l.Level == LogLevel.Error).Select(l => l.Message).ToList();
        errors.Count.ShouldBe(2, "one line for each batch");
        errors.ShouldAllBe(m => m.Contains($"uploads/{stuck.SourceId:D}", StringComparison.Ordinal));

        fails = false;
        (await purge.RunAsync(Ct)).Left.ShouldBe(0);
        (await StoredAsync(stuck)).ShouldBeEmpty();
        (await WaitingAsync(stuck)).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_deleted_sources_content_leaves_the_search_though_the_store_fails()
    {
        var seed = await SeedAsync();
        await SlotRowAsync(seed, Slot("a"), File("one"));
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = $1""", seed.SourceId);
        await using var runner = new CommandRunner(database, s => s.AddSingleton<IBlobStore>(new HookedBlobs(Blobs()) { Listing = _ => throw new IOException("Input/output error") }));

        (await runner.RunAsync(new DeleteSourceCommand { SourceId = seed.SourceId }, seed.DepartmentId)).Result.ShouldBeOfType<JobResult.Committed>();

        (await WaitingAsync(seed)).ShouldContain("a/one");
    }

    [Fact]
    public async Task A_copy_the_purge_is_taking_while_the_source_goes_back_to_its_level_is_stored_again()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await LevelAsync(await SeedAsync(), Classification.Public);
        try
        {
            await CommitAsync(seed, (UploadOperation.Add, Slot("a"), "a.md", File("one")));
            foreach (var level in new[] { Classification.Internal, Classification.Public })
            {
                seed = await LevelAsync(seed, level);
                await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));
            }

            // Public again, and the internal copy is due: the purge has seen that nothing uses it, and has not removed it yet.
            (await StoredAsync(seed)).ShouldContain("a/one.internal");
            await TombstoneAllAsync(seed);
            var (reached, release) = (new TaskCompletionSource(), new TaskCompletionSource());
            var purge = Purge(new HookedBlobs(Blobs())
            {
                Deleting = async key =>
                {
                    if (key.EndsWith(".internal", StringComparison.Ordinal))
                    {
                        reached.TrySetResult();
                        await release.Task;
                    }
                },
            }).RunAsync(Ct);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);

            seed = await LevelAsync(seed, Classification.Internal);
            var run = await EngineKit.SyncNowAsync(database, seed);
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (await EngineKit.RunAsync(database, run) is null or { State: RunStates.Running } && await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND wait_event_type = 'Lock' AND query LIKE 'DELETE FROM content."BlobTombstones"%'
                """) == 0)
            {
                waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
                await Task.Delay(20, Ct);
            }

            release.TrySetResult();
            await purge;

            (await EngineKit.WaitForRunAsync(database, run)).State.ShouldBe(RunStates.Succeeded);
            (await StoredAsync(seed)).ShouldContain("a/one.internal");
            (await WaitingAsync(seed)).ShouldNotContain("a/one.internal");
            (await AnsweringAsync(seed)).ShouldBe(["a/one"]);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("internal", ",internal", "internal")]
    [InlineData("public", ",internal", "")]
    [InlineData("public,internal", ",internal", ",internal")]
    [InlineData("public", "internal", "internal")]
    [InlineData("", ",internal", null)]
    public void Of_the_copies_of_a_file_the_one_at_the_level_is_read_else_the_one_without_else_what_there_is(string levels, string stored, string? read)
    {
        var copies = stored.Split(',').ToHashSet();

        copies.Where(c => UploadUse.Reads(levels.Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet(), copies, c)).ShouldBe(read?.Split(',') ?? [], ignoreOrder: true);
    }

    [Fact]
    public async Task Whether_a_file_is_used_is_asked_by_index()
    {
        await using var connection = new NpgsqlConnection(database.Connection(null));
        await connection.OpenAsync(Ct);
        // Rolled back at the end: enough rows that the planner chooses as for real tables.
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        await using (var fill = new NpgsqlCommand($"""
            SET LOCAL session_replication_role = replica;
            SET LOCAL plan_cache_mode = force_generic_plan;
            INSERT INTO content."Documents" ("Id", "SourceId", "Classification", "IdentityKind", "CanonicalIdentity", "IdentityHash", "ContentHash", "ContentHashVersion", "FirstSeenAt", "LastSeenAt")
            SELECT gen_random_uuid(), md5((g % 20)::text)::uuid, 'internal', 'upload', 'upload:' || g, sha256(g::text::bytea), sha256(g::text::bytea), 1, now(), now()
              FROM generate_series(1, 20000) g;
            INSERT INTO content."ChunkSets" ("Id", "DocumentId", "Classification", "CollectionId", "PipelineVersionId", "EmbeddingProfileId", "ContentHash", "InputHash", "State", "PiiFlagged", "ChunkCount")
            SELECT gen_random_uuid(), "Id", 'internal', gen_random_uuid(), gen_random_uuid(), gen_random_uuid(), "ContentHash", "ContentHash", 'live', false, 1 FROM content."Documents" WHERE "ContentHash" IS NOT NULL;
            INSERT INTO content."Uploads" ("Id", "SourceId", "Classification", "BatchId", "FileName", "Bytes", "Sha256", "State", "UploadedAt")
            SELECT gen_random_uuid(), md5((g % 20)::text)::uuid, 'internal', gen_random_uuid(), 'f', 1, sha256(g::text::bytea), 'indexed', now() FROM generate_series(1, 20000) g;
            ANALYZE content."Documents", content."ChunkSets", content."Uploads";
            PREPARE used(uuid, interval, uuid, bytea) AS {UploadUse.OfSlotSql};
            """, connection, transaction))
        {
            await fill.ExecuteNonQueryAsync(Ct);
        }

        var plan = new List<string>();
        await using var explain = new NpgsqlCommand($@"EXPLAIN EXECUTE used('{Guid.NewGuid()}', '14 days', '{Guid.NewGuid()}', '\x00')", connection, transaction);
        await using var reader = await explain.ExecuteReaderAsync(Ct);
        while (await reader.ReadAsync(Ct))
        {
            plan.Add(reader.GetString(0));
        }

        foreach (var table in new[] { "Documents", "ChunkSets", "Uploads" })
        {
            plan.ShouldNotContain(l => l.Contains($"Seq Scan on \"{table}\"", StringComparison.Ordinal), string.Join('\n', plan));
        }
    }

    /// <summary>An upload source listed tonight, or one that is not, whichever day the test runs.</summary>
    private async Task<SourceSeed> SeedAsync(bool weekly = false)
    {
        Guid id;
        do
        {
            id = Guid.NewGuid();
        }
        while (UnusedUploads.IsWeekly(id, DateTimeOffset.UtcNow) != weekly || (!weekly && UnusedUploads.IsWeekly(id, DateTimeOffset.UtcNow.AddDays(1))));

        return await EngineKit.SeedUploadAsync(database, Classification.Internal, sourceId: id);
    }

    /// <summary>The admin's change of the level, taken for done: the tests queue its sync themselves.</summary>
    private Task<SourceSeed> LevelAsync(SourceSeed seed, string level) => LevelChangeKit.SetLevelAsync(database, seed, level);

    /// <summary>Nights of the source: everything of it a day older each time, then the maintenance.</summary>
    private async Task NightsAsync(WorkerHost worker, SourceSeed seed, int nights, params SourceSeed[] others)
    {
        for (var night = 0; night < nights; night++)
        {
            await AgeAsync(1, [seed, .. others]);
            await worker.Services.GetRequiredService<MaintenanceService>().RunAsync(Ct);
            await LevelChangeKit.IdleAsync(database, seed);
        }
    }

    private Task AgeAsync(int days, params SourceSeed[] seeds) => Sql.ExecuteAsync(database.Connection(null), $"""
        WITH d AS (SELECT make_interval(days => $2) AS by),
        documents AS (UPDATE content."Documents" SET "DeletedAt" = "DeletedAt" - by, "PurgeAfter" = "PurgeAfter" - by FROM d WHERE "SourceId" = ANY($1)),
        sets AS (UPDATE content."ChunkSets" s SET "SupersededAt" = s."SupersededAt" - by FROM d, content."Documents" o WHERE o."Id" = s."DocumentId" AND o."SourceId" = ANY($1)),
        runs AS (UPDATE content."Runs" SET "StartedAt" = "StartedAt" - by FROM d WHERE "SourceId" = ANY($1)),
        tombstones AS (UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - by FROM d)
        UPDATE content."Uploads" SET "UploadedAt" = "UploadedAt" - by, "ReplacedAt" = "ReplacedAt" - by, "DeletedAt" = "DeletedAt" - by FROM d WHERE "SourceId" = ANY($1)
        """, seeds.Select(s => s.SourceId).ToArray(), days);

    /// <summary>The source's stored files as <c>slot/file</c>, with the level behind a copy that names one.</summary>
    private Task<string[]> StoredAsync(SourceSeed seed)
    {
        var root = new DirectoryInfo(Path.Combine(BlobRoot.FullName, "uploads", seed.SourceId.ToString("D")));
        return Task.FromResult<string[]>(root.Exists
            ? [.. root.EnumerateFiles("*", SearchOption.AllDirectories).Where(f => f.Directory!.Name != "batches").Select(f => NameOf(f.Directory!.Name, f.Name)).Order(StringComparer.Ordinal)]
            : []);
    }

    /// <summary>The source's files that wait for the purge.</summary>
    private async Task<string[]> WaitingAsync(SourceSeed seed) =>
        [.. (await Sql.ScalarAsync<string[]>(database.Connection(null), """
            SELECT coalesce(array_agg("Key"), '{}') FROM content."BlobTombstones" WHERE starts_with("Key", 'uploads/' || $1::text || '/')
            """, seed.SourceId)).Select(k => k.Split('/')).Select(p => p[2] == "batches" ? "batches" : NameOf(p[2], p[3])).Order(StringComparer.Ordinal)];

    /// <summary>What answers, as <c>slot/file</c>: the content of each live document's answering set, an attachment's under its e-mail's slot.</summary>
    private async Task<string[]> AnsweringAsync(SourceSeed seed) =>
        [.. (await Sql.ScalarAsync<string[]>(database.Connection(null), """
            SELECT coalesce(array_agg(substr(split_part(d."CanonicalIdentity", '#', 1), 8) || '/' || encode(s."ContentHash", 'hex')), '{}') FROM content."Documents" d
              JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" AND s."State" = 'live'
             WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL AND EXISTS (SELECT 1 FROM content."Chunks" c WHERE c."ChunkSetId" = s."Id" AND c."DeletedAt" IS NULL)
            """, seed.SourceId)).Select(a => a.Split('/')).Select(p => NameOf(p[0], p[1])).Order(StringComparer.Ordinal)];

    /// <summary>A tombstone past the delay for every file of the source.</summary>
    private async Task TombstoneAllAsync(SourceSeed seed)
    {
        await foreach (var blob in Blobs().ListAsync(new BlobKey($"uploads/{seed.SourceId:D}"), Ct))
        {
            if (!blob.Key.Value.Contains("/batches/", StringComparison.Ordinal))
            {
                await Sql.ExecuteAsync(database.Connection(null), """
                    INSERT INTO content."BlobTombstones" ("Key", "DeletedAt", "Reason") VALUES ($1, now() - interval '40 days', 'test')
                    ON CONFLICT ("Key") DO UPDATE SET "DeletedAt" = EXCLUDED."DeletedAt"
                    """, blob.Key.Value);
            }
        }
    }

    private async Task<RunCounters> CommitAsync(SourceSeed seed, params (UploadOperation Operation, Guid Slot, string? Name, byte[]? Bytes)[] files) =>
        await EngineKit.WaitForRunAsync(database, await UploadKit.CommitAsync(database, BlobRoot, seed, files));

    /// <summary>The administrator's restore: a batch that adds the slot again, of the bytes the store has.</summary>
    private async Task RestoreAsync(SourceSeed seed, Guid slot, string name, byte[] bytes)
    {
        var batchId = Guid.NewGuid();
        var manifest = new UploadBatchManifest
        {
            BatchId = batchId, SourceId = seed.SourceId, CommittedBy = "admin@umea.se",
            Entries = [new UploadManifestEntry { Operation = UploadOperation.Add, UploadId = slot, FileName = name, Bytes = bytes.Length, Sha256 = Hash(bytes) }],
        };
        await Blobs().PutAsync(UploadConnector.ManifestKey(seed.SourceId, batchId), new MemoryStream(Encoding.UTF8.GetBytes(ContractJson.Serialize(manifest))), null, Ct);
        var payload = new SyncPayload { SourceId = seed.SourceId, Kind = SyncKind.Sync, Trigger = RunTrigger.Upload, BatchId = batchId };
        var job = new JobRequest(JobClasses.Sync, seed.DepartmentId, seed.Classification, ContractJson.Serialize(payload)) { DedupKey = JobDedupKeys.SyncUpload(batchId), Priority = 10 };
        await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct);
        await EngineKit.WaitForRunAsync(database, job.Id);
    }

    private Task SlotRowAsync(SourceSeed seed, Guid slot, byte[] bytes, int? replaced = null, int? deleted = null) => Sql.ExecuteAsync(database.Connection(null), """
        INSERT INTO content."Uploads" ("Id", "SourceId", "Classification", "BatchId", "FileName", "Bytes", "Sha256", "State", "UploadedAt", "ReplacedAt", "DeletedAt")
        VALUES ($1, $2, 'internal', gen_random_uuid(), 'fil.md', 1, $3, 'refused', now() - interval '200 days', now() - make_interval(days => $4), now() - make_interval(days => $5))
        """, slot, seed.SourceId, Convert.FromHexString(Hash(bytes)), replaced ?? (object)DBNull.Value, deleted ?? (object)DBNull.Value);

    private Task<BlobWriteResult> StoreAsync(SourceSeed seed, Guid slot, byte[] bytes) =>
        Blobs().PutAsync(UploadConnector.BlobKeyOf(seed.SourceId, slot, Hash(bytes)), new MemoryStream(bytes), bytes.Length, Ct);

    private FileSystemBlobStore Blobs() => new(Options.Create(new BlobStoreOptions { Root = BlobRoot.FullName }), TimeProvider.System);

    private BlobPurgeSweep Purge(IBlobStore? blobs = null, FakeLogCollector? logs = null)
    {
        var db = database.Database(RagDatabase.Worker);
        return new BlobPurgeSweep(db, blobs ?? Blobs(), new EngineSettings(db, TimeProvider.System, NullLogger<EngineSettings>.Instance), new FakeLogger<BlobPurgeSweep>(logs));
    }

    private UnusedUploads Step(IBlobStore blobs, TimeProvider time, FakeLogCollector? logs = null) =>
        new(database.Database(RagDatabase.Worker), blobs, time, new FakeLogger<UnusedUploads>(logs));

    private Task<WorkerHost> StartAsync(TestSite site) => EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: LevelChangeKit.QuietScheduler, services: s =>
    {
        s.AddSingleton<IParserConverter>(_parser);
        s.AddSingleton<IParserBuild>(new FixedBuild("sha256:" + _tag));
        s.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
        s.AddHttpClient(EmbeddingClient.HttpClientName).SetHandlerLifetime(Timeout.InfiniteTimeSpan).AddHttpMessageHandler(() => _refuse.Handler());
    });

    private Guid Slot(string name)
    {
        if (_names.FirstOrDefault(n => n.Value == name && Guid.TryParse(n.Key, out _)).Key is { } known)
        {
            return Guid.Parse(known);
        }

        var slot = Guid.NewGuid();
        _names[slot.ToString("D")] = name;
        return slot;
    }

    private byte[] Named(string name, byte[] bytes)
    {
        _names[Hash(bytes)] = name;
        return bytes;
    }

    private byte[] File(string name) => Named(name, Encoding.UTF8.GetBytes(
        $"# {name} {_tag}\n\nUmeå kommun ansvarar för {name}. Här finns information om hur du ansöker, vad det kostar och vem du kontaktar.\n"));

    private byte[] Pdf(string name) => Named(name, Encoding.ASCII.GetBytes($"%PDF-1.7\n% {name} {_tag}\n%%EOF\n"));

    private string NameOf(string slot, string file) => $"{_names[slot]}/{_names[file.Split('.')[0]]}{(file.Contains('.', StringComparison.Ordinal) ? file[file.IndexOf('.', StringComparison.Ordinal)..] : "")}";

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>A store that says what is listed and deleted before it is, or fails then.</summary>
    private sealed class HookedBlobs(IBlobStore inner) : IBlobStore
    {
        public Action<string>? Listing { get; init; }

        public Func<string, Task>? Deleting { get; init; }

        public IAsyncEnumerable<BlobInfo> ListAsync(BlobKey prefix, CancellationToken cancellationToken)
        {
            Listing?.Invoke(prefix.Value);
            return inner.ListAsync(prefix, cancellationToken);
        }

        public async Task DeleteAsync(BlobKey key, CancellationToken cancellationToken)
        {
            await (Deleting?.Invoke(key.Value) ?? Task.CompletedTask);
            await inner.DeleteAsync(key, cancellationToken);
        }

        public Task<BlobWriteResult> PutAsync(BlobKey key, Stream content, long? length, CancellationToken cancellationToken) => inner.PutAsync(key, content, length, cancellationToken);

        public Task<Stream?> OpenReadAsync(BlobKey key, BlobRange? range, CancellationToken cancellationToken) => inner.OpenReadAsync(key, range, cancellationToken);

        public Task<bool> ExistsAsync(BlobKey key, CancellationToken cancellationToken) => inner.ExistsAsync(key, cancellationToken);

        public Task<BlobWriteResult> PromoteAsync(BlobKey from, BlobKey to, CancellationToken cancellationToken) => inner.PromoteAsync(from, to, cancellationToken);

        public Task DeletePrefixAsync(BlobKey prefix, CancellationToken cancellationToken) => inner.DeletePrefixAsync(prefix, cancellationToken);
    }
}
