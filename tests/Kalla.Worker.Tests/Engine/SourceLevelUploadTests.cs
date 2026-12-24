using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Testing;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors.Malware;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Embedding;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Blobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;
using static Kalla.Worker.Tests.Engine.LevelChangeKit;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A source's level changes (engine design §15) for a source with files, which has no schedule to meet later what one sync leaves: file batches
/// round the change, files that are refused or infected with and without an earlier version that answers, and files that fail and are moved
/// by the nightly sync. Each ends with nothing of the source at the old level, read from the tables and the store.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed class SourceLevelUploadTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private static readonly byte[] Eicar = Encoding.ASCII.GetBytes(@"X5O!P%@AP[4\PZX54(P^)7CC)7}$EICAR-STANDARD-ANTIVIRUS-TEST-FILE!$H+H*");
    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];
    private readonly EmbeddingGate _gate = new();
    private readonly CountingScanner _scanner = new();
    private readonly Refusals _refuse = new();
    private readonly MailConverter _parser = new();
    private readonly FakeLogCollector _logs = new();

    [Theory]
    [InlineData("before the scheduler's pass", 1)]
    [InlineData("two before the scheduler's pass", 2)]
    public async Task A_batch_that_runs_first_after_the_change_leaves_the_other_files_to_the_changes_sync(string when, int batches)
    {
        _ = when;
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            await CommitAsync(seed, (UploadOperation.Add, a, "a.md", File("ett")), (UploadOperation.Add, b, "b.md", File("beta")));
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            for (var i = 0; i < batches; i++)
            {
                (await CommitAsync(seed, (UploadOperation.Add, Guid.NewGuid(), $"ny{i}.md", File($"ny{i}")))).Added.ShouldBe(1);
            }

            (await SyncedAsync(worker, seed, documents: 2 + batches)).Updated.ShouldBe(2);
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0);
            await CommitAsync(seed, (UploadOperation.Replace, a, "a.md", File("ersatt")));
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "a later batch starts nothing: all the files are at the level");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_batch_queued_when_the_level_changes_and_one_committed_during_the_changes_sync_leave_nothing_behind()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
            await CommitAsync(seed, (UploadOperation.Add, a, "a.md", File("ett")), (UploadOperation.Add, b, "b.md", File("beta")));

            // One batch is being processed, and the next waits for it, when the level changes.
            Hold("gaende");
            var going = await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Add, Guid.NewGuid(), "p.md", File("gaende")));
            await _gate.Blocked.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
            var queued = await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Add, Guid.NewGuid(), "k.md", File("köad")));
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            _gate.Open();
            (await EngineKit.WaitForRunAsync(database, going)).State.ShouldBe(RunStates.Cancelled);
            await DueAsync(queued);
            (await EngineKit.WaitForRunAsync(database, queued)).Added.ShouldBe(1);

            // And one is committed while the change's own sync is going on.
            Hold("beta");
            var level = await LevelRunAsync(database, seed);
            await WaitForAsync("""SELECT count(*) FROM content."Runs" WHERE "Id" = $1""", level);
            var during = await UploadKit.CommitAsync(database, BlobRoot, seed, (UploadOperation.Replace, a, "a.md", File("ersatt")));
            _gate.Open();
            (await EngineKit.WaitForRunAsync(database, level)).State.ShouldBe(RunStates.Succeeded);
            await DueAsync(during);
            (await EngineKit.WaitForRunAsync(database, during)).Updated.ShouldBe(1);

            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0);
            (await CatchUpAsync(worker)).ShouldBe(0);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4);
            await NothingLeftAsync(worker, seed);
        }
        finally
        {
            _gate.Open();
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("malware", false)]
    [InlineData("malware", true)]
    [InlineData("refused", false)]
    [InlineData("refused", true)]
    public async Task A_file_that_is_no_document_moves_too_and_so_does_the_earlier_version_that_answers(string state, bool earlier)
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var slot = Guid.NewGuid();
            if (earlier)
            {
                await CommitAsync(seed, (UploadOperation.Add, slot, "fil.md", File("första")));
            }

            // Not a PDF, whatever its name says.
            var (name, bytes) = state == "malware" ? ("fil.txt", Eicar) : ("fil.pdf", [0, 1, 2, 3, 4, 5, 6, 7]);
            await CommitAsync(seed, (earlier ? UploadOperation.Replace : UploadOperation.Add, slot, name, bytes));
            var before = await SlotAsync(slot);
            before.ShouldStartWith(state + " " + (state == "malware" ? "" : UploadTypeMismatch));
            var (files, scans, findings) = (await QuarantineAsync(seed), _scanner.Scans, _scanner.Findings);
            files.Length.ShouldBe(state == "malware" ? 1 : 0);

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            await using (var answers = Watch(database, seed))
            {
                (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed))).Updated.ShouldBe(earlier ? 1 : 0);
                answers.Fewest.ShouldBe(earlier ? 1 : 0);
            }

            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1 AND "Classification" = 'public'
                """, seed.SourceId)).ShouldBe(0, "the page says that nothing is left");
            (await CatchUpAsync(worker)).ShouldBe(0);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed));
            await NothingLeftAsync(worker, seed);

            (await SlotAsync(slot)).ShouldBe(before);
            (await LiveTextAsync(seed, "första")).ShouldBe(earlier ? 1 : 0);
            _scanner.Findings.ShouldBe(findings, "the finding stands: no new scan of the file");
            (await QuarantineAsync(seed)).ShouldBe(files, "and no new row or retention period");
            if (state == "malware")
            {
                _scanner.Scans.ShouldBe(scans);
                await using var stored = await TestBlobKeys.Store(BlobRoot).OpenReadAsync(
                    new Domain.Ports.BlobKey($"quarantine/{seed.SourceId:D}/{Hash(Eicar)}.internal"), null, Ct);
                using var content = new MemoryStream();
                await stored.ShouldNotBeNull().CopyToAsync(content, Ct);
                content.ToArray().ShouldBe(Eicar);
            }
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_document_of_a_file_found_infected_later_takes_the_level_with_the_version_it_answers_with_or_empty()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            // Both files are read and then not embedded, one of them replacing a version that answers; and then a new signature finds them.
            var (answers, empty) = (Guid.NewGuid(), Guid.NewGuid());
            await CommitAsync(seed, (UploadOperation.Add, answers, "a.md", File("första")));
            _refuse.Text = "nyare";
            (await CommitAsync(seed, (UploadOperation.Replace, answers, "a.md", File("nyare ett")), (UploadOperation.Add, empty, "b.md", File("nyare två")))).Failed.ShouldBe(2);
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Uploads" SET "State" = 'malware', "Reason" = 'clamav.found' WHERE "SourceId" = $1
                """, seed.SourceId);

            await SyncedAsync(worker, await SetLevelAsync(database, seed, Classification.Internal), documents: 1);

            (await LiveTextAsync(seed, "första")).ShouldBe(1);
            (await SlotAsync(answers)).ShouldBe("malware clamav.found");
            (await CatchUpAsync(worker)).ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_file_that_failed_answers_until_the_nightly_sync_moves_it_once_a_night_and_one_that_cannot_be_read_starts_none()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (fails, lost) = (Guid.NewGuid(), Guid.NewGuid());
            await CommitAsync(seed, (UploadOperation.Add, fails, "f.md", File("trog")), (UploadOperation.Add, lost, "l.md", File("borta")));
            (await CatchUpAsync(worker)).ShouldBe(0);
            _refuse.Text = "trog";
            BlobRoot.EnumerateFiles(Hash(File("borta")), SearchOption.AllDirectories).ShouldHaveSingleItem().Delete();

            await using var answers = Watch(database, seed);
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            (await CatchUpAsync(worker)).ShouldBe(1, "a night that comes before the scheduler's pass starts the same sync");
            var level = await NewestSyncAsync(seed);
            (await EngineKit.WaitForRunAsync(database, level)).Failed.ShouldBe(2);
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "it is not tried again every minute");
            (await CatchUpAsync(worker)).ShouldBe(0, "nor twice in a night");

            // The next night it fails again, and the one after that it doesn't.
            await AgeAsync(seed);
            (await CatchUpAsync(worker)).ShouldBe(1);
            (await EngineKit.WaitForRunAsync(database, await NewestSyncAsync(seed))).Failed.ShouldBe(2);
            answers.Fewest.ShouldBe(2);
            _refuse.Text = null;
            await AgeAsync(seed);
            await worker.Services.GetRequiredService<MaintenanceService>().RunAsync(Ct);
            var last = await EngineKit.WaitForRunAsync(database, await NewestSyncAsync(seed));
            (last.Updated, last.Failed).ShouldBe((1, 1));

            // What is left can't be read at any level, and is not asked for again: not at night, and not after a batch either.
            await AgeAsync(seed);
            (await CatchUpAsync(worker)).ShouldBe(0);
            await CommitAsync(seed, (UploadOperation.Add, Guid.NewGuid(), "ny.md", File("ny")));
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0);
            answers.Fewest.ShouldBe(2);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(d."Classification" || ' ' || s."Classification", ',' ORDER BY d."Classification") FROM content."Documents" d
                  JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" WHERE d."SourceId" = $1
                """, seed.SourceId)).ShouldBe("internal internal,internal internal,public public");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task After_many_nights_with_every_trouble_at_once_all_that_answered_answers_and_only_what_cannot_be_read_is_left()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var slots = Enumerable.Range(0, 9).Select(_ => Guid.NewGuid()).ToArray();
            var lostMail = _parser.Mail($"Borttappad {_tag}", "Brevet finns inte kvar.", [("lost.pdf", "file", Pdf("lost-part"))]);
            var refusedMail = _parser.Mail($"Refuserad {_tag}", "Brevet kan inte läsas igen.", [("refused.pdf", "file", Pdf("refused-part"))]);
            var forwarded = _parser.Mail($"Vidarebefordrat {_tag}", "Ett brev i ett brev.", [("inner.pdf", "file", Pdf("inner-part"))]);
            // Everything that answers from the start, a mail within a mail too.
            await CommitAsync(seed,
                (UploadOperation.Add, slots[0], "hel.md", File("hel")), (UploadOperation.Add, slots[1], "lost.md", File("lost")),
                (UploadOperation.Add, slots[2], "damaged.md", File("damaged")), (UploadOperation.Add, slots[3], "embedding.md", File("stuck")),
                (UploadOperation.Add, slots[4], "budget.md", File("unpaid")), (UploadOperation.Add, slots[5], "v1.md", File("answers")),
                (UploadOperation.Add, slots[6], "post.eml", _parser.Mail($"Kallelse {_tag}", "Handlingar bifogas.",
                    [("a.pdf", "file", Pdf("whole-part")), ("b.pdf", "file", Pdf("found-part")), ("c.pdf", "file", Pdf("stuck-part")), ("virus.txt", "file", Eicar),
                        ("d.xyz", "file", [0, 1, 2, 3, 4, 5, 6, 7]), ("e.eml", "message", forwarded)])),
                (UploadOperation.Add, slots[7], "lost.eml", lostMail), (UploadOperation.Add, slots[8], "refused.eml", refusedMail));
            // And files that are none: infected, one of them in the place of a version that answers, and refused.
            await CommitAsync(seed, (UploadOperation.Replace, slots[5], "v2.txt", Eicar), (UploadOperation.Add, Guid.NewGuid(), "fel.pdf", [0, 1, 2, 3, 4, 5, 6, 7]));
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "LastSeenAt" = now() - interval '30 days', "FirstSeenAt" = now() - interval '60 days' WHERE "SourceId" = $1
                """, seed.SourceId);
            var answered = await AnsweringAsync(seed);
            answered.Length.ShouldBe(16);

            BlobOf(File("lost")).Delete();
            BlobOf(lostMail).Delete();
            await System.IO.File.WriteAllBytesAsync(BlobOf(File("damaged")).FullName, File("annat"), Ct);
            _parser.Refuse(refusedMail, "document_corrupt");
            _refuse.Text = "stuck";
            _refuse.Unpaid = "unpaid";
            _scanner.Finds = "found-part";

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            await using var watch = Watch(database, seed);
            await LevelRunAsync(database, seed);
            await IdleAsync(database, seed);
            var (findings, quarantined, events) = (_scanner.Findings, await QuarantineAsync(seed), Events(seed));

            for (var night = 1; night <= 6; night++)
            {
                (await NightAsync(database, worker.Services, seed)).ShouldBe(1, $"night {night}: something can still be moved, and one sync a night tries it");
                (await AnsweringAsync(seed)).ShouldBe(answered, $"night {night}");
                (_scanner.Findings, Events(seed)).ShouldBe((findings, events), $"night {night}: a finding is made once");
                (await QuarantineAsync(seed)).ShouldBe(quarantined);
            }

            // What the drift sweep finds at the level and not embedded, it finishes before the night's sync is asked for.
            _refuse.Text = _refuse.Unpaid = null;
            (await NightAsync(database, worker.Services, seed)).ShouldBeLessThanOrEqualTo(1);
            var scans = _scanner.Scans;
            for (var night = 8; night <= 10; night++)
            {
                (await NightAsync(database, worker.Services, seed)).ShouldBe(0, $"night {night}: nothing is left that can be moved");
            }

            _scanner.Scans.ShouldBe(scans);
            (_scanner.Findings, Events(seed)).ShouldBe((findings, events));
            (await AnsweringAsync(seed)).ShouldBe(answered);
            watch.Fewest.ShouldBe(answered.Length);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT (SELECT count(*) FROM content."DeletionProposals" WHERE "SourceId" = $1) + (SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1 AND "DeletedAt" IS NOT NULL)
                     + (SELECT count(*) FROM content."RunItems" i JOIN content."Runs" r ON r."Id" = i."RunId" WHERE r."SourceId" = $1 AND i."Outcome" = 'deleted')
                """, seed.SourceId)).ShouldBe(0, "nobody took a file away");
            (await Sql.ScalarAsync<string[]>(database.Connection(null), """
                SELECT array_agg(coalesce(p."DisplayName" || ' > ', '') || d."DisplayName" ORDER BY 1) FROM content."Documents" d
                  JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" LEFT JOIN content."Documents" p ON p."Id" = d."ParentDocumentId"
                 WHERE d."SourceId" = $1 AND (d."Classification" = 'public' OR s."Classification" = 'public')
                """, seed.SourceId)).Order(StringComparer.Ordinal).ShouldBe(["damaged.md", "lost.eml", "lost.eml > lost.pdf", "lost.md", "refused.eml", "refused.eml > refused.pdf"], Case.Sensitive,
                "the store or the parser can't read them any more");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_lost_file_is_never_deleted_and_moves_by_a_retry_when_it_is_back_and_one_the_administrator_deletes_is_deleted()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var (lost, deleted) = (Guid.NewGuid(), Guid.NewGuid());
            await CommitAsync(seed, (UploadOperation.Add, lost, "a.md", File("lost")), (UploadOperation.Add, deleted, "b.md", File("borta")));
            var blob = BlobOf(File("lost"));
            var bytes = await System.IO.File.ReadAllBytesAsync(blob.FullName, Ct);
            blob.Delete();
            // As many failed fetches as would have a page removed, counted before files were left out of that.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "LastSeenAt" = now() - interval '30 days', "ConsecutiveFailures" = 4 WHERE "SourceId" = $1
                """, seed.SourceId);
            seed = await SetLevelAsync(database, seed, Classification.Internal);
            (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed))).Failed.ShouldBe(1);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed))).Failed.ShouldBe(1, "it is in the next report too");
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg("ConsecutiveFailures"::text || CASE WHEN "DeletedAt" IS NULL THEN '' ELSE ' deleted' END, ',' ORDER BY "ConsecutiveFailures") FROM content."Documents" WHERE "SourceId" = $1
                """, seed.SourceId)).ShouldBe("0,4", "a file that can't be read was taken away by nobody, and is not counted as a page is");

            await System.IO.File.WriteAllBytesAsync(blob.FullName, bytes, Ct);
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.RetryFailed, RunTrigger.Retry))).Updated.ShouldBe(1);
            (await CommitAsync(seed, (UploadOperation.Delete, deleted, null, null))).Deleted.ShouldBe(1);

            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(1);
            await NothingLeftAsync(worker, seed);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_attachment_replaced_by_an_infected_one_moves_with_the_version_that_answers_and_is_found_once()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            var slot = Guid.NewGuid();
            await CommitAsync(seed, (UploadOperation.Add, slot, "post.eml", _parser.Mail($"Ett {_tag}", "Med bilaga.", [("a.pdf", "file", Pdf("first-part"))])));
            await CommitAsync(seed, (UploadOperation.Replace, slot, "post.eml", _parser.Mail($"Två {_tag}", "Med en annan.", [("a.pdf", "file", Eicar)])));
            var (findings, quarantined, events) = (_scanner.Findings, await QuarantineAsync(seed), Events(seed));
            (findings, quarantined.Length, events).ShouldBe((1, 1, 1));

            seed = await SetLevelAsync(database, seed, Classification.Internal);
            await using (var answers = Watch(database, seed))
            {
                (await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed))).Updated.ShouldBe(2);
                answers.Fewest.ShouldBe(2);
            }

            (await NightAsync(database, worker.Services, seed)).ShouldBe(0);
            (_scanner.Findings, Events(seed)).ShouldBe((findings, events));
            (await QuarantineAsync(seed)).ShouldBe(quarantined);
            await NothingLeftAsync(worker, seed);
            (await LiveTextAsync(seed, "first-part")).ShouldBe(1);

            // The e-mail uploaded again asks the scanner again.
            await CommitAsync(seed, (UploadOperation.Replace, slot, "post.eml", _parser.Mail($"Tre {_tag}", "Samma bilaga.", [("a.pdf", "file", Eicar)])));
            _scanner.Findings.ShouldBe(findings + 1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_earlier_version_that_never_answered_is_scanned_before_it_is_processed()
    {
        await using var site = await TestSite.StartAsync(_ => { });
        await using var worker = await StartAsync(site);
        var seed = await SeedAsync();
        try
        {
            // Three versions: one answers, one was taken in and not embedded, and one is no document; the scanner knows more since.
            var slot = Guid.NewGuid();
            await CommitAsync(seed, (UploadOperation.Add, slot, "a.md", File("answers")));
            _refuse.Text = "never";
            await CommitAsync(seed, (UploadOperation.Replace, slot, "a.md", File("never")));
            await CommitAsync(seed, (UploadOperation.Replace, slot, "a.pdf", [0, 1, 2, 3, 4, 5, 6, 7]));
            _refuse.Text = null;
            _scanner.Finds = "never";

            await SyncedAsync(worker, await SetLevelAsync(database, seed, Classification.Internal), documents: 1);

            (await LiveTextAsync(seed, "answers")).ShouldBe(1);
            (await LiveTextAsync(seed, "never")).ShouldBe(0);
            _scanner.Findings.ShouldBe(1);
            (await QuarantineAsync(seed)).Length.ShouldBe(1);
            (await SlotAsync(slot)).ShouldBe("refused upload.type_mismatch");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private const string UploadTypeMismatch = "upload.type_mismatch";

    /// <summary>The embeddings of a text wait until the gate is opened.</summary>
    private void Hold(string text)
    {
        _gate.Only = text;
        _gate.Arm();
    }

    private async Task<SourceSeed> SeedAsync()
    {
        var seed = await EngineKit.SeedUploadAsync(database, Classification.Public);
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        return await SetLevelAsync(database, seed, Classification.Public);
    }

    private async Task<RunCounters> CommitAsync(SourceSeed seed, params (UploadOperation Operation, Guid Slot, string? Name, byte[]? Bytes)[] files) =>
        await EngineKit.WaitForRunAsync(database, await UploadKit.CommitAsync(database, BlobRoot, seed, files));

    /// <summary>The change's sync, and then nothing at the old level.</summary>
    private async Task<RunCounters> SyncedAsync(WorkerHost worker, SourceSeed seed, int documents)
    {
        var run = await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, seed));
        (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(documents);
        await NothingLeftAsync(worker, seed);
        return run;
    }

    private async Task NothingLeftAsync(WorkerHost worker, SourceSeed seed)
    {
        await SweepAsync(database, worker.Services);
        (await AtAsync(database, seed, BlobRoot, Classification.Public)).ShouldBeEmpty();
        (await EngineKit.StrayChunksAsync(database, seed)).ShouldBe(0);
    }

    private static Task<int> CatchUpAsync(WorkerHost worker) => worker.Services.GetRequiredService<LevelCatchUp>().RunAsync(Ct);

    /// <summary>The source's runs become a day older.</summary>
    private Task AgeAsync(SourceSeed seed) => Sql.ExecuteAsync(database.Connection(null), """
        UPDATE content."Runs" SET "StartedAt" = "StartedAt" - interval '1 day' WHERE "SourceId" = $1
        """, seed.SourceId);

    private Task<Guid> NewestSyncAsync(SourceSeed seed) => Sql.ScalarAsync<Guid>(database.Connection(null), """
        SELECT "Id" FROM content."Jobs" WHERE "Class" = 'sync' AND "Payload" ->> 'sourceId' = $1 AND NOT "Payload" ? 'runId' ORDER BY "EnqueuedAt" DESC LIMIT 1
        """, seed.SourceId.ToString());

    private async Task WaitForAsync(string sql, params object[] parameters)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (await Sql.ScalarAsync<long>(database.Connection(null), sql, parameters) == 0)
        {
            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(30));
            await Task.Delay(50, Ct);
        }
    }

    /// <summary>A sync that found another run going on looks again now, and not in a minute.</summary>
    private Task DueAsync(Guid job) => Sql.ExecuteAsync(database.Connection(null), """
        UPDATE content."Jobs" SET "AvailableAt" = now() WHERE "Id" = $1 AND "State" = 'queued'
        """, job);

    private Task<string> SlotAsync(Guid slot) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT "State" || ' ' || coalesce("Reason", '') FROM content."Uploads" WHERE "Id" = $1
        """, slot);

    /// <summary>The source's quarantined files with the dates they are kept to.</summary>
    private Task<string[]> QuarantineAsync(SourceSeed seed) => Sql.ScalarAsync<string[]>(database.Connection(null), """
        SELECT coalesce(array_agg("Id"::text || ' ' || "PurgeAfter"::text ORDER BY "Id"), '{}') FROM content."QuarantinedFiles" WHERE "SourceId" = $1
        """, seed.SourceId);

    private Task<long> LiveTextAsync(SourceSeed seed, string text) => Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(DISTINCT d."Id") FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" AND d."DeletedAt" IS NULL
         WHERE d."SourceId" = $1 AND c."DeletedAt" IS NULL AND c."Text" LIKE '%' || $2 || '%'
        """, seed.SourceId, text);

    private Task<WorkerHost> StartAsync(TestSite site) => EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, _gate, _logs, QuietScheduler, services: s =>
    {
        s.AddSingleton<IMalwareScanner>(_scanner);
        s.AddSingleton<IParserConverter>(_parser);
        s.AddSingleton<IParserBuild>(new FixedBuild("sha256:" + _tag));
        s.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
        s.AddHttpClient(EmbeddingClient.HttpClientName).SetHandlerLifetime(Timeout.InfiniteTimeSpan).AddHttpMessageHandler(() => _refuse.Handler());
    });

    /// <summary>The documents that answer, with the content they answer with.</summary>
    private Task<string[]> AnsweringAsync(SourceSeed seed) => Sql.ScalarAsync<string[]>(database.Connection(null), """
        SELECT array_agg(d."CanonicalIdentity" || ' ' || encode(s."ContentHash", 'hex') ORDER BY d."CanonicalIdentity") FROM content."Documents" d
          JOIN content."ChunkSets" s ON s."Id" = d."LiveChunkSetId" AND s."State" = 'live' WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL
        """, seed.SourceId);

    /// <summary>The security events of malware found in the source.</summary>
    private int Events(SourceSeed seed) => _logs.GetSnapshot().Count(e => e.Id.Id == 5102 && e.Message.Contains(seed.SourceId.ToString(), StringComparison.Ordinal));

    private FileInfo BlobOf(byte[] bytes) => BlobRoot.EnumerateFiles(Hash(bytes), SearchOption.AllDirectories).Single(f => f.FullName.Contains("uploads", StringComparison.Ordinal));

    private byte[] Pdf(string marker) => Encoding.ASCII.GetBytes($"%PDF-1.7\n% {marker} {_tag}\n%%EOF\n");

    private byte[] File(string title) => Encoding.UTF8.GetBytes(
        $"# {title} {_tag}\n\nUmeå kommun ansvarar för {title}. Här finns information om hur du ansöker, vad det kostar och vem du kontaktar.\n");

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>The test scanner, counting what it is asked and what it finds.</summary>
    private sealed class CountingScanner : IMalwareScanner
    {
        private readonly EicarOnlyScanner _inner = new();
        private int _scans;
        private int _findings;

        /// <summary>A signature the scanner has got: files with this text are infected.</summary>
        public string? Finds { get; set; }

        public int Scans => Volatile.Read(ref _scans);

        public int Findings => Volatile.Read(ref _findings);

        public async Task<ScanResult> ScanAsync(Stream content, string origin, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _scans);
            using var bytes = new MemoryStream();
            await content.CopyToAsync(bytes, cancellationToken);
            bytes.Position = 0;
            var result = Finds is { } text && bytes.ToArray().AsSpan().IndexOf(Encoding.UTF8.GetBytes(text)) >= 0
                ? new ScanResult.Malware("Test.New-1")
                : await _inner.ScanAsync(bytes, origin, cancellationToken);
            if (result is ScanResult.Malware)
            {
                Interlocked.Increment(ref _findings);
            }

            return result;
        }

        public Task<SignatureState> GetSignaturesAsync(CancellationToken cancellationToken) => _inner.GetSignaturesAsync(cancellationToken);
    }
}
