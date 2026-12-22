using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain.Entities;
using Kalla.Worker.Connectors.Render;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Engine;

/// <summary>
/// A site that starts to need a sign-in loses no content (connectors design §3.2, §5.4, §13.1): in a crawl, a URL list and a
/// rendered source of fewer documents than the deletion guard's floor, a page that answers with a sign-in page, by 200 or by
/// a redirect, keeps its document, chunks and hash, and so do the pages below it; the failure counts towards
/// <c>persistent-failure</c> as a 403 does. A page that is gone or has moved is still removed.
/// </summary>
[Collection(RagDatabaseGroup4.Name)]
public sealed class SignInWallEngineTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string SignIn = "http.sign_in_page";

    private static readonly Dictionary<string, string?> Renderer = new()
    {
        ["Render:Endpoint"] = RenderTestKit.Options().Endpoint,
    };

    public static TheoryData<WallKind, string> Crawled => new()
    {
        { WallKind.Form, "failed " + SignIn },
        { WallKind.Inside, "failed " + SignIn },
        { WallKind.OtherHost, "skipped redirect.out_of_scope" },
        { WallKind.MetaRefresh, "skipped redirect.out_of_scope" },
        { WallKind.Permanent, "failed " + SignIn },
        { WallKind.PermanentExcluded, "failed " + SignIn },
        { WallKind.SamlPost, "failed " + SignIn },
        { WallKind.Forbidden, "failed http.403" },
    };

    public static TheoryData<WallKind, string> Listed => new()
    {
        { WallKind.Form, "failed " + SignIn },
        { WallKind.Inside, "failed " + SignIn },
        { WallKind.OtherHost, "failed " + SignIn },
        { WallKind.MetaRefresh, "failed " + SignIn },
        { WallKind.Permanent, "failed " + SignIn },
        { WallKind.RobotsForbidden, "blocked robots.disallow" },
        { WallKind.SamlPost, "failed " + SignIn },
        { WallKind.Forbidden, "failed http.403" },
    };

    [Theory]
    [MemberData(nameof(Crawled))]
    public async Task A_crawled_page_that_turns_into_a_wall_keeps_its_document_and_the_pages_below_it(WallKind wall, string item)
    {
        await using var site = await SignInSite.StartAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(4);
            var before = await DocumentsAsync(seed);

            // /p/a is reached by a link and leads to /p/c: the traversal is complete, and neither may be not-seen.
            site.Walls["/p/a"] = wall;
            var (runId, run) = await RunAsync(seed);

            (await ItemAsync(runId, site.Url("/p/a"))).ShouldBe(item);
            (run.Deleted, run.ProposedDeletions, run.Unchanged).ShouldBe((0, 0, Seen(item, 3)));
            (await DocumentsAsync(seed)).ShouldBe(before);
            (await CompleteAsync(runId)).ShouldBeTrue("the run could have proposed not-seen deletions");
            (await FailuresAsync(seed, site.Url("/p/a"))).ShouldBe((short)1);

            // The wall is lifted: the kept validators still speak for the kept content.
            site.Walls.Clear();
            site.Hits.Clear();
            (await RunAsync(seed)).Counters.Unchanged.ShouldBe(4);
            site.Hits.ShouldContain(h => h.StartsWith("site.test /p/a \"", StringComparison.Ordinal), "the page is asked for with the stored ETag");
            (await FailuresAsync(seed, site.Url("/p/a"))).ShouldBe((short)0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [MemberData(nameof(Crawled))]
    public async Task A_start_page_that_turns_into_a_wall_loses_nothing_below_it(WallKind wall, string item)
    {
        await using var site = await SignInSite.StartAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(4);
            var before = await DocumentsAsync(seed);

            site.Walls["/"] = wall;
            var (runId, run) = await RunAsync(seed);

            (await ItemAsync(runId, site.Url("/"))).ShouldBe(item);
            (run.Deleted, run.ProposedDeletions, run.Unchanged).ShouldBe((0, 0, Seen(item, 3)), "the pages below are reached from the start page's last good links");
            (await DocumentsAsync(seed)).ShouldBe(before);

            // The whole site: nothing is seen, nothing goes and nothing waits for a decision.
            foreach (var path in new[] { "/", "/p/a", "/p/c", "/p/z" })
            {
                site.Walls[path] = wall;
            }

            (_, run) = await RunAsync(seed);
            (run.State, run.Deleted, run.ProposedDeletions).ShouldBe((RunStates.Failed, 0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [MemberData(nameof(Crawled))]
    public async Task A_page_that_leaves_the_sitemap_as_it_turns_into_a_wall_keeps_its_document(WallKind wall, string item)
    {
        await using var site = await SignInSite.StartAsync();
        site.Sitemap = ["/p/s"];
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(5);
            var before = await DocumentsAsync(seed);

            // Only the sitemap named /p/s: the run checks its removal, and the next one again, as the first learnt nothing.
            site.Sitemap = ["/p/z"];
            site.Walls["/p/s"] = wall;
            Guid runId;
            RunCounters run;
            for (var i = 0; i < 2; i++)
            {
                (runId, run) = await RunAsync(seed);

                (await ItemAsync(runId, site.Url("/p/s"))).ShouldBe(item);
                (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
                (await DocumentsAsync(seed)).ShouldBe(before);
            }

            // A page that is gone goes, as before.
            site.Walls.Clear();
            site.Sitemap = ["/p/s", "/p/z"];
            await RunAsync(seed);
            site.Sitemap = ["/p/z"];
            site.Gone["/p/s"] = true;
            (runId, run) = await RunAsync(seed);
            run.Deleted.ShouldBe(1);
            (await DeletionsAsync(runId)).ShouldBe($"{site.Url("/p/s").AbsoluteUri} http.404");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [MemberData(nameof(Listed))]
    public async Task A_listed_page_that_turns_into_a_wall_keeps_its_document_and_no_sign_in_page_is_stored(WallKind wall, string item)
    {
        await using var site = await SignInSite.StartAsync();
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/z")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(2);
            var before = await DocumentsAsync(seed);

            site.Walls["/p/a"] = wall;
            var (runId, run) = await RunAsync(seed);

            (await ItemAsync(runId, site.Url("/p/a"))).ShouldBe(item);
            (run.Deleted, run.ProposedDeletions, run.Unchanged).ShouldBe((0, 0, 1));
            (await DocumentsAsync(seed)).ShouldBe(before);
            (await EngineKit.DocumentsAsync(database, seed, live: false)).ShouldBe(2, "the sign-in page never became a document");
            (await FailuresAsync(seed, site.Url("/p/a"))).ShouldBe((short)1);

            site.Walls.Clear();
            (await RunAsync(seed)).Counters.Unchanged.ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("url-list", "form")]
    [InlineData("url-list", "script")]
    [InlineData("crawl", "form")]
    [InlineData("crawl", "script")]
    public async Task A_rendered_page_that_turns_into_a_sign_in_page_keeps_its_document(string type, string wall)
    {
        await using var site = await SignInSite.StartAsync();
        var walled = false;
        var renderer = new FakeRenderer();
        renderer.Render = async (request, _) =>
        {
            var path = request.Url.AbsolutePath;
            return path == "/konto/in" || (walled && wall == "form" && path == "/p/a") ? FakeRenderer.Page(SignInSite.SignInPage)
                : walled && path == "/p/a" ? FakeRenderer.Navigated(site.Url("/konto/in"))
                : FakeRenderer.Page(await new StreamReader(request.MainDocument.OpenRead()).ReadToEndAsync(Ct));
        };
        var seed = type == "crawl"
            ? await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri, site.Url("/p/z").AbsoluteUri }, crawlWindow = "00:00-00:00", fetchMode = "browser" })
            : await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/z")]);
        if (type != "crawl")
        {
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "Settings" = "Settings" || '{"fetchMode":"browser"}' WHERE "Id" = $1""", seed.SourceId);
        }

        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot, settings: Renderer,
            services: s => s.AddSingleton<IRenderer>(renderer));
        try
        {
            var pages = type == "crawl" ? 4 : 2;
            (await RunAsync(seed)).Counters.Added.ShouldBe(pages);
            var before = await DocumentsAsync(seed);

            walled = true;
            var (runId, run) = await RunAsync(seed);

            (await ItemAsync(runId, site.Url("/p/a"))).ShouldBe("failed " + SignIn);
            (run.Deleted, run.ProposedDeletions, run.Unchanged).ShouldBe((0, 0, pages - 1));
            (await DocumentsAsync(seed)).ShouldBe(before);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("url-list")]
    [InlineData("crawl")]
    public async Task A_robots_txt_answered_with_a_sign_in_page_stops_the_fetching_and_removes_nothing(string type)
    {
        await using var site = await SignInSite.StartAsync();
        var seed = type == "crawl" ? await EngineKit.SeedCrawlAsync(database, Settings(site)) : await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/z")]);
        try
        {
            await using (var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot))
            {
                (await RunAsync(seed)).Counters.Added.ShouldBe(type == "crawl" ? 4 : 2);
            }

            var before = await DocumentsAsync(seed);
            site.RobotsHtml = SignInSite.SignInPage;
            site.Hits.Clear();

            // A new worker: robots.txt is kept for 24 hours in memory.
            await using var next = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
            var (_, run) = await RunAsync(seed);

            (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
            site.Hits.ShouldAllBe(h => h == "site.test /robots.txt");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_page_that_is_gone_or_has_moved_is_still_removed_and_so_is_what_only_it_led_to()
    {
        await using var site = await SignInSite.StartAsync();
        var gone = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(gone)).Counters.Added.ShouldBe(4);
            site.Moved["/p/c"] = true;
            var (movedRun, moved) = await RunAsync(gone);
            moved.Deleted.ShouldBe(1);
            (await DeletionsAsync(movedRun)).ShouldBe($"{site.Url("/p/c").AbsoluteUri} http.moved_out_of_scope");

            site.Moved.Clear();
            (await RunAsync(gone)).Counters.Deleted.ShouldBe(0);
            (await EngineKit.DocumentsAsync(database, gone)).ShouldBe(4);
            site.Gone["/p/a"] = true;
            var (goneRun, removed) = await RunAsync(gone);
            removed.Deleted.ShouldBe(2);
            (await DeletionsAsync(goneRun)).ShouldBe($"{site.Url("/p/a").AbsoluteUri} http.404\n{site.Url("/p/c").AbsoluteUri} not-seen");
        }
        finally
        {
            await EngineKit.PauseAsync(database, gone);
        }
    }

    [Theory]
    [InlineData(WallKind.Forbidden)]
    [InlineData(WallKind.Form)]
    [InlineData(WallKind.OtherHost)]
    public async Task A_wall_counts_towards_persistent_failure_as_a_403_does(WallKind wall)
    {
        await using var site = await SignInSite.StartAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(4);
            site.Walls["/p/a"] = wall;

            // Two runs failed before, and the page was last seen 15 days ago: the third failing run proposes nothing, the fourth does.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "ConsecutiveFailures" = 2, "LastSeenAt" = "LastSeenAt" - interval '15 days' WHERE "SourceId" = $1 AND "CanonicalIdentity" = $2
                """, seed.SourceId, site.Url("/p/a").AbsoluteUri);
            (await RunAsync(seed)).Counters.Deleted.ShouldBe(0);
            var (fourth, run) = await RunAsync(seed);

            run.Deleted.ShouldBe(1);
            (await DeletionsAsync(fourth)).ShouldBe($"{site.Url("/p/a").AbsoluteUri} persistent-failure");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Two_sources_that_share_a_url_both_keep_it_and_the_wall_neither_counts_as_a_parse_nor_slows_the_host()
    {
        await using var site = await SignInSite.StartAsync();
        var one = await EngineKit.SeedCrawlAsync(database, Settings(site));
        var two = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(one)).Counters.Added.ShouldBe(4);
            (await RunAsync(two)).Counters.Added.ShouldBe(4);
            var (before, observations) = (await DocumentsAsync(one) + await DocumentsAsync(two), await ObservationsAsync(one, two));
            var facts = await FrontierAsync(site.Url("/p/a"));

            site.Walls["/p/a"] = WallKind.Form;
            var first = await EngineKit.SyncNowAsync(database, one);
            var second = await EngineKit.SyncNowAsync(database, two);
            (await EngineKit.WaitForRunAsync(database, first)).Failed.ShouldBe(1);
            (await EngineKit.WaitForRunAsync(database, second)).Failed.ShouldBe(1);

            (await ItemAsync(first, site.Url("/p/a"))).ShouldBe("failed " + SignIn);
            (await ItemAsync(second, site.Url("/p/a"))).ShouldBe("failed " + SignIn);
            (await DocumentsAsync(one) + await DocumentsAsync(two)).ShouldBe(before);
            (await ObservationsAsync(one, two)).ShouldBe(observations, "a sign-in page is no parse of the site");
            (await FrontierAsync(site.Url("/p/a"))).ShouldBe(facts, "the last good answer still speaks for the page: status, fetch time, validators and hash");
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "BackoffFactor"::text || ' ' || ("PausedUntil" IS NULL)::text FROM content."CrawlHosts" WHERE "Host" = $1
                """, site.Url("/").Authority)).ShouldBe("1 true");
        }
        finally
        {
            await EngineKit.PauseAsync(database, one);
            await EngineKit.PauseAsync(database, two);
        }
    }

    [Fact]
    public async Task A_start_address_that_led_to_the_start_page_and_now_to_a_sign_in_keeps_the_start_page()
    {
        await using var site = await SignInSite.StartAsync();
        site.Alias = "/p/a";
        var seed = await EngineKit.SeedCrawlAsync(database, new
        {
            startUrls = new[] { site.Url("/start").AbsoluteUri, site.Url("/p/z").AbsoluteUri },
            crawlWindow = "00:00-00:00",
        });
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(3);
            var before = await DocumentsAsync(seed);

            // The document's own address, /p/a, is not asked for in this run: only the start address that led to it.
            site.Walls["/start"] = WallKind.OtherHost;
            var (_, run) = await RunAsync(seed);

            (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    private static object Settings(SignInSite site) => new
    {
        // Two start pages, so a wall on one of them leaves a run that reached something.
        startUrls = new[] { site.Url("/").AbsoluteUri, site.Url("/p/z").AbsoluteUri },
        crawlWindow = "00:00-00:00",
    };

    /// <summary>The run's <c>Unchanged</c>, which counts the skipped items too.</summary>
    private static int Seen(string item, int unchanged) => item.StartsWith("skipped", StringComparison.Ordinal) ? unchanged + 1 : unchanged;

    private async Task<(Guid Id, RunCounters Counters)> RunAsync(SourceSeed seed)
    {
        var id = await EngineKit.SyncNowAsync(database, seed);
        return (id, await EngineKit.WaitForRunAsync(database, id));
    }

    /// <summary>The source's live documents: address, content hash, live chunk set and its searchable chunks.</summary>
    private Task<string> DocumentsAsync(SourceSeed seed) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg(d."CanonicalIdentity" || ' ' || encode(d."ContentHash", 'hex') || ' ' || d."LiveChunkSetId" || ' ' ||
                          (SELECT count(*) FROM content."Chunks" c WHERE c."ChunkSetId" = d."LiveChunkSetId" AND c."DeletedAt" IS NULL), E'\n' ORDER BY d."CanonicalIdentity")
        FROM content."Documents" d WHERE d."SourceId" = $1 AND d."DeletedAt" IS NULL
        """, seed.SourceId);

    private Task<string> ItemAsync(Guid runId, Uri url) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT "Outcome" || ' ' || coalesce("Reason", '-') FROM content."RunItems" WHERE "RunId" = $1 AND "Identity" = $2 ORDER BY "CreatedAt" DESC LIMIT 1
        """, runId, url.AbsoluteUri);

    private Task<string> DeletionsAsync(Guid runId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg("Identity" || ' ' || "Reason", E'\n' ORDER BY "Identity") FROM content."RunItems" WHERE "RunId" = $1 AND "Outcome" = 'deleted'
        """, runId);

    private Task<short> FailuresAsync(SourceSeed seed, Uri url) => Sql.ScalarAsync<short>(database.Connection(null), """
        SELECT "ConsecutiveFailures" FROM content."Documents" WHERE "SourceId" = $1 AND "CanonicalIdentity" = $2
        """, seed.SourceId, url.AbsoluteUri);

    private Task<bool> CompleteAsync(Guid runId) =>
        Sql.ScalarAsync<bool>(database.Connection(null), """SELECT "Complete" FROM content."CrawlRuns" WHERE "RunId" = $1""", runId);

    private Task<long> ObservationsAsync(params SourceSeed[] seeds) => Sql.ScalarAsync<long>(database.Connection(null), """
        SELECT count(*) FROM content."ParseObservations" o JOIN content."Documents" d ON d."Id" = o."DocumentId" WHERE d."SourceId" = ANY($1)
        """, (object)seeds.Select(s => s.SourceId).ToArray());

    private Task<string> FrontierAsync(Uri url) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT concat_ws(' ', "State", "LastStatus", "LastFetchedAt", "ETag", encode("ContentHash", 'hex')) FROM content."CrawlFrontier" WHERE "Url" = $1
        """, url.AbsoluteUri);
}
