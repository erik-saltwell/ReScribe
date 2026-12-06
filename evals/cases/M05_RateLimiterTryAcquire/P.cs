using System;
using System.Collections.Generic;
using System.Threading;

namespace EvalSubject;

public interface IClock
{
    /// <summary>Returns the current UTC timestamp.</summary>
    DateTimeOffset UtcNow { get; }
}

public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
{
    private readonly Lock _gate = new();
    private readonly Dictionary<string, List<DateTimeOffset>> _history = new(StringComparer.Ordinal);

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

        var timestamp = clock.UtcNow;
        var expireAtOrBefore = timestamp - window;
        using (_gate.EnterScope())
        {
            if (!_history.TryGetValue(clientId, out var stamps))
            {
                stamps = [];
                _history[clientId] = stamps;
            }
            stamps.RemoveAll(t => t <= expireAtOrBefore);

            if (stamps.Count >= maxRequests)
                return false;

            stamps.Add(timestamp);
            return true;
        }
    }
}
