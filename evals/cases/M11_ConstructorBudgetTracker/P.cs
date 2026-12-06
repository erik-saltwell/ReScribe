using System;

namespace EvalSubject;

public sealed class BudgetTracker
{
    public decimal Limit { get; }
    public decimal Spent { get; private set; }
    public decimal Remaining => Limit - Spent;
    public string CurrencyCode { get; }

    private static bool IsValidCurrency(string? code) =>
        code is { Length: 3 } &&
        char.IsAsciiLetter(code[0]) &&
        char.IsAsciiLetter(code[1]) &&
        char.IsAsciiLetter(code[2]);

    /// <summary>
    /// Creates a budget tracker with <see cref="Limit"/> set to <paramref name="limit"/>, <see cref="Spent"/> initialized to 0
    /// (so <see cref="Remaining"/> equals <paramref name="limit"/>), and <see cref="CurrencyCode"/> normalized to uppercase.
    /// </summary>
    /// <param name="limit">The non-negative spending limit (0 is allowed).</param>
    /// <param name="currencyCode">A 3-letter ASCII currency code.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is negative.</exception>
    /// <exception cref="ArgumentException"><paramref name="currencyCode"/> is not exactly 3 ASCII letters.</exception>
    public BudgetTracker(decimal limit, string currencyCode)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        if (!IsValidCurrency(currencyCode))
            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));

        CurrencyCode = currencyCode.ToUpperInvariant();
        Limit = limit;
        Spent = 0m;
    }
}
