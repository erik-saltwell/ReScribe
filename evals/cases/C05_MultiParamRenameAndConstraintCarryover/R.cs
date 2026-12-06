using System;
using System.Collections.Generic;

namespace EvalSubject;

public static class PageSlicer
{
    /// <summary>
    /// Returns a single zero-based page of items in their original order, or an empty list if the page starts beyond the end of the sequence.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The non-null source list to slice.</param>
    /// <param name="pageIndex">The zero-based page index; must be non-negative.</param>
    /// <param name="limit">The number of items per page; must be in the inclusive range [1, 100].</param>
    /// <returns>The items belonging to the requested page.</returns>
    public static IReadOnlyList<T> Paginate<T>(IReadOnlyList<T> source, int pageIndex, int pageSize)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (pageIndex < 0)
            throw new ArgumentOutOfRangeException(nameof(pageIndex));
        if (pageSize < 1 || pageSize > 100)
            throw new ArgumentOutOfRangeException(nameof(pageSize));

        int start = pageIndex * pageSize;
        if (start >= source.Count)
            return [];

        int count = Math.Min(pageSize, source.Count - start);
        var page = new T[count];
        for (int i = 0; i < count; i++)
            page[i] = source[start + i];
        return page;
    }
}
