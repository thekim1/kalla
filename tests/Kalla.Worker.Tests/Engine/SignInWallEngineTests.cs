using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain.Entities;
using Kalla.Worker.Connectors.Egress;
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

    /// <summary>What a crawl's item says of a page behind each kind of wall.</summary>
    private static readonly Dictionary<WallKind, string> Crawled = new()
    {
        [WallKind.Form] = "failed " + SignIn,
        [WallKind.Inside] = "failed " + SignIn,
        [WallKind.OtherHost] = "skipped redirect.out_of_scope",
        [WallKind.MetaRefresh] = "skipped redirect.out_of_scope",
        [WallKind.Permanent] = "failed " + SignIn,
        [WallKind.PermanentExcluded] = "failed " + SignIn,
        [WallKind.SamlPost] = "failed " + SignIn,
        [WallKind.Forbidden] = "failed http.403",
        [WallKind.CookieLoop] = "failed redirect.cookie_required",
        [WallKind.Loop] = "failed redirect.limit",
    };

    /// <summary>A list has no scope, so it follows every redirect that robots.txt allows.</summary>
    private static readonly Dictionary<WallKind, string> Listed = new()
    {
        [WallKind.Form] = "failed " + SignIn,
        [WallKind.Inside] = "failed " + SignIn,
        [WallKind.OtherHost] = "failed " + SignIn,
        [WallKind.MetaRefresh] = "failed " + SignIn,
        [WallKind.Permanent] = "failed " + SignIn,
        [WallKind.RobotsForbidden] = "blocked robots.disallow",
        [WallKind.PrivateAddress] = "blocked egress.private_address",
        [WallKind.SamlPost] = "failed " + SignIn,
        [WallKind.Forbidden] = "failed http.403",
        [WallKind.CookieLoop] = "failed redirect.cookie_required",
        [WallKind.Loop] = "failed redirect.limit",
    };

    [Fact]
    public async Task Crawled_pages_that_turn_into_a_wall_of_any_kind_keep_their_documents_and_the_pages_below_them()
    {
        await using var site = await SignInSite.StartAsync();
        site.Sections = ["p", .. Crawled.Keys.Select(Section)];
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            var pages = 2 + (2 * site.Sections.Count);
            (await RunAsync(seed)).Counters.Added.ShouldBe(pages);
            var before = await DocumentsAsync(seed);

            // Each section's a is reached by a link and leads to its c: the traversal is complete, and neither may be not-seen.
            Wall(site, Crawled.Keys, "a");
            var (runId, run) = await RunAsync(seed);

            (await ItemsAsync(runId, "a")).ShouldBe(Expected(site, Crawled, "a", $"{site.Url("/p/a").AbsoluteUri} unchanged -"));
            (run.Deleted, run.ProposedDeletions, run.Added, run.Updated).ShouldBe((0, 0, 0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
            (await CompleteAsync(runId)).ShouldBeTrue("the run could have proposed not-seen deletions");
            foreach (var wall in Crawled.Keys)
            {
                (await FailuresAsync(seed, site.Url($"/{Section(wall)}/a"))).ShouldBe((short)1, wall.ToString());
                site.Hits.Count(h => h.StartsWith($"site.test /{Section(wall)}/c", StringComparison.Ordinal)).ShouldBe(2, $"{wall}: the page below is reached from the last good links");
            }

            // The walls are lifted: the kept validators still speak for the kept content.
            site.Walls.Clear();
            site.Hits.Clear();
            (await RunAsync(seed)).Counters.Unchanged.ShouldBe(pages);
            foreach (var wall in Crawled.Keys)
            {
                site.Hits.ShouldContain(h => h.StartsWith($"site.test /{Section(wall)}/a \"", StringComparison.Ordinal), $"{wall}: asked for with the stored ETag");
                (await FailuresAsync(seed, site.Url($"/{Section(wall)}/a"))).ShouldBe((short)0, wall.ToString());
            }
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData(WallKind.Form)]
    [InlineData(WallKind.OtherHost)]
    [InlineData(WallKind.Permanent)]
    [InlineData(WallKind.Forbidden)]
    public async Task A_small_source_whose_start_page_turns_into_a_wall_loses_nothing(WallKind wall)
    {
        // Four documents: the deletion guard stops nothing below five.
        await using var site = await SignInSite.StartAsync();
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(4);
            var before = await DocumentsAsync(seed);

            site.Walls["/"] = wall;
            var (runId, run) = await RunAsync(seed);

            (await ItemAsync(runId, site.Url("/"))).ShouldBe(Crawled[wall]);
            (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
            site.Hits.Count(h => h.StartsWith("site.test /p/c", StringComparison.Ordinal)).ShouldBe(2, "the pages below are reached from the start page's last good links");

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

    [Fact]
    public async Task Pages_that_leave_the_sitemap_as_they_turn_into_a_wall_keep_their_documents()
    {
        await using var site = await SignInSite.StartAsync();
        site.Sections = ["p", .. Crawled.Keys.Select(Section)];
        string[] closed = [.. Crawled.Keys.Select(w => $"/{Section(w)}/s")];
        site.Sitemap = ["/p/z", "/p/s", .. closed];
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/p/z").AbsoluteUri }, crawlWindow = "00:00-00:00" });
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(2 + closed.Length);
            var before = await DocumentsAsync(seed);

            // Nothing but the sitemap named them: the run checks their removal, and the next one again, as the first learnt nothing.
            site.Sitemap = ["/p/z", "/p/s"];
            Wall(site, Crawled.Keys, "s");
            for (var i = 0; i < 2; i++)
            {
                var (runId, run) = await RunAsync(seed);

                (await ItemsAsync(runId, "s")).ShouldBe(Expected(site, Crawled, "s", $"{site.Url("/p/s").AbsoluteUri} unchanged -"));
                (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
                (await DocumentsAsync(seed)).ShouldBe(before);
            }

            // A page that is gone goes, as before.
            site.Sitemap = ["/p/z"];
            site.Gone["/p/s"] = true;
            var (goneRun, gone) = await RunAsync(seed);
            gone.Deleted.ShouldBe(1);
            (await DeletionsAsync(goneRun)).ShouldBe($"{site.Url("/p/s").AbsoluteUri} http.404");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task Listed_pages_that_turn_into_a_wall_of_any_kind_keep_their_documents_and_no_sign_in_page_is_stored()
    {
        await using var site = await SignInSite.StartAsync();
        site.Sections = ["p", .. Listed.Keys.Select(Section)];
        var seed = await EngineKit.SeedUrlListAsync(database, [site.Url("/p/z"), .. Listed.Keys.Select(w => site.Url($"/{Section(w)}/a"))]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(1 + Listed.Count);
            var before = await DocumentsAsync(seed);

            Wall(site, Listed.Keys, "a");
            var (runId, run) = await RunAsync(seed);

            (await ItemsAsync(runId, "a")).ShouldBe(Expected(site, Listed, "a"));
            (run.Added, run.Updated, run.Deleted, run.ProposedDeletions).ShouldBe((0, 0, 0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
            (await EngineKit.DocumentsAsync(database, seed, live: false)).ShouldBe(1 + Listed.Count, "no sign-in page ever became a document");
            foreach (var wall in Listed.Keys)
            {
                (await FailuresAsync(seed, site.Url($"/{Section(wall)}/a"))).ShouldBe((short)1, wall.ToString());
            }

            site.Walls.Clear();
            (await RunAsync(seed)).Counters.Unchanged.ShouldBe(1 + Listed.Count);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("url-list")]
    [InlineData("crawl")]
    public async Task A_page_over_https_that_redirects_to_a_sign_in_over_http_keeps_its_document_and_the_pages_below_it(string type)
    {
        await using var site = await SignInSite.StartAsync();
        Uri Secure(string path) => site.Site.SecureUrl(path);
        var seed = type == "crawl"
            ? await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { Secure("/").AbsoluteUri, Secure("/p/z").AbsoluteUri }, crawlWindow = "00:00-00:00" })
            : await EngineKit.SeedUrlListAsync(database, [Secure("/p/a"), Secure("/p/z")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot,
            services: s => s.AddSingleton(sp => new CrawlHttpClient(sp.GetRequiredService<IEgressGuard>(), site.Site.TrustsOnlyThisSite)));
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(type == "crawl" ? 4 : 2);
            var before = await DocumentsAsync(seed);

            site.Walls["/p/a"] = WallKind.Downgrade;
            var (runId, run) = await RunAsync(seed);

            (await ItemAsync(runId, Secure("/p/a"))).ShouldBe("blocked redirect.downgrade");
            (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
            (await FailuresAsync(seed, Secure("/p/a"))).ShouldBe((short)1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("url-list")]
    [InlineData("crawl")]
    public async Task Rendered_pages_that_turn_into_a_sign_in_page_keep_their_documents(string type)
    {
        await using var site = await SignInSite.StartAsync();
        site.Sections = ["p", "q"];
        var walled = false;
        var renderer = new FakeRenderer();
        renderer.Render = async (request, _) => (walled, request.Url.AbsolutePath) switch
        {
            // /p/a renders the form in its place, /q/a's script goes to the sign-in page.
            (_, "/konto/in") or (true, "/p/a") => FakeRenderer.Page(SignInSite.SignInPage),
            (true, "/q/a") => FakeRenderer.Navigated(site.Url("/konto/in")),
            _ => FakeRenderer.Page(await new StreamReader(request.MainDocument.OpenRead()).ReadToEndAsync(Ct)),
        };
        var seed = type == "crawl"
            ? await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/").AbsoluteUri }, crawlWindow = "00:00-00:00", fetchMode = "browser" })
            : await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/q/a"), site.Url("/p/z")]);
        if (type != "crawl")
        {
            await Sql.ExecuteAsync(database.Connection(null), """UPDATE config."Sources" SET "Settings" = "Settings" || '{"fetchMode":"browser"}' WHERE "Id" = $1""", seed.SourceId);
        }

        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot, settings: Renderer,
            services: s => s.AddSingleton<IRenderer>(renderer));
        try
        {
            var pages = type == "crawl" ? 5 : 3;
            (await RunAsync(seed)).Counters.Added.ShouldBe(pages);
            var before = await DocumentsAsync(seed);

            walled = true;
            var (runId, run) = await RunAsync(seed);

            (await ItemsAsync(runId, "a")).ShouldBe($"{site.Url("/p/a").AbsoluteUri} failed {SignIn}\n{site.Url("/q/a").AbsoluteUri} failed {SignIn}");
            (run.Deleted, run.ProposedDeletions, run.Unchanged).ShouldBe((0, 0, pages - 2));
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

    [Fact]
    public async Task A_wall_counts_towards_persistent_failure_as_a_403_does()
    {
        await using var site = await SignInSite.StartAsync();
        WallKind[] kinds = [WallKind.Forbidden, WallKind.Form, WallKind.OtherHost];
        site.Sections = ["p", .. kinds.Select(Section)];
        var seed = await EngineKit.SeedCrawlAsync(database, Settings(site));
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(10);
            Wall(site, kinds, "a");

            // Two runs failed before, and the pages were last seen 15 days ago: the third failing run proposes nothing, the fourth does.
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "ConsecutiveFailures" = 2, "LastSeenAt" = "LastSeenAt" - interval '15 days'
                WHERE "SourceId" = $1 AND "CanonicalIdentity" = ANY($2)
                """, seed.SourceId, kinds.Select(k => site.Url($"/{Section(k)}/a").AbsoluteUri).ToArray());
            (await RunAsync(seed)).Counters.Deleted.ShouldBe(0);
            var (fourth, run) = await RunAsync(seed);

            run.Deleted.ShouldBe(3);
            (await DeletionsAsync(fourth)).ShouldBe(Expected(site, kinds.ToDictionary(k => k, _ => "persistent-failure"), "a"));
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
                """, site.Url("/").Authority)).ShouldBe("1.00 true");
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

            // The page behind the redirect answers 304: the start address still leads to it.
            (await RunAsync(seed)).Counters.Deleted.ShouldBe(0);
            site.Hits.ShouldContain(h => h.StartsWith("site.test /p/a \"", StringComparison.Ordinal));

            // The document's own address, /p/a, is not asked for in this run: only the start address that led to it.
            site.Walls["/start"] = WallKind.OtherHost;
            var (_, run) = await RunAsync(seed);

            (run.Deleted, run.ProposedDeletions).ShouldBe((0, 0));
            (await DocumentsAsync(seed)).ShouldBe(before);
            (await FailuresAsync(seed, site.Url("/p/a"))).ShouldBe((short)1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData(WallKind.OtherHost)]
    [InlineData(WallKind.ServerError)]
    public async Task A_page_that_only_failing_addresses_lead_to_counts_one_failure_a_run_and_goes_as_any_other(WallKind wall)
    {
        await using var site = await SignInSite.StartAsync();
        site.Alias = "/p/a";
        // Two addresses lead to /p/a: one failure a run, not two.
        var seed = await EngineKit.SeedCrawlAsync(database, new
        {
            startUrls = new[] { site.Url("/start").AbsoluteUri, site.Url("/start2").AbsoluteUri, site.Url("/p/z").AbsoluteUri },
            crawlWindow = "00:00-00:00",
        });
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Deleted.ShouldBe(0);
            (await EngineKit.DocumentsAsync(database, seed)).ShouldBe(3);
            site.Walls["/start"] = site.Walls["/start2"] = wall;
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "ConsecutiveFailures" = 2, "LastSeenAt" = "LastSeenAt" - interval '15 days' WHERE "SourceId" = $1 AND "CanonicalIdentity" = $2
                """, seed.SourceId, site.Url("/p/a").AbsoluteUri);

            (await RetriedRunAsync(seed)).Counters.Deleted.ShouldBe(0);
            (await FailuresAsync(seed, site.Url("/p/a"))).ShouldBe((short)3);
            var (fourth, run) = await RetriedRunAsync(seed);

            run.Deleted.ShouldBe(1);
            (await DeletionsAsync(fourth)).ShouldBe($"{site.Url("/p/a").AbsoluteUri} persistent-failure");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_page_that_fails_itself_and_by_the_address_that_led_to_it_counts_one_failure()
    {
        await using var site = await SignInSite.StartAsync();
        site.Alias = "/p/a";
        var seed = await EngineKit.SeedCrawlAsync(database, new
        {
            startUrls = new[] { site.Url("/start").AbsoluteUri, site.Url("/p/a").AbsoluteUri, site.Url("/p/z").AbsoluteUri },
            crawlWindow = "00:00-00:00",
        });
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            await RunAsync(seed);
            site.Walls["/start"] = site.Walls["/p/a"] = WallKind.Form;

            await RunAsync(seed);

            (await FailuresAsync(seed, site.Url("/p/a"))).ShouldBe((short)1);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_closed_page_that_left_the_sitemap_is_not_asked_for_once_its_document_is_gone()
    {
        await using var site = await SignInSite.StartAsync();
        site.Sitemap = ["/p/z", "/p/s"];
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url("/p/z").AbsoluteUri }, crawlWindow = "00:00-00:00" });
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            (await RunAsync(seed)).Counters.Added.ShouldBe(2);
            site.Sitemap = ["/p/z"];
            site.Walls["/p/s"] = WallKind.Form;
            await RunAsync(seed);
            await Sql.ExecuteAsync(database.Connection(null), """
                UPDATE content."Documents" SET "DeletedAt" = now(), "PurgeAfter" = now() + interval '14 days' WHERE "SourceId" = $1 AND "CanonicalIdentity" = $2
                """, seed.SourceId, site.Url("/p/s").AbsoluteUri);

            // The check the last run asked for, and none after it.
            await RunAsync(seed);
            site.Hits.Clear();
            await RunAsync(seed);

            site.Hits.ShouldNotContain(h => h.StartsWith("site.test /p/s", StringComparison.Ordinal));
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Theory]
    [InlineData("url-list")]
    [InlineData("crawl")]
    public async Task A_site_that_answers_every_address_with_one_page_robots_txt_too_is_fetched_as_before(string type)
    {
        await using var site = await SignInSite.StartAsync();
        site.RobotsHtml = "<!doctype html><html><head><title>Appen</title></head><body><div id=\"app\"></div><script src=\"/app.js\"></script></body></html>";
        var seed = type == "crawl" ? await EngineKit.SeedCrawlAsync(database, Settings(site)) : await EngineKit.SeedUrlListAsync(database, [site.Url("/p/a"), site.Url("/p/z")]);
        await using var worker = await EngineKit.StartWorkerAsync(database, site.Site, gateway, BlobRoot);
        try
        {
            var (_, run) = await RunAsync(seed);

            (run.State, run.Added).ShouldBe((RunStates.Succeeded, type == "crawl" ? 4 : 2));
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

    /// <summary>The section of <see cref="SignInSite"/> a kind of wall is put on.</summary>
    private static string Section(WallKind wall) => wall.ToString().ToLowerInvariant();

    private static void Wall(SignInSite site, IEnumerable<WallKind> walls, string page)
    {
        foreach (var wall in walls)
        {
            site.Walls[$"/{Section(wall)}/{page}"] = wall;
        }
    }

    /// <summary>The items the walls give, and <paramref name="others"/>, as <see cref="ItemsAsync"/> writes them.</summary>
    private static string Expected(SignInSite site, IReadOnlyDictionary<WallKind, string> items, string page, params string[] others) =>
        string.Join('\n', items.Select(i => $"{site.Url($"/{Section(i.Key)}/{page}").AbsoluteUri} {i.Value}").Concat(others).Order(StringComparer.Ordinal));

    private async Task<(Guid Id, RunCounters Counters)> RunAsync(SourceSeed seed)
    {
        var id = await EngineKit.SyncNowAsync(database, seed);
        return (id, await EngineKit.WaitForRunAsync(database, id));
    }

    /// <summary>A run whose fetch retries (a 5xx) are due at once.</summary>
    private async Task<(Guid Id, RunCounters Counters)> RetriedRunAsync(SourceSeed seed)
    {
        var id = await EngineKit.SyncNowAsync(database, seed);
        await Commands.WaitUntilAsync(async () =>
        {
            await Sql.ExecuteAsync(database.Connection(null), """
                WITH due AS (
                    UPDATE content."Jobs" SET "AvailableAt" = now()
                    WHERE "RunId" = $1 AND "Class" = 'fetch' AND "State" = 'queued' AND "LastError" = 'http.5xx' AND "AvailableAt" > now()
                    RETURNING 1)
                SELECT pg_notify('rag_jobs', 'fetch') FROM due LIMIT 1
                """, id);
            return await EngineKit.RunAsync(database, id) is not (null or { State: RunStates.Running });
        }, TimeSpan.FromSeconds(90));
        return (id, (await EngineKit.RunAsync(database, id))!);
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

    /// <summary>The run's items of the sections' pages named <paramref name="page"/>.</summary>
    private Task<string> ItemsAsync(Guid runId, string page) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg("Identity" || ' ' || "Outcome" || ' ' || coalesce("Reason", '-'), E'\n' ORDER BY "Identity" COLLATE "C") FROM content."RunItems"
        WHERE "RunId" = $1 AND "Identity" LIKE '%/' || $2
        """, runId, page);

    private Task<string> DeletionsAsync(Guid runId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg("Identity" || ' ' || "Reason", E'\n' ORDER BY "Identity" COLLATE "C") FROM content."RunItems"
        WHERE "RunId" = $1 AND "Outcome" = 'deleted'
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
