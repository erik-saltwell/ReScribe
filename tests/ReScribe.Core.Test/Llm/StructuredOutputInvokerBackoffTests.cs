using ReScribe.Core.Llm;

namespace ReScribe.Core.Test.Llm;

public sealed class StructuredOutputInvokerBackoffTests
{
    private static StructuredOutputInvoker CreateInvoker() =>
        new(delayAsync: (_, _) => Task.CompletedTask, jitterRandom: () => 0.0);

    [Fact]
    public void ComputeBackoffDelay_ZeroBaseBackoffWithExtremeAttempt_DoesNotThrowAndReturnsMinimumDelay()
    {
        var delay = CreateInvoker().ComputeBackoffDelay(
            attempt: 5000,
            baseBackoff: TimeSpan.Zero,
            retryAfter: null,
            maxCap: TimeSpan.FromSeconds(30));

        Assert.Equal(TimeSpan.FromMilliseconds(1), delay);
    }

    [Theory]
    [InlineData(0.0)]
    [InlineData(0.5)]
    [InlineData(-10.0)]
    public void ComputeBackoffDelay_CapBelowOneMillisecond_NeverExceedsCap(double capMs)
    {
        var delay = CreateInvoker().ComputeBackoffDelay(
            attempt: 3,
            baseBackoff: TimeSpan.FromSeconds(1),
            retryAfter: null,
            maxCap: TimeSpan.FromMilliseconds(capMs));

        Assert.True(delay >= TimeSpan.Zero);
        Assert.True(delay <= TimeSpan.FromMilliseconds(Math.Max(0, capMs)));
    }
}
