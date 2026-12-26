using System.Collections.Concurrent;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain;
using Kalla.Domain.Entities;
using Kalla.Pipelines.Jobs;
using Kalla.TestKit;
using Kalla.Worker.Engine;
using Kalla.Worker.Processing.Detect;
using Kalla.Worker.Processing.Parse;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;
using static Kalla.Worker.Tests.Engine.ClosedPartitionKit;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A closed source's own part of the crawl frontier and of the raw content (connectors design §6.2; Decisions "Sources that need a sign-in"):
/// what is fetched for it never serves another source, and nothing another one fetched serves it. An address in two sources is two requests and
/// two files; a source that is marked closed leaves the shared part when its pages have been fetched again; and a deletion, a change of the
/// level and the night's sweeps take from one part what is its own.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class ClosedPartitionEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string Host = ClosedKit.ClosedHost;
    private static readonly string[] Paths = ["/", "/a", "/b"];

    [Theory]
    [InlineData("open first", false)]
    [InlineData("open first", true)]
    [InlineData("closed first", false)]
    [InlineData("closed first", true)]
    [InlineData("same time", false)]
    [InlineData("same time", true)]
    public async Task An_address_of_an_open_and_a_closed_source_is_two_requests_and_two_files_and_no_shared_row(string order, bool restart)
    {
        await using var kit = await SiteAsync();
        var open = await CrawlAsync(kit);
        var closed = await CrawlAsync(kit);
        await ClosedKit.MarkAsync(database, closed);
        var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            if (order == "same time")
            {
                // The open source's request for a page is out when the host is approved for the closed one: neither waits for the other's.
                var (held, go) = (Signal(), Signal());
                kit.Before = async _ =>
                {
                    if (kit.Hits.Count == 1)
                    {
                        held.TrySetResult();
                        await go.Task.WaitAsync(Ct);
                    }
                };
                var first = await EngineKit.SyncNowAsync(database, open, trigger: RunTrigger.Schedule);
                await held.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);
                await ClosedKit.ApproveAsync(database, closed, [Host]);
                (await RunAsync(closed)).Added.ShouldBe(3, "its own requests, while another one for the start page is out");
                await FreeAsync(closed);
                await ClosedKit.HeardAsync(database, worker);
                if (restart)
                {
                    await worker.DisposeAsync();
                    go.SetResult();
                    worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
                }

                go.TrySetResult();
                (await EngineKit.WaitForRunAsync(database, first)).Added.ShouldBe(3);
            }
            else
            {
                foreach (var seed in order == "open first" ? [open, closed] : new[] { closed, open })
                {
                    if (seed == closed)
                    {
                        await ClosedKit.ApproveAsync(database, closed, [Host]);
                    }

                    // On its schedule, so that what another source fetched a moment ago would serve it.
                    (await RunAsync(seed)).Added.ShouldBe(3);
                    if (seed == closed)
                    {
                        await FreeAsync(closed);
                    }

                    if (restart)
                    {
                        await worker.DisposeAsync();
                        worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
                    }

                    await ClosedKit.HeardAsync(database, worker);
                }
            }

            // A request that was out when its worker was stopped is sent again by the next.
            foreach (var path in Paths)
            {
                kit.Hits.Count(h => h == Host + path).ShouldBe(order == "same time" && restart && path == "/" ? 3 : 2, path);
            }

            (await SharedItemsAsync(open, closed)).ShouldBe(0, "no page was answered by another source's request");
            (await StraysAsync(database, BlobRoot, open, closed)).ShouldBeEmpty();
            (await OfAsync(database, BlobRoot, open, own: true)).ShouldBeEmpty();
            (await OfAsync(database, BlobRoot, closed, own: false)).ShouldBeEmpty();
            foreach (var (seed, own) in new[] { (open, false), (closed, true) })
            {
                var its = await OfAsync(database, BlobRoot, seed, own);
                foreach (var kind in new[] { "document ", "claim ", "job " })
                {
                    its.Count(l => l.StartsWith(kind, StringComparison.Ordinal)).ShouldBe(3, kind + string.Join('\n', its));
                }

                its.Count(l => l.StartsWith("file ", StringComparison.Ordinal)).ShouldBe(6, "three pages and the links of each");
            }

            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."CrawlFrontier" WHERE "Url" LIKE $1""", kit.Closed("/") + "%")).ShouldBe(6);
        }
        finally
        {
            await worker.DisposeAsync();
            await PauseAsync(open, closed);
        }
    }

    [Fact]
    public async Task Two_closed_sources_share_nothing_and_each_goes_on_from_what_it_has_itself()
    {
        await using var kit = await SiteAsync();
        var (one, two) = (await CrawlAsync(kit), await CrawlAsync(kit));
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            foreach (var seed in new[] { one, two })
            {
                await ClosedKit.MarkAsync(database, seed);
                await ClosedKit.ApproveAsync(database, seed, [Host]);
            }

            await ClosedKit.HeardAsync(database, worker);
            var runs = new[] { await EngineKit.SyncNowAsync(database, one, trigger: RunTrigger.Schedule), await EngineKit.SyncNowAsync(database, two, trigger: RunTrigger.Schedule) };
            foreach (var run in runs)
            {
                (await EngineKit.WaitForRunAsync(database, run)).Added.ShouldBe(3);
            }

            kit.Hits.Count.ShouldBe(6);
            (await SharedItemsAsync(one, two)).ShouldBe(0);
            (await StraysAsync(database, BlobRoot, one, two)).ShouldBeEmpty();
            Files(BlobRoot).Count.ShouldBe(12);

            // Within one source: what it fetched itself a moment ago serves it (the freshness window), without a request.
            (await RunAsync(one)).Unchanged.ShouldBe(3);
            kit.Hits.Count.ShouldBe(6);
            kit.Conditional.ShouldBeEmpty();

            // And a 304 says what it says: the pages below are reached by the links stored in the source's own part.
            (await RunAsync(one, RunTrigger.Manual)).Unchanged.ShouldBe(3);
            kit.Conditional.Order(StringComparer.Ordinal).ShouldBe([Host + "/", Host + "/a", Host + "/b"]);

            // One of them changes: the other has its own file still, at the same address.
            var before = await OfAsync(database, BlobRoot, two, own: true);
            kit.Text = "changed" + kit.Text;
            (await RunAsync(one, RunTrigger.Manual)).Updated.ShouldBe(3);
            (await OfAsync(database, BlobRoot, two, own: true)).ShouldBe(before);
            (await RunAsync(two, RunTrigger.Manual)).Updated.ShouldBe(3);
            (await StraysAsync(database, BlobRoot, one, two)).Where(s => !s.EndsWith("of no document", StringComparison.Ordinal)).ShouldBeEmpty();

            // The earlier contents stay while a set made from them is kept for a rollback, and go with the listing of the store, each from its own part.
            await worker.Services.GetRequiredService<UnusedRaw>().OfLevelAsync(Classification.Internal, Ct);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."BlobTombstones" WHERE "Key" LIKE '%/' || $1 || '/%' OR "Key" LIKE '%/' || $2 || '/%'
                """, one.SourceId.ToString(), two.SourceId.ToString())).ShouldBe(0);
            await NightsAsync(worker);
            (await StraysAsync(database, BlobRoot, one, two)).ShouldBeEmpty();
            Files(BlobRoot).Count.ShouldBe(12);
        }
        finally
        {
            await PauseAsync(one, two);
        }
    }

    [Theory]
    [InlineData(SourceTypes.Crawl)]
    [InlineData(SourceTypes.UrlList)]
    public async Task A_source_that_is_marked_closed_keeps_what_it_has_and_moves_when_it_is_approved(string type)
    {
        await using var kit = await SiteAsync();
        kit.Pages[Host + "/a"] = ["/only"];
        kit.Pages[Host + "/only"] = [];
        // Another source has three of its four pages at the same level, and another content of none.
        var other = await CrawlAsync(kit, exclude: "**/only");
        var seed = type == SourceTypes.Crawl ? await CrawlAsync(kit) : await EngineKit.SeedUrlListAsync(database, new[] { "/", "/a", "/b", "/only" }.Select(p => new Uri(kit.Closed(p))));
        await EngineKit.PauseOtherSourcesAsync(database, seed, other);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot, settings: LevelChangeKit.QuietScheduler);
        try
        {
            (await RunAsync(seed)).Added.ShouldBe(4);
            (await RunAsync(other)).Added.ShouldBe(3);
            (await SharedItemsAsync(seed, other)).ShouldBe(type == SourceTypes.Crawl ? 3 : 0, "open crawls share a page's request, and an address list asks for itself");
            var had = await OfAsync(database, BlobRoot, seed, own: false);
            var shared = Files(BlobRoot);

            // Marked, not yet approved: nothing moves and nothing goes, however many nights pass; it answers, and is still kept in order.
            await ClosedKit.MarkAsync(database, seed);
            var answers = await ClosedKit.DocumentsAsync(database, seed);
            (await LevelChangeKit.Scheduler(database).TickAsync(Ct)).ShouldBe(0);
            await NightsAsync(worker);
            (await OfAsync(database, BlobRoot, seed, own: false)).ShouldBe(had.Where(l => !l.StartsWith("job ", StringComparison.Ordinal)));
            (await ClosedKit.DocumentsAsync(database, seed)).ShouldBe(answers);
            Files(BlobRoot).ShouldBe(shared);
            await EngineKit.PublishAsync(database, seed, type == SourceTypes.Crawl ? "website" : "url-list", """{"chunkTokens":200}""");
            (await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess))).State.ShouldBe(RunStates.Succeeded);
            (await OfAsync(database, BlobRoot, seed, own: true)).ShouldBeEmpty();

            // What it fetched serves no other source from here on: the other one asks for itself, though the last answer is a moment old.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."CrawlFrontier" SET "LastRunId" = (SELECT "Id" FROM content."Runs" WHERE "SourceId" = $1 AND "Kind" = 'sync' AND "State" = 'succeeded' LIMIT 1)
                """, seed.SourceId);
            kit.Hits.Clear();
            var again = await RunAsync(other);
            (again.State, again.Unchanged, again.Failed).ShouldBe((RunStates.Succeeded, 3, 0));
            kit.Hits.Count.ShouldBe(3);
            kit.Conditional.ShouldBeEmpty("another source's validators are not its");
            (await SharedItemsAsync(seed, other)).ShouldBe(0);

            // Approved: one sync, at the scheduler's next pass, fetches every page into its own part, and the old copy answers until then.
            await ClosedKit.ApproveAsync(database, seed, [Host]);
            kit.Hits.Clear();
            await using (var watch = LevelChangeKit.Watch(database, seed))
            {
                var run = await EngineKit.WaitForRunAsync(database, await LevelChangeKit.LevelRunAsync(database, seed));
                (run.State, run.Added, run.Unchanged, run.Failed, run.Deleted).ShouldBe((RunStates.Succeeded, 0, 4, 0, 0), "the same text: no copy of it is made again");
                watch.Fewest.ShouldBe(4);
            }

            kit.Hits.Count.ShouldBe(4);
            kit.Conditional.ShouldBeEmpty("a 304 would leave a page where it is");
            (await LevelChangeKit.Scheduler(database).TickAsync(Ct)).ShouldBe(0, "one sync for the mark");
            await SharedClaimsLeftAsync(seed);

            // What the shared part had for it goes, but for what the other source uses.
            await LevelChangeKit.SweepAsync(database, worker.Services);
            (await StraysAsync(database, BlobRoot, seed, other)).ShouldBeEmpty();
            (await OfAsync(database, BlobRoot, seed, own: false)).ShouldBeEmpty();
            var its = await OfAsync(database, BlobRoot, seed, own: true);
            its.Count(l => l.StartsWith("file ", StringComparison.Ordinal)).ShouldBe(type == SourceTypes.Crawl ? 8 : 4);
            Files(BlobRoot).Count(f => f.Split('/').Length == 3).ShouldBe(6, "the other source's three pages with their links");
            (await EngineKit.DocumentsAsync(database, other)).ShouldBe(3);

            // It goes on in its own part as any source.
            (await RunAsync(seed, RunTrigger.Manual)).Unchanged.ShouldBe(4);
            kit.Conditional.Count.ShouldBe(4);
            (await StraysAsync(database, BlobRoot, seed, other)).ShouldBeEmpty();
        }
        finally
        {
            await PauseAsync(seed, other);
        }
    }

    [Theory]
    [InlineData("there")]
    [InlineData("gone")]
    public async Task What_is_on_its_way_when_a_source_is_marked_is_stored_nowhere_and_the_run_ends(string page)
    {
        await using var kit = await SiteAsync();
        var seed = await CrawlAsync(kit);
        await EngineKit.PauseOtherSourcesAsync(database, seed);
        // One page at a time: the start page is stored as open, and the last page is asked for by a job that starts after the mark.
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot,
            settings: new Dictionary<string, string?>(LevelChangeKit.QuietScheduler) { ["Worker:Concurrency:fetch"] = "1" });
        try
        {
            var (held, go) = (Signal(), Signal());
            kit.Before = async key =>
            {
                if (key == Host + "/a" && !go.Task.IsCompleted)
                {
                    held.TrySetResult();
                    await go.Task.WaitAsync(Ct);
                }
            };
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await held.Task.WaitAsync(TimeSpan.FromSeconds(60), Ct);

            // Marked and approved within a minute, by one platform admin: the run could go on, but what it fetches was asked for as open.
            await ClosedKit.MarkAsync(database, seed);
            await ClosedKit.ApproveAsync(database, seed, [Host]);
            await ClosedKit.HeardAsync(database, worker);
            if (page == "gone")
            {
                kit.Statuses[Host + "/a"] = 404; // an answer that stores no document, so the run goes on to its next page
            }

            go.SetResult();
            (await EngineKit.WaitForRunAsync(database, runId)).State.ShouldBe(RunStates.Cancelled);
            await LevelChangeKit.IdleAsync(database, seed);
            kit.Hits.ShouldNotContain(Host + "/b", "a page that was claimed in the shared part is not asked for");
            kit.Statuses.Clear();

            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%/a'
                """, seed.SourceId)).ShouldBe(0, "the page on its way was not stored");
            (await OfAsync(database, BlobRoot, seed, own: true)).ShouldBeEmpty();

            // The scheduler starts over, in its own part, and the night takes the file that the refused fetch had written.
            var run = await EngineKit.WaitForRunAsync(database, await LevelChangeKit.LevelRunAsync(database, seed));
            (run.State, run.Failed).ShouldBe((RunStates.Succeeded, 0));
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(3);
            await SharedClaimsLeftAsync(seed);
            await LevelChangeKit.SweepAsync(database, worker.Services);
            (await StraysAsync(database, BlobRoot, seed)).ShouldBeEmpty();
            Files(BlobRoot).Count.ShouldBe(6, string.Join('\n', Files(BlobRoot)));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_deleted_closed_source_leaves_nothing_in_its_part_and_takes_nothing_from_the_others()
    {
        await using var kit = await SiteAsync();
        // An open source with the same content at its own address, and one with the same pages, from before they were closed.
        var open = await CrawlAsync(kit);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            (await RunAsync(open)).Added.ShouldBe(3);
            var before = await OfAsync(database, BlobRoot, open, own: false);
            var closed = await CrawlAsync(kit);
            await ClosedKit.MarkAsync(database, closed);
            await ClosedKit.ApproveAsync(database, closed, [Host]);
            (await RunAsync(closed)).Added.ShouldBe(3);
            (await OfAsync(database, BlobRoot, closed, own: true)).Count(l => l.StartsWith("file ", StringComparison.Ordinal)).ShouldBe(6);

            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = $1""", closed.SourceId);
            await worker.Services.GetRequiredService<DocumentPurge>().RunAsync(Ct); // queues the delete
            await Commands.WaitUntilAsync(async () => await EngineKit.DocumentsAsync(database, closed) == 0, TimeSpan.FromSeconds(30));

            // Its files stay as long as its documents can be read back from a backup, and its addresses go at once.
            await worker.Services.GetRequiredService<LeftLevelSweep>().RunAsync(Ct);
            (await OfAsync(database, BlobRoot, closed, own: true)).ShouldAllBe(l => l.StartsWith("document ", StringComparison.Ordinal) || l.StartsWith("file ", StringComparison.Ordinal));
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "PurgeAfter" = now() - interval '1 minute' WHERE "SourceId" = $1""", closed.SourceId);
            await LevelChangeKit.SweepAsync(database, worker.Services);

            (await OfAsync(database, BlobRoot, closed, own: true)).ShouldBeEmpty();
            (await OfAsync(database, BlobRoot, open, own: false)).ShouldBe(before);
            (await StraysAsync(database, BlobRoot, open, closed)).ShouldBeEmpty();
        }
        finally
        {
            await EngineKit.PauseAsync(database, open);
        }
    }

    [Fact]
    public async Task A_redirect_to_another_host_of_the_source_stays_in_its_part()
    {
        await using var kit = await SiteAsync();
        kit.Pages[Host + "/"] = ["/a", "/b", "/moved"];
        kit.Answers[Host + "/moved"] = _ => Results.Redirect(kit.Open("/there"));
        kit.Pages[TestSite.Host + "/there"] = ["/below"];
        kit.Pages[TestSite.Host + "/below"] = [];
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { kit.Closed("/") }, extraHosts = new[] { TestSite.Host }, crawlWindow = "00:00-00:00", revalidateEvery = 100 });
        await ClosedKit.MarkAsync(database, seed);
        await ClosedKit.ApproveAsync(database, seed, [Host, TestSite.Host]);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Added.ShouldBe(5);
            var its = await OfAsync(database, BlobRoot, seed, own: true);
            foreach (var page in new[] { "document " + kit.Open("/there"), "claim " + kit.Open("/there"), "claim " + kit.Closed("/moved"), "document " + kit.Open("/below") })
            {
                its.ShouldContain(page);
            }

            // The target has its answer in the same part, so a later run asks for it on condition and reads its links there.
            (await RunAsync(seed, RunTrigger.Manual)).ShouldSatisfyAllConditions(r => r.Failed.ShouldBe(0), r => r.Added.ShouldBe(0), r => r.Deleted.ShouldBe(0));
            kit.Conditional.ShouldContain(TestSite.Host + "/below");
            (await StraysAsync(database, BlobRoot, seed)).ShouldBeEmpty();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task An_email_and_its_attachments_are_in_one_part_before_and_after_the_mark()
    {
        var parser = new MailConverter();
        var pdf = Encoding.ASCII.GetBytes("%PDF-1.7\n% bilagan\n%%EOF\n");
        var inner = Encoding.ASCII.GetBytes("%PDF-1.7\n% inre\n%%EOF\n");
        var mail = parser.Mail("Kallelse", "Härmed kallas ledamöterna.",
            [("bilagan.pdf", "file", pdf), ("okänd.xyz", "file", [0, 1, 2, 3, 4, 5, 6, 7]), ("brev.eml", "message", parser.Mail("Vidare", "Ett brev i brevet.", [("inre.pdf", "file", inner)]))]);
        await using var kit = await StartAsync();
        kit.Answers[Host + "/brev.eml"] = _ => Results.Bytes(mail, "message/rfc822");
        var seed = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Closed("/brev.eml"))]);
        // The same e-mail at an address of an open source: the same files, in the shared part.
        kit.Answers[TestSite.Host + "/brev.eml"] = kit.Answers[Host + "/brev.eml"];
        var open = await EngineKit.SeedUrlListAsync(database, [new Uri(kit.Open("/brev.eml"))]);
        await EngineKit.PauseOtherSourcesAsync(database, seed, open);
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot, services =>
        {
            services.AddSingleton<IParserConverter>(parser);
            services.AddSingleton<IParserBuild>(new FixedBuild("sha256:mail"));
            services.AddSingleton<IDocumentInspector>(new FakeInspector(new InspectFacts("pdf", 1, true, [new InspectPageSignals(1) { TextChars = 1000, ImageCoverage = 0 }])));
        }, LevelChangeKit.QuietScheduler);
        try
        {
            await RunAsync(seed);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4);
            await RunAsync(open);
            var others = await OfAsync(database, BlobRoot, open, own: false);

            // Marked, and processed again before it is approved: the e-mail and its attachments stay where they are.
            await ClosedKit.MarkAsync(database, seed);
            await EngineKit.PublishAsync(database, seed, "url-list", """{"chunkTokens":200}""");
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, SyncKind.Reprocess));
            await LevelChangeKit.IdleAsync(database, seed);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4);
            (await OfAsync(database, BlobRoot, seed, own: true)).ShouldBeEmpty();

            await ClosedKit.ApproveAsync(database, seed, [Host]);
            await using (var watch = LevelChangeKit.Watch(database, seed))
            {
                await EngineKit.WaitForRunAsync(database, await LevelChangeKit.LevelRunAsync(database, seed));
                await LevelChangeKit.IdleAsync(database, seed);
                watch.Fewest.ShouldBe(4);
            }

            await SharedClaimsLeftAsync(seed);
            // One whose fetch failed as the e-mail moved is met by the next sync, though the e-mail itself answers 200 with the same bytes.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "Partitioned" = false WHERE "SourceId" = $1 AND "CanonicalIdentity" LIKE '%#att/3#att/1'
                """, seed.SourceId);
            await RunAsync(seed, RunTrigger.Manual);
            await LevelChangeKit.IdleAsync(database, seed);
            (await OfAsync(database, BlobRoot, seed, own: false)).ShouldBeEmpty();
            (await OfAsync(database, BlobRoot, seed, own: true)).Count(l => l.StartsWith("document ", StringComparison.Ordinal)).ShouldBe(4);

            // The part that no document could be made of goes too, from both, after its weeks; nothing else does.
            await LevelChangeKit.SweepAsync(database, worker.Services);
            await NightsAsync(worker);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(4);
            (await OfAsync(database, BlobRoot, open, own: false)).ShouldBe(others);
            (await StraysAsync(database, BlobRoot, seed, open)).ShouldBeEmpty();
        }
        finally
        {
            await PauseAsync(seed, open);
        }
    }

    [Fact]
    public async Task A_page_that_differs_from_another_sources_only_in_what_is_called_noise_keeps_its_own_text_and_takes_it_along_when_it_goes()
    {
        await using var kit = await StartAsync();
        IResult Page(string who) => EngineKit.Html(EngineKit.Page("Reseregler", $"</p><p class=\"who\">Inloggad som {who}.</p><p>"));
        kit.Answers[Host + "/a"] = _ => Page("Robot i förvaltningen");
        kit.Answers[TestSite.Host + "/a"] = _ => Page("Ingen alls");
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot);
        var seeds = new List<SourceSeed>();
        try
        {
            foreach (var closed in new[] { true, false })
            {
                var seed = await EngineKit.SeedUrlListAsync(database, [new Uri(closed ? kit.Closed("/a") : kit.Open("/a"))]);
                seeds.Add(seed);
                await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "Settings" = "Settings" || '{"noiseSelectors": [".who"]}' WHERE "Id" = $1""", seed.SourceId);
                if (closed)
                {
                    await ClosedKit.MarkAsync(database, seed);
                    await ClosedKit.ApproveAsync(database, seed, [Host]);
                }

                (await RunAsync(seed)).Added.ShouldBe(1);
            }

            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(DISTINCT "ContentHash") FROM content."Documents" WHERE "SourceId" = ANY($1)
                """, (object)seeds.Select(s => s.SourceId).ToArray())).ShouldBe(1, "one content by its hash");
            (await TextAsync(seeds[0], "Robot i förvaltningen")).ShouldBeGreaterThan(0);
            (await TextAsync(seeds[1], "Robot i förvaltningen")).ShouldBe(0, "the closed page's text answers for no other source");
            (await TextAsync(seeds[1], "Ingen alls")).ShouldBeGreaterThan(0);

            // The closed source is deleted, and the open one goes on with the same content hash: no stage's output of the closed page stays (#1724).
            (await StraysAsync(database, BlobRoot, [.. seeds])).ShouldBeEmpty();
            var (closedOutputs, openOutputs) = (await OutputsAsync(seeds[0]), await OutputsAsync(seeds[1]));
            closedOutputs.Except(openOutputs).Count().ShouldBe(4, "parse, clean, chunk and personal-data; detect is one for both");
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "DeletedAt" = now() WHERE "Id" = $1""", seeds[0].SourceId);
            await worker.Services.GetRequiredService<DocumentPurge>().RunAsync(Ct); // queues the delete
            await Commands.WaitUntilAsync(async () => await EngineKit.DocumentsAsync(database, seeds[0]) == 0, TimeSpan.FromSeconds(30));
            await worker.Services.GetRequiredService<LeftLevelSweep>().RunAsync(Ct);
            (await StoredAsync(closedOutputs)).ShouldBe(closedOutputs, ignoreOrder: true, "as long as the document can be brought back");

            await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."Documents" SET "PurgeAfter" = now() - interval '1 minute' WHERE "SourceId" = $1""", seeds[0].SourceId);
            await LevelChangeKit.SweepAsync(database, worker.Services);
            (await StoredAsync(closedOutputs)).ShouldBe(closedOutputs.Intersect(openOutputs), ignoreOrder: true);
            (await StoredAsync(openOutputs)).ShouldBe(openOutputs, ignoreOrder: true);
            (await StraysAsync(database, BlobRoot, [.. seeds])).ShouldBeEmpty();
        }
        finally
        {
            await PauseAsync([.. seeds]);
        }
    }

    [Fact]
    public async Task Pages_of_both_parts_wait_for_one_hosts_pace()
    {
        await using var kit = await SiteAsync();
        var times = new ConcurrentQueue<DateTimeOffset>();
        kit.Before = _ =>
        {
            times.Enqueue(DateTimeOffset.UtcNow);
            return Task.CompletedTask;
        };
        var (one, two) = (await CrawlAsync(kit), await CrawlAsync(kit));
        await using var worker = await kit.StartWorkerAsync(database, gateway, BlobRoot, services =>
        {
            var policy = new FixedCrawlPolicy(TestSite.Host);
            policy.Overrides[Host] = FixedCrawlPolicy.Budget(5);
            services.AddSingleton<Kalla.Worker.Connectors.Hosts.ICrawlPolicySource>(policy);
        });
        try
        {
            foreach (var seed in new[] { one, two })
            {
                await ClosedKit.MarkAsync(database, seed);
                await ClosedKit.ApproveAsync(database, seed, [Host]);
            }

            var runs = new[] { await EngineKit.SyncNowAsync(database, one), await EngineKit.SyncNowAsync(database, two) };
            foreach (var run in runs)
            {
                (await EngineKit.WaitForRunAsync(database, run)).Added.ShouldBe(3);
            }

            times.Count.ShouldBe(6);
            (times.Last() - times.First()).ShouldBeGreaterThan(TimeSpan.FromSeconds(0.9), "six pages at five a second, whoever asks");
        }
        finally
        {
            await PauseAsync(one, two);
        }
    }

    private static TaskCompletionSource Signal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>A site at a port that no earlier test's rows of the frontier have: they would answer for this one's addresses.</summary>
    private async Task<ClosedKit> StartAsync()
    {
        var kit = await ClosedKit.StartAsync();
        await Sql.ExecuteAsync(database.Connection(null), """
            WITH rows AS (DELETE FROM content."CrawlFrontier" WHERE "Host" LIKE '%:' || $1::text RETURNING "Classification", "UrlHash")
            DELETE FROM content."CrawlClaims" c USING rows WHERE c."Classification" = rows."Classification" AND c."UrlHash" = rows."UrlHash"
            """, kit.Site.Port);
        return kit;
    }

    private async Task<ClosedKit> SiteAsync()
    {
        var kit = await StartAsync();
        kit.Text = Guid.NewGuid().ToString("N"); // no other test's documents have these contents
        kit.Pages[Host + "/"] = ["/a", "/b"];
        kit.Pages[Host + "/a"] = [];
        kit.Pages[Host + "/b"] = [];
        return kit;
    }

    private Task<SourceSeed> CrawlAsync(ClosedKit kit, string? exclude = null) => EngineKit.SeedCrawlAsync(database, exclude is null
        ? new { startUrls = new[] { kit.Closed("/") }, crawlWindow = "00:00-00:00", revalidateEvery = 100 }
        : new { startUrls = new[] { kit.Closed("/") }, crawlWindow = "00:00-00:00", revalidateEvery = 100, exclude = new[] { exclude } });

    /// <summary>A sync, on the source's schedule unless said otherwise: what was fetched a moment ago then serves it.</summary>
    private async Task<RunCounters> RunAsync(SourceSeed seed, RunTrigger trigger = RunTrigger.Schedule) =>
        await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed, trigger: trigger));

    /// <summary>The closed source is done with the host, which is free again: another source may ask it, as before the approval.</summary>
    private Task FreeAsync(SourceSeed seed) => Sql.ExecuteAsync(database.Connection(RagDatabase.Admin), """
        UPDATE config."Sources" SET "ApprovedUntil" = now(), "ApprovalEndedAt" = now(), "ApprovalEndedBy" = 'platform', "ReservedHosts" = '{}', "ApprovedHosts" = '{}' WHERE "Id" = $1
        """, seed.SourceId);

    private async Task PauseAsync(params SourceSeed[] seeds)
    {
        foreach (var seed in seeds)
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    /// <summary>Items that another source's request answered.</summary>
    private Task<long> SharedItemsAsync(params SourceSeed[] seeds) => Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(*) FROM content."CrawlClaims" c JOIN content."Runs" r ON r."Id" = c."SharedRunId" WHERE r."SourceId" <> c."SourceId" AND c."SourceId" = ANY($1)
        """, (object)seeds.Select(s => s.SourceId).ToArray());

    private Task<long> TextAsync(SourceSeed seed, string text) => Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(*) FROM content."Chunks" c JOIN content."Documents" d ON d."LiveChunkSetId" = c."ChunkSetId" WHERE d."SourceId" = $1 AND strpos(c."Text", $2) > 0
        """, seed.SourceId, text);

    /// <summary>The blobs of every stage's output that the source's documents were made from, from each document's content and its own parse on.</summary>
    private Task<string[]> OutputsAsync(SourceSeed seed) => Sql.ScalarAsync<string[]>(database.Connection(null), """
        WITH RECURSIVE o AS (
            SELECT n."NodeType", n."OutputHash", n."BlobPath", n."Classification" FROM content."Documents" d
              JOIN content."NodeOutputs" n ON n."Classification" = d."Classification" AND (n."CacheKey" = d."ParseCacheKey" OR (n."NodeType" = 'detect' AND n."InputHash" = d."ContentHash"))
             WHERE d."SourceId" = $1
            UNION
            SELECT n."NodeType", n."OutputHash", n."BlobPath", n."Classification" FROM o
              JOIN content."NodeOutputs" n ON n."Classification" = o."Classification" AND n."InputHash" = o."OutputHash"
               AND (o."NodeType", n."NodeType") IN (('parse', 'clean'), ('clean', 'chunk'), ('chunk', 'personal-data')))
        SELECT array_agg(DISTINCT "BlobPath") FROM o
        """, seed.SourceId);

    /// <summary>Which of the outputs are there still, as a row or as a file (a parse output's path is a directory).</summary>
    private async Task<IReadOnlyList<string>> StoredAsync(string[] outputs)
    {
        var rows = await Sql.ScalarAsync<string[]>(database.Connection(null), """SELECT coalesce(array_agg("BlobPath"), '{}') FROM content."NodeOutputs" WHERE "BlobPath" = ANY($1)""", (object)outputs);
        return [.. outputs.Where(o => rows.Contains(o) || Path.Combine(BlobRoot.FullName, o) is var path && (File.Exists(path) || (Directory.Exists(path) && Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories).Any())))];
    }

    /// <summary>Waits until the source has no claim in the shared part: its sync has just ended, and removes them last.</summary>
    private Task SharedClaimsLeftAsync(SourceSeed seed) => Commands.WaitUntilAsync(async () =>
        !(await OfAsync(database, BlobRoot, seed, own: false)).Any(l => l.StartsWith("claim ", StringComparison.Ordinal)), TimeSpan.FromSeconds(10));

    /// <summary>
    /// Weeks of nights: the sets kept for a rollback are past their days, the store is listed, and what waited for the purge is past its delay;
    /// then once more for what the listing found.
    /// </summary>
    private async Task NightsAsync(WorkerHost worker)
    {
        await worker.Services.GetRequiredService<IndexWriter>().SweepOrphansAsync(DateTimeOffset.UtcNow.AddDays(15), Ct);
        for (var i = 0; i < 2; i++)
        {
            await LevelChangeKit.SweepAsync(database, worker.Services);
            foreach (var level in Classification.All)
            {
                await worker.Services.GetRequiredService<UnusedRaw>().OfLevelAsync(level, Ct);
            }
        }

        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."BlobTombstones" SET "DeletedAt" = "DeletedAt" - interval '40 days'""");
        await worker.Services.GetRequiredService<BlobPurgeSweep>().RunAsync(Ct);
    }
}
