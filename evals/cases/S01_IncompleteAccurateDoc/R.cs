using System;
using System.Collections.Generic;
using System.Linq;

namespace EvalSubject;

public static class TextFilter
{
    /// <summary>
    /// Returns non-null strings from <paramref name="items"/> whose length is at least <paramref name="minLength"/>, preserving order.
    /// </summary>
    /// <param name="items">The source sequence of strings.</param>
    /// <returns>The matching strings in their original order.</returns>
    public static IReadOnlyList<string> FilterByMinLength(IEnumerable<string?> items, int minLength)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (minLength < 0)
            throw new ArgumentOutOfRangeException(nameof(minLength), "Minimum length cannot be negative.");

        return items.Where(s => s is not null && s.Length >= minLength).Cast<string>().ToArray();
    }
}
