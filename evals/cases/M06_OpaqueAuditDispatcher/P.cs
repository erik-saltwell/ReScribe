using System;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

public sealed record AuditEntry(string Actor, string Action);
public interface IAuditSink { Task WriteAsync(AuditEntry entry, CancellationToken ct); }

public sealed class AuditDispatcher(IAuditSink sink)
{
    public int DispatchedCount { get; private set; }

    /// <summary>
    /// Writes <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> after the write completes.
    /// Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="entry">The audit entry to write.</param>
    /// <param name="cancellationToken">Forwarded to the audit sink write operation.</param>
    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
    public async Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
    {
        if (entry is null)
            throw new ArgumentNullException(nameof(entry));

        await sink.WriteAsync(entry, cancellationToken).ConfigureAwait(false);
        DispatchedCount += 1;
    }
}
