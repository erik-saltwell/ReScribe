using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace EvalSubject;

public interface IKeyLookup<T>
{
    /// <summary>Attempts to retrieve the value associated with <paramref name="key"/>.</summary>
    bool TryResolve(string key, out T? value);
}

public sealed class AliasedLookup : IKeyLookup<string>
{
    private readonly Dictionary<string, string> _values;
    private readonly Dictionary<string, string> _aliases;

    public AliasedLookup(
        IReadOnlyDictionary<string, string> values,
        IReadOnlyDictionary<string, string> aliases)
    {
        _values = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        _aliases = new Dictionary<string, string>(aliases, StringComparer.OrdinalIgnoreCase);
    }

    private static string CollapseSpaces(string input) =>
        Regex.Replace(input.Trim(), @"\s+", " ");

    /// <summary>
    /// Resolves <paramref name="key"/> case-insensitively after trimming and collapsing internal whitespace,
    /// following at most one alias hop before looking up the final value.
    /// </summary>
    /// <param name="key">The key to look up. If <see langword="null"/>, empty, or whitespace, resolution fails.</param>
    /// <param name="value">When this method returns <see langword="true"/>, the resolved value; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if a value was found; otherwise, <see langword="false"/>.</returns>
    bool IKeyLookup<string>.TryResolve(string key, out string? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(key))
            return false;

        var canonical = CollapseSpaces(key);
        var lookupKey = _aliases.TryGetValue(canonical, out var redirected)
            ? CollapseSpaces(redirected)
            : canonical;

        return _values.TryGetValue(lookupKey, out value);
    }
}
