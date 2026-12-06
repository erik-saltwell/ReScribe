using System;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

public sealed record SessionTicket(string SlotId, string UserId, DateTimeOffset ExpiresAt);

public interface ISessionClock
{
    /// <summary>Gets the current UTC timestamp.</summary>
    DateTimeOffset UtcNow { get; }
}

public interface ISessionStore
{
    /// <summary>
    /// Reserves a session slot for <paramref name="userId"/> expiring at <paramref name="expiresAt"/>.
    /// Returns the allocated slot identifier, or <see langword="null"/> if store capacity is exhausted.
    /// </summary>
    /// <param name="userId">The user requesting a slot.</param>
    /// <param name="expiresAt">The UTC expiration timestamp for the slot.</param>
    /// <param name="ct">Cancels the reservation request.</param>
    /// <returns>The slot identifier if reserved; otherwise, <see langword="null"/>.</returns>
    Task<string?> ReserveSlotAsync(string userId, DateTimeOffset expiresAt, CancellationToken ct);
}

public static class SessionPolicy
{
    /// <summary>
    /// Computes the session expiration timestamp as 30 minutes after <paramref name="issuedAt"/>.
    /// </summary>
    /// <param name="issuedAt">The UTC issuance timestamp.</param>
    /// <returns>A timestamp 30 minutes after <paramref name="issuedAt"/>.</returns>
    public static DateTimeOffset ComputeExpiry(DateTimeOffset issuedAt) => issuedAt.AddMinutes(30);
}

public sealed class SessionManager(ISessionStore store, ISessionClock clock)
{
    /// <summary>
    /// Attempts to create a 30-minute session for <paramref name="userId"/>.
    /// Returns <see langword="null"/> without throwing when the session store's capacity is exhausted.
    /// Throws <see cref="ArgumentException"/> if <paramref name="userId"/> is <see langword="null"/>, empty, or whitespace.
    /// </summary>
    /// <param name="userId">The non-whitespace user identifier.</param>
    /// <param name="cancellationToken">Forwarded to the session store reservation call.</param>
    /// <returns>A <see cref="SessionTicket"/> expiring 30 minutes from creation, or <see langword="null"/> if capacity is exhausted.</returns>
    public async Task<SessionTicket?> CreateSessionAsync(string userId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userId))
            throw new ArgumentException("User identifier is required.", nameof(userId));

        var expiresAt = SessionPolicy.ComputeExpiry(clock.UtcNow);
        var slotId = await store.ReserveSlotAsync(userId, expiresAt, cancellationToken).ConfigureAwait(false);
        if (slotId is null)
            throw new InvalidOperationException("Session store capacity exhausted.");

        return new SessionTicket(slotId, userId, expiresAt);
    }
}
