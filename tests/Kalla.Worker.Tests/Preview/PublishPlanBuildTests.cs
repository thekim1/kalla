using Kalla.Pipelines.Jobs;
using Kalla.Worker.Preview;

namespace Kalla.Worker.Tests.Preview;

/// <summary>Engine design §12.2 (A-52): the plan's groups in stage order, their work from their stage on, and the sums.</summary>
public sealed class PublishPlanBuildTests
{
    private static readonly Guid Version = Guid.CreateVersion7();
    private static readonly Guid A = Guid.CreateVersion7();
    private static readonly Guid B = Guid.CreateVersion7();

    [Fact]
    public void Groups_follow_the_stage_order_and_count_work_from_their_stage_on()
    {
        var plan = PublishPlan.Build(Version,
        [
            new PlanCohort(A, "html", "chunk", 1180, 1180, 2_100_000),
            new PlanCohort(A, "parser", "parse", 60, 900, 310_000),
            new PlanCohort(B, "html", "index", 5, 5, 4_000),
            new PlanCohort(B, "parser", "chunk", 3, 40, 9_000),
            new PlanCohort(B, "text", null, 7, 7, 1_000),
        ]);

        plan.Groups.Select(g => g.FromStage).ShouldBe(["parse", "chunk", "index"]);
        plan.Groups[0].ShouldBe(new PublishPlanGroup { FromStage = "parse", Documents = 60, ParserPages = 900, EmbeddingTokens = 310_000, LlmTokens = 0, EstimatedMinutes = 48 });
        plan.Groups[1].ShouldBe(new PublishPlanGroup { FromStage = "chunk", Documents = 1183, ParserPages = 0, EmbeddingTokens = 2_109_000, LlmTokens = 0, EstimatedMinutes = 24 },
            "a group after parse reads no parser pages");
        plan.Groups[2].ShouldBe(new PublishPlanGroup { FromStage = "index", Documents = 5, ParserPages = 0, EmbeddingTokens = 0, LlmTokens = 0, EstimatedMinutes = 1 },
            "a group after embed embeds nothing");
        (plan.Documents, plan.RekeyedOnly).ShouldBe((1255, 7));
        plan.Documents.ShouldBe(plan.Groups.Sum(g => g.Documents) + plan.RekeyedOnly);
        (plan.ParserPages, plan.EmbeddingTokens, plan.LlmTokens, plan.EstimatedMinutes).ShouldBe((900, 2_419_000, 0, 73));
        plan.Sources.ShouldBe([new PublishPlanSource { SourceId = A, Documents = 1240 }, new PublishPlanSource { SourceId = B, Documents = 15 }]);
    }

    [Fact]
    public void Nothing_to_do_has_no_groups_and_a_source_without_documents_still_counts()
    {
        var plan = PublishPlan.Build(Version, [new PlanCohort(A, "html", null, 4, 4, 800), new PlanCohort(B, null, "detect", 0, 0, 0)]);

        plan.Groups.ShouldBeEmpty();
        (plan.Documents, plan.RekeyedOnly, plan.EstimatedMinutes).ShouldBe((4, 4, 0));
        plan.Sources.ShouldBe([new PublishPlanSource { SourceId = A, Documents = 4 }, new PublishPlanSource { SourceId = B, Documents = 0 }]);
    }

    [Fact]
    public void The_cost_prices_the_embedding_tokens_of_the_groups_that_embed_at_each_source_s_price()
    {
        var plan = PublishPlan.Build(Version,
        [
            new PlanCohort(A, "html", "chunk", 10, 10, 2_000_000, 0.02m),
            new PlanCohort(B, "parser", "parse", 2, 30, 500_000, 0.13m),
            new PlanCohort(B, "html", "index", 5, 5, 4_000_000, 0.13m),
            new PlanCohort(A, "text", null, 7, 7, 9_000_000, 0.02m),
        ]);

        plan.EstimatedCostUsd.ShouldBe((2_000_000 * 0.02m + 500_000 * 0.13m) / 1_000_000m,
            "a group after embed and the re-keyed documents embed nothing; parser pages cost nothing");
    }

    [Fact]
    public void A_model_without_a_price_makes_the_cost_unknown_and_a_price_of_zero_is_free()
    {
        var unpriced = PublishPlan.Build(Version,
            [new PlanCohort(A, "html", "chunk", 10, 10, 2_000_000), new PlanCohort(B, "html", "chunk", 10, 10, 2_000_000, 0.13m)]);
        (unpriced.EstimatedCostUnknown, unpriced.EstimatedCostUsd).ShouldBe((true, 0.26m));

        var free = PublishPlan.Build(Version, [new PlanCohort(A, "html", "chunk", 10, 10, 2_000_000, 0m)]);
        (free.EstimatedCostUnknown, free.EstimatedCostUsd).ShouldBe((false, 0m));

        // A model the plan sends nothing to has no part in its cost: a group after embed, re-keyed documents, a source without tokens.
        PublishPlan.Build(Version,
        [
            new PlanCohort(A, "html", "index", 5, 5, 4_000_000), new PlanCohort(A, "text", null, 7, 7, 9_000_000), new PlanCohort(A, "html", "chunk", 1, 1, 0),
            new PlanCohort(B, "html", "chunk", 10, 10, 2_000_000, 0.13m),
        ]).EstimatedCostUnknown.ShouldBeFalse();
    }
}
