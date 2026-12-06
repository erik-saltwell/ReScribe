using System;
using System.Linq;

namespace EvalSubject;

public sealed class BudgetTracker
{
    public decimal Limit { get; }
    public decimal Spent { get; private set; }
    public decimal Remaining => Limit - Spent;
    public string CurrencyCode { get; }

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
        if (limit < 0m)
            throw new ArgumentOutOfRangeException(nameof(limit), "Limit cannot be negative.");
        if (string.IsNullOrEmpty(currencyCode) || currencyCode.Length != 3 ||
            !currencyCode.All(static c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));

        Limit = limit;
        Spent = 0m;
        CurrencyCode = currencyCode.ToUpperInvariant();
    }
}
