using Kalla.Domain.Access;

namespace Kalla.Domain.Tools;

/// <summary>
/// The agent loop's cost estimate (tools design §6.5): the text terms of the gateway's <c>CostCalculator.Calculate</c>
/// (<c>Ume.LlmGateway.Domain/Usage/CostCalculator.cs</c>), since streamed answers carry no <c>x-fors-cost-usd</c>.
/// </summary>
public static class CostEstimate
{
    private const decimal Million = 1_000_000m;

    /// <summary>Characters per token of a prompt estimate (tools design §6.5; chat design §6.3).</summary>
    public const int CharactersPerToken = 3;

    /// <summary>
    /// Whether <paramref name="price"/> is known: an entry with input and output prices. A missing cached price counts as the
    /// input price, as the chat path's estimate.
    /// </summary>
    public static bool IsKnown(ModelPricesEntry? price) => price is { InputPerMillionUsd: not null, OutputPerMillionUsd: not null };

    /// <summary>
    /// The cost in USD of a step's usage, the gateway's text formula: (input − cached) × input price + cached × cached price +
    /// output × output price, per million, cached clamped to [0, input], negative counts 0, rounded to eight decimals away
    /// from zero. Null when the price is unknown (<see cref="IsKnown"/>): the caller fails closed (§6.5).
    /// </summary>
    public static decimal? Calculate(long inputTokens, long cachedInputTokens, long outputTokens, ModelPricesEntry? price)
    {
        if (!IsKnown(price))
        {
            return null;
        }

        var input = Math.Max(inputTokens, 0);
        var cached = Math.Clamp(cachedInputTokens, 0, input);
        var uncached = Math.Max(input - cached, 0);
        var output = Math.Max(outputTokens, 0);
        var inputPrice = price!.InputPerMillionUsd!.Value;
        var usd = (uncached * inputPrice + cached * (price.CachedInputPerMillionUsd ?? inputPrice) + output * price.OutputPerMillionUsd!.Value) / Million;
        return Math.Round(usd, 8, MidpointRounding.AwayFromZero);
    }

    /// <summary>
    /// The estimate of the next call before it is made (tools design §6.5): (prompt characters ÷ 3) × input price +
    /// <paramref name="maxTokens"/> × output price. Null when the price is unknown.
    /// </summary>
    public static decimal? Next(long promptCharacters, int maxTokens, ModelPricesEntry? price) =>
        Calculate(Math.Max(promptCharacters, 0) / CharactersPerToken, 0, maxTokens, price);
}
