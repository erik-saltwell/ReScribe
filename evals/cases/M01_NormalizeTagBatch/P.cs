using System;
using System.Collections.Generic;
using System.Linq;

namespace EvalSubject;

public sealed class TagCatalog
{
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
        var normalized = rawTags
            .Where(static entry => !string.IsNullOrWhiteSpace(entry))
            .Select(static entry => entry!.Trim().ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToList();
        normalized.Sort(StringComparer.Ordinal);
        return normalized;
    }
}
