using System;
using System.Collections.Generic;
using System.Linq;

namespace EvalSubject;

public static class BatchPartitioner
{
    private static List<TItem> EnsureBucket<TItem, TKey>(Dictionary<TKey, List<TItem>> map, TKey key)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var list))
        {
            list = new List<TItem>();
            map[key] = list;
        }
        return list;
    }

    /// <summary>
    /// Groups <paramref name="items"/> by keys produced by <paramref name="keySelector"/>,
    /// retaining at most the first <paramref name="maxPerKey"/> items per key in encounter order.
    /// When <paramref name="maxPerKey"/> is 0, each distinct key is mapped to an empty list.
    /// </summary>
    /// <typeparam name="TItem">The type of items to group.</typeparam>
    /// <typeparam name="TKey">The non-null key type.</typeparam>
    /// <param name="items">The items to partition.</param>
    /// <param name="keySelector">Extracts the grouping key for each item.</param>
    /// <param name="maxPerKey">The maximum number of items to retain per key; must be non-negative.</param>
    /// <returns>A dictionary mapping each distinct key to at most the first <paramref name="maxPerKey"/> matching items.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="maxPerKey"/> is negative.</exception>
    public static IReadOnlyDictionary<TKey, IReadOnlyList<TItem>> GroupTopByKey<TItem, TKey>(
        IEnumerable<TItem> items,
        Func<TItem, TKey> keySelector,
        int maxPerKey)
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(keySelector);
        if (maxPerKey < 0)
            throw new ArgumentOutOfRangeException(nameof(maxPerKey));

        var buckets = new Dictionary<TKey, List<TItem>>();
        foreach (var item in items)
        {
            var key = keySelector(item);
            var bucket = EnsureBucket(buckets, key);
            if (bucket.Count < maxPerKey)
                bucket.Add(item);
        }
        return buckets.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TItem>)kv.Value);
    }
}
