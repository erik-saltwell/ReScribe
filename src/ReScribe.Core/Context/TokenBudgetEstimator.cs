namespace ReScribe.Core.Context;

/// <summary>
/// Provides a conservative, deterministic estimate of the token count for text, and defines default token budget constants. <see cref="EstimateTokens"/> returns <c>0</c> for <see langword="null"/> or empty input and otherwise approximates one token per 3.5 characters, rounding up.
/// </summary>
public static class TokenBudgetEstimator
{
    /// <summary>
    /// Default soft token budget of 4000 used by <see cref="TokenBudgetEstimator"/> when no explicit target is supplied.
    /// </summary>
    public const int DefaultSoftTokenTarget = 4_000;
    /// <summary>
    /// Default maximum estimated token count, 6000, used as the hard cap for context budgeting when no explicit cap is supplied.
    /// </summary>
    public const int DefaultHardTokenCap = 6_000;
    /// <summary>
    /// The default maximum nesting depth used when estimating token budgets for object graphs, applied when no explicit depth is supplied.
    /// </summary>
    public const int DefaultMaxDepth = 3;

    /// <summary>
    /// Estimates the token count of <paramref name="text"/> at roughly 3.5 characters per token, rounding up to a whole token. Returns 0 when <paramref name="text"/> is <see langword="null"/> or empty.
    /// </summary>
    /// <param name="text">The text to estimate. <see langword="null"/> is treated as empty.</param>
    /// <returns>
    /// The estimated token count, or 0 when <paramref name="text"/> is <see langword="null"/> or empty.
    /// </returns>
    public static int EstimateTokens(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return 0;
        }

        // Conservative ~3.5 chars per token: ceil(len * 2 / 7).
        return (int)((text.Length * 2L + 6L) / 7L);
    }
}
