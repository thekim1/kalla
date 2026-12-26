using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Jobs;
using Kalla.Worker.Processing.Persistence;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The stage outputs whose commit never came (engine design §8, data-model §9; <see cref="UnusedOutputs"/>): files without a <c>NodeOutputs</c> row,
/// which nothing that goes by the rows can find. The tests read the files of the store itself.
/// </summary>
[Collection(RagDatabaseGroup1.Name)]
public sealed class UnusedOutputsTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];
    private readonly Dictionary<string, string> _names = [];

    [Fact]
    public async Task What_a_superseded_execution_stored_goes_when_the_page_has_another_text_and_every_output_in_use_stays()
    {
        var text = "first";
        await using var site = await EngineKit.SiteAsync((name, _) => Task.FromResult(EngineKit.Html(EngineKit.Page($"{name} {(name == "a" ? text : "")} {_tag}"))));
        var (a, b) = (await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a")]), await EngineKit.SeedUrlListAsync(database, [site.Url("/p/b")]));
        var superseding = false;
        var logs = new FakeLogCollector();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, logs: logs, settings: LevelChangeKit.QuietScheduler, services: services =>
            services.AddSingleton<IBlobStore>(sp => new HookedBlobs(new EnvelopeBlobStore(sp.GetRequiredService<BlobEnvelope>(),
                new FileSystemBlobStore(sp.GetRequiredService<IOptions<BlobStoreOptions>>(), sp.GetRequiredService<TimeProvider>())))
            {
                // The last stage's output is on its way to the store when another execution of the document begins: this one's commit is refused.
                Putting = async key =>
                {
                    if (superseding && key.Contains("/personal-data/", StringComparison.Ordinal))
                    {
                        superseding = false;
                        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "CurrentExecutionId" = gen_random_uuid() WHERE "SourceId" = $1""", a.SourceId);
                    }
                },
            }));
        try
        {
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, b));
            (await RowlessAsync()).ShouldBeEmpty();
            superseding = true;
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, a));
            (await EngineKit.DocumentsAsync(database, a)).ShouldBe(0);
            var left = await RowlessAsync();
            left.Select(k => string.Join('/', k.Split('/')[..^1])).ShouldBe([$"parse/{a.Classification}", .. new[] { "chunk", "clean", "detect", "personal-data" }.Select(s => $"stages/{a.Classification}/{s}")],
                ignoreOrder: true, "every stage has stored its output, and none has a row");

            // The page has another text by the next fetch, so what was stored of the first is asked for by nothing any more.
            text = "second";
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, a));
            (await EngineKit.DocumentsAsync(database, a)).ShouldBe(1);
            var used = Outputs().Except(left).ToList();
            used.Count.ShouldBe(10, "five stages of two pages");
            await LevelChangeKit.SweepAsync(database, worker.Services);
            (await RowlessAsync()).ShouldBe(left, ignoreOrder: true, "the sweeps that go by the rows don't find them");

            (await worker.Services.GetRequiredService<UnusedOutputs>().OfLevelAsync(a.Classification, Ct)).ShouldBe(5);
            await worker.Services.GetRequiredService<BlobPurgeSweep>().RunAsync(Ct);
            Outputs().ShouldBe([.. used, .. left], ignoreOrder: true, "the backups need them until the purge delay has passed");
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '40 days'""");
            await worker.Services.GetRequiredService<BlobPurgeSweep>().RunAsync(Ct);

            Outputs().ShouldBe(used, ignoreOrder: true);

            // The nightly run has the step, whether or not tonight is a level's night.
            await worker.Services.GetRequiredService<MaintenanceService>().RunAsync(Ct);
            logs.GetSnapshot().ShouldContain(l => l.Message.EndsWith("stage outputs without a row", StringComparison.Ordinal));
            Outputs().ShouldBe(used, ignoreOrder: true);
        }
        finally
        {
            await EngineKit.PauseAsync(database, a);
            await EngineKit.PauseAsync(database, b);
        }
    }

    [Fact]
    public async Task Each_level_is_listed_one_night_a_week_and_an_output_without_a_row_at_its_level_waits_for_the_purge_from_the_first()
    {
        foreach (var level in new[] { Classification.Public, Classification.Internal })
        {
            foreach (var name in new[] { "used", "elsewhere", "left", "late" })
            {
                await StoreAsync($"parse/{level}/{Hex(name)}/result.json");
                await StoreAsync($"parse/{level}/{Hex(name)}/ranges/1-20.text_layer.result.json");
                await StoreAsync($"stages/{level}/clean/{Hex(name + "-clean")}.json.gz");
            }

            await StoreAsync($"stages/{level}/no-output"); // no name of an output: no one's to remove
        }

        foreach (var name in new[] { "used", "used-clean" })
        {
            await RowAsync(name, Classification.Public);
            await RowAsync(name, Classification.Internal);
        }

        await RowAsync("elsewhere", Classification.Public);
        await RowAsync("elsewhere-clean", Classification.Public);
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        var listed = new List<string>();
        var raw = new List<string>();
        var step = Step(new HookedBlobs(Blobs()) { Listing = listed.Add }, clock);
        var other = new UnusedRaw(database.Database(RagDatabase.Worker), new HookedBlobs(Blobs()) { Listing = raw.Add }, clock, NullLogger<UnusedRaw>.Instance);
        for (var night = 0; night < 7; night++)
        {
            var before = listed.Count + raw.Count;
            await step.RunAsync(Ct);
            await other.RunAsync(Ct);
            (listed.Count + raw.Count - before).ShouldBeOneOf(0, 1, 2); // the raw files of a level, or its two kinds of outputs, never both
            clock.Advance(TimeSpan.FromDays(1));
        }

        listed.Order(StringComparer.Ordinal).ShouldBe(["parse/internal", "parse/public", "parse/sensitive", "stages/internal", "stages/public", "stages/sensitive"]);
        string[] waiting = ["parse internal elsewhere", "stages internal elsewhere-clean", .. new[] { "public", "internal" }.SelectMany(l => new[] { "left", "late" }.SelectMany(n => new[] { $"parse {l} {n}", $"stages {l} {n}-clean" }))];
        (await WaitingAsync()).ShouldBe(waiting, ignoreOrder: true);

        // Listed again a week later, it still waits from the first time; one that has its row by then no longer does.
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = now() - interval '40 days'""");
        await RowAsync("late", Classification.Internal);
        await RowAsync("late-clean", Classification.Internal);
        (await step.OfLevelAsync(Classification.Internal, Ct)).ShouldBe(0);
        (await WaitingAsync()).ShouldBe(waiting.Except(["parse internal late", "stages internal late-clean"]), ignoreOrder: true);
        // And one that has it since the listing: the purge asks once more.
        await RowAsync("late", Classification.Public);
        await Purge(Blobs()).RunAsync(Ct);

        Files().ShouldBe([
            .. new[] { "public used", "internal used", "public elsewhere", "internal late", "public late" }.SelectMany(n => new[] { $"parse {n} result.json", $"parse {n} 1-20.text_layer.result.json" }),
            "stages public used-clean", "stages internal used-clean", "stages public elsewhere-clean", "stages internal late-clean", "stages public no-output", "stages internal no-output",
        ], ignoreOrder: true);
        (await WaitingAsync()).ShouldBeEmpty();
    }

    [Theory]
    [InlineData("before")]
    [InlineData("meanwhile")]
    public async Task An_output_that_comes_back_as_the_purge_removes_it_is_there_for_its_commit(string purge)
    {
        // Its file waits for the purge without a row, and the same content is processed again: the row comes with the commit, after the file.
        var key = Convert.FromHexString(Hex("again"));
        var stored = new StageOutputs(new PostgresNodeOutputStore(database.Database(RagDatabase.Worker)), Blobs(), TimeProvider.System, database.Database(RagDatabase.Worker));
        Task<NodeOutputRecord> PutAsync(string stage) => stored.PutAsync(Classification.Internal, stage, key, key, key, "text", Ct);
        var paths = new[] { (await PutAsync("clean")).BlobPath, (await PutAsync("parse")).BlobPath };
        await SourceLevels.TombstoneAsync(database.Database(RagDatabase.Worker), paths, "test", DateTimeOffset.UtcNow.AddDays(-40), Ct);
        var (reached, release) = (new TaskCompletionSource(), new TaskCompletionSource());
        var purging = Task.CompletedTask;
        if (purge == "meanwhile")
        {
            purging = Purge(new HookedBlobs(Blobs())
            {
                Deleting = async _ =>
                {
                    reached.TrySetResult();
                    await release.Task;
                },
            }).RunAsync(Ct);
            await reached.Task.WaitAsync(TimeSpan.FromSeconds(30), Ct);
        }

        var again = Task.WhenAll(PutAsync("clean"), PutAsync("parse"));
        await Task.Delay(purge == "meanwhile" ? 300 : 0, Ct);
        var waited = !again.IsCompleted;
        release.TrySetResult(); // before anything can fail: a held purge keeps its locks

        await Task.WhenAll(purging, again);
        (waited || purge == "before").ShouldBeTrue("it waits for the purge");
        await Purge(Blobs()).RunAsync(Ct);

        Files().ShouldBe(["parse internal again result.json", "stages internal again"], ignoreOrder: true);
        (await WaitingAsync()).ShouldBeEmpty();
    }

    [Fact]
    public async Task A_batch_of_outputs_that_fails_holds_up_no_other()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            await StoreAsync($"stages/public/clean/{Hex(name)}.json.gz");
        }

        var logs = new FakeLogCollector();
        var step = new UnusedOutputs(database.Database(RagDatabase.Worker), Blobs(), TimeProvider.System, new FakeLogger<UnusedOutputs>(logs)) { Batch = 1 };
        await Sql.ExecuteAsync(database.Connection(null), $"""
            CREATE FUNCTION content.refuse_one() RETURNS trigger LANGUAGE plpgsql AS $f$ BEGIN
                IF NEW."Key" = 'stages/public/clean/{Hex("b")}.json.gz' THEN RAISE EXCEPTION 'canceling statement due to statement timeout'; END IF; RETURN NEW; END $f$;
            CREATE TRIGGER refuse_one BEFORE INSERT ON content."BlobTombstones" FOR EACH ROW EXECUTE FUNCTION content.refuse_one();
            """);
        try
        {
            (await step.OfLevelAsync(Classification.Public, Ct)).ShouldBe(2);
        }
        finally
        {
            await Sql.ExecuteAsync(database.Connection(null), """DROP TRIGGER refuse_one ON content."BlobTombstones"; DROP FUNCTION content.refuse_one();""");
        }

        logs.GetSnapshot().Where(l => l.Level == LogLevel.Error).ShouldHaveSingleItem().Message.ShouldStartWith("1 stage outputs at public");
        (await step.OfLevelAsync(Classification.Public, Ct)).ShouldBe(1);
    }

    /// <summary>The outputs in the store, as a row and a tombstone name them: a parse output by its prefix.</summary>
    private IReadOnlyList<string> Outputs() => [.. new[] { "parse", "stages" }.Select(a => new DirectoryInfo(Path.Combine(BlobRoot.FullName, a))).Where(d => d.Exists)
        .SelectMany(d => d.EnumerateFiles("*", SearchOption.AllDirectories)).Select(f => Path.GetRelativePath(BlobRoot.FullName, f.FullName).Replace('\\', '/'))
        .Select(k => k.StartsWith("parse/", StringComparison.Ordinal) ? string.Join('/', k.Split('/')[..3]) : k).Distinct()];

    /// <summary>The outputs in the store that have no row.</summary>
    private async Task<IReadOnlyList<string>> RowlessAsync()
    {
        var outputs = Outputs();
        var rows = await Sql.ScalarAsync<string[]>(database.Connection(null), """SELECT coalesce(array_agg("BlobPath"), '{}') FROM content."NodeOutputs" WHERE "BlobPath" = ANY($1)""", (object)outputs.ToArray());
        return [.. outputs.Except(rows)];
    }

    /// <summary>The files of the store with their outputs' names: <c>area level name</c>, and the file of a parse output.</summary>
    private IEnumerable<string> Files() => new[] { "parse", "stages" }.SelectMany(a => new DirectoryInfo(Path.Combine(BlobRoot.FullName, a)).EnumerateFiles("*", SearchOption.AllDirectories)).Select(f =>
        Path.GetRelativePath(BlobRoot.FullName, f.FullName).Replace('\\', '/').Split('/') switch
        {
            ["parse", var level, var output, .., var file] => $"parse {level} {_names[output]} {file}",
            ["stages", var level, .., var file] => $"stages {level} {(file.Length > 64 ? _names[file[..64]] : file)}",
            var other => string.Join('/', other),
        });

    private async Task<IEnumerable<string>> WaitingAsync() =>
        (await Sql.ScalarAsync<string[]>(database.Connection(null), """SELECT coalesce(array_agg("Key"), '{}') FROM content."BlobTombstones" WHERE "Key" ~ '^(parse|stages)/'"""))
            .Select(k => k.Split('/')).Where(p => _names.ContainsKey(p[^1][..64])).Select(p => $"{p[0]} {p[1]} {_names[p[^1][..64]]}");

    private Task RowAsync(string name, string level) => Sql.ExecuteAsync(database.Connection(null), """
        INSERT INTO content."NodeOutputs" ("CacheKey", "Classification", "NodeType", "NodeVersion", "ParamsHash", "InputHash", "OutputHash", "BlobPath", "IsParseOutput", "CreatedAt", "LastUsedAt")
        VALUES (decode($1, 'hex'), $2, 'clean', 1, '\x00', '\x01', '\x02', $1, false, now(), now())
        """, Hex(name), level);

    private string Hex(string name)
    {
        var hex = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name + _tag)));
        _names[hex] = name;
        return hex;
    }

    private UnusedOutputs Step(IBlobStore blobs, TimeProvider clock) => new(database.Database(RagDatabase.Worker), blobs, clock, NullLogger<UnusedOutputs>.Instance);

    private BlobPurgeSweep Purge(IBlobStore blobs)
    {
        var db = database.Database(RagDatabase.Worker);
        return new BlobPurgeSweep(db, blobs, new EngineSettings(db, TimeProvider.System, NullLogger<EngineSettings>.Instance), NullLogger<BlobPurgeSweep>.Instance);
    }

    private Task<BlobWriteResult> StoreAsync(string key) => Blobs().PutAsync(new BlobKey(key), new MemoryStream([1]), 1, Ct);

    private FileSystemBlobStore Blobs() => new(Options.Create(new BlobStoreOptions { Root = BlobRoot.FullName }), TimeProvider.System);
}
