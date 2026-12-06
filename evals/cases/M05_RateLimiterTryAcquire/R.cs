using System;
using System.Collections.Generic;

namespace EvalSubject;

public interface IClock
{
    /// <summary>Returns the current UTC timestamp.</summary>
    DateTimeOffset UtcNow { get; }
}

public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
{
    private readonly object _sync = new();
    private readonly Dictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);

    /// <summary>
    /// Attempts to acquire a request slot for <paramref name="clientId"/> within the configured sliding window.
    /// Quotas are tracked independently per client using ordinal (case-sensitive) comparison, and calls are thread-safe.
    /// Rejected requests do not consume quota.
    /// </summary>
    /// <param name="clientId">The non-whitespace client identifier.</param>
    /// <returns><see langword="true"/> if fewer than the maximum allowed requests have occurred in the current window and the request is recorded; otherwise, <see langword="false"/>.</returns>
    /// <exception cref="ArgumentException"><paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace.</exception>
    public bool TryAcquire(string clientId)
    {
        if (string.IsNullOrWhiteSpace(clientId))
            throw new ArgumentException("Client identifier is required.", nameof(clientId));

        var now = clock.UtcNow;
        var cutoff = now - window;
        lock (_sync)
        {
            if (!_buckets.TryGetValue(clientId, out var queue))
            {
                queue = new Queue<DateTimeOffset>();
                _buckets[clientId] = queue;
            }
            while (queue.Count > 0 && queue.Peek() <= cutoff)
                queue.Dequeue();

            if (queue.Count >= maxRequests)
                return false;

            queue.Enqueue(now);
            return true;
        }
    }
}
