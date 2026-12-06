using System;

namespace EvalSubject;

public static class BackoffPolicy
{
    /// <summary>
    /// Computes the exponential backoff delay in milliseconds for the given attempt count.
    /// </summary>
    /// <param name="maxRetries">The attempt count; must be at least 1, and values above 10 are clamped to 10.</param>
    /// <returns>The delay in milliseconds.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The attempt count is less than 1.</exception>
    public static int ComputeBackoffDelay(int maxAttempts)
    {
        if (maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        int effective = Math.Min(maxAttempts, 10);
        return 100 * (1 << (effective - 1));
    }
}
