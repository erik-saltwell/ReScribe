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
    public static string NormalizeInvoiceCode(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            throw new ArgumentException("Invoice code is required.", nameof(raw));

        ReadOnlySpan<char> span = raw.AsSpan().Trim();
        if (span.StartsWith("INV-", StringComparison.OrdinalIgnoreCase))
            span = span[4..];

        if (span.IsWhiteSpace() || span.IsEmpty)
            throw new ArgumentException("Invoice code must contain characters after INV-.", nameof(raw));

        return FormatWithModulo10(span.ToString().ToUpperInvariant());
    }

    private static string FormatWithModulo10(string normalized)
    {
        int total = 0;
        for (int i = 0; i < normalized.Length; i++)
            total += normalized[i];

        return string.Concat(normalized, "-", (total % 10).ToString());
    }
}
