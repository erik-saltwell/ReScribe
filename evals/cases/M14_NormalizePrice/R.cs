using System;

namespace EvalSubject;

public static class PricingRules
{
    public const decimal MaxAllowedPrice = 999_999.99m;

    /// <summary>
    /// Normalizes a price by substituting <paramref name="fallback"/> when <paramref name="rawAmount"/> is <see langword="null"/> or negative,
    /// rounding to 2 decimal places using <see cref="MidpointRounding.AwayFromZero"/>, and clamping values above <see cref="MaxAllowedPrice"/>.
    /// </summary>
    /// <param name="rawAmount">The raw price to normalize, or <see langword="null"/>.</param>
    /// <param name="fallback">The fallback price in the inclusive range [0, <see cref="MaxAllowedPrice"/>].</param>
    /// <returns>The normalized price rounded to 2 decimal places and clamped to at most <see cref="MaxAllowedPrice"/>.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fallback"/> is negative or exceeds <see cref="MaxAllowedPrice"/>.</exception>
    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback)
    {
        if (fallback < 0m || fallback > MaxAllowedPrice)
            throw new ArgumentOutOfRangeException(nameof(fallback));

        if (rawAmount is null || rawAmount.Value < 0m)
            return Math.Round(fallback, 2, MidpointRounding.AwayFromZero);

        var rounded = Math.Round(rawAmount.Value, 2, MidpointRounding.AwayFromZero);
        return rounded > MaxAllowedPrice ? MaxAllowedPrice : rounded;
    }
}
