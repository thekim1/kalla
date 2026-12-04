using System.Globalization;
using System.Text;
using Kalla.Pipelines.Json;
using Kalla.Pipelines.Schemas;
using Kalla.Pipelines.SiteProfiles;
using Kalla.Worker.Engine;
using Kalla.Worker.Processing.Clean;
using Kalla.Worker.Processing.Html;

namespace Kalla.Worker.Tests.Processing;

/// <summary>
/// A-46 (connectors design §5.6 <i>Applied automatically</i>, <i>Re-learning</i>; to-verify #159, fixture part): the
/// re-learning trigger's thresholds and the guardrail's check, on the umea.se corpus and on two redesigns of it: the same pages
/// with their root moved into an <c>article</c> (<see cref="Redesign"/>), or into a plain <c>div</c> (<see cref="DivRedesign"/>).
/// Parsing either under the applied umea.se profile shows a drop; the corpus parsed again does not. Re-learning the
/// <c>article</c> redesign passes the check (the applied version's text there was a fallback, not main text); re-learning the
/// <c>div</c> one picks a wider container whose boilerplate share rises, and a version that strips main text, or leaves pages
/// empty, fails.
/// </summary>
public sealed class SiteProfileRelearnCheckTests(ITestOutputHelper output)
{
    private static readonly HtmlExtractor Extractor = new(new HtmlPresets());
    private static readonly SiteProfileLearner Learner = new(Extractor);

    /// <summary>
    /// A corpus page after a redesign: its main text moved from <c>main</c> into an <c>article</c>, and <c>.pagecontent</c> renamed,
    /// so the umea.se profile's <c>main, .pagecontent</c> no longer matches.
    /// </summary>
    public static byte[] Redesign(byte[] html) => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(html)
        .Replace("<main", "<article", StringComparison.Ordinal)
        .Replace("</main>", "</article>", StringComparison.Ordinal)
        .Replace("pagecontent", "nyttinnehall", StringComparison.Ordinal));

    /// <summary>A redesign without a landmark: the root a plain <c>div</c>.</summary>
    public static byte[] DivRedesign(byte[] html) => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(html)
        .Replace("<main", "<div class=\"ny-huvudyta\"", StringComparison.Ordinal)
        .Replace("</main>", "</div>", StringComparison.Ordinal)
        .Replace("pagecontent", "nyttinnehall", StringComparison.Ordinal));

    /// <summary>The sitemap's HTML pages of the corpus, redesigned.</summary>
    public static IReadOnlyList<SiteProfileSampleInput> RedesignSample(Func<byte[], byte[]>? redesign = null) =>
        [.. SiteProfileLearnerTests.UmeaSample().Select(p => p with { Html = (redesign ?? Redesign)(p.Html.ToArray()) })];

    [Fact]
    public void A_redesign_parsed_under_the_applied_profile_is_a_drop_and_the_corpus_parsed_again_is_none()
    {
        var corpus = Side(SiteProfileLearnerTests.UmeaSample(), UmeaCorpusTests.UmeaProfile);
        var redesign = Side(RedesignSample(), UmeaCorpusTests.UmeaProfile);
        var divRedesign = Side(RedesignSample(DivRedesign), UmeaCorpusTests.UmeaProfile);
        output.WriteLine($"corpus:   pages {corpus.Pages}, empty-root rate {corpus.EmptyRoot}, boilerplate share {corpus.Boilerplate}, median chars {corpus.Chars}");
        output.WriteLine($"redesign: pages {redesign.Pages}, empty-root rate {redesign.EmptyRoot}, boilerplate share {redesign.Boilerplate}, median chars {redesign.Chars}");
        output.WriteLine($"div:      pages {divRedesign.Pages}, empty-root rate {divRedesign.EmptyRoot}, boilerplate share {divRedesign.Boilerplate}, median chars {divRedesign.Chars}");
        new SiteProfileRelearnTriggers.HostQuality("www.umea.se", true, divRedesign, corpus).Drop().ShouldContain("emptyRoot");

        new SiteProfileRelearnTriggers.HostQuality("www.umea.se", true, corpus, corpus).Drop().ShouldBeEmpty();
        var drop = new SiteProfileRelearnTriggers.HostQuality("www.umea.se", true, redesign, corpus).Drop();
        drop.ShouldContain("emptyRoot");
        output.WriteLine("drop: " + string.Join(", ", drop));

        // The margins the thresholds leave on this corpus.
        (redesign.EmptyRoot - corpus.EmptyRoot).ShouldBeGreaterThanOrEqualTo(SiteProfileRelearnTriggers.EmptyRootRise * 2);
        corpus.EmptyRoot.ShouldBe(0);
    }

    [Fact]
    public void Too_few_pages_on_either_side_is_no_drop()
    {
        var full = new SiteProfileRelearnTriggers.Side(SiteProfileRelearnTriggers.MinPages, 1, 0.9, 10);
        var baseline = new SiteProfileRelearnTriggers.Side(SiteProfileRelearnTriggers.MinPages, 0, 0, 5000);
        new SiteProfileRelearnTriggers.HostQuality("h", true, full, baseline).Drop().ShouldBe(["emptyRoot", "boilerplateShare", "textYield"]);
        new SiteProfileRelearnTriggers.HostQuality("h", true, full with { Pages = SiteProfileRelearnTriggers.MinPages - 1 }, baseline).Drop().ShouldBeEmpty();
        new SiteProfileRelearnTriggers.HostQuality("h", true, full, baseline with { Pages = SiteProfileRelearnTriggers.MinPages - 1 }).Drop().ShouldBeEmpty();
    }

    [Fact]
    public void Re_learning_the_redesign_passes_the_check_against_the_applied_profile()
    {
        var sample = RedesignSample();
        var learned = Learner.Learn(UmeaCorpusTests.Host, sample, sample.Count);
        output.WriteLine($"re-learned root: {learned.Profile.MainRoot}");
        learned.Profile.MainRoot.ShouldNotBe(UmeaCorpusTests.UmeaProfile.MainRoot);

        var check = Learner.Check(UmeaCorpusTests.Host, sample, UmeaCorpusTests.UmeaProfile, 1, learned.Profile);
        Write(check);

        check.Passed.ShouldBeTrue();
        check.AgainstVersion.ShouldBe(1);
        check.EmptyPages.ShouldBe(0);
        check.Pages.ShouldAllBe(p => p.RootBefore != SampleRoots.Profile, "the applied root matches no redesigned page");
        check.BoilerplateAfter.ShouldBeLessThanOrEqualTo(check.BoilerplateBefore);
        ContractSchemas.Validator(typeof(SiteProfileSample)).Validate(ContractJson.ToElement(learned.Sample with { Check = check })).ShouldBeEmpty();
    }

    [Fact]
    public void Re_learning_the_div_redesign_picks_a_wider_root_whose_boilerplate_share_rises_and_fails()
    {
        var sample = RedesignSample(DivRedesign);
        var learned = Learner.Learn(UmeaCorpusTests.Host, sample, sample.Count);
        output.WriteLine($"re-learned root: {learned.Profile.MainRoot}");

        var check = Learner.Check(UmeaCorpusTests.Host, sample, UmeaCorpusTests.UmeaProfile, 1, learned.Profile);
        Write(check);

        check.Passed.ShouldBeFalse();
        check.BoilerplateAfter.ShouldBeGreaterThan(check.BoilerplateBefore);
    }

    [Fact]
    public void A_version_that_strips_main_text_fails_with_the_words_lost_per_page()
    {
        var sample = SiteProfileLearnerTests.UmeaSample();
        // A learned boilerplate selector that takes the pages' paragraphs with it.
        var lossy = UmeaCorpusTests.UmeaProfile with
        {
            Boilerplate = UmeaCorpusTests.UmeaProfile.Boilerplate with { Selectors = [.. UmeaCorpusTests.UmeaProfile.Boilerplate.Selectors, "p"] },
        };

        var check = Learner.Check(UmeaCorpusTests.Host, sample, UmeaCorpusTests.UmeaProfile, 3, lossy);
        Write(check);

        check.Passed.ShouldBeFalse();
        check.LargestLoss.ShouldBeGreaterThan(SiteProfileCheck.MaxLoss);
        check.Pages.ShouldContain(p => p.Lost > SiteProfileCheck.MaxLoss && p.WordsAfter < p.WordsBefore);
        check.BoilerplateAfter.ShouldBeGreaterThan(check.BoilerplateBefore, "the stripped paragraphs count as boilerplate");

        // Negative proof: the applied version against itself loses nothing and passes.
        var same = Learner.Check(UmeaCorpusTests.Host, sample, UmeaCorpusTests.UmeaProfile, 3, UmeaCorpusTests.UmeaProfile);
        (same.Passed, same.LargestLoss, same.EmptyPages).ShouldBe((true, 0.0, 0));
    }

    [Fact]
    public void A_version_that_leaves_a_page_empty_fails()
    {
        var sample = SiteProfileLearnerTests.UmeaSample();
        // A boilerplate selector that matches everything inside the root.
        var emptying = UmeaCorpusTests.UmeaProfile with
        {
            Boilerplate = UmeaCorpusTests.UmeaProfile.Boilerplate with { Selectors = [.. UmeaCorpusTests.UmeaProfile.Boilerplate.Selectors, "main *", ".pagecontent *"] },
        };

        var check = Learner.Check(UmeaCorpusTests.Host, sample, UmeaCorpusTests.UmeaProfile, 1, emptying);
        Write(check);

        check.Passed.ShouldBeFalse();
        check.EmptyPages.ShouldBeGreaterThan(0);
        check.Pages.ShouldContain(p => p.WordsBefore > 0 && p.WordsAfter == 0);
    }

    /// <summary>One side of the trigger's comparison, as the run report computes it from <c>ParseObservations</c>.</summary>
    private static SiteProfileRelearnTriggers.Side Side(IReadOnlyList<SiteProfileSampleInput> pages, SiteProfile profile)
    {
        var version = new HtmlProfileVersion(UmeaCorpusTests.Host, 1, profile);
        var facts = pages.Select(p =>
        {
            var parsed = Extractor.Extract(p.Html.ToArray(), version).Document;
            return Cleaner.Clean(parsed).Facts;
        }).ToList();
        var chars = facts.Select(f => f.GetValueOrDefault("quality.chars")).Order().ToList();
        var median = chars.Count % 2 == 1 ? chars[chars.Count / 2] : (chars[(chars.Count / 2) - 1] + chars[chars.Count / 2]) / 2;
        return new SiteProfileRelearnTriggers.Side(facts.Count, Math.Round(facts.Average(f => f.GetValueOrDefault("quality.emptyRoot")), 4),
            Math.Round(facts.Average(f => f.GetValueOrDefault("quality.boilerplateShare")), 4), median);
    }

    private void Write(SiteProfileCheck check)
    {
        output.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"passed {check.Passed}, largest loss {check.LargestLoss}, empty {check.EmptyPages}, boilerplate {check.BoilerplateBefore} -> {check.BoilerplateAfter}"));
        foreach (var page in check.Pages)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  {page.RootBefore,-8} {page.WordsBefore,5} -> {page.WordsAfter,5}  lost {page.Lost}  {page.Url}"));
        }
    }
}
