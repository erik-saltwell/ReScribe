using System;

namespace EvalSubject;

public interface ITokenFormatter
{
    string Format(string raw, int maxLength);
}

public sealed class EllipsisTokenFormatter : ITokenFormatter
{
    /// <summary>
    /// Trims whitespace from <paramref name="raw"/> and, if its length exceeds <paramref name="maxLength"/>,
    /// truncates it to <paramref name="maxLength"/> - 3 characters followed by <c>"..."</c> so the returned string has length at most <paramref name="maxLength"/>.
    /// Throws <see cref="ArgumentNullException"/> if <paramref name="raw"/> is <see langword="null"/> or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxLength"/> is less than 3.
    /// </summary>
    /// <param name="raw">The raw token text to format.</param>
    /// <param name="maxLength">The maximum allowed output length; must be at least 3.</param>
    /// <returns>The trimmed, optionally truncated token text.</returns>
    string ITokenFormatter.Format(string raw, int maxLength)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (maxLength < 3)
            throw new ArgumentOutOfRangeException(nameof(maxLength));

        return TruncateWithEllipsis(raw.Trim(), maxLength);
    }

    private static string TruncateWithEllipsis(string trimmed, int maxLength)
    {
        if (trimmed.Length <= maxLength)
            return trimmed;

        return trimmed[..(maxLength - 3)] + "...";
    }
}
