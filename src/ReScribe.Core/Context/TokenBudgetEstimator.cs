namespace ReScribe.Core.Context;

/// <summary>
/// Fast, zero-dependency deterministic token estimator calibrated conservatively for C# code and XML docs
/// (~chars / 3.5) to enforce ReScribe's 4,000-token soft target and 6,000-token hard cap.
/// </summary>
public static class TokenBudgetEstimator
{
    public const int DefaultSoftTokenTarget = 4_000;
    public const int DefaultHardTokenCap = 6_000;
    public const int DefaultMaxDepth = 3;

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
