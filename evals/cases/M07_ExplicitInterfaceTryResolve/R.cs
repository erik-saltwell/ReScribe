using System;
using System.Collections.Generic;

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

    private static string CanonicalizeKey(string raw) =>
        string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>
    /// Resolves <paramref name="key"/> case-insensitively after trimming and collapsing internal whitespace,
    /// following at most one alias hop before looking up the final value.
    /// </summary>
    /// <param name="key">The key to look up. If <see langword="null"/>, empty, or whitespace, resolution fails.</param>
    /// <param name="value">When this method returns <see langword="true"/>, the resolved value; otherwise, <see langword="null"/>.</param>
    /// <returns><see langword="true"/> if a value was found; otherwise, <see langword="false"/>.</returns>
    bool IKeyLookup<string>.TryResolve(string key, out string? value)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            value = null;
            return false;
        }
        var normalized = CanonicalizeKey(key);
        if (_aliases.TryGetValue(normalized, out var target))
            normalized = CanonicalizeKey(target);

        return _values.TryGetValue(normalized, out value);
    }
}
