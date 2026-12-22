using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Schemas;
using Kalla.Pipelines.SiteProfiles;
using Kalla.Worker.Processing;
using Kalla.Worker.Processing.Html;

namespace Kalla.Worker.Tests.Processing;

/// <summary>
/// Site-profile learning's derivation (A-45; connectors design §5.6 <i>Learning</i>; to-verify #137's fixture part): the
/// umea.se corpus pages learn the Sitevision preset's values and extract to their goldens; a fixture site without a CMS
/// fingerprint learns its profile from the landmarks, its breadcrumb, date label, repeated share block and link list; a site
/// without landmarks learns its densest container, and a page with none falls through to <c>body</c>.
/// </summary>
public sealed class SiteProfileLearnerTests
{
    public static readonly string SiteProfiles = Path.Combine(Fixtures.Root, "tests", "fixtures", "site-profiles");

    private static readonly SiteProfileLearner Learner = new(new HtmlExtractor(new HtmlPresets()));

    /// <summary>The corpus pages a sitemap lists (the node-id URLs are not in it): HTML with their sitemap lastmod.</summary>
    public static IReadOnlyList<SiteProfileSampleInput> UmeaSample() =>
    [
        .. UmeaCorpusTests.Manifest.Where(p => p.MediaType == "text/html" && p.SitemapLastmod is not null)
            .Select(p => new SiteProfileSampleInput(new Uri(p.Url), SiteProfileLearner.Section(new Uri(p.Url)),
                File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, p.File)), p.SitemapLastmod)),
    ];

    [Fact]
    public void The_umea_corpus_learns_the_sitevision_values_of_to_verify_137()
    {
        var learned = Learner.Learn(UmeaCorpusTests.Host, UmeaSample(), 17);

        learned.PresetId.ShouldBe(SitevisionPreset.Name);
        var profile = learned.Profile;
        profile.Cms.ShouldBe("sitevision");
        profile.MainRoot.ShouldBe("main, .pagecontent", "landing pages have no main; the preset's .pagecontent is confirmed by the sample");
        profile.Boilerplate.Selectors.ShouldBe([".sol-toolbar", "form"], "the toolbar holds the share widget and the short-URL line");
        profile.Boilerplate.Phrases.ShouldBeEmpty();
        profile.LinkBlocks.ShouldContain(".sv-jcrmenu-portlet", "the Undersidor list is kept for links only");
        profile.Breadcrumb.ShouldBe("nav[aria-label=\"Brödsmulor\"] li:not(:first-child)");
        profile.DatePattern.ShouldBe(@"Sidan uppdaterades (?<d>\d{4}-\d{2}-\d{2})");
        profile.LastmodReliable.ShouldBeFalse();
        profile.ExcludedTypes.ShouldBe(["image/*", "video/*"]);
        profile.IdentityRule.ShouldBeNull("only a verified rule is kept; the job verifies the candidate");
        learned.IdentityCandidate.ShouldBe(SitevisionPreset.Profile.IdentityRule);
        learned.Sample.Count.ShouldBe(17);
        learned.Sample.FellToBody.ShouldBe(0);
        learned.Sample.Sections.ShouldBe(["byggaboochmiljo", "kommunochpolitik", "omsorgochstod", "sida", "upplevaochgora"]);
        ContractSchemas.Validator(typeof(SiteProfile)).Validate(ContractJson.ToElement(profile)).ShouldBeEmpty();
        ContractSchemas.Validator(typeof(SiteProfileSample)).Validate(ContractJson.ToElement(learned.Sample)).ShouldBeEmpty();
    }

    [Theory]
    [MemberData(nameof(UmeaCorpusTests.HtmlPages), MemberType = typeof(UmeaCorpusTests))]
    public void Every_corpus_page_extracts_to_its_golden_under_the_learned_profile(string file)
    {
        var learned = Learner.Learn(UmeaCorpusTests.Host, UmeaSample(), 17).Profile;
        var extractor = new HtmlExtractor(new HtmlPresets());
        var html = File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, file));

        var byLearned = extractor.Extract(html, new HtmlProfileVersion(UmeaCorpusTests.Host, 1, learned));
        var byProfile = extractor.Extract(html, new HtmlProfileVersion(UmeaCorpusTests.Host, 1, UmeaCorpusTests.UmeaProfile));

        byLearned.Outcome.ShouldBe(HtmlExtraction.ByProfile);
        // The golden is the umea.se profile's extraction (UmeaCorpusTests checks it against the file).
        Content(byLearned.Document).ShouldBe(Content(byProfile.Document));
    }

    [Fact]
    public void A_site_without_a_cms_fingerprint_learns_its_profile_from_the_landmarks()
    {
        var learned = Learner.Learn("plain.test", PlainSample(), 5);

        learned.PresetId.ShouldBeNull();
        learned.IdentityCandidate.ShouldBeNull();
        var profile = learned.Profile;
        profile.Cms.ShouldBeNull();
        profile.MainRoot.ShouldBe("main");
        profile.Breadcrumb.ShouldBe("nav[aria-label=\"breadcrumb\"]");
        profile.DatePattern.ShouldBe(@"Senast uppdaterad (?<d>\d{4}-\d{2}-\d{2})");
        profile.LinkBlocks.ShouldBe(["ul.related-links"]);
        profile.Boilerplate.Selectors.ShouldBe([".share"], "the share block repeats on every page and its class marks nothing else");
        learned.Sample.FellToBody.ShouldBe(0);

        var page = new HtmlExtractor(new HtmlPresets()).Extract(File.ReadAllBytes(Path.Combine(SiteProfiles, "plain", "skola", "grundskola.html")),
            new HtmlProfileVersion("plain.test", 1, profile)).Document;
        page.Blocks.Select(b => b.Text).ShouldBe([
            "Grundskola",
            "Alla barn i kommunen har rätt till en plats i grundskolan. Du väljer skola i e-tjänsten under våren innan barnet börjar förskoleklass.",
            "Kontakt",
            "Ring kontaktcenter om du har frågor om grundskola.",
            "Senast uppdaterad 2026-03-02",
        ]);
        page.Breadcrumb.ShouldBe(["Start", "Skola"]);
        page.VisibleDate.ShouldBe(new DateOnly(2026, 3, 2));
    }

    [Fact]
    public void Negative_proof_without_the_repetition_a_block_is_content_and_without_dates_there_is_no_pattern()
    {
        // Only two of five pages keep the share block: under 60 % it is content, not boilerplate.
        var sample = PlainSample().Select((p, i) => i < 3 ? p with { Html = Encoding.UTF8.GetBytes(ShareBlock().Replace(Encoding.UTF8.GetString(p.Html.Span), "")) } : p).ToList();
        Learner.Learn("plain.test", sample, 5).Profile.Boilerplate.Selectors.ShouldBeEmpty();

        // Without sitemap lastmod no date is matched, so no pattern is learned.
        Learner.Learn("plain.test", [.. PlainSample().Select(p => p with { SitemapLastMod = null })], 5).Profile.DatePattern.ShouldBeNull();
    }

    [Fact]
    public void A_site_without_landmarks_learns_its_densest_container_and_a_page_without_one_falls_through_to_body()
    {
        var learned = Learner.Learn("divs.test", DivsSample(), 4);

        learned.Profile.MainRoot.ShouldBe("#content");
        learned.Sample.FellToBody.ShouldBe(1);
        learned.Sample.Pages.Single(p => p.Url.EndsWith("/bare.html", StringComparison.Ordinal)).Root.ShouldBe(SampleRoots.Body);
        learned.Sample.Pages.Where(p => !p.Url.EndsWith("/bare.html", StringComparison.Ordinal)).ShouldAllBe(p => p.Root == SampleRoots.Profile);
    }

    [Fact]
    public void The_sample_is_spread_over_the_path_sections_round_robin()
    {
        Uri[] listed =
        [
            new("https://h.test/"), new("https://h.test/a/1"), new("https://h.test/a/2"), new("https://h.test/a/3"),
            new("https://h.test/b/1"), new("https://h.test/c.4.abc.html"), new("https://h.test/c/2"),
        ];

        SiteProfileLearner.Spread(listed, u => u, 5).Select(u => u.AbsolutePath)
            .ShouldBe(["/", "/a/1", "/b/1", "/c.4.abc.html", "/a/2"]);
        SiteProfileLearner.Section(new Uri("https://www.umea.se/byggaboochmiljo.4.1c16b00a1742340e02ea2a.html")).ShouldBe("byggaboochmiljo");
    }

    [Fact]
    public void A_parameter_whose_value_changes_between_two_fetches_is_noise()
    {
        var page = new Uri("https://h.test/p");
        var first = Encoding.UTF8.GetBytes("""<a href="/x?sid=1&amp;lang=sv">x</a><a href="https://other.test/y?t=1">y</a>""");
        var second = Encoding.UTF8.GetBytes("""<a href="/x?sid=2&amp;lang=sv">x</a><a href="https://other.test/y?t=2">y</a>""");

        SiteProfileLearner.NoisyParameters(page, first, second).ShouldBe(["sid"]);
        SiteProfileLearner.NoisyParameters(page, first, first).ShouldBeEmpty();
    }

    [Fact]
    public void A_re_learned_profile_keeps_from_the_applied_one_what_the_sample_cannot_tell()
    {
        var ownRule = new SiteProfileIdentityRule { Pattern = "^/a/(?<id>[0-9]+)$", Replacement = "/${id}", Verified = true };
        var applied = SitevisionPreset.Profile with
        {
            IgnoreQueryParams = ["sv.*", "State"], ExcludedTypes = ["image/*", "application/zip"], LastmodReliable = true, IdentityRule = ownRule,
        };
        var fresh = Learner.Learn(UmeaCorpusTests.Host, UmeaSample(), 17);
        var verified = fresh.Profile.IdentityRule ?? fresh.IdentityCandidate! with { Verified = true };
        LearnedSiteProfile Learned(int? answered, SiteProfileIdentityRule? rule) => fresh with
        {
            Profile = fresh.Profile with { IdentityRule = rule, IgnoreQueryParams = ["besok", "state", "sv.target"] },
            Sample = fresh.Sample with { Identity = answered is { } n ? new SiteProfileIdentityCheck { Answered = n, Matched = n } : null },
        };

        var kept = SiteProfileLearner.KeepFrom(applied, Learned(1, null)).Profile;
        kept.ExcludedTypes.ShouldBe(applied.ExcludedTypes);
        kept.LastmodReliable.ShouldBeTrue();
        kept.IgnoreQueryParams.ShouldBe(["sv.*", "State", "besok"], "only a parameter no applied entry covers is new");
        kept.IdentityRule.ShouldBe(ownRule);
        kept.MainRoot.ShouldBe(fresh.Profile.MainRoot, "the rest is the learned profile's");

        SiteProfileLearner.KeepFrom(applied, Learned(null, null)).Profile.IdentityRule.ShouldBe(ownRule, "no preset rule to check");
        SiteProfileLearner.KeepFrom(applied, Learned(2, null)).Profile.IdentityRule.ShouldBeNull("two answers that did not match say the rule is wrong");
        SiteProfileLearner.KeepFrom(applied, Learned(2, verified)).Profile.IdentityRule.ShouldBe(verified);
    }

    [Fact]
    public void The_preset_identity_rule_maps_a_full_url_to_its_id_only_path()
    {
        var rule = SitevisionPreset.Profile.IdentityRule!;
        SiteProfileLearner.IdOnlyPath(rule, "/byggaboochmiljo/avfallochatervinning/hamtning.4.27a2de8b172da059ace15f4.html").ShouldBe("/4.27a2de8b172da059ace15f4.html");
        SiteProfileLearner.IdOnlyPath(rule, "/4.27a2de8b172da059ace15f4.html").ShouldBeNull("already id-only");
        SiteProfileLearner.IdOnlyPath(rule, "/kontakt").ShouldBeNull();
    }

    [Theory]
    [MemberData(nameof(UmeaCorpusTests.NodeIdPairs), MemberType = typeof(UmeaCorpusTests))]
    public void A_node_id_page_extracts_to_the_full_pages_output_under_the_learned_profile(string full, string nodeId)
    {
        var profile = Learner.Learn(UmeaCorpusTests.Host, UmeaSample(), 17).Profile;
        Learner.SameOutput(UmeaCorpusTests.Host, File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, full)),
            File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, nodeId)), profile).ShouldBeTrue();
        Learner.SameOutput(UmeaCorpusTests.Host, File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, full)),
            File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, "library.html")), profile).ShouldBeFalse();
    }

    public static IReadOnlyList<SiteProfileSampleInput> PlainSample()
    {
        var sitemap = File.ReadAllText(Path.Combine(SiteProfiles, "plain", "sitemap.xml"));
        return
        [
            .. LastmodEntry().Matches(sitemap).Select(m =>
            {
                var url = new Uri("https://plain.test/" + m.Groups["path"].Value);
                return new SiteProfileSampleInput(url, SiteProfileLearner.Section(url),
                    File.ReadAllBytes(Path.Combine(SiteProfiles, "plain", m.Groups["path"].Value)), DateTimeOffset.Parse(m.Groups["lastmod"].Value, System.Globalization.CultureInfo.InvariantCulture));
            }),
        ];
    }

    private static List<SiteProfileSampleInput> DivsSample() =>
    [
        .. new[] { "a.html", "b.html", "c.html", "bare.html" }.Select(f =>
        {
            var url = new Uri("https://divs.test/" + f);
            return new SiteProfileSampleInput(url, SiteProfileLearner.Section(url), File.ReadAllBytes(Path.Combine(SiteProfiles, "divs", f)), null);
        }),
    ];

    private static string Content(ParsedDocument document) => JsonSerializer.Serialize(document with { Strategy = null }, ProcessingJson.Options);

    private static Regex LastmodEntry() => new(@"<loc>\{origin\}/(?<path>[^<]+)</loc><lastmod>(?<lastmod>[^<]+)</lastmod>");

    private static Regex ShareBlock() => new(@"<div class=""share"">.*?</div>", RegexOptions.Singleline);
}
