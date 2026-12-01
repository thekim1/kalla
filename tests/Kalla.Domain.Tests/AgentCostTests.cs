using Kalla.Domain.Access;
using Kalla.Domain.Tools;

namespace Kalla.Domain.Tests;

/// <summary><c>CostEstimate</c> on the gateway's golden values and the limits of tools design §6.5 at their boundaries.</summary>
public sealed class AgentCostTests
{
    // The gateway's CostCalculatorTests price (Ume.LlmGateway.Domain.Tests/BudgetAndCostTests.cs): 2.50 / 1.25 / 10 USD per million.
    private static readonly ModelPricesEntry Price = new(2.50m, 1.25m, 10m);

    [Theory]
    [InlineData(1_000_000, 0, 100_000, "3.5")] // Calculates_usd
    [InlineData(1_000_000, 400_000, 0, "2.0")] // Cached_tokens_are_billed_at_cached_rate: (600,000 × 2.5 + 400,000 × 1.25) / 1e6
    [InlineData(100, 500, 0, "0.000125")] // Cached_tokens_cannot_exceed_input: 100 × 1.25 / 1e6
    [InlineData(-5, -5, -5, "0")]
    public void Golden_values_shared_with_the_gateway(long input, long cached, long output, string expected) =>
        CostEstimate.Calculate(input, cached, output, Price).ShouldBe(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));

    [Fact]
    public void Rounds_to_eight_decimals_away_from_zero_as_the_gateway() =>
        CostEstimate.Calculate(1, 0, 0, new ModelPricesEntry(0.005m, 0m, 0m)).ShouldBe(0.00000001m);

    [Fact]
    public void A_missing_cached_price_counts_as_the_input_price() =>
        CostEstimate.Calculate(1_000_000, 400_000, 0, Price with { CachedInputPerMillionUsd = null }).ShouldBe(2.5m);

    [Fact]
    public void On_prem_models_cost_nothing() => CostEstimate.Calculate(1_000_000, 0, 1_000_000, new ModelPricesEntry(0m, 0m, 0m)).ShouldBe(0m);

    [Fact]
    public void An_unknown_price_is_null()
    {
        CostEstimate.Calculate(1, 0, 1, null).ShouldBeNull();
        CostEstimate.Calculate(1, 0, 1, Price with { InputPerMillionUsd = null }).ShouldBeNull();
        CostEstimate.Calculate(1, 0, 1, Price with { OutputPerMillionUsd = null }).ShouldBeNull();
        CostEstimate.Next(300, 1024, null).ShouldBeNull();
    }

    [Fact]
    public void The_next_step_costs_prompt_characters_over_three_plus_max_tokens()
    {
        // 3,000,000 characters = 1,000,000 tokens × 2.5 + 1,024 × 10 per million.
        CostEstimate.Next(3_000_000, 1024, Price).ShouldBe(2.5m + 0.01024m);
        CostEstimate.Next(2, 0, Price).ShouldBe(0m);
    }

    [Fact]
    public void Defaults_and_hard_caps()
    {
        AgentLimits.Defaults.ShouldBe(new AgentLimits(8, 60, 0.05m, 4));
        AgentLimits.HardCaps.ShouldBe(new AgentLimits(20, 120, 0.25m, 4));
    }

    [Theory]
    [InlineData(8, 60, "0.05", 4, false, null)]
    [InlineData(3, 30, "0.01", 1, false, null)]
    [InlineData(9, 60, "0.05", 4, false, "limit_above_default")]
    [InlineData(9, 60, "0.05", 4, true, null)]
    [InlineData(20, 120, "0.25", 4, true, null)]
    [InlineData(21, 60, "0.05", 4, true, "limit_above_cap")]
    [InlineData(8, 121, "0.05", 4, true, "limit_above_cap")]
    [InlineData(8, 60, "0.26", 4, true, "limit_above_cap")]
    [InlineData(8, 60, "0.05", 5, true, "limit_above_cap")]
    [InlineData(0, 60, "0.05", 4, true, "invalid_value")]
    [InlineData(8, 60, "-0.01", 4, true, "invalid_value")]
    public void Assistants_lower_platform_admins_raise_to_the_cap(int calls, int seconds, string cost, int parallel, bool admin, string? error) =>
        AgentLimits.Check(new AgentLimits(calls, seconds, decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture), parallel),
            AgentLimits.Defaults, AgentLimits.HardCaps, admin).ShouldBe(error);

    [Fact]
    public void Effective_limits_are_the_stored_ones_within_the_caps()
    {
        AgentLimits.Effective(null, AgentLimits.Defaults, AgentLimits.HardCaps).ShouldBe(AgentLimits.Defaults);
        AgentLimits.Effective(new AgentLimits(20, 120, 0.25m, 4), AgentLimits.Defaults, AgentLimits.HardCaps with { MaxToolCalls = 10, MaxCostUsd = 0.10m })
            .ShouldBe(new AgentLimits(10, 120, 0.10m, 4));
    }

    [Theory]
    [InlineData(7, 52_000, "0.03", "0.01", "0.01", true)] // all at the boundary
    [InlineData(8, 0, "0", "0", "0", false)] // the 9th call (8 done) goes to the final step
    [InlineData(7, 52_001, "0", "0", "0", false)] // elapsed + 8 s > 60 s
    [InlineData(0, 0, "0.03", "0.01", "0.01000001", false)] // the reserve tips it
    [InlineData(0, 0, "0", null, "0", false)] // unknown price for the next step
    [InlineData(0, 0, "0", "0", null, false)] // unknown price for the final answer
    public void A_tool_step_is_allowed_within_every_limit(int calls, int elapsedMs, string spent, string? next, string? reserve, bool allowed)
    {
        static decimal? D(string? v) => v is null ? null : decimal.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
        AgentLimits.Defaults.AllowsToolStep(calls, TimeSpan.FromMilliseconds(elapsedMs), AgentLimits.DefaultStepTimeEstimate, D(spent)!.Value, D(next), D(reserve),
            AgentLimits.HardCaps.MaxCostUsd).ShouldBe(allowed);
    }

    [Fact]
    public void Limits_are_read_from_and_written_to_query_steps_agent()
    {
        AgentLimits.FromQuerySteps(null).ShouldBeNull();
        AgentLimits.FromQuerySteps("""{"retrieval":{"topK":5}}""").ShouldBeNull();
        AgentLimits.FromQuerySteps("not json").ShouldBeNull();
        AgentLimits.FromQuerySteps("""{"agent":{"maxToolCalls":3,"maxSeconds":30,"maxCostUsd":0.02,"maxParallelCalls":2}}""").ShouldBe(new AgentLimits(3, 30, 0.02m, 2));
        // A missing or mistyped value takes the default's.
        AgentLimits.FromQuerySteps("""{"agent":{"maxToolCalls":"3","maxCostUsd":0.01}}""").ShouldBe(AgentLimits.Defaults with { MaxCostUsd = 0.01m });

        var written = new AgentLimits(4, 20, 0.03m, 4).WriteTo("""{"retrieval":{"topK":5}}""");
        AgentLimits.FromQuerySteps(written).ShouldBe(new AgentLimits(4, 20, 0.03m, 4));
        written.ShouldContain("\"topK\":5");
    }

    [Fact]
    public void A_draft_save_keeps_the_stored_agent_member()
    {
        var stored = """{"agent":{"maxToolCalls":3,"maxSeconds":30,"maxCostUsd":0.02,"maxParallelCalls":2}}""";

        AgentLimits.FromQuerySteps(AgentLimits.KeepMember("""{"retrieval":{"topK":5},"agent":{"maxToolCalls":20}}""", stored)).ShouldBe(new AgentLimits(3, 30, 0.02m, 2));
        AgentLimits.FromQuerySteps(AgentLimits.KeepMember("""{"agent":{"maxToolCalls":20}}""", "{}")).ShouldBeNull();
        AgentLimits.KeepMember("""{"retrieval":{"topK":5}}""", "{}").ShouldBe("""{"retrieval":{"topK":5}}""");
    }

    [Fact]
    public void The_first_limit_above_another_is_named()
    {
        AgentLimits.Defaults.FirstAbove(AgentLimits.HardCaps).ShouldBeNull();
        (AgentLimits.Defaults with { MaxSeconds = 61 }).FirstAbove(AgentLimits.Defaults).ShouldBe("maxSeconds");
        (AgentLimits.Defaults with { MaxCostUsd = 0.3m }).FirstAbove(AgentLimits.HardCaps).ShouldBe("maxCostUsd");
    }
}
