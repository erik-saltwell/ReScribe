using System;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

// Opaque injected dependency (no source body, no XML documentation)
public interface IPaymentGateway
{
    Task<string> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct);
}

public sealed class PaymentService(IPaymentGateway gateway)
{
    /// <summary>
    /// Submits a payment charge for <paramref name="amount"/> and returns the gateway receipt identifier.
    /// Duplicate requests sharing the same <paramref name="idempotencyKey"/> are deduplicated by the payment gateway without double-charging.
    /// </summary>
    /// <param name="idempotencyKey">The non-whitespace idempotency key identifying this charge request.</param>
    /// <param name="amount">The positive charge amount.</param>
    /// <param name="cancellationToken">Cancels the gateway call.</param>
    /// <returns>The receipt identifier returned by the payment gateway.</returns>
    /// <exception cref="ArgumentException"><paramref name="idempotencyKey"/> is <see langword="null"/>, empty, or whitespace.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is less than or equal to zero.</exception>
    public Task<string> SubmitChargeAsync(string idempotencyKey, decimal amount, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
            throw new ArgumentException("Idempotency key is required.", nameof(idempotencyKey));
        if (amount <= 0m)
            throw new ArgumentOutOfRangeException(nameof(amount));

        return gateway.ChargeAsync(idempotencyKey, amount, cancellationToken);
    }
}
