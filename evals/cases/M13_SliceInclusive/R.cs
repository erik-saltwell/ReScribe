using System;
using System.Collections.Generic;

namespace EvalSubject;

public static class SequenceWindow
{
    /// <summary>
    /// Returns a new list containing the elements of <paramref name="items"/> from index <paramref name="start"/>
    /// through index <paramref name="end"/> inclusive, preserving order without modifying <paramref name="items"/>.
    /// </summary>
    /// <typeparam name="T">The element type.</typeparam>
    /// <param name="items">The source list to slice.</param>
    /// <param name="start">The zero-based inclusive starting index.</param>
    /// <param name="end">The zero-based inclusive ending index.</param>
    /// <returns>A new list containing the elements in [<paramref name="start"/>, <paramref name="end"/>].</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to <paramref name="items"/>.Count.</exception>
    public static IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (start < 0 || end < start || end >= items.Count)
            throw new ArgumentOutOfRangeException();

        var length = end - start + 1;
        var buffer = new T[length];
        for (int i = 0; i < length; i++)
            buffer[i] = items[start + i];
        return buffer;
    }
}
