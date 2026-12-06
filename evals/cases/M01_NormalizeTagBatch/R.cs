using System;
using System.Collections.Generic;
using System.Linq;

namespace EvalSubject;

public sealed class TagCatalog
{
    private static string? CleanOne(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return value.Trim().ToLowerInvariant();
    }

    /// <summary>
    /// Normalizes a sequence of tags by trimming whitespace, converting to lowercase using invariant culture,
    /// ignoring <see langword="null"/>, empty, or whitespace-only entries, deduplicating case-insensitively,
    /// and sorting in ascending ordinal order.
    /// </summary>
    /// <param name="rawTags">The raw tag strings to normalize.</param>
    /// <returns>A sorted, deduplicated list of normalized lowercase tags.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="rawTags"/> is <see langword="null"/>.</exception>
    public IReadOnlyList<string> NormalizeTagBatch(IEnumerable<string?> rawTags)
    {
        ArgumentNullException.ThrowIfNull(rawTags);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in rawTags)
        {
            var cleaned = CleanOne(item);
            if (cleaned is not null)
                seen.Add(cleaned);
        }
        return seen.OrderBy(static t => t, StringComparer.Ordinal).ToArray();
    }
}
