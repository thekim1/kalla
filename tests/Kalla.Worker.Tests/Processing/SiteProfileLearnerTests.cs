using Kalla.Pipelines.Json;
using Kalla.Worker.Processing.Html;

namespace Kalla.Worker.Tests.Processing;

public sealed class SiteProfileLearnerTests(ITestOutputHelper output)
{
    [Fact]
    public void Explore()
    {
        var pages = UmeaCorpusTests.Manifest.Where(p => p.MediaType == "text/html" && p.SitemapLastmod is not null)
            .Select(p => new SiteProfileSampleInput(new Uri(p.Url), SiteProfileLearner.Section(new Uri(p.Url)),
                File.ReadAllBytes(Path.Combine(UmeaCorpusTests.Pages, p.File)), p.SitemapLastmod)).ToList();
        var learned = new SiteProfileLearner(new HtmlExtractor(new HtmlPresets())).Learn("www.umea.se", pages, pages.Count);
        output.WriteLine(ContractJson.Serialize(learned.Profile));
        output.WriteLine(ContractJson.Serialize(learned.Sample));
        throw new InvalidOperationException(ContractJson.Serialize(learned.Profile) + "\n" + ContractJson.Serialize(learned.Sample));
    }
}
