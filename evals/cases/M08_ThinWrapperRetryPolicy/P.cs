using System;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

public interface IRetryExecutor
{
    /// <summary>
    /// Runs <paramref name="operation"/> up to <paramref name="maxAttempts"/> total attempts
    /// with exponential backoff on transient failures, propagating the final exception if all attempts fail.
    /// </summary>
    Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct);
}

public sealed class IdempotentClient(IRetryExecutor executor)
{
    private const int DefaultMaxAttempts = 3;

    /// <summary>
    /// Executes <paramref name="action"/> with exponential backoff up to 3 total attempts on transient failures,
    /// propagating the final exception if all attempts fail.
    /// </summary>
    /// <typeparam name="T">The result type produced by <paramref name="action"/>.</typeparam>
    /// <param name="action">The idempotent asynchronous operation to invoke.</param>
    /// <param name="cancellationToken">Forwarded to the retry executor and operation.</param>
    /// <returns>The result produced by a successful attempt of <paramref name="action"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
    public Task<T> ExecuteIdempotentAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        if (action is null)
            throw new ArgumentNullException(nameof(action));

        return executor.RunWithBackoffAsync(action, DefaultMaxAttempts, cancellationToken);
    }
}
