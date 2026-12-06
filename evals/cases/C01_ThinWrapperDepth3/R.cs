using System;

namespace EvalSubject;

public static class InvoiceCodeFormatter
{
    /// <summary>
    /// Normalizes <paramref name="raw"/> by trimming whitespace, stripping a single leading case-insensitive <c>INV-</c> prefix if present,
    /// converting the core code to uppercase using invariant culture, and appending a dash followed by a check digit equal to the sum of its UTF-16 code units modulo 10.
    /// Throws <see cref="ArgumentException"/> if <paramref name="raw"/> is blank or has no remaining characters after stripping the prefix.
    /// </summary>
    /// <param name="raw">The raw invoice code string to normalize.</param>
    /// <returns>The uppercased invoice code suffixed with its modulo-10 check digit (for example, <c>AB0-9</c>).</returns>
    public static string NormalizeInvoiceCode(string raw) => CleanCode(raw);

    private static string CleanCode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("Invoice code is required.", nameof(raw));

        return StripPrefix(raw.Trim());
    }

    private static string StripPrefix(string trimmed)
    {
        var core = trimmed.StartsWith("INV-", StringComparison.OrdinalIgnoreCase)
            ? trimmed[4..]
            : trimmed;

        if (string.IsNullOrWhiteSpace(core))
            throw new ArgumentException("Invoice code must contain characters after INV-.", nameof(trimmed));

        return ApplyCheckDigit(core.ToUpperInvariant());
    }

    private static string ApplyCheckDigit(string upperCore)
    {
        int sum = 0;
        foreach (var ch in upperCore)
            sum += ch;

        int checkDigit = sum % 10;
        return $"{upperCore}-{checkDigit}";
    }
}
