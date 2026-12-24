using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;
using static Kalla.Worker.Tests.Engine.LevelChangeKit;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A source's level changes (engine design §15): the sync that the change starts stores every document of the source again at the new
/// level, and nothing of the source is left at the old one after it and the night's sweeps, for a crawl, a URL list and an upload source,
/// raised and lowered, while every document answers all the way through.
/// </summary>
[Collection(RagDatabaseGroup3.Name)]
public sealed class SourceLevelChangeTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private readonly string _tag = Guid.NewGuid().ToString("N")[..12];
    private readonly ConcurrentQueue<string> _conditional = new();
    private readonly ConcurrentDictionary<string, int> _status = new(StringComparer.Ordinal);
    private volatile string _text = "första";
    private volatile string[] _links = ["/p/a", "/p/b", "/p/c"];

    [Theory]
    [InlineData(SourceTypes.Crawl, Classification.Public, Classification.Internal)]
    [InlineData(SourceTypes.Crawl, Classification.Internal, Classification.Public)]
    [InlineData(SourceTypes.UrlList, Classification.Public, Classification.Internal)]
    [InlineData(SourceTypes.UrlList, Classification.Internal, Classification.Public)]
    [InlineData(SourceTypes.Upload, Classification.Public, Classification.Internal)]
    [InlineData(SourceTypes.Upload, Classification.Internal, Classification.Public)]
    public async Task Nothing_of_the_source_is_left_at_the_old_level_after_the_sync_and_the_sweeps(string type, string from, string to)
    {
        await using var site = await SiteAsync();
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, settings: QuietScheduler, services: Parser);
        var seed = await SeedAsync(type, site, from);
        try
        {
            // Two versions, so the old level holds an earlier content too, and its set kept for a rollback.
            var documents = await FillAsync(type, seed, "första");
            _text = "andra";
            await FillAsync(type, seed, "andra");
            var before = await AtAsync(database, seed, BlobRoot, from);
            before.ShouldContain(l => l.StartsWith("document ", StringComparison.Ordinal));
            before.ShouldContain(l => l.StartsWith("set superseded", StringComparison.Ordinal));
            before.ShouldContain(l => l.StartsWith("file stages/", StringComparison.Ordinal));
            before.ShouldContain(l => l.StartsWith(type == SourceTypes.Upload ? "file uploads/" : "file raw/", StringComparison.Ordinal));
            (await AtAsync(database, seed, BlobRoot, to)).ShouldBeEmpty();
            // As they were fetched and as they were parsed; the later stages' outputs are compressed.
            (await ReadableAsync(BlobRoot, $"andra{_tag}")).Count.ShouldBe(from == Classification.Public ? 2 * documents : 0);

            _conditional.Clear();
            var changed = await SetLevelAsync(database, seed, to);
            await using (var answers = Watch(database, seed))
            {
                var run = await EngineKit.WaitForRunAsync(database, await LevelRunAsync(database, changed));

                run.State.ShouldBe(RunStates.Succeeded);
                (run.Added, run.Updated, run.Unchanged, run.Failed, run.Deleted).ShouldBe((0, documents, 0, 0, 0), "an unchanged content counts as new at another level");
                answers.Asked.ShouldBeGreaterThan(5);
                answers.Fewest.ShouldBe(documents, "the old copy answers until the new one is there");
            }

            _conditional.ShouldBeEmpty("a 304 would point at content the new level doesn't have");
            (await Scheduler(database).TickAsync(Ct)).ShouldBe(0, "one sync per change");
            await SweepAsync(database, worker.Services);

            (await AtAsync(database, changed, BlobRoot, from)).ShouldBeEmpty();
            (await OutputRowsAsync(database, before)).ShouldBe(0);
            (await ReadableAsync(BlobRoot, $"andra{_tag}")).Count.ShouldBe(to == Classification.Public ? 2 * documents : 0, "an internal document is encrypted");
            (await EngineKit.DocumentsAsync(database, changed)).ShouldBe(documents);
            (await EngineKit.StrayChunksAsync(database, changed)).ShouldBe(0);

            // What the old level had, the new one has, and has not taken from it: the stages ran again there.
            var after = await AtAsync(database, changed, BlobRoot, to);
            after.Count(l => l.StartsWith("document ", StringComparison.Ordinal)).ShouldBe(documents);
            foreach (var stage in new[] { "file parse/", $"file stages/{to}/detect/", $"file stages/{to}/chunk/", $"file stages/{to}/personal-data/" })
            {
                after.Count(l => l.StartsWith(stage, StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(documents, stage);
            }

            // At the new level the source goes on as before: the next sync finds it unchanged.
            if (type != SourceTypes.Upload)
            {
                (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, changed))).Unchanged.ShouldBe(documents);
                _conditional.Count.ShouldBe(documents, "at the new level a 304 says what it says");
            }
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>The site: a start page with links, each page with an <c>ETag</c> answered with a 304 when it is asked for.</summary>
    private Task<TestSite> SiteAsync() => TestSite.StartAsync(app =>
    {
        app.MapGet("/", (HttpContext context) => Page(context, "start", string.Concat(_links.Select(l => $"""<a href="{l}">{l}</a> """))));
        app.MapGet("/p/{name}", (string name, HttpContext context) => Page(context, name, ""));
    });

    private IResult Page(HttpContext context, string name, string extra)
    {
        if (_status.TryGetValue(name, out var status))
        {
            return Results.StatusCode(status);
        }

        var tag = $"\"{name}-{_text.Length}\""; // the two texts differ in length; a header takes no å, ä or ö
        if (context.Request.Headers.IfNoneMatch.ToString() is { Length: > 0 } sent)
        {
            _conditional.Enqueue(name);
            if (sent == tag)
            {
                return Results.StatusCode(StatusCodes.Status304NotModified);
            }
        }

        context.Response.Headers.ETag = tag;
        return EngineKit.Html(EngineKit.Page($"{_text}{_tag} {name}", extra));
    }

    private async Task<SourceSeed> SeedAsync(string type, TestSite site, string level)
    {
        var seed = type switch
        {
            SourceTypes.Crawl => await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri }, crawlWindow = "00:00-00:00", revalidateEvery = 100 }, level),
            SourceTypes.UrlList => await EngineKit.SeedUrlListAsync(database, new[] { "/", "/p/a", "/p/b", "/p/c" }.Select(site.Url), level),
            _ => await EngineKit.SeedUploadAsync(database, level),
        };
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        return await SetLevelAsync(database, seed, level);
    }

    private readonly Guid[] _slots = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

    /// <summary>A sync, or an upload of the four files, with the site's text now; returns how many documents there are.</summary>
    private async Task<int> FillAsync(string type, SourceSeed seed, string text)
    {
        var first = await EngineKit.DocumentsAsync(database, seed, live: false) == 0;
        var run = type == SourceTypes.Upload
            ? await UploadKit.CommitAsync(database, BlobRoot, seed, [.. _slots.Select((s, i) =>
                (first ? UploadOperation.Add : UploadOperation.Replace, s, (string?)$"fil{i}.md", (byte[]?)File($"{text}{_tag} fil{i}")))])
            : await EngineKit.SyncNowAsync(database, seed);
        (await EngineKit.WaitForRunAsync(database, run)).State.ShouldBe(RunStates.Succeeded);
        return 4;
    }

    private static byte[] File(string title) => Encoding.UTF8.GetBytes(
        $"# {title}\n\nUmeå kommun ansvarar för {title}. Här finns information om hur du ansöker, vad det kostar och vem du kontaktar.\n");

    private static void Parser(IServiceCollection services)
    {
        services.AddSingleton<IParserConverter>(new MailConverter());
        services.AddSingleton<IParserBuild>(new FixedBuild("sha256:level"));
        services.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
    }
}
