using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Testing;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using Kalla.Domain.Ports;
using Kalla.Infrastructure.Blobs;
using Kalla.Worker.Engine;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// The upload batches nobody finished (data-model §8, §9): closed one night when nothing was written in them for 24 hours, removed the next, and
/// one that is being filled, or was committed today, is not touched. The files of the store are read after each night.
/// </summary>
public sealed class UnfinishedUploadsTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("kalla-unfinished-");
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UtcNow);
    private readonly FakeLogCollector _logs = new();
    private Action<string>? _deleting;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public async Task A_batch_nobody_touched_for_a_day_is_closed_one_night_and_removed_the_next()
    {
        Batch("abandoned", ("batch.json", 30), ("files/1.json", 26), ("data/a", 26));
        Batch("empty", ("batch.json", 25));
        Batch("committed", ("batch.json", 50), ("committed.json", 25));
        // Started days ago, and a file came two hours ago; and one committed this evening, whose answer may be asked for again.
        Batch("filled", ("batch.json", 80), ("files/1.json", 79), ("data/a", 79), ("files/2.json", 2), ("data/b", 2));
        Batch("answered", ("batch.json", 60), ("committed.json", 23));

        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(3, 0));

        Files().ShouldBe(["abandoned/closed.json", "abandoned/data/a", "abandoned/files/1.json", "answered/batch.json", "answered/committed.json", "committed/closed.json",
            "committed/committed.json", "empty/closed.json", "filled/batch.json", "filled/data/a", "filled/data/b", "filled/files/1.json", "filled/files/2.json"], "a commit that began before still has its files");

        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(2, 3));
        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(0, 2));
        Files().ShouldBeEmpty();
        Directory.Exists(Path.Combine(_root.FullName, "tmp", "upload-batches", "abandoned")).ShouldBeFalse();
    }

    [Fact]
    public async Task What_a_request_wrote_after_the_batch_was_closed_waits_for_the_night_after()
    {
        Batch("a", ("batch.json", 30), ("data/a", 30));
        await NightAsync();
        Batch("a", ("committed.json", 1));

        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(0, 0), "written an hour ago");
        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(0, 1));
        Files().ShouldBeEmpty();
    }

    [Fact]
    public async Task A_batch_the_store_cannot_remove_holds_up_no_other()
    {
        foreach (var name in new[] { "a", "b", "c" })
        {
            Batch(name, ("batch.json", 30));
        }

        _deleting = key => { if (key.Contains("/b/", StringComparison.Ordinal)) { throw new IOException("Input/output error"); } };
        (await NightAsync()).Closed.ShouldBe(2);
        Files().ShouldBe(["a/closed.json", "b/batch.json", "b/closed.json", "c/closed.json"]);
        _logs.GetSnapshot().Where(l => l.Level == LogLevel.Error).ShouldHaveSingleItem().Message.ShouldContain(" b ");

        _deleting = null;
        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(1, 2));
        (await NightAsync()).ShouldBe(new UnfinishedUploadsResult(0, 1));
        Files().ShouldBeEmpty();
    }

    [Fact]
    public async Task Another_worker_the_same_night_removes_nothing_of_what_the_first_one_closed()
    {
        // Long idle, so that its files alone would be old enough for both steps.
        Batch("a", ("batch.json", 90), ("files/1.json", 90), ("data/a", 90));

        (await PassAsync()).ShouldBe(new UnfinishedUploadsResult(1, 0));
        (await PassAsync()).ShouldBe(new UnfinishedUploadsResult(0, 0));
        Files().ShouldBe(["a/closed.json", "a/data/a", "a/files/1.json"]);

        // The next night comes to it some minutes earlier than this one did.
        _clock.Advance(TimeSpan.FromDays(1) - TimeSpan.FromMinutes(20));
        (await PassAsync()).ShouldBe(new UnfinishedUploadsResult(0, 1));
        (await PassAsync()).ShouldBe(new UnfinishedUploadsResult(0, 0));
        Files().ShouldBeEmpty();
    }

    /// <summary>One night, and the day after it.</summary>
    private async Task<UnfinishedUploadsResult> NightAsync()
    {
        var result = await PassAsync();
        _clock.Advance(TimeSpan.FromDays(1));
        return result;
    }

    private async Task<UnfinishedUploadsResult> PassAsync()
    {
        var store = new HookedBlobs(new FileSystemBlobStore(Options.Create(new BlobStoreOptions { Root = _root.FullName }), TimeProvider.System))
        {
            Deleting = key =>
            {
                _deleting?.Invoke(key);
                return Task.CompletedTask;
            },
        };
        var closed = Files().Where(f => f.EndsWith("closed.json", StringComparison.Ordinal)).ToHashSet();
        var result = await new UnfinishedUploads(store, _clock, new FakeLogger<UnfinishedUploads>(_logs)).RunAsync(Ct);
        // The store's clock is the test's.
        foreach (var file in Files().Where(f => f.EndsWith("closed.json", StringComparison.Ordinal) && !closed.Contains(f)))
        {
            File.SetLastWriteTimeUtc(Path.Combine(_root.FullName, "tmp", "upload-batches", file), _clock.GetUtcNow().UtcDateTime);
        }

        return result;
    }

    /// <summary>Files of a batch, each written so many hours ago.</summary>
    private void Batch(string id, params (string Name, int Hours)[] files)
    {
        foreach (var (name, hours) in files)
        {
            var path = Path.Combine(_root.FullName, new BlobKey($"tmp/upload-batches/{id}/{name}").Value);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "x");
            File.SetLastWriteTimeUtc(path, _clock.GetUtcNow().UtcDateTime.AddHours(-hours));
        }
    }

    private string[] Files()
    {
        var batches = new DirectoryInfo(Path.Combine(_root.FullName, "tmp", "upload-batches"));
        return [.. batches.EnumerateFiles("*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(batches.FullName, f.FullName).Replace('\\', '/')).Order(StringComparer.Ordinal)];
    }
}
