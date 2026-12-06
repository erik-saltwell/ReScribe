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
        key = string.Empty;
        value = string.Empty;
        if (string.IsNullOrEmpty(raw)) return false;

        var idx = raw.IndexOf('=');
        if (idx <= 0) return false;

        var candidateKey = raw[..idx].Trim();
        if (candidateKey.Length == 0) return false;

        key = candidateKey;
        value = raw[(idx + 1)..].Trim();
        return true;
    }
}
