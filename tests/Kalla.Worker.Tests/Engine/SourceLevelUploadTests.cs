using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Connectors.Malware;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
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
            await NightAsync(seed);
            (await CatchUpAsync(worker)).ShouldBe(1);
            (await EngineKit.WaitForRunAsync(database, await NewestSyncAsync(seed))).Failed.ShouldBe(2);
            answers.Fewest.ShouldBe(2);
            _refuse.Text = null;
            await NightAsync(seed);
            await worker.Services.GetRequiredService<MaintenanceService>().RunAsync(Ct);
            var last = await EngineKit.WaitForRunAsync(database, await NewestSyncAsync(seed));
            (last.Updated, last.Failed).ShouldBe((1, 1));

            // What is left can't be read at any level, and is not asked for again: not at night, and not after a batch either.
            await NightAsync(seed);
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
    private Task NightAsync(SourceSeed seed) => Sql.ExecuteAsync(database.Connection(null), """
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

    private Task<WorkerHost> StartAsync(TestSite site) => EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, _gate, settings: QuietScheduler, services: s =>
    {
        s.AddSingleton<IMalwareScanner>(_scanner);
        s.AddSingleton<IParserConverter>(new MailConverter());
        s.AddSingleton<IParserBuild>(new FixedBuild("sha256:" + _tag));
        s.AddHttpClient(EmbeddingClient.HttpClientName).AddHttpMessageHandler(() => _refuse.Handler());
    });

    private byte[] File(string title) => Encoding.UTF8.GetBytes(
        $"# {title} {_tag}\n\nUmeå kommun ansvarar för {title}. Här finns information om hur du ansöker, vad det kostar och vem du kontaktar.\n");

    private static string Hash(byte[] bytes) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(bytes));

    /// <summary>The test scanner, counting what it is asked and what it finds.</summary>
    private sealed class CountingScanner : IMalwareScanner
    {
        private readonly EicarOnlyScanner _inner = new();
        private int _scans;
        private int _findings;

        public int Scans => Volatile.Read(ref _scans);

        public int Findings => Volatile.Read(ref _findings);

        public async Task<ScanResult> ScanAsync(Stream content, string origin, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _scans);
            var result = await _inner.ScanAsync(content, origin, cancellationToken);
            if (result is ScanResult.Malware)
            {
                Interlocked.Increment(ref _findings);
            }

            return result;
        }

        public Task<SignatureState> GetSignaturesAsync(CancellationToken cancellationToken) => _inner.GetSignaturesAsync(cancellationToken);
    }
}
