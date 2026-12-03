using Kalla.Pipelines.Definitions;

namespace Kalla.Pipelines.Tests;

/// <summary>
/// Engine design §12.2 (P2, A-52): a document's first affected stage is the earliest effect tag among the parameters that
/// differ and apply to its route, and the earliest stage whose code version differs; none → re-keyed only.
/// </summary>
public sealed class PublishPlanningTests
{
    private static readonly string[] Routes = [ParseRoutes.Html, ParseRoutes.Parser, ParseRoutes.Text, ParseRoutes.Csv];

    // website v1 and a v2 that bumps chunk to 2 and adds nothing else.
    private static readonly PipelineValidator Validator = new(TemplateCatalog.Create(
    [
        TemplateTests.Website(),
        TemplateTests.Website() with { Version = 2, Stages = new Dictionary<string, int>(TemplateTests.Website().Stages) { ["chunk"] = 2 } },
        TemplateTests.Website() with { Version = 3, Stages = new Dictionary<string, int>(TemplateTests.Website().Stages) { ["fetch"] = 2 } },
    ]));

    private static ResolvedPipeline Pipeline(string parameters = "{}", int version = 1) =>
        Validator.Validate(Repository.Json($$"""{"schema":"pipeline/v2","template":"website","templateVersion":{{version}},"params":{{parameters}}}""")).Pipeline.ShouldNotBeNull();

    [Theory]
    [InlineData("""{"chunkTokens":600}""")]
    [InlineData("""{"overlapPercent":20}""")]
    [InlineData("""{"pathRules":[{"match":"/a/**","on":"path","tags":["a"]}]}""")]
    public void A_chunk_parameter_plans_every_route_from_chunk(string parameters)
    {
        foreach (var route in Routes)
        {
            PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(parameters), route).ShouldBe(StageNames.Chunk, route);
        }
    }

    [Theory]
    [InlineData("""{"ocr":"force"}""")]
    [InlineData("""{"tables":"fast"}""")]
    public void A_parser_parameter_plans_parser_documents_from_parse_and_re_keys_the_others(string parameters)
    {
        PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(parameters), ParseRoutes.Parser).ShouldBe(StageNames.Parse);
        PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(parameters), ParseRoutes.Html).ShouldBeNull();
        PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(parameters), ParseRoutes.Text).ShouldBeNull();
        PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(parameters), null).ShouldBeNull("a document without a parse route has no parser settings");
    }

    [Fact]
    public void The_earliest_tag_wins_when_several_parameters_differ()
    {
        var candidate = Pipeline("""{"ocr":"off","chunkTokens":300}""");
        PublishPlanning.FirstAffectedStage(Pipeline(), candidate, ParseRoutes.Parser).ShouldBe(StageNames.Parse);
        PublishPlanning.FirstAffectedStage(Pipeline(), candidate, ParseRoutes.Html).ShouldBe(StageNames.Chunk);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"ocr":"auto","tables":"accurate","chunkTokens":400,"overlapPercent":15,"pathRules":[]}""")]
    public void An_unchanged_draft_re_keys_every_document(string parameters)
    {
        foreach (var route in Routes)
        {
            PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(parameters), route).ShouldBeNull("defaults written out are the same values");
        }
    }

    [Fact]
    public void A_stage_version_bump_plans_every_route_from_that_stage()
    {
        foreach (var route in Routes)
        {
            PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(version: 2), route).ShouldBe(StageNames.Chunk, route);
            PublishPlanning.FirstAffectedStage(Pipeline(version: 2), Pipeline("""{"ocr":"force"}"""), route)
                .ShouldBe(route == ParseRoutes.Parser ? StageNames.Parse : StageNames.Chunk, "a rollback over a bump plans from it too");
        }
    }

    [Fact]
    public void A_fetch_version_bump_needs_no_reprocessing_because_no_key_reads_it() =>
        PublishPlanning.FirstAffectedStage(Pipeline(), Pipeline(version: 3), ParseRoutes.Html).ShouldBeNull();

    [Fact]
    public void A_site_profile_version_plans_html_documents_from_parse()
    {
        PublishPlanning.SiteProfileStage(ParseRoutes.Html).ShouldBe(StageNames.Parse);
        PublishPlanning.SiteProfileStage(ParseRoutes.Parser).ShouldBeNull();
    }

    [Fact]
    public void Earliest_follows_the_stage_order_and_ignores_unkeyed_stages()
    {
        PublishPlanning.Earliest(["embed", "chunk", "parse"]).ShouldBe("parse");
        PublishPlanning.Earliest(["fetch", "scan"]).ShouldBeNull();
        PublishPlanning.Earliest(TemplateTests.Website().Stages.Keys).ShouldBe("detect");
    }
}
