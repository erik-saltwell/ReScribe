using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
public interface ILeaseRepository
{
    /// <summary>Lists all stored leases.</summary>
    Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct);
    /// <summary>Deletes the lease with the given identifier.</summary>
    Task DeleteAsync(string id, CancellationToken ct);
}

public sealed class LeaseCleaner(ILeaseRepository repo)
{
    /// <summary>
    /// Deletes all stored leases whose <see cref="LeaseItem.ExpiresAt"/> timestamp is strictly earlier than <paramref name="cutoff"/>,
    /// retaining leases expiring at or after <paramref name="cutoff"/>.
    /// </summary>
    /// <param name="cutoff">The exclusive expiration threshold.</param>
    /// <param name="cancellationToken">Cancels enumeration and deletion, throwing <see cref="OperationCanceledException"/> if triggered.</param>
    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
    {
        var allLeases = await repo.ListAsync(cancellationToken).ConfigureAwait(false);
        var expiredIds = allLeases
            .Where(item => item.ExpiresAt < cutoff)
            .Select(static item => item.Id);

        foreach (var id in expiredIds)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await repo.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
        }
    }
}
