using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Kalla.Domain.Entities;
using SiteProfile = Kalla.Pipelines.SiteProfiles.SiteProfile;
using Kalla.Domain.Ports;
using Kalla.Pipelines.Jobs;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.SiteProfiles;
using Kalla.TestKit;
using Kalla.Worker.Commands;
using Kalla.Worker.Preview;
using Kalla.Worker.Processing.Html;
using Kalla.Worker.Tests.CommandJobs;
using Kalla.Worker.Tests.Connectors;
using Kalla.Worker.Tests.Engine;
using Kalla.Worker.Tests.Processing;

namespace Kalla.Worker.Tests.Preview;

/// <summary>
/// A-45's done-when (connectors design §5.6 <i>Learning</i>; to-verify #137, fixture part): a <c>preview</c> <c>site-profile</c>
/// over the saved umea.se pages, served by a local fixture host with a sitemap, learns and applies the Sitevision values
/// (identity rule verified on the node-id URLs) as a <c>learned</c> version with its sample, the learning dates and an audit
/// entry; its fetches are paced by the host budget (<c>CrawlHosts</c>); a host that has a profile is not learned again; the
/// stage preview's before/after names the learned version; and a crawl's first sync on a host without a profile sets the
/// learning off. A-46 (§5.6 <i>Re-learning</i>, <i>Applied automatically</i>): a re-learning of the host after a redesign
/// passes its check and applies itself, a second one inside the week does nothing, and one whose check fails is stored
/// <c>proposed</c> with the check while the applied version stays. So is one that would replace a version edited by hand or
/// change the documents' identity, each with its reason; what learning cannot tell is kept from the applied version; a host
/// with too few pages waits a week; and the run that set a re-learning off gets its outcome in its report.
/// </summary>
[Collection(RagDatabaseGroup2.Name)]
public sealed partial class SiteProfileLearningTests(RagDatabaseFixture database, FakeGatewayFactory gateway) : EngineTest(database.ResetAsync)
{
    private const string StartPath = "/byggaboochmiljo.4.1c16b00a1742340e02ea2a.html";

    [Fact]
    public async Task The_umea_fixture_host_learns_the_sitevision_profile_and_applies_it_once()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await UmeaSiteAsync(requests);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await LearnAsync(seed, site.Url(StartPath)));

            result.Outcome.ShouldBe(SiteProfileLearnOutcome.Applied);
            result.Host.ShouldBe("site.test");
            result.Version.ShouldBe(1);
            result.Sampled.ShouldBe(17, "the 17 HTML pages of the sitemap; the PDF is not HTML");
            result.FellToBody.ShouldBe(0);

            var row = await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT v."Origin" || '|' || v."State" || '|' || v."CreatedBy" || '|' || v."AppliedBy" || '|' || coalesce(p."PresetId", '-') || '|'
                       || (p."AppliedVersionId" = v."Id")::text || '|' || (p."NextLearnAfter" - p."LastLearnedAt")::text || '|' || (v."LearnedFromRunId" IS NULL)::text
                FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" WHERE p."Id" = $1
                """, result.SiteProfileId);
            row.ShouldBe("learned|applied|system:worker|system:worker|sitevision|true|7 days|true");

            var profile = ContractJson.Deserialize<SiteProfile>(JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
                """SELECT "Profile"::text FROM content."SiteProfileVersions" WHERE "Id" = $1""", result.VersionId!.Value)).RootElement);
            // to-verify #137: the hand-checked umea.se profile, but for the robots.txt parameters set by hand there.
            ContractJson.Serialize(profile).ShouldBe(ContractJson.Serialize(UmeaCorpusTests.UmeaProfile with { IgnoreQueryParams = [] }));
            profile.IdentityRule!.Verified.ShouldBeTrue("the node-id URLs extract to the full pages' output hash");

            var sample = ContractJson.Deserialize<SiteProfileSample>(JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
                """SELECT "Sample"::text FROM content."SiteProfileVersions" WHERE "Id" = $1""", result.VersionId!.Value)).RootElement);
            sample.Count.ShouldBe(17);
            sample.Listed.ShouldBe(18);
            sample.Cms.ShouldBe("sitevision");
            sample.Identity.ShouldNotBeNull();
            sample.Identity.Answered.ShouldBeGreaterThanOrEqualTo(2);
            sample.Identity.Matched.ShouldBe(sample.Identity.Answered);
            sample.Pages.ShouldAllBe(p => p.Root == SampleRoots.Profile);

            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT "Actor" || '|' || "Action" || '|' || "EntityType" || '|' || "Classification" || '|' || ("Details" -> 'after' ->> 'origin')
                FROM audit."AuditLog" WHERE "EntityId" = $1
                """, result.SiteProfileId.ToString("D"))).ShouldBe($"system:worker|{LearnedSiteProfiles.AuditAction}|siteprofile|{seed.Classification}|learned");

            // Each sampled fetch took its slot in the host's budget (CrawlHosts, a municipal host: 10 req/s).
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."CrawlHosts" WHERE "Host" = $1""", site.Url("/").Authority))
                .ShouldBe(1);
            var pages = requests.Where(r => r.Path.EndsWith(".html", StringComparison.Ordinal)).Select(r => r.At).Order().ToList();
            pages.Count.ShouldBeGreaterThanOrEqualTo(17);
            // The slot spaces sends 100 ms apart. Arrivals jitter on a loaded runner (one late arrival left a 23 ms gap to the
            // next), so the check is the whole span: paced, n pages take about (n - 1) x 100 ms; unpaced, a few ms in all.
            Stopwatch.GetElapsedTime(pages[0], pages[^1]).ShouldBeGreaterThan(TimeSpan.FromMilliseconds(80 * (pages.Count - 1)));

            // A host that has a profile is not learned again by this path. A sync of the source (its own, or the learning's
            // follow-up for pages it stored meanwhile) fetches too, so it ends before the count.
            await WaitForNoSyncAsync(seed);
            var fetched = (requests.Count, Stopwatch.GetTimestamp());
            var again = await ResultAsync<SiteProfileLearnResult>(await LearnAsync(seed, site.Url(StartPath)));
            again.Outcome.ShouldBe(SiteProfileLearnOutcome.Exists);
            again.VersionId.ShouldBe(result.VersionId);
            await NothingFetchedSinceAsync(worker, requests, fetched, "nothing is fetched for a host with a profile");
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1""",
                result.SiteProfileId)).ShouldBe(1);

            // The stage preview's before/after uses the learned version.
            var preview = await ResultAsync<StagePreviewResult>(await EnqueueAsync(seed, new StagePreviewPayload
            {
                PipelineVersionId = seed.VersionId,
                CollectionId = seed.CollectionId,
                SourceId = seed.SourceId,
                Urls = [site.Url("/byggaboochmiljo/avfallochatervinning/hamtning.4.27a2de8b172da059ace15f4.html").AbsoluteUri],
                UntilStage = "parse",
            }));
            var before = preview.Documents.ShouldHaveSingleItem().SiteProfile.ShouldNotBeNull();
            before.Origin.ShouldBe(SiteProfileOrigin.Learned);
            before.SiteProfileVersionId.ShouldBe(result.VersionId);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            // The collection's other tests expect site.test without a profile.
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_crawls_first_sync_on_a_host_without_a_profile_sets_learning_off()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>());
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri }, maxPages = 3, maxDepth = 0, crawlWindow = "00:00-00:00" });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot,
            settings: new Dictionary<string, string?> { ["Crawl:LearnSiteProfiles"] = "true" });
        try
        {
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await EngineKit.WaitForRunAsync(database, runId, TimeSpan.FromSeconds(120));

            var learning = await Sql.ScalarAsync<Guid>(database.Connection(null), """
                SELECT "Id" FROM content."Jobs" WHERE "Class" = 'preview' AND "DedupKey" = $1
                """, JobDedupKeys.SiteProfileLearn(seed.Classification, "site.test"));
            (await ResultAsync<SiteProfileLearnResult>(learning)).Outcome.ShouldBe(SiteProfileLearnOutcome.Applied);
            (await Sql.ScalarAsync<Guid>(database.Connection(null), """
                SELECT v."LearnedFromRunId" FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."Id" = p."AppliedVersionId"
                WHERE p."Host" = 'site.test' AND p."Classification" = $1
                """, seed.Classification)).ShouldBe(runId);

            // The learning's follow-up re-processes the pages the first run stored before the profile was applied.
            await WaitForNoSyncAsync(seed);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."Runs" WHERE "SourceId" = $1 AND "Trigger" = 'site-profile'
                """, seed.SourceId)).ShouldBe(1);

            // Every parse left an observation with the facts the run report's re-learning trigger reads (A-46).
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."ParseObservations" o JOIN content."Documents" d ON d."Id" = o."DocumentId"
                WHERE d."SourceId" = $1 AND o."Domain" = 'site.test' AND o."DocumentType" = 'text/html'
                  AND o."Metrics" ? 'emptyRoot' AND o."Metrics" ? 'boilerplateShare' AND o."Metrics" ? 'chars'
                """, seed.SourceId)).ShouldBeGreaterThan(0);

            // The next sync finds the profile and enqueues no learning.
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."Jobs" WHERE "Class" = 'preview'""");
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed), TimeSpan.FromSeconds(120));
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."Jobs" WHERE "Class" = 'preview'""")).ShouldBe(0);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            // The collection's other tests expect site.test without a profile.
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    /// <summary>
    /// The saved umea.se pages under their own paths, a sitemap with their <c>lastmod</c> (HTML and the PDF), and the node-id
    /// paths: the three saved node-id pages, every other page's id-only path serving the page itself. The sitemap lists
    /// <paramref name="htmlPages"/> HTML pages, the start page among them (null: all 17 and the PDF); a node-id path answers when
    /// <paramref name="servesIdOnly"/> says so (null: always); a path <paramref name="redirect"/> gives a URL for redirects there,
    /// and <c>/inloggning</c> is a page of its own.
    /// </summary>
    internal static async Task<TestSite> UmeaSiteAsync(ConcurrentQueue<SiteRequest> requests, Func<byte[], byte[]>? redesign = null, int? htmlPages = null,
        Func<string, bool>? servesIdOnly = null, Func<TestSite, HttpRequest, string?>? redirect = null, string listedQuery = "")
    {
        TestSite? self = null;
        var listed = UmeaCorpusTests.Manifest.Where(p => p.SitemapLastmod is not null);
        if (htmlPages is { } count)
        {
            listed = listed.Where(p => p.MediaType == "text/html").OrderByDescending(p => new Uri(p.Url).AbsolutePath == StartPath).Take(count);
        }

        var sitemap = listed.ToList();
        var byPath = UmeaCorpusTests.Manifest.ToDictionary(p => new Uri(p.Url).AbsolutePath, StringComparer.Ordinal);
        var site = await TestSite.StartAsync(app =>
        {
            app.Use(async (context, next) =>
            {
                requests.Enqueue(new SiteRequest(context.Request.Path.Value ?? "", Stopwatch.GetTimestamp(),
                    $"{context.Request.Method} on connection {context.Connection.Id} from port {context.Connection.RemotePort}, {context.Request.Headers.UserAgent}", context.Request.Host.Host));
                await next(context);
            });
            app.MapGet("/robots.txt", () => Results.Text($"User-agent: *\nAllow: /\nSitemap: {self!.Url("/sitemap.xml")}\n"));
            app.MapGet("/sitemap.xml", () => Results.Text(
                "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<urlset xmlns=\"http://www.sitemaps.org/schemas/sitemap/0.9\">\n"
                + string.Concat(sitemap
                    .Select(p => $"<url><loc>{self!.Url(new Uri(p.Url).PathAndQuery + listedQuery)}</loc><lastmod>{p.SitemapLastmod:yyyy-MM-ddTHH:mm:sszzz}</lastmod></url>\n"))
                + "</urlset>\n", "application/xml"));
            app.MapFallback("{**path}", (HttpContext context) =>
            {
                var path = context.Request.Path.Value ?? "/";
                if (redirect?.Invoke(self!, context.Request) is { } location)
                {
                    return Results.Redirect(location);
                }

                if (path == "/inloggning")
                {
                    return Results.Content("<html><body><main><h1>Logga in</h1><p>Ange ditt användarnamn och lösenord.</p></main></body></html>", "text/html; charset=utf-8");
                }

                if (servesIdOnly is not null && NodeIdPath().IsMatch(path) && !servesIdOnly(path))
                {
                    return Results.NotFound();
                }

                if (!byPath.TryGetValue(path, out var page))
                {
                    var full = UmeaCorpusTests.Manifest.FirstOrDefault(p => p.MediaType == "text/html"
                        && SiteProfileLearner.IdOnlyPath(SitevisionPreset.Profile.IdentityRule!, new Uri(p.Url).AbsolutePath) == path);
                    if (full is null)
                    {
                        return Results.NotFound();
                    }

                    page = full;
                }

                var bytes = File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, page.File));
                return page.MediaType == "text/html"
                    ? Results.File(redesign is null ? bytes : redesign(bytes), "text/html; charset=utf-8")
                    : Results.File(bytes, page.MediaType);
            });
        });
        self = site;
        return site;
    }

    [Fact]
    public async Task A_redesigned_host_with_a_learned_profile_re_learns_applies_itself_and_a_second_trigger_inside_the_week_does_nothing()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await UmeaSiteAsync(requests, SiteProfileRelearnCheckTests.Redesign);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        var profileId = await AppliedUmeaAsync(seed, origin: SiteProfileOrigins.Learned);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await RelearnAsync(seed, site.Url(StartPath)));

            result.Outcome.ShouldBe(SiteProfileLearnOutcome.Applied);
            result.SiteProfileId.ShouldBe(profileId);
            result.Version.ShouldBe(2);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(v."Number" || ':' || v."Origin" || ':' || v."State", ',' ORDER BY v."Number") || '|' || (p."AppliedVersionId" = $2)::text
                       || '|' || (p."NextLearnAfter" - p."LastLearnedAt")::text
                FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" WHERE p."Id" = $1
                GROUP BY p."AppliedVersionId", p."NextLearnAfter", p."LastLearnedAt"
                """, profileId, result.VersionId!.Value)).ShouldBe("1:learned:superseded,2:learned:applied|true|7 days");
            var sample = await SampleAsync(result.VersionId!.Value);
            sample.Reasons.ShouldBeNull("it applied itself");
            var check = sample.Check.ShouldNotBeNull();
            (check.Passed, check.AgainstVersion, check.EmptyPages).ShouldBe((true, 1, 0));
            check.Pages.Count.ShouldBe(17);
            (await AuditAsync(profileId)).ShouldBe($"system:worker|{LearnedSiteProfiles.RelearnAuditAction}|applied");

            // A second trigger inside the week: nothing fetched, nothing stored (after the source's syncs, which fetch too).
            await WaitForNoSyncAsync(seed);
            var fetched = (requests.Count, Stopwatch.GetTimestamp());
            var again = await ResultAsync<SiteProfileLearnResult>(await RelearnAsync(seed, site.Url(StartPath)));
            again.Outcome.ShouldBe(SiteProfileLearnOutcome.NotDue);
            again.Version.ShouldBe(2);
            await NothingFetchedSinceAsync(worker, requests, fetched, "a re-learning that is not due fetches nothing");
            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1""", profileId))
                .ShouldBe(2);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_re_learning_whose_check_fails_is_stored_proposed_with_its_check_and_the_applied_version_stays()
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await UmeaSiteAsync(requests, SiteProfileRelearnCheckTests.DivRedesign);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        var profileId = await AppliedUmeaAsync(seed, origin: SiteProfileOrigins.Learned);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await RelearnAsync(seed, site.Url(StartPath)));

            result.Outcome.ShouldBe(SiteProfileLearnOutcome.Proposed);
            (await SampleAsync(result.VersionId!.Value)).Reasons.ShouldBe([SiteProfileProposalReasons.Check]);
            result.Version.ShouldBe(2);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT string_agg(v."Number" || ':' || v."State" || ':' || coalesce(v."AppliedBy", '-'), ',' ORDER BY v."Number") || '|' || (p."AppliedVersionId" = $2)::text
                FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" WHERE p."Id" = $1
                GROUP BY p."AppliedVersionId"
                """, profileId, result.VersionId!.Value)).ShouldBe("1:applied:system:worker,2:proposed:-|false");
            var check = (await SampleAsync(result.VersionId!.Value)).Check.ShouldNotBeNull();
            check.Passed.ShouldBeFalse();
            check.BoilerplateAfter.ShouldBeGreaterThan(check.BoilerplateBefore, "the re-learned wider root keeps more of the page's chrome");
            check.Pages.ShouldAllBe(p => p.WordsBefore > 0 && p.WordsAfter > 0);
            (await AuditAsync(profileId)).ShouldBe($"system:worker|{LearnedSiteProfiles.RelearnAuditAction}|proposed");
            // A proposal changes nothing until a platform admin approves it.
            await FollowUpsShouldBeAsync(seed);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_re_learning_that_derives_the_applied_profile_again_stores_nothing_and_waits_a_week()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>());
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        // The hand-checked profile: what learning cannot see on the pages (its robots.txt parameters, and here a type and a lastmod
        // verdict set by hand) is kept, so nothing is left to propose.
        var profileId = await AppliedUmeaAsync(seed, UmeaCorpusTests.UmeaProfile with { ExcludedTypes = ["image/*", "video/*", "audio/*"], LastmodReliable = true });
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await RelearnAsync(seed, site.Url(StartPath)));

            result.Outcome.ShouldBe(SiteProfileLearnOutcome.Unchanged);
            result.Version.ShouldBe(1);
            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT (SELECT count(*) FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1)::text || '|' || ("NextLearnAfter" - "LastLearnedAt")::text
                FROM content."SiteProfiles" WHERE "Id" = $1
                """, profileId)).ShouldBe("1|7 days");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_run_on_a_redesigned_host_whose_profile_was_edited_by_hand_gets_a_proposal_with_the_reason_and_the_outcome_in_its_report()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>(), SiteProfileRelearnCheckTests.Redesign);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri }, maxPages = 20, maxDepth = 0, crawlWindow = "00:00-00:00" });
        var profileId = await AppliedUmeaAsync(seed);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfileVersions" SET "AppliedAt" = now() - interval '30 days' WHERE "SiteProfileId" = $1""", profileId);
        // The host's parses before the redesign (SiteProfileRelearnCheckTests' numbers of the corpus), and no others: the
        // collection's other tests crawl a small site.test at the same level, and their parses would be this run's baseline.
        await ForgetParsesAsync();
        for (var i = 0; i < 6; i++)
        {
            await Sql.ExecuteAsync(database.Connection(null), """
                INSERT INTO content."ParseObservations" ("Id", "Classification", "DocumentId", "Domain", "PathPattern", "DocumentType", "Strategy", "Score", "Metrics", "ObservedAt")
                VALUES ($1, $2, $3, 'site.test', '/*', 'text/html', 'html', 0.8, '{"emptyRoot":0,"boilerplateShare":0.4543,"chars":1634}'::jsonb, now() - interval '3 days')
                """, Guid.CreateVersion7(), seed.Classification, Guid.CreateVersion7());
        }

        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var runId = await EngineKit.SyncNowAsync(database, seed);
            await EngineKit.WaitForRunAsync(database, runId, TimeSpan.FromSeconds(120));
            var learning = await Sql.ScalarAsync<Guid>(database.Connection(null), """
                SELECT "Id" FROM content."Jobs" WHERE "Class" = 'preview' AND "DedupKey" = $1
                """, JobDedupKeys.SiteProfileLearn(seed.Classification, "site.test"));

            var result = await ResultAsync<SiteProfileLearnResult>(learning);

            (result.Outcome, result.Version).ShouldBe((SiteProfileLearnOutcome.Proposed, 2));
            (await VersionsAsync(profileId)).ShouldBe("1:manual:applied,2:learned:proposed|1");
            var sample = await SampleAsync(result.VersionId!.Value);
            sample.Check.ShouldNotBeNull().Passed.ShouldBeTrue("the check alone would have applied it");
            sample.Reasons.ShouldBe([SiteProfileProposalReasons.Manual]);
            (await ProfileAsync(profileId, 1)).IgnoreQueryParams.ShouldBe(UmeaCorpusTests.UmeaProfile.IgnoreQueryParams);
            var proposed = await ProfileAsync(profileId, 2);
            proposed.IgnoreQueryParams.ShouldBe(UmeaCorpusTests.UmeaProfile.IgnoreQueryParams, "learning cannot see them, so they are kept");
            proposed.MainRoot.ShouldBe("article");
            await FollowUpsShouldBeAsync(seed);

            var entry = await EntryAsync(runId, "site.test");
            (entry.GetProperty("relearn").GetString(), entry.GetProperty("outcome").GetString(), entry.GetProperty("version").GetInt32()).ShouldBe(("enqueued", "proposed", 2));
            entry.GetProperty("drop").EnumerateArray().Select(r => r.GetString()).ShouldBe(["emptyRoot"], "the comparison stays beside the outcome");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await ForgetParsesAsync();
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_re_learning_with_an_inconclusive_identity_check_keeps_the_applied_rule_and_applies_without_a_crawl()
    {
        // Only the first node-id URL asked for answers: the check needs two.
        string? only = null;
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>(), SiteProfileRelearnCheckTests.Redesign,
            servesIdOnly: path => (only ??= path) == path);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        var profileId = await AppliedUmeaAsync(seed, origin: SiteProfileOrigins.Learned);
        await CommandSeeds.DocumentAsync(database, seed, site.Url(StartPath).AbsoluteUri);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await RelearnAsync(seed, site.Url(StartPath)));

            result.Outcome.ShouldBe(SiteProfileLearnOutcome.Applied);
            (await SampleAsync(result.VersionId!.Value)).Identity.ShouldNotBeNull().Answered.ShouldBe(1);
            (await VersionsAsync(profileId)).ShouldBe("1:learned:superseded,2:learned:applied|2");
            var applied = await ProfileAsync(profileId, 2);
            applied.IdentityRule.ShouldBe(UmeaCorpusTests.UmeaProfile.IdentityRule);
            applied.MainRoot.ShouldBe("article");
            await FollowUpsShouldBeAsync(seed, "reprocess");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_re_learning_that_finds_a_new_noise_parameter_is_proposed_with_the_reason_identity()
    {
        var visits = 0;
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>(), html => System.Text.Encoding.UTF8.GetBytes(
            System.Text.Encoding.UTF8.GetString(html).Replace("</body>", $"<a href=\"/kontakt?besok={Interlocked.Increment(ref visits)}\">Kontakt</a></body>", StringComparison.Ordinal)));
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        var profileId = await AppliedUmeaAsync(seed, origin: SiteProfileOrigins.Learned);
        await CommandSeeds.DocumentAsync(database, seed, site.Url(StartPath).AbsoluteUri);
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await RelearnAsync(seed, site.Url(StartPath)));

            result.Outcome.ShouldBe(SiteProfileLearnOutcome.Proposed);
            var sample = await SampleAsync(result.VersionId!.Value);
            sample.Check.ShouldNotBeNull().Passed.ShouldBeTrue();
            sample.Reasons.ShouldBe([SiteProfileProposalReasons.Identity]);
            (await ProfileAsync(profileId, 2)).IgnoreQueryParams.ShouldBe([.. UmeaCorpusTests.UmeaProfile.IgnoreQueryParams, "besok"]);
            (await VersionsAsync(profileId)).ShouldBe("1:learned:applied,2:learned:proposed|1");
            await FollowUpsShouldBeAsync(seed);
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_first_sync_on_a_host_with_nine_pages_learns_nothing_and_the_next_try_waits_a_week()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>(), htmlPages: 9);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri }, maxPages = 2, maxDepth = 0, crawlWindow = "00:00-00:00" });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot,
            settings: new Dictionary<string, string?> { ["Crawl:LearnSiteProfiles"] = "true" });
        try
        {
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed), TimeSpan.FromSeconds(120));
            (await FailedAsync((await LearningsAsync(seed)).ShouldHaveSingleItem())).ShouldBe(SiteProfileLearning.SmallSample);

            (await Sql.ScalarAsync<string>(database.Connection(null), """
                SELECT (p."AppliedVersionId" IS NULL)::text || '|' || (p."LastLearnedAt" IS NULL)::text || '|'
                       || (p."NextLearnAfter" BETWEEN now() + interval '6 days 23 hours' AND now() + interval '7 days')::text
                       || '|' || (SELECT count(*) FROM content."SiteProfileVersions" WHERE "SiteProfileId" = p."Id")
                FROM content."SiteProfiles" p WHERE p."Host" = 'site.test' AND p."Classification" = $1
                """, seed.Classification)).ShouldBe("true|true|true|0");

            // A day later the host still waits; the sync itself runs on the preset.
            await LaterAsync(1);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed), TimeSpan.FromSeconds(120));
            (await LearningsAsync(seed)).Count.ShouldBe(1);

            // Eight days after the failure it is learned again.
            await LaterAsync(7);
            await EngineKit.WaitForRunAsync(database, await EngineKit.SyncNowAsync(database, seed), TimeSpan.FromSeconds(120));
            var again = await LearningsAsync(seed);
            again.Count.ShouldBe(2);
            (await FailedAsync(again[1])).ShouldBe(SiteProfileLearning.SmallSample);
            (await Sql.ScalarAsync<long>(database.Connection(null), """
                SELECT count(*) FROM content."SiteProfiles" WHERE "Host" = 'site.test' AND "NextLearnAfter" > now() + interval '6 days'
                """)).ShouldBe(1, "the second failure waits a week again");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_re_learning_whose_sample_is_too_small_keeps_the_applied_version_and_reports_failed()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>(), htmlPages: 9);
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        var profileId = await AppliedUmeaAsync(seed);
        var runId = await LearnedSiteProfilesTests.ReportedRunAsync(database, seed, "a.example.se", "site.test");
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await FailedAsync(await RelearnAsync(seed, site.Url(StartPath), runId))).ShouldBe(SiteProfileLearning.SmallSample);

            (await VersionsAsync(profileId)).ShouldBe("1:manual:applied|1");
            (await Sql.ScalarAsync<bool>(database.Connection(null), """SELECT "NextLearnAfter" > now() + interval '6 days' FROM content."SiteProfiles" WHERE "Id" = $1""", profileId))
                .ShouldBeTrue();
            var entry = await EntryAsync(runId, "site.test");
            (entry.GetProperty("outcome").GetString(), entry.GetProperty("version").GetInt32(), entry.GetProperty("relearn").GetString()).ShouldBe(("failed", 1, "enqueued"));
            (await EntryAsync(runId, "a.example.se")).TryGetProperty("outcome", out _).ShouldBeFalse("the run's other host is not touched");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Listed_pages_that_redirect_to_one_page_or_to_another_host_are_no_sample_of_the_host(bool otherHost)
    {
        var requests = new ConcurrentQueue<SiteRequest>();
        await using var site = await UmeaSiteAsync(requests, redirect: (self, request) => request.Host.Host != TestSite.Host || request.Path == StartPath || !request.Path.Value!.EndsWith(".html", StringComparison.Ordinal) ? null
            : otherHost ? $"http://{TestSite.SecureHost}:{self.Port}{request.Path}" : "/inloggning");
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            (await FailedAsync(await LearnAsync(seed, site.Url(StartPath)))).ShouldBe(SiteProfileLearning.SmallSample);

            (await Sql.ScalarAsync<long>(database.Connection(null), """SELECT count(*) FROM content."SiteProfiles" WHERE "Host" = 'site.test' AND "AppliedVersionId" IS NULL"""))
                .ShouldBe(1);
            requests.Count(r => r.Path.EndsWith(".html", StringComparison.Ordinal)).ShouldBeGreaterThanOrEqualTo(17, "every listed page was asked for");
            requests.Where(r => r.Host == TestSite.SecureHost).ShouldBeEmpty("another host is not requested");
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task Listed_pages_that_moved_on_the_host_itself_are_sampled_where_they_are()
    {
        // The sitemap lists each page with a parameter its site redirects away, as a move to https or to new paths does.
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>(), redirect: (_, request) => request.Query.ContainsKey("gammal") ? request.Path.Value : null,
            listedQuery: "?gammal=1");
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot);
        try
        {
            var result = await ResultAsync<SiteProfileLearnResult>(await LearnAsync(seed, site.Url(StartPath)));

            (result.Outcome, result.Sampled).ShouldBe((SiteProfileLearnOutcome.Applied, 17));
            var sample = await SampleAsync(result.VersionId!.Value);
            sample.Listed.ShouldBe(19, "the start page is listed with and without the parameter");
            sample.Pages.Select(p => p.Url).ShouldAllBe(url => !url.Contains("gammal", StringComparison.Ordinal));
            sample.Pages.Select(p => p.Url).ShouldBeUnique();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    [Fact]
    public async Task A_learning_that_dies_and_cannot_record_it_reports_its_own_exception()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>());
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        await Sql.ExecuteAsync(database.Connection(null), """
            CREATE FUNCTION content.refuse_site_profile() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RAISE EXCEPTION 'refused by the test'; END $$;
            CREATE TRIGGER refuse_site_profile BEFORE INSERT ON content."SiteProfiles" FOR EACH ROW EXECUTE FUNCTION content.refuse_site_profile();
            """);
        try
        {
            var logs = new Microsoft.Extensions.Logging.Testing.FakeLogCollector();
            await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot, logs: logs,
                services: services => services.AddSingleton(new SiteProfileLearner(null!)));
            await FailedAsync(await EnqueueAsync(seed, new SiteProfileLearnPayload { Url = site.Url(StartPath).AbsoluteUri, SourceId = seed.SourceId }, maxAttempts: 1),
                JobStates.Dead);

            var errors = logs.GetSnapshot().Where(e => e.Level == Microsoft.Extensions.Logging.LogLevel.Error).ToList();
            errors.Where(e => e.Exception is Npgsql.PostgresException).ShouldHaveSingleItem().Message.ShouldContain("could not be recorded");
            // The dispatcher names the type it caught: what the learning died of, not what its recording did.
            errors.Where(e => e.Message.Contains(" threw ", StringComparison.Ordinal)).ShouldHaveSingleItem().Message.ShouldContain(nameof(NullReferenceException));
        }
        finally
        {
            await Sql.ExecuteAsync(database.Connection(null), """DROP TRIGGER refuse_site_profile ON content."SiteProfiles"; DROP FUNCTION content.refuse_site_profile();""");
            await EngineKit.PauseAsync(database, seed);
        }
    }

    [Fact]
    public async Task A_learning_that_dies_waits_a_week_like_one_that_failed()
    {
        await using var site = await UmeaSiteAsync(new ConcurrentQueue<SiteRequest>());
        var seed = await EngineKit.SeedCrawlAsync(database, new { startUrls = new[] { site.Url(StartPath).AbsoluteUri } });
        var profileId = await AppliedUmeaAsync(seed);
        var runId = await LearnedSiteProfilesTests.ReportedRunAsync(database, seed, "site.test");
        // A learner without its extractor throws while it derives the profile.
        await using var worker = await EngineKit.StartWorkerAsync(database, site, gateway, BlobRoot,
            services: services => services.AddSingleton(new SiteProfileLearner(null!)));
        try
        {
            await FailedAsync(await RelearnAsync(seed, site.Url(StartPath), runId, maxAttempts: 1), JobStates.Dead);

            const string waits = """SELECT ("NextLearnAfter" > now() + interval '6 days') IS TRUE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""";
            (await Sql.ScalarAsync<bool>(database.Connection(null), waits)).ShouldBeTrue();
            (await VersionsAsync(profileId)).ShouldBe("1:manual:applied|1");
            (await EntryAsync(runId, "site.test")).GetProperty("outcome").GetString().ShouldBe("failed");

            // A host's first learning too: it leaves the row that holds the next one off. Its first attempt writes nothing yet.
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
            await FailedAsync(await EnqueueAsync(seed, new SiteProfileLearnPayload { Url = site.Url(StartPath).AbsoluteUri, SourceId = seed.SourceId }, maxAttempts: 1),
                JobStates.Dead);
            (await Sql.ScalarAsync<bool>(database.Connection(null), waits)).ShouldBeTrue();
        }
        finally
        {
            await EngineKit.PauseAsync(database, seed);
            await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        }
    }

    /// <summary>Removes every test's parses of site.test: the run report's baseline is the host's, whichever source parsed it.</summary>
    private Task ForgetParsesAsync() => Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."ParseObservations" WHERE "Domain" = 'site.test'""");

    /// <summary>The profile's versions as <c>number:origin:state</c>, then the applied one's number.</summary>
    private Task<string> VersionsAsync(Guid profileId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT string_agg(v."Number" || ':' || v."Origin" || ':' || v."State", ',' ORDER BY v."Number") || '|' || max(v."Number") FILTER (WHERE v."Id" = p."AppliedVersionId")
        FROM content."SiteProfiles" p JOIN content."SiteProfileVersions" v ON v."SiteProfileId" = p."Id" WHERE p."Id" = $1
        """, profileId);

    private async Task<SiteProfile> ProfileAsync(Guid profileId, int number) =>
        ContractJson.Deserialize<SiteProfile>(JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
            """SELECT "Profile"::text FROM content."SiteProfileVersions" WHERE "SiteProfileId" = $1 AND "Number" = $2""", profileId, number)).RootElement);

    /// <summary>The kinds of the syncs a new site-profile version enqueued for the source; none for a proposal.</summary>
    private async Task FollowUpsShouldBeAsync(SourceSeed seed, string kinds = "-") => (await Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT coalesce(string_agg(DISTINCT "Payload" ->> 'kind', ','), '-') FROM content."Jobs"
        WHERE "Class" = 'sync' AND "Payload" ->> 'trigger' = 'site-profile' AND "Payload" ->> 'sourceId' = $1
        """, seed.SourceId.ToString())).ShouldBe(kinds);

    private async Task<JsonElement> EntryAsync(Guid runId, string host)
    {
        using var section = JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
            """SELECT ("Report" -> 'siteProfiles')::text FROM content."Runs" WHERE "Id" = $1""", runId));
        return section.RootElement.EnumerateArray().Where(e => e.GetProperty("host").GetString() == host).ShouldHaveSingleItem().Clone();
    }

    /// <summary>The learning jobs of site.test at the source's level, in the order they were enqueued.</summary>
    private async Task<IReadOnlyList<Guid>> LearningsAsync(SourceSeed seed) =>
        [.. (await Sql.ScalarAsync<Guid[]>(database.Connection(null), """
            SELECT coalesce(array_agg("Id" ORDER BY "EnqueuedAt"), '{}'::uuid[]) FROM content."Jobs" WHERE "Class" = 'preview' AND "DedupKey" = $1
            """, JobDedupKeys.SiteProfileLearn(seed.Classification, "site.test")))];

    /// <summary><paramref name="days"/> pass: the host's next learning is that much closer.</summary>
    private Task LaterAsync(int days) => Sql.ExecuteAsync(database.Connection(null),
        """UPDATE content."SiteProfiles" SET "NextLearnAfter" = "NextLearnAfter" - make_interval(days => $1) WHERE "Host" = 'site.test'""", days);

    /// <summary>Waits for a job that fails; its error.</summary>
    private async Task<string?> FailedAsync(Guid jobId, string state = JobStates.Failed)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var row = await Sql.JobAsync(database.Connection(null), jobId);
            if (row.State is JobStates.Succeeded or JobStates.Failed or JobStates.Dead)
            {
                row.State.ShouldBe(state, row.LastError);
                return row.LastError;
            }

            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(150), $"preview job {jobId} is still {row.State}");
            await Task.Delay(100, Ct);
        }
    }

    [System.Text.RegularExpressions.GeneratedRegex(@"^/[0-9]+\.[0-9a-f]{10,}\.html$")]
    private static partial System.Text.RegularExpressions.Regex NodeIdPath();

    /// <summary>
    /// site.test with the umea.se profile applied as its version 1 (edited by hand, as the pilot set it up, unless
    /// <paramref name="origin"/> says learned), due for re-learning.
    /// </summary>
    private async Task<Guid> AppliedUmeaAsync(SourceSeed seed, SiteProfile? profile = null, string origin = SiteProfileOrigins.Manual)
    {
        await Sql.ExecuteAsync(database.Connection(null), """DELETE FROM content."SiteProfiles" WHERE "Host" = 'site.test'""");
        var (profileId, versionId) = (Guid.CreateVersion7(), Guid.CreateVersion7());
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfiles" ("Id", "Classification", "Host", "PresetId", "UpdatedAt") VALUES ($1, $2, 'site.test', 'sitevision', now())
            """, profileId, seed.Classification);
        await Sql.ExecuteAsync(database.Connection(null), """
            INSERT INTO content."SiteProfileVersions" ("Id", "SiteProfileId", "Number", "Profile", "Origin", "State", "CreatedBy", "CreatedAt", "AppliedAt", "AppliedBy")
            VALUES ($2, $1, 1, $3::jsonb, $4, 'applied', 'system:worker', now(), now(), 'system:worker')
            """, profileId, versionId, ContractJson.Serialize(profile ?? UmeaCorpusTests.UmeaProfile), origin);
        await Sql.ExecuteAsync(database.Connection(null), """UPDATE content."SiteProfiles" SET "AppliedVersionId" = $2 WHERE "Id" = $1""", profileId, versionId);
        return profileId;
    }

    private async Task<SiteProfileSample> SampleAsync(Guid versionId) =>
        ContractJson.Deserialize<SiteProfileSample>(JsonDocument.Parse(await Sql.ScalarAsync<string>(database.Connection(null),
            """SELECT "Sample"::text FROM content."SiteProfileVersions" WHERE "Id" = $1""", versionId)).RootElement);

    private Task<string> AuditAsync(Guid profileId) => Sql.ScalarAsync<string>(database.Connection(null), """
        SELECT "Actor" || '|' || "Action" || '|' || ("Details" -> 'after' ->> 'state') FROM audit."AuditLog" WHERE "EntityId" = $1 AND "Action" = $2
        """, profileId.ToString("D"), LearnedSiteProfiles.RelearnAuditAction);

    private Task<Guid> RelearnAsync(SourceSeed seed, Uri url, Guid? runId = null, short? maxAttempts = null) =>
        EnqueueAsync(seed, new SiteProfileLearnPayload { Url = url.AbsoluteUri, SourceId = seed.SourceId, RunId = runId, Relearn = true }, maxAttempts);

    private async Task WaitForNoSyncAsync(SourceSeed seed)
    {
        var waited = Stopwatch.StartNew();
        while (await Sql.ScalarAsync<long>(database.Connection(null), """
                   SELECT (SELECT count(*) FROM content."Jobs" WHERE "Class" = 'sync' AND "State" IN ('queued', 'running') AND "Payload" ->> 'sourceId' = $1)
                        + (SELECT count(*) FROM content."Runs" WHERE "SourceId" = $2 AND "State" = 'running')
                   """, seed.SourceId.ToString(), seed.SourceId) > 0)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(120))
            {
                var state = await Sql.ScalarAsync<string>(database.Connection(null), """
                    SELECT coalesce(string_agg("Kind" || ':' || "Trigger" || ':' || "State" || ':' || coalesce("Phase", '-'), ', '), '-')
                           || ' / ' || coalesce((SELECT string_agg(j."Class" || ':' || j."State" || ':' || coalesce(j."LastError", '-'), ', ') FROM content."Jobs" j
                                                 WHERE j."State" IN ('queued', 'running')), '-')
                    FROM content."Runs" WHERE "SourceId" = $1
                    """, seed.SourceId);
                throw new TimeoutException("the source's syncs are still running: " + state);
            }

            await Task.Delay(200, Ct);
        }
    }

    /// <summary>
    /// No request reached the site after the count taken at <paramref name="fetched"/>; else the failure names each extra
    /// request with the worker's age when it came, and the work the worker did since it started (#1417).
    /// </summary>
    private async Task NothingFetchedSinceAsync(WorkerHost worker, ConcurrentQueue<SiteRequest> requests, (int Count, long At) fetched, string because)
    {
        var extra = requests.Skip(fetched.Count).ToList();
        if (extra.Count > 0)
        {
            string Line(SiteRequest r) => $"+{worker.Age(r.At).TotalSeconds:F3} s {r.Path} ({r.Client})";
            because = $"{because}; counted at +{worker.Age(fetched.At).TotalSeconds:F3} s; the requests before:\n  "
                + string.Join("\n  ", requests.Take(fetched.Count).Select(Line)) + "\nafter:\n  " + string.Join("\n  ", extra.Select(Line))
                + "\nthe learning's log:\n  " + string.Join("\n  ", worker.Logs.GetSnapshot().Where(e => e.Timestamp >= worker.StartedAt
                    && e.Category?.EndsWith("SiteProfileLearning", StringComparison.Ordinal) == true).Select(e => $"+{(e.Timestamp - worker.StartedAt).TotalSeconds:F3} {e.Message}"))
                + "\n" + await worker.WorkSinceStartAsync(database);
        }

        extra.ShouldBeEmpty(because);
    }

    private Task<Guid> LearnAsync(SourceSeed seed, Uri url) => EnqueueAsync(seed, new SiteProfileLearnPayload { Url = url.AbsoluteUri, SourceId = seed.SourceId });

    private async Task<Guid> EnqueueAsync<T>(SourceSeed seed, T payload, short? maxAttempts = null)
    {
        var job = new JobRequest(JobClasses.Preview, seed.DepartmentId, seed.Classification, ContractJson.Serialize(payload)) { MaxAttempts = maxAttempts };
        (await database.Queue(RagDatabase.Admin).EnqueueAsync([job], null, Ct)).ShouldContain(job.Id);
        return job.Id;
    }

    private async Task<T> ResultAsync<T>(Guid jobId)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            var row = await Sql.JobAsync(database.Connection(null), jobId);
            if (row.State is JobStates.Succeeded or JobStates.Failed or JobStates.Dead)
            {
                (row.State, row.LastError).ShouldBe((JobStates.Succeeded, (string?)null),
                    string.Join("\n", EngineKit.Logs.GetSnapshot().Where(e => e.Message.Contains("Site-profile", StringComparison.Ordinal)).TakeLast(8).Select(e => e.Message)));
                using var json = JsonDocument.Parse(row.Result!);
                return ContractJson.Deserialize<T>(json.RootElement);
            }

            waited.Elapsed.ShouldBeLessThan(TimeSpan.FromSeconds(150), $"preview job {jobId} is still {row.State}");
            await Task.Delay(100, Ct);
        }
    }
}

/// <summary>A request the fixture site received: its path and host, when it came (<see cref="Stopwatch.GetTimestamp"/>) and who sent it.</summary>
internal sealed record SiteRequest(string Path, long At, string Client, string Host);
