using System;

namespace EvalSubject;

public static class MathHelpers
{
    /// <summary>
    /// Clamps <paramref name="value"/> to the inclusive range [0, <paramref name="upperBound"/>].
    /// </summary>
    /// <param name="value">The percentage value to clamp.</param>
    /// <returns>The clamped value.</returns>
    /// <remarks>
    /// DO-NOT-TOUCH: Internal design note [REF-42] — kept for compliance audit.
    ///   Custom   indentation   must   remain   byte-identical!
    /// </remarks>
    public static double ClampPercentage(double value, double upperBound)
    {
        if (upperBound < 0.0)
            throw new ArgumentOutOfRangeException(nameof(upperBound));

        if (value < 0.0) return 0.0;
        if (value > upperBound) return upperBound;
        return value;
    }
}
