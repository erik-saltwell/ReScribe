using System;

namespace EvalSubject;

public static class HeaderParser
{
    /// <summary>
    /// Parses <paramref name="raw"/> into a key-value pair by splitting on the first <c>'='</c> character.
    /// Surrounding whitespace is trimmed from <paramref name="key"/>, while <paramref name="value"/> is preserved verbatim without trimming (including empty values).
    /// </summary>
    /// <param name="raw">The raw header string to parse.</param>
    /// <param name="key">When this method returns <see langword="true"/>, the trimmed key; otherwise, <see cref="string.Empty"/>.</param>
    /// <param name="value">When this method returns <see langword="true"/>, the verbatim text after the first <c>'='</c>; otherwise, <see cref="string.Empty"/>.</param>
    /// <returns><see langword="true"/> if <paramref name="raw"/> contains <c>'='</c> preceded by a non-whitespace key; otherwise, <see langword="false"/>.</returns>
    public static bool ParseHeaderPair(string? raw, out string key, out string value)
    {
        if (!string.IsNullOrEmpty(raw))
        {
            ReadOnlySpan<char> span = raw.AsSpan();
            int sep = span.IndexOf('=');
            if (sep > 0)
            {
                ReadOnlySpan<char> trimmedKey = span[..sep].Trim();
                if (!trimmedKey.IsEmpty)
                {
                    key = trimmedKey.ToString();
                    value = span[(sep + 1)..].ToString();
                    return true;
                }
            }
        }

        key = string.Empty;
        value = string.Empty;
        return false;
    }
}
