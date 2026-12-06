using System;
using System.Collections.Generic;

namespace EvalSubject;

public sealed class ViewportModel
{
    private readonly List<string> _items = [];

    /// <summary>
    /// Returns the currently visible items in display order.
    /// Must be called on the UI thread, and callers must not mutate the underlying model while enumerating the returned list.
    /// </summary>
    /// <returns>A read-only view of the visible items.</returns>
    public IReadOnlyList<string> GetVisibleItems()
    {
        return _items;
    }
}
