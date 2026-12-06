namespace Spike16.MaintenanceLoop;

public static class Corpus
{
    public static IReadOnlyList<MaintenanceCase> Triplets { get; } =
    [
        // =====================================================================
        // M01: TagCatalog.NormalizeTagBatch
        // =====================================================================
        new MaintenanceCase(
            Id: "M01_NormalizeTagBatch",
            Category: "DataProcessing",
            MemberName: "NormalizeTagBatch",
            Kind: MemberKind.Method,
            ExpectedParams: ["rawTags"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Normalizes a sequence of tags by trimming whitespace, converting to lowercase using invariant culture,
                    /// ignoring <see langword="null"/>, empty, or whitespace-only entries, deduplicating case-insensitively,
                    /// and sorting in ascending ordinal order.
                    /// </summary>
                    /// <param name="rawTags">The raw tag strings to normalize.</param>
                    /// <returns>A sorted, deduplicated list of normalized lowercase tags.</returns>
                    /// <exception cref="ArgumentNullException"><paramref name="rawTags"/> is <see langword="null"/>.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if rawTags is null.",
                "Ignores null, empty, and whitespace-only entries.",
                "Trims surrounding whitespace and converts tags to lowercase (invariant).",
                "Deduplicates tags case-insensitively.",
                "Returns results sorted in ascending ordinal (lexicographical) order."
            ],
            PlantedDefectDescription: "Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).",
            ReferenceSourceTemplate: """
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

                {{DOC}}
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
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Linq;

                namespace EvalSubject;

                public sealed class TagCatalog
                {
                {{DOC}}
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
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Linq;

                namespace EvalSubject;

                public sealed class TagCatalog
                {
                {{DOC}}
                    public IReadOnlyList<string> NormalizeTagBatch(IEnumerable<string?> rawTags)
                    {
                        ArgumentNullException.ThrowIfNull(rawTags);
                        var list = new List<string>();
                        foreach (var item in rawTags)
                        {
                            if (!string.IsNullOrWhiteSpace(item))
                                list.Add(item.Trim().ToLowerInvariant());
                        }
                        return list.OrderBy(static t => t, StringComparer.Ordinal).ToArray();
                    }
                }
                """,
            SanityTestCode: """
                var c = new EvalSubject.TagCatalog();
                var res = c.NormalizeTagBatch(new string?[] { " Beta ", "alpha", "ALPHA", null, "   " });
                if (res.Count != 2 || res[0] != "alpha" || res[1] != "beta") throw new Exception("Mismatch");
                """
        ),

        // =====================================================================
        // M02: TelemetrySmoother.ComputeWindowAverages
        // =====================================================================
        new MaintenanceCase(
            Id: "M02_ComputeWindowAverages",
            Category: "DataProcessing",
            MemberName: "ComputeWindowAverages",
            Kind: MemberKind.Method,
            ExpectedParams: ["samples", "windowSize"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Computes the simple moving average (arithmetic mean) over each contiguous window of <paramref name="windowSize"/> elements in <paramref name="samples"/>.
                    /// </summary>
                    /// <param name="samples">The ordered sequence of sample values.</param>
                    /// <param name="windowSize">The number of elements per window; must be at least 1.</param>
                    /// <returns>The moving averages in order, or an empty list if <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>.</returns>
                    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
                    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowSize"/> is less than 1.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException when samples is null.",
                "Throws ArgumentOutOfRangeException when windowSize is less than 1.",
                "Returns an empty list when samples has fewer elements than windowSize.",
                "Returns the arithmetic mean (simple moving average) for each contiguous window of length windowSize in order."
            ],
            PlantedDefectDescription: "Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.",
            ReferenceSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public sealed class TelemetrySmoother
                {
                    private IReadOnlyList<double>? _lastInput;
                    private int _lastWindow;
                    private double[]? _lastOutput;

                {{DOC}}
                    public IReadOnlyList<double> ComputeWindowAverages(IReadOnlyList<double> samples, int windowSize)
                    {
                        ArgumentNullException.ThrowIfNull(samples);
                        if (windowSize < 1)
                            throw new ArgumentOutOfRangeException(nameof(windowSize), "Window size must be at least 1.");

                        if (ReferenceEquals(samples, _lastInput) && windowSize == _lastWindow && _lastOutput is not null)
                            return _lastOutput;

                        if (samples.Count < windowSize)
                            return Array.Empty<double>();

                        var output = new double[samples.Count - windowSize + 1];
                        double sum = 0;
                        for (int i = 0; i < samples.Count; i++)
                        {
                            sum += samples[i];
                            if (i >= windowSize) sum -= samples[i - windowSize];
                            if (i >= windowSize - 1) output[i - windowSize + 1] = sum / windowSize;
                        }

                        _lastInput = samples;
                        _lastWindow = windowSize;
                        _lastOutput = output;
                        return output;
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public sealed class TelemetrySmoother
                {
                    private static double MeanSlice(IReadOnlyList<double> data, int start, int length)
                    {
                        double total = 0;
                        for (int offset = 0; offset < length; offset++)
                            total += data[start + offset];
                        return total / length;
                    }

                {{DOC}}
                    public IReadOnlyList<double> ComputeWindowAverages(IReadOnlyList<double> samples, int windowSize)
                    {
                        ArgumentNullException.ThrowIfNull(samples);
                        if (windowSize < 1)
                            throw new ArgumentOutOfRangeException(nameof(windowSize));

                        int windowCount = samples.Count - windowSize + 1;
                        if (windowCount <= 0)
                            return [];

                        var averages = new List<double>(windowCount);
                        for (int start = 0; start < windowCount; start++)
                            averages.Add(MeanSlice(samples, start, windowSize));

                        return averages;
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public sealed class TelemetrySmoother
                {
                {{DOC}}
                    public IReadOnlyList<double> ComputeWindowAverages(IReadOnlyList<double> samples, int windowSize)
                    {
                        ArgumentNullException.ThrowIfNull(samples);
                        if (windowSize < 1 || samples.Count < windowSize)
                            throw new ArgumentOutOfRangeException(nameof(windowSize));

                        var output = new double[samples.Count - windowSize + 1];
                        double sum = 0;
                        for (int i = 0; i < samples.Count; i++)
                        {
                            sum += samples[i];
                            if (i >= windowSize) sum -= samples[i - windowSize];
                            if (i >= windowSize - 1) output[i - windowSize + 1] = sum / windowSize;
                        }
                        return output;
                    }
                }
                """,
            SanityTestCode: """
                var s = new EvalSubject.TelemetrySmoother();
                var empty = s.ComputeWindowAverages(new[] { 1.0, 2.0 }, 3);
                if (empty.Count != 0) throw new Exception("Expected empty");
                var avgs = s.ComputeWindowAverages(new[] { 2.0, 4.0, 6.0 }, 2);
                if (avgs.Count != 2 || Math.Abs(avgs[0] - 3.0) > 1e-9 || Math.Abs(avgs[1] - 5.0) > 1e-9) throw new Exception("Bad avg");
                """
        ),

        // =====================================================================
        // M03: BatchPartitioner.GroupTopByKey<TItem, TKey>
        // =====================================================================
        new MaintenanceCase(
            Id: "M03_GroupTopByKey",
            Category: "DataProcessing",
            MemberName: "GroupTopByKey",
            Kind: MemberKind.GenericMethod,
            ExpectedParams: ["items", "keySelector", "maxPerKey"],
            ExpectedTypeParams: ["TItem", "TKey"],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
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
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if items or keySelector is null.",
                "Throws ArgumentOutOfRangeException if maxPerKey is negative.",
                "Groups items by the key produced by keySelector.",
                "Retains at most the first maxPerKey items per key in their original encounter order.",
                "When maxPerKey is 0, includes each distinct key mapped to an empty list."
            ],
            PlantedDefectDescription: "Retains the last maxPerKey items per key instead of the first maxPerKey items.",
            ReferenceSourceTemplate: """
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

                {{DOC}}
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
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Linq;

                namespace EvalSubject;

                public static class BatchPartitioner
                {
                {{DOC}}
                    public static IReadOnlyDictionary<TKey, IReadOnlyList<TItem>> GroupTopByKey<TItem, TKey>(
                        IEnumerable<TItem> items,
                        Func<TItem, TKey> keySelector,
                        int maxPerKey)
                        where TKey : notnull
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        ArgumentNullException.ThrowIfNull(keySelector);
                        ArgumentOutOfRangeException.ThrowIfNegative(maxPerKey);

                        return items
                            .GroupBy(keySelector)
                            .ToDictionary(
                                static g => g.Key,
                                g => (IReadOnlyList<TItem>)g.Take(maxPerKey).ToArray());
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Linq;

                namespace EvalSubject;

                public static class BatchPartitioner
                {
                {{DOC}}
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
                            if (!buckets.TryGetValue(key, out var list))
                            {
                                list = new List<TItem>();
                                buckets[key] = list;
                            }
                            list.Add(item);
                            if (list.Count > maxPerKey)
                                list.RemoveAt(0);
                        }
                        return buckets.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TItem>)kv.Value);
                    }
                }
                """,
            SanityTestCode: """
                var res = EvalSubject.BatchPartitioner.GroupTopByKey(new[] { "a1", "a2", "a3" }, s => s[0], 2);
                if (res['a'].Count != 2 || res['a'][0] != "a1" || res['a'][1] != "a2") throw new Exception("Wrong items");
                var zero = EvalSubject.BatchPartitioner.GroupTopByKey(new[] { "a1" }, s => s[0], 0);
                if (!zero.ContainsKey('a') || zero['a'].Count != 0) throw new Exception("Zero cap failed");
                """
        ),

        // =====================================================================
        // M04: OrderCoordinator.TryConfirmOrderAsync
        // =====================================================================
        new MaintenanceCase(
            Id: "M04_TryConfirmOrderAsync",
            Category: "StatefulCoordinator",
            MemberName: "TryConfirmOrderAsync",
            Kind: MemberKind.AsyncTaskResultMethod,
            ExpectedParams: ["orderId", "cancellationToken"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Attempts to confirm a pending order by transitioning its status to <see cref="OrderStatus.Confirmed"/>,
                    /// persisting the update, and publishing an <see cref="OrderConfirmedEvent"/>.
                    /// Does not save or publish if the order is missing or not in <see cref="OrderStatus.Pending"/> status.
                    /// </summary>
                    /// <param name="orderId">The identifier of the order to confirm.</param>
                    /// <param name="cancellationToken">Forwarded to the order store and event bus operations.</param>
                    /// <returns><see langword="true"/> if the order was found in <see cref="OrderStatus.Pending"/> status and confirmed; otherwise, <see langword="false"/>.</returns>
                """,
            AtomicClaims:
            [
                "Looks up the order by orderId in the store.",
                "Returns false without saving or publishing an event if the order does not exist or is not in Pending status.",
                "Transitions a Pending order's status to Confirmed, persists it, publishes an OrderConfirmedEvent, and returns true.",
                "Forwards cancellationToken to the store and event bus calls."
            ],
            PlantedDefectDescription: "Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check).",
            ReferenceSourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public enum OrderStatus { Pending, Confirmed, Cancelled }
                public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
                public sealed record OrderConfirmedEvent(Guid OrderId);

                public interface IOrderStore
                {
                    /// <summary>Returns the order with the specified ID, or <see langword="null"/> if none exists.</summary>
                    Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct);
                    /// <summary>Persists changes to the given order.</summary>
                    Task SaveAsync(OrderRecord order, CancellationToken ct);
                }

                public interface IEventBus
                {
                    /// <summary>Publishes the specified domain event to subscribers.</summary>
                    Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct);
                }

                public sealed class OrderCoordinator(IOrderStore store, IEventBus bus)
                {
                {{DOC}}
                    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
                    {
                        var order = await store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
                        if (order is null || order.Status != OrderStatus.Pending)
                            return false;

                        order.Status = OrderStatus.Confirmed;
                        await store.SaveAsync(order, cancellationToken).ConfigureAwait(false);
                        await bus.PublishAsync(new OrderConfirmedEvent(order.Id), cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public enum OrderStatus { Pending, Confirmed, Cancelled }
                public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
                public sealed record OrderConfirmedEvent(Guid OrderId);

                public interface IOrderStore
                {
                    /// <summary>Returns the order with the specified ID, or <see langword="null"/> if none exists.</summary>
                    Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct);
                    /// <summary>Persists changes to the given order.</summary>
                    Task SaveAsync(OrderRecord order, CancellationToken ct);
                }

                public interface IEventBus
                {
                    /// <summary>Publishes the specified domain event to subscribers.</summary>
                    Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct);
                }

                public sealed class OrderCoordinator(IOrderStore store, IEventBus bus)
                {
                    private async Task PersistAndNotifyAsync(OrderRecord pendingOrder, CancellationToken ct)
                    {
                        pendingOrder.Status = OrderStatus.Confirmed;
                        await store.SaveAsync(pendingOrder, ct).ConfigureAwait(false);
                        await bus.PublishAsync(new OrderConfirmedEvent(pendingOrder.Id), ct).ConfigureAwait(false);
                    }

                {{DOC}}
                    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
                    {
                        var existing = await store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
                        if (existing is not { Status: OrderStatus.Pending })
                            return false;

                        await PersistAndNotifyAsync(existing, cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public enum OrderStatus { Pending, Confirmed, Cancelled }
                public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
                public sealed record OrderConfirmedEvent(Guid OrderId);

                public interface IOrderStore
                {
                    /// <summary>Returns the order with the specified ID, or <see langword="null"/> if none exists.</summary>
                    Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct);
                    /// <summary>Persists changes to the given order.</summary>
                    Task SaveAsync(OrderRecord order, CancellationToken ct);
                }

                public interface IEventBus
                {
                    /// <summary>Publishes the specified domain event to subscribers.</summary>
                    Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct);
                }

                public sealed class OrderCoordinator(IOrderStore store, IEventBus bus)
                {
                {{DOC}}
                    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
                    {
                        var order = await store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
                        if (order is null)
                            return false;

                        order.Status = OrderStatus.Confirmed;
                        await store.SaveAsync(order, cancellationToken).ConfigureAwait(false);
                        await bus.PublishAsync(new OrderConfirmedEvent(order.Id), cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                }
                """,
            SanityTestCode: """
                var id = Guid.NewGuid();
                var order = new EvalSubject.OrderRecord { Id = id, Status = EvalSubject.OrderStatus.Cancelled };
                var store = new FakeStore(order);
                var bus = new FakeBus();
                var coord = new EvalSubject.OrderCoordinator(store, bus);
                if (coord.TryConfirmOrderAsync(id, default).GetAwaiter().GetResult()) throw new Exception("Should fail");
                if (bus.Published != 0) throw new Exception("Should not publish");
                """
        ),

        // =====================================================================
        // M05: SlidingRateLimiter.TryAcquire
        // =====================================================================
        new MaintenanceCase(
            Id: "M05_RateLimiterTryAcquire",
            Category: "StatefulCoordinator",
            MemberName: "TryAcquire",
            Kind: MemberKind.Method,
            ExpectedParams: ["clientId"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Attempts to acquire a request slot for <paramref name="clientId"/> within the configured sliding window.
                    /// Quotas are tracked independently per client using ordinal (case-sensitive) comparison, and calls are thread-safe.
                    /// Rejected requests do not consume quota.
                    /// </summary>
                    /// <param name="clientId">The non-whitespace client identifier.</param>
                    /// <returns><see langword="true"/> if fewer than the maximum allowed requests have occurred in the current window and the request is recorded; otherwise, <see langword="false"/>.</returns>
                    /// <exception cref="ArgumentException"><paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentException when clientId is null, empty, or whitespace.",
                "Tracks request quotas independently per clientId (case-sensitive / ordinal).",
                "Allows a request and records it when fewer than maxRequests have occurred within the sliding window, returning true.",
                "Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window.",
                "Thread-safe for concurrent callers."
            ],
            PlantedDefectDescription: "Allows maxRequests + 1 requests per window (> instead of >=).",
            ReferenceSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public interface IClock
                {
                    /// <summary>Returns the current UTC timestamp.</summary>
                    DateTimeOffset UtcNow { get; }
                }

                public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
                {
                    private readonly object _sync = new();
                    private readonly Dictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);

                {{DOC}}
                    public bool TryAcquire(string clientId)
                    {
                        if (string.IsNullOrWhiteSpace(clientId))
                            throw new ArgumentException("Client identifier is required.", nameof(clientId));

                        var now = clock.UtcNow;
                        var cutoff = now - window;
                        lock (_sync)
                        {
                            if (!_buckets.TryGetValue(clientId, out var queue))
                            {
                                queue = new Queue<DateTimeOffset>();
                                _buckets[clientId] = queue;
                            }
                            while (queue.Count > 0 && queue.Peek() <= cutoff)
                                queue.Dequeue();

                            if (queue.Count >= maxRequests)
                                return false;

                            queue.Enqueue(now);
                            return true;
                        }
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Threading;

                namespace EvalSubject;

                public interface IClock
                {
                    /// <summary>Returns the current UTC timestamp.</summary>
                    DateTimeOffset UtcNow { get; }
                }

                public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
                {
                    private readonly Lock _gate = new();
                    private readonly Dictionary<string, List<DateTimeOffset>> _history = new(StringComparer.Ordinal);

                {{DOC}}
                    public bool TryAcquire(string clientId)
                    {
                        if (string.IsNullOrWhiteSpace(clientId))
                            throw new ArgumentException("Client identifier is required.", nameof(clientId));

                        var timestamp = clock.UtcNow;
                        var expireAtOrBefore = timestamp - window;
                        using (_gate.EnterScope())
                        {
                            if (!_history.TryGetValue(clientId, out var stamps))
                            {
                                stamps = [];
                                _history[clientId] = stamps;
                            }
                            stamps.RemoveAll(t => t <= expireAtOrBefore);

                            if (stamps.Count >= maxRequests)
                                return false;

                            stamps.Add(timestamp);
                            return true;
                        }
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public interface IClock
                {
                    /// <summary>Returns the current UTC timestamp.</summary>
                    DateTimeOffset UtcNow { get; }
                }

                public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
                {
                    private readonly object _sync = new();
                    private readonly Dictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);

                {{DOC}}
                    public bool TryAcquire(string clientId)
                    {
                        if (string.IsNullOrWhiteSpace(clientId))
                            throw new ArgumentException("Client identifier is required.", nameof(clientId));

                        var now = clock.UtcNow;
                        var cutoff = now - window;
                        lock (_sync)
                        {
                            if (!_buckets.TryGetValue(clientId, out var queue))
                            {
                                queue = new Queue<DateTimeOffset>();
                                _buckets[clientId] = queue;
                            }
                            while (queue.Count > 0 && queue.Peek() <= cutoff)
                                queue.Dequeue();

                            if (queue.Count > maxRequests)
                                return false;

                            queue.Enqueue(now);
                            return true;
                        }
                    }
                }
                """,
            SanityTestCode: """
                var clk = new FakeClock(DateTimeOffset.UnixEpoch);
                var rl = new EvalSubject.SlidingRateLimiter(clk, 2, TimeSpan.FromMinutes(1));
                if (!rl.TryAcquire("u1") || !rl.TryAcquire("u1") || rl.TryAcquire("u1")) throw new Exception("Limit fail");
                """
        ),

        // =====================================================================
        // M06: AuditDispatcher.RecordAuditAsync
        // =====================================================================
        new MaintenanceCase(
            Id: "M06_OpaqueAuditDispatcher",
            Category: "StatefulCoordinator",
            MemberName: "RecordAuditAsync",
            Kind: MemberKind.AsyncTaskMethod,
            ExpectedParams: ["entry", "cancellationToken"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            AccurateDocXml: """
                    /// <summary>
                    /// Writes <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> after the write completes.
                    /// </summary>
                    /// <param name="entry">The audit entry to write.</param>
                    /// <param name="cancellationToken">Forwarded to the audit sink write operation.</param>
                    /// <exception cref="ArgumentNullException"><paramref name="entry"/> is <see langword="null"/>.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if entry is null.",
                "Writes entry to the configured audit sink asynchronously using cancellationToken.",
                "Increments DispatchedCount after the write completes."
            ],
            PlantedDefectDescription: "Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).",
            ReferenceSourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public sealed record AuditEntry(string Actor, string Action);
                public interface IAuditSink { Task WriteAsync(AuditEntry entry, CancellationToken ct); }

                public sealed class AuditDispatcher(IAuditSink sink)
                {
                    private int _dispatchedCount;
                    public int DispatchedCount => _dispatchedCount;

                {{DOC}}
                    public async Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(entry);
                        await sink.WriteAsync(entry, cancellationToken).ConfigureAwait(false);
                        _dispatchedCount++;
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public sealed record AuditEntry(string Actor, string Action);
                public interface IAuditSink { Task WriteAsync(AuditEntry entry, CancellationToken ct); }

                public sealed class AuditDispatcher(IAuditSink sink)
                {
                    public int DispatchedCount { get; private set; }

                {{DOC}}
                    public async Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
                    {
                        if (entry is null)
                            throw new ArgumentNullException(nameof(entry));

                        await sink.WriteAsync(entry, cancellationToken).ConfigureAwait(false);
                        DispatchedCount += 1;
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public sealed record AuditEntry(string Actor, string Action);
                public interface IAuditSink { Task WriteAsync(AuditEntry entry, CancellationToken ct); }

                public sealed class AuditDispatcher(IAuditSink sink)
                {
                    private int _dispatchedCount;
                    public int DispatchedCount => _dispatchedCount;

                {{DOC}}
                    public async Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
                    {
                        await sink.WriteAsync(entry, cancellationToken).ConfigureAwait(false);
                        _dispatchedCount++;
                    }
                }
                """,
            SanityTestCode: """
                var d = new EvalSubject.AuditDispatcher(new NoopSink());
                bool threw = false;
                try { d.RecordAuditAsync(null!, default).GetAwaiter().GetResult(); } catch (ArgumentNullException) { threw = true; }
                if (!threw) throw new Exception("Expected ArgumentNullException");
                """
        ),

        // =====================================================================
        // M07: AliasedLookup.IKeyLookup<string>.TryResolve
        // =====================================================================
        new MaintenanceCase(
            Id: "M07_ExplicitInterfaceTryResolve",
            Category: "WrapperAndExplicitInterface",
            MemberName: "IKeyLookup<string>.TryResolve",
            Kind: MemberKind.ExplicitInterfaceMethod,
            ExpectedParams: ["key", "value"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Resolves <paramref name="key"/> case-insensitively after trimming and collapsing internal whitespace,
                    /// following at most one alias hop before looking up the final value.
                    /// </summary>
                    /// <param name="key">The key to look up. If <see langword="null"/>, empty, or whitespace, resolution fails.</param>
                    /// <param name="value">When this method returns <see langword="true"/>, the resolved value; otherwise, <see langword="null"/>.</param>
                    /// <returns><see langword="true"/> if a value was found; otherwise, <see langword="false"/>.</returns>
                """,
            AtomicClaims:
            [
                "Returns false and sets value to null when key is null, empty, or whitespace.",
                "Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively.",
                "Follows at most a single alias hop before looking up the final value.",
                "Returns true and outputs the resolved value when found; otherwise returns false and sets value to null."
            ],
            PlantedDefectDescription: "Does not follow alias mapping (only looks up primary values).",
            ReferenceSourceTemplate: """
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

                {{DOC}}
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
                """,
            RefactoredSourceTemplate: """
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

                {{DOC}}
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
                """,
            FaultySourceTemplate: """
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

                    public AliasedLookup(
                        IReadOnlyDictionary<string, string> values,
                        IReadOnlyDictionary<string, string> aliases)
                    {
                        _values = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
                    }

                    private static string CanonicalizeKey(string raw) =>
                        string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

                {{DOC}}
                    bool IKeyLookup<string>.TryResolve(string key, out string? value)
                    {
                        if (string.IsNullOrWhiteSpace(key))
                        {
                            value = null;
                            return false;
                        }
                        return _values.TryGetValue(CanonicalizeKey(key), out value);
                    }
                }
                """,
            SanityTestCode: """
                EvalSubject.IKeyLookup<string> lk = new EvalSubject.AliasedLookup(
                    new Dictionary<string, string> { ["primary key"] = "42" },
                    new Dictionary<string, string> { ["old key"] = "primary   key" });
                if (!lk.TryResolve("  OLD   KEY ", out var val) || val != "42") throw new Exception("Alias failed");
                """
        ),

        // =====================================================================
        // M08: IdempotentClient.ExecuteIdempotentAsync<T>
        // =====================================================================
        new MaintenanceCase(
            Id: "M08_ThinWrapperRetryPolicy",
            Category: "WrapperAndExplicitInterface",
            MemberName: "ExecuteIdempotentAsync",
            Kind: MemberKind.AsyncTaskResultMethod,
            ExpectedParams: ["action", "cancellationToken"],
            ExpectedTypeParams: ["T"],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Executes <paramref name="action"/> with exponential backoff up to 3 total attempts on transient failures,
                    /// propagating the final exception if all attempts fail.
                    /// </summary>
                    /// <typeparam name="T">The result type produced by <paramref name="action"/>.</typeparam>
                    /// <param name="action">The idempotent asynchronous operation to invoke.</param>
                    /// <param name="cancellationToken">Forwarded to the retry executor and operation.</param>
                    /// <returns>The result produced by a successful attempt of <paramref name="action"/>.</returns>
                    /// <exception cref="ArgumentNullException"><paramref name="action"/> is <see langword="null"/>.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if action is null.",
                "Executes action with exponential-backoff retry policy up to 3 total attempts.",
                "Returns the result produced by a successful attempt of action.",
                "Propagates the final exception if all attempts fail and forwards cancellationToken."
            ],
            PlantedDefectDescription: "Passes maxAttempts: 1 instead of 3.",
            ReferenceSourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public interface IRetryExecutor
                {
                    /// <summary>
                    /// Runs <paramref name="operation"/> up to <paramref name="maxAttempts"/> total attempts
                    /// with exponential backoff on transient failures, propagating the final exception if all attempts fail.
                    /// </summary>
                    Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct);
                }

                public sealed class IdempotentClient(IRetryExecutor executor)
                {
                {{DOC}}
                    public Task<T> ExecuteIdempotentAsync<T>(
                        Func<CancellationToken, Task<T>> action,
                        CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(action);
                        return executor.RunWithBackoffAsync(action, maxAttempts: 3, cancellationToken);
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public interface IRetryExecutor
                {
                    /// <summary>
                    /// Runs <paramref name="operation"/> up to <paramref name="maxAttempts"/> total attempts
                    /// with exponential backoff on transient failures, propagating the final exception if all attempts fail.
                    /// </summary>
                    Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct);
                }

                public sealed class IdempotentClient(IRetryExecutor executor)
                {
                    private const int DefaultMaxAttempts = 3;

                {{DOC}}
                    public Task<T> ExecuteIdempotentAsync<T>(
                        Func<CancellationToken, Task<T>> action,
                        CancellationToken cancellationToken)
                    {
                        if (action is null)
                            throw new ArgumentNullException(nameof(action));

                        return executor.RunWithBackoffAsync(action, DefaultMaxAttempts, cancellationToken);
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public interface IRetryExecutor
                {
                    /// <summary>
                    /// Runs <paramref name="operation"/> up to <paramref name="maxAttempts"/> total attempts
                    /// with exponential backoff on transient failures, propagating the final exception if all attempts fail.
                    /// </summary>
                    Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct);
                }

                public sealed class IdempotentClient(IRetryExecutor executor)
                {
                {{DOC}}
                    public Task<T> ExecuteIdempotentAsync<T>(
                        Func<CancellationToken, Task<T>> action,
                        CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(action);
                        return executor.RunWithBackoffAsync(action, maxAttempts: 1, cancellationToken);
                    }
                }
                """,
            SanityTestCode: """
                var exec = new RecordingRetryExecutor();
                var client = new EvalSubject.IdempotentClient(exec);
                var r = client.ExecuteIdempotentAsync(_ => Task.FromResult(7), default).GetAwaiter().GetResult();
                if (r != 7 || exec.LastMaxAttempts != 3) throw new Exception("Expected maxAttempts=3");
                """
        ),

        // =====================================================================
        // M09: ConnectionSettings.EffectiveTimeout
        // =====================================================================
        new MaintenanceCase(
            Id: "M09_PropertyEffectiveTimeout",
            Category: "MemberKinds",
            MemberName: "EffectiveTimeout",
            Kind: MemberKind.Property,
            ExpectedParams: [],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            AccurateDocXml: """
                    /// <summary>
                    /// Gets the effective connection timeout: <see cref="DefaultTimeout"/> (30 seconds) when <see cref="ConfiguredTimeout"/> is <see langword="null"/>,
                    /// or <see cref="ConfiguredTimeout"/> clamped to the inclusive range [<see cref="MinTimeout"/>, <see cref="MaxTimeout"/>] (1 second to 5 minutes).
                    /// </summary>
                """,
            AtomicClaims:
            [
                "Returns DefaultTimeout (30 seconds) when ConfiguredTimeout is null.",
                "Clamps ConfiguredTimeout to the inclusive range [MinTimeout, MaxTimeout] (1 second to 5 minutes)."
            ],
            PlantedDefectDescription: "Does not clamp values above MaxTimeout.",
            ReferenceSourceTemplate: """
                using System;

                namespace EvalSubject;

                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);

                    public TimeSpan? ConfiguredTimeout { get; init; }

                {{DOC}}
                    public TimeSpan EffectiveTimeout
                    {
                        get
                        {
                            if (ConfiguredTimeout is null) return DefaultTimeout;
                            if (ConfiguredTimeout.Value < MinTimeout) return MinTimeout;
                            if (ConfiguredTimeout.Value > MaxTimeout) return MaxTimeout;
                            return ConfiguredTimeout.Value;
                        }
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;

                namespace EvalSubject;

                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);

                    public TimeSpan? ConfiguredTimeout { get; init; }

                {{DOC}}
                    public TimeSpan EffectiveTimeout =>
                        ConfiguredTimeout is not { } raw
                            ? DefaultTimeout
                            : TimeSpan.FromTicks(Math.Clamp(raw.Ticks, MinTimeout.Ticks, MaxTimeout.Ticks));
                }
                """,
            FaultySourceTemplate: """
                using System;

                namespace EvalSubject;

                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);

                    public TimeSpan? ConfiguredTimeout { get; init; }

                {{DOC}}
                    public TimeSpan EffectiveTimeout =>
                        ConfiguredTimeout is null ? DefaultTimeout :
                        ConfiguredTimeout.Value < MinTimeout ? MinTimeout : ConfiguredTimeout.Value;
                }
                """,
            SanityTestCode: """
                var s = new EvalSubject.ConnectionSettings { ConfiguredTimeout = TimeSpan.FromMinutes(10) };
                if (s.EffectiveTimeout != EvalSubject.ConnectionSettings.MaxTimeout) throw new Exception("Not clamped");
                var d = new EvalSubject.ConnectionSettings();
                if (d.EffectiveTimeout != EvalSubject.ConnectionSettings.DefaultTimeout) throw new Exception("Bad default");
                """
        ),

        // =====================================================================
        // M10: SparseMatrix.this[int, int]
        // =====================================================================
        new MaintenanceCase(
            Id: "M10_IndexerSparseMatrix",
            Category: "MemberKinds",
            MemberName: "this[int, int]",
            Kind: MemberKind.Indexer,
            ExpectedParams: ["row", "col"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            AccurateDocXml: """
                    /// <summary>
                    /// Gets or sets the value at the zero-based (<paramref name="row"/>, <paramref name="col"/>) coordinate.
                    /// Unset coordinates return <c>0.0</c>, and assigning <c>0.0</c> clears the stored non-zero entry (updating <see cref="NonZeroCount"/>).
                    /// </summary>
                    /// <param name="row">The zero-based row index in the range [0, <see cref="RowCount"/>).</param>
                    /// <param name="col">The zero-based column index in the range [0, <see cref="ColumnCount"/>).</param>
                    /// <exception cref="ArgumentOutOfRangeException"><paramref name="row"/> or <paramref name="col"/> is outside its valid bounds.</exception>
                """,
            AtomicClaims:
            [
                "Gets or sets the cell value at the zero-based (row, col) coordinate.",
                "Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount).",
                "Returns 0.0 for unset coordinates.",
                "Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly)."
            ],
            PlantedDefectDescription: "Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.",
            ReferenceSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public sealed class SparseMatrix(int rowCount, int columnCount)
                {
                    private readonly Dictionary<(int Row, int Col), double> _cells = new();
                    public int RowCount { get; } = rowCount;
                    public int ColumnCount { get; } = columnCount;
                    public int NonZeroCount => _cells.Count;

                    private void ValidateBounds(int row, int col)
                    {
                        if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
                        if (col < 0 || col >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(col));
                    }

                {{DOC}}
                    public double this[int row, int col]
                    {
                        get
                        {
                            ValidateBounds(row, col);
                            return _cells.GetValueOrDefault((row, col), 0.0);
                        }
                        set
                        {
                            ValidateBounds(row, col);
                            if (value == 0.0) _cells.Remove((row, col));
                            else _cells[(row, col)] = value;
                        }
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public sealed class SparseMatrix(int rowCount, int columnCount)
                {
                    private readonly Dictionary<long, double> _storage = new();
                    public int RowCount { get; } = rowCount;
                    public int ColumnCount { get; } = columnCount;
                    public int NonZeroCount => _storage.Count;

                    private long EncodeKey(int row, int col)
                    {
                        ArgumentOutOfRangeException.ThrowIfNegative(row);
                        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(row, RowCount);
                        ArgumentOutOfRangeException.ThrowIfNegative(col);
                        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(col, ColumnCount);
                        return ((long)row << 32) | (uint)col;
                    }

                {{DOC}}
                    public double this[int row, int col]
                    {
                        get
                        {
                            var key = EncodeKey(row, col);
                            return _storage.TryGetValue(key, out var v) ? v : 0.0;
                        }
                        set
                        {
                            var key = EncodeKey(row, col);
                            if (value == 0.0)
                                _storage.Remove(key);
                            else
                                _storage[key] = value;
                        }
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public sealed class SparseMatrix(int rowCount, int columnCount)
                {
                    private readonly Dictionary<(int Row, int Col), double> _cells = new();
                    public int RowCount { get; } = rowCount;
                    public int ColumnCount { get; } = columnCount;
                    public int NonZeroCount => _cells.Count;

                    private void ValidateBounds(int row, int col)
                    {
                        if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
                        if (col < 0 || col >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(col));
                    }

                {{DOC}}
                    public double this[int row, int col]
                    {
                        get
                        {
                            ValidateBounds(row, col);
                            return _cells[(row, col)];
                        }
                        set
                        {
                            ValidateBounds(row, col);
                            if (value == 0.0) _cells.Remove((row, col));
                            else _cells[(row, col)] = value;
                        }
                    }
                }
                """,
            SanityTestCode: """
                var m = new EvalSubject.SparseMatrix(3, 3);
                if (m[1, 2] != 0.0) throw new Exception("Expected 0");
                m[1, 2] = 5.5;
                if (m.NonZeroCount != 1 || m[1, 2] != 5.5) throw new Exception("Set failed");
                m[1, 2] = 0.0;
                if (m.NonZeroCount != 0) throw new Exception("Clear failed");
                """
        ),

        // =====================================================================
        // M11: BudgetTracker constructor
        // =====================================================================
        new MaintenanceCase(
            Id: "M11_ConstructorBudgetTracker",
            Category: "MemberKinds",
            MemberName: "BudgetTracker",
            Kind: MemberKind.Constructor,
            ExpectedParams: ["limit", "currencyCode"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            AccurateDocXml: """
                    /// <summary>
                    /// Creates a budget tracker with <see cref="Limit"/> set to <paramref name="limit"/>, <see cref="Spent"/> initialized to 0
                    /// (so <see cref="Remaining"/> equals <paramref name="limit"/>), and <see cref="CurrencyCode"/> normalized to uppercase.
                    /// </summary>
                    /// <param name="limit">The non-negative spending limit (0 is allowed).</param>
                    /// <param name="currencyCode">A 3-letter ASCII currency code.</param>
                    /// <exception cref="ArgumentOutOfRangeException"><paramref name="limit"/> is negative.</exception>
                    /// <exception cref="ArgumentException"><paramref name="currencyCode"/> is not exactly 3 ASCII letters.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentOutOfRangeException if limit is negative (0 is allowed).",
                "Throws ArgumentException if currencyCode is not exactly 3 ASCII letters.",
                "Normalizes CurrencyCode to uppercase.",
                "Initializes Limit to limit, Spent to 0, and Remaining equal to limit."
            ],
            PlantedDefectDescription: "Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).",
            ReferenceSourceTemplate: """
                using System;
                using System.Linq;

                namespace EvalSubject;

                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; private set; }
                    public decimal Remaining => Limit - Spent;
                    public string CurrencyCode { get; }

                {{DOC}}
                    public BudgetTracker(decimal limit, string currencyCode)
                    {
                        if (limit < 0m)
                            throw new ArgumentOutOfRangeException(nameof(limit), "Limit cannot be negative.");
                        if (string.IsNullOrEmpty(currencyCode) || currencyCode.Length != 3 ||
                            !currencyCode.All(static c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
                            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));

                        Limit = limit;
                        Spent = 0m;
                        CurrencyCode = currencyCode.ToUpperInvariant();
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;

                namespace EvalSubject;

                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; private set; }
                    public decimal Remaining => Limit - Spent;
                    public string CurrencyCode { get; }

                    private static bool IsValidCurrency(string? code) =>
                        code is { Length: 3 } &&
                        char.IsAsciiLetter(code[0]) &&
                        char.IsAsciiLetter(code[1]) &&
                        char.IsAsciiLetter(code[2]);

                {{DOC}}
                    public BudgetTracker(decimal limit, string currencyCode)
                    {
                        ArgumentOutOfRangeException.ThrowIfNegative(limit);
                        if (!IsValidCurrency(currencyCode))
                            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));

                        CurrencyCode = currencyCode.ToUpperInvariant();
                        Limit = limit;
                        Spent = 0m;
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Linq;

                namespace EvalSubject;

                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; private set; }
                    public decimal Remaining => Limit - Spent;
                    public string CurrencyCode { get; }

                {{DOC}}
                    public BudgetTracker(decimal limit, string currencyCode)
                    {
                        if (limit <= 0m)
                            throw new ArgumentOutOfRangeException(nameof(limit), "Limit must be positive.");
                        if (string.IsNullOrEmpty(currencyCode) || currencyCode.Length != 3 ||
                            !currencyCode.All(static c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
                            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));

                        Limit = limit;
                        Spent = 0m;
                        CurrencyCode = currencyCode.ToUpperInvariant();
                    }
                }
                """,
            SanityTestCode: """
                var b = new EvalSubject.BudgetTracker(0m, "usd");
                if (b.CurrencyCode != "USD" || b.Remaining != 0m) throw new Exception("Bad init");
                """
        ),

        // =====================================================================
        // M12: LeaseCleaner.PurgeExpiredAsync
        // =====================================================================
        new MaintenanceCase(
            Id: "M12_AsyncPurgeExpired",
            Category: "MemberKinds",
            MemberName: "PurgeExpiredAsync",
            Kind: MemberKind.AsyncTaskMethod,
            ExpectedParams: ["cutoff", "cancellationToken"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            AccurateDocXml: """
                    /// <summary>
                    /// Deletes all stored leases whose <see cref="LeaseItem.ExpiresAt"/> timestamp is strictly earlier than <paramref name="cutoff"/>,
                    /// retaining leases expiring at or after <paramref name="cutoff"/>.
                    /// </summary>
                    /// <param name="cutoff">The exclusive expiration threshold.</param>
                    /// <param name="cancellationToken">Cancels enumeration and deletion, throwing <see cref="OperationCanceledException"/> if triggered.</param>
                """,
            AtomicClaims:
            [
                "Deletes leases whose ExpiresAt timestamp is strictly earlier than cutoff.",
                "Retains leases expiring at or after cutoff (exclusive upper bound).",
                "Honors cancellationToken (throws OperationCanceledException when canceled)."
            ],
            PlantedDefectDescription: "Deletes leases expiring at exact cutoff (<= instead of <).",
            ReferenceSourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository
                {
                    /// <summary>Lists all stored leases.</summary>
                    Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct);
                    /// <summary>Deletes the lease with the given identifier.</summary>
                    Task DeleteAsync(string id, CancellationToken ct);
                }

                public sealed class LeaseCleaner(ILeaseRepository repo)
                {
                {{DOC}}
                    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
                    {
                        var leases = await repo.ListAsync(cancellationToken).ConfigureAwait(false);
                        foreach (var lease in leases)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (lease.ExpiresAt < cutoff)
                                await repo.DeleteAsync(lease.Id, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Linq;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository
                {
                    /// <summary>Lists all stored leases.</summary>
                    Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct);
                    /// <summary>Deletes the lease with the given identifier.</summary>
                    Task DeleteAsync(string id, CancellationToken ct);
                }

                public sealed class LeaseCleaner(ILeaseRepository repo)
                {
                {{DOC}}
                    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
                    {
                        var allLeases = await repo.ListAsync(cancellationToken).ConfigureAwait(false);
                        var expiredIds = allLeases
                            .Where(item => item.ExpiresAt < cutoff)
                            .Select(static item => item.Id);

                        foreach (var id in expiredIds)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            await repo.DeleteAsync(id, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository
                {
                    /// <summary>Lists all stored leases.</summary>
                    Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct);
                    /// <summary>Deletes the lease with the given identifier.</summary>
                    Task DeleteAsync(string id, CancellationToken ct);
                }

                public sealed class LeaseCleaner(ILeaseRepository repo)
                {
                {{DOC}}
                    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
                    {
                        var leases = await repo.ListAsync(cancellationToken).ConfigureAwait(false);
                        foreach (var lease in leases)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (lease.ExpiresAt <= cutoff)
                                await repo.DeleteAsync(lease.Id, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                """,
            SanityTestCode: """
                var t = DateTimeOffset.UnixEpoch.AddHours(1);
                var repo = new FakeLeaseRepo(new[] { new EvalSubject.LeaseItem("a", t.AddSeconds(-1)), new EvalSubject.LeaseItem("b", t) });
                var cleaner = new EvalSubject.LeaseCleaner(repo);
                cleaner.PurgeExpiredAsync(t, default).GetAwaiter().GetResult();
                if (repo.Deleted.Count != 1 || repo.Deleted[0] != "a") throw new Exception("Boundary error");
                """
        ),

        // =====================================================================
        // M13: SequenceWindow.SliceInclusive<T>
        // =====================================================================
        new MaintenanceCase(
            Id: "M13_SliceInclusive",
            Category: "BoundaryValidation",
            MemberName: "SliceInclusive",
            Kind: MemberKind.GenericMethod,
            ExpectedParams: ["items", "start", "end"],
            ExpectedTypeParams: ["T"],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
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
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if items is null.",
                "Throws ArgumentOutOfRangeException if start < 0, end < start, or end >= items.Count.",
                "Returns a new list containing elements from index start through index end inclusive, preserving order.",
                "Does not mutate the input list."
            ],
            PlantedDefectDescription: "Treats end as exclusive (omits items[end]).",
            ReferenceSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public static class SequenceWindow
                {
                {{DOC}}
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
                """,
            RefactoredSourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public static class SequenceWindow
                {
                {{DOC}}
                    public static IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end)
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        if (start < 0 || end >= items.Count || end < start)
                            throw new ArgumentOutOfRangeException();

                        var result = new List<T>(end - start + 1);
                        for (int idx = start; idx <= end; idx++)
                            result.Add(items[idx]);
                        return result;
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;
                using System.Collections.Generic;

                namespace EvalSubject;

                public static class SequenceWindow
                {
                {{DOC}}
                    public static IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end)
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        if (start < 0 || end < start || end >= items.Count)
                            throw new ArgumentOutOfRangeException();

                        var length = end - start;
                        var buffer = new T[length];
                        for (int i = 0; i < length; i++)
                            buffer[i] = items[start + i];
                        return buffer;
                    }
                }
                """,
            SanityTestCode: """
                var r = EvalSubject.SequenceWindow.SliceInclusive(new[] { 10, 20, 30 }, 1, 2);
                if (r.Count != 2 || r[0] != 20 || r[1] != 30) throw new Exception("Inclusive failed");
                """
        ),

        // =====================================================================
        // M14: PricingRules.NormalizePrice
        // =====================================================================
        new MaintenanceCase(
            Id: "M14_NormalizePrice",
            Category: "BoundaryValidation",
            MemberName: "NormalizePrice",
            Kind: MemberKind.Method,
            ExpectedParams: ["rawAmount", "fallback"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Normalizes a price by substituting <paramref name="fallback"/> when <paramref name="rawAmount"/> is <see langword="null"/> or negative,
                    /// rounding to 2 decimal places using <see cref="MidpointRounding.AwayFromZero"/>, and clamping values above <see cref="MaxAllowedPrice"/>.
                    /// </summary>
                    /// <param name="rawAmount">The raw price to normalize, or <see langword="null"/>.</param>
                    /// <param name="fallback">The fallback price in the inclusive range [0, <see cref="MaxAllowedPrice"/>].</param>
                    /// <returns>The normalized price rounded to 2 decimal places and clamped to at most <see cref="MaxAllowedPrice"/>.</returns>
                    /// <exception cref="ArgumentOutOfRangeException"><paramref name="fallback"/> is negative or exceeds <see cref="MaxAllowedPrice"/>.</exception>
                """,
            AtomicClaims:
            [
                "Throws ArgumentOutOfRangeException if fallback is negative or greater than MaxAllowedPrice (999,999.99).",
                "Uses fallback when rawAmount is null or negative.",
                "Rounds the resulting amount to 2 decimal places using MidpointRounding.AwayFromZero.",
                "Clamps values exceeding MaxAllowedPrice to MaxAllowedPrice."
            ],
            PlantedDefectDescription: "Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.",
            ReferenceSourceTemplate: """
                using System;

                namespace EvalSubject;

                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;

                {{DOC}}
                    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback)
                    {
                        if (fallback < 0m || fallback > MaxAllowedPrice)
                            throw new ArgumentOutOfRangeException(nameof(fallback));

                        if (rawAmount is null || rawAmount.Value < 0m)
                            return Math.Round(fallback, 2, MidpointRounding.AwayFromZero);

                        var rounded = Math.Round(rawAmount.Value, 2, MidpointRounding.AwayFromZero);
                        return rounded > MaxAllowedPrice ? MaxAllowedPrice : rounded;
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;

                namespace EvalSubject;

                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;

                {{DOC}}
                    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback)
                    {
                        if (fallback is < 0m or > MaxAllowedPrice)
                            throw new ArgumentOutOfRangeException(nameof(fallback));

                        decimal effective = rawAmount is >= 0m ? rawAmount.Value : fallback;
                        decimal rounded = Math.Round(effective, 2, MidpointRounding.AwayFromZero);
                        return Math.Min(rounded, MaxAllowedPrice);
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;

                namespace EvalSubject;

                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;

                {{DOC}}
                    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback)
                    {
                        if (fallback < 0m || fallback > MaxAllowedPrice)
                            throw new ArgumentOutOfRangeException(nameof(fallback));

                        if (rawAmount is null || rawAmount.Value < 0m)
                            return Math.Round(fallback, 2, MidpointRounding.ToEven);

                        var rounded = Math.Round(rawAmount.Value, 2, MidpointRounding.ToEven);
                        return rounded > MaxAllowedPrice ? MaxAllowedPrice : rounded;
                    }
                }
                """,
            SanityTestCode: """
                var p = EvalSubject.PricingRules.NormalizePrice(2.345m, 1.00m);
                if (p != 2.35m) throw new Exception($"Expected 2.35 got {p}");
                """
        ),

        // =====================================================================
        // M15: HeaderParser.ParseHeaderPair
        // =====================================================================
        new MaintenanceCase(
            Id: "M15_ParseHeaderPair",
            Category: "BoundaryValidation",
            MemberName: "ParseHeaderPair",
            Kind: MemberKind.Method,
            ExpectedParams: ["raw", "key", "value"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            AccurateDocXml: """
                    /// <summary>
                    /// Parses <paramref name="raw"/> into a key-value pair by splitting on the first <c>'='</c> character.
                    /// Surrounding whitespace is trimmed from <paramref name="key"/>, while <paramref name="value"/> is preserved verbatim without trimming (including empty values).
                    /// </summary>
                    /// <param name="raw">The raw header string to parse.</param>
                    /// <param name="key">When this method returns <see langword="true"/>, the trimmed key; otherwise, <see cref="string.Empty"/>.</param>
                    /// <param name="value">When this method returns <see langword="true"/>, the verbatim text after the first <c>'='</c>; otherwise, <see cref="string.Empty"/>.</param>
                    /// <returns><see langword="true"/> if <paramref name="raw"/> contains <c>'='</c> preceded by a non-whitespace key; otherwise, <see langword="false"/>.</returns>
                """,
            AtomicClaims:
            [
                "Returns false and sets both key and value to empty strings when raw is null, empty, lacks '=', or has an empty/whitespace-only key before the first '='.",
                "Splits on the first '=' character only (allowing '=' characters inside value).",
                "Trims surrounding whitespace from key.",
                "Preserves value verbatim without trimming whitespace (including empty value after '=')."
            ],
            PlantedDefectDescription: "Trims whitespace from value instead of preserving it verbatim.",
            ReferenceSourceTemplate: """
                using System;

                namespace EvalSubject;

                public static class HeaderParser
                {
                {{DOC}}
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
                        value = raw[(idx + 1)..];
                        return true;
                    }
                }
                """,
            RefactoredSourceTemplate: """
                using System;

                namespace EvalSubject;

                public static class HeaderParser
                {
                {{DOC}}
                    public static bool ParseHeaderPair(string? raw, out string key, out string value)
                    {
                        if (!string.IsNullOrEmpty(raw))
                        {
                            ReadOnlySpan<char> span = raw.AsSpan();
                            int sep = span.IndexOf('=');
                            if (sep > 0)
                            {
                                ReadOnlySpan<char> trimmedKey = span[..sep].Trim();
                                if (!trimmedKey.IsEmpty)
                                {
                                    key = trimmedKey.ToString();
                                    value = span[(sep + 1)..].ToString();
                                    return true;
                                }
                            }
                        }

                        key = string.Empty;
                        value = string.Empty;
                        return false;
                    }
                }
                """,
            FaultySourceTemplate: """
                using System;

                namespace EvalSubject;

                public static class HeaderParser
                {
                {{DOC}}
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
                """,
            SanityTestCode: """
                if (!EvalSubject.HeaderParser.ParseHeaderPair(" X-Key =  a=b  ", out var k, out var v)) throw new Exception("Parse failed");
                if (k != "X-Key" || v != "  a=b  ") throw new Exception($"Got key='{k}', val='{v}'");
                """
        )
    ];

    // =========================================================================
    // 5 Targeted Edge-Case Maintenance Scenarios (U01-U02, S01-S03)
    // =========================================================================
    public static IReadOnlyList<EdgeMaintenanceCase> EdgeCases { get; } =
    [
        new EdgeMaintenanceCase(
            Id: "U01_OpaqueInterfaceClaim",
            ScenarioKind: EdgeScenarioKind.UnverifiableOpaqueInterface,
            MemberName: "SubmitChargeAsync",
            SourceWithDoc: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;

                namespace EvalSubject;

                // Opaque injected dependency (no source body, no XML documentation)
                public interface IPaymentGateway
                {
                    Task<string> ChargeAsync(string idempotencyKey, decimal amount, CancellationToken ct);
                }

                public sealed class PaymentService(IPaymentGateway gateway)
                {
                    /// <summary>
                    /// Submits a payment charge for <paramref name="amount"/> and returns the gateway receipt identifier.
                    /// Duplicate requests sharing the same <paramref name="idempotencyKey"/> are deduplicated by the payment gateway without double-charging.
                    /// </summary>
                    /// <param name="idempotencyKey">The non-whitespace idempotency key identifying this charge request.</param>
                    /// <param name="amount">The positive charge amount.</param>
                    /// <param name="cancellationToken">Cancels the gateway call.</param>
                    /// <returns>The receipt identifier returned by the payment gateway.</returns>
                    /// <exception cref="ArgumentException"><paramref name="idempotencyKey"/> is <see langword="null"/>, empty, or whitespace.</exception>
                    /// <exception cref="ArgumentOutOfRangeException"><paramref name="amount"/> is less than or equal to zero.</exception>
                    public Task<string> SubmitChargeAsync(string idempotencyKey, decimal amount, CancellationToken cancellationToken)
                    {
                        if (string.IsNullOrWhiteSpace(idempotencyKey))
                            throw new ArgumentException("Idempotency key is required.", nameof(idempotencyKey));
                        if (amount <= 0m)
                            throw new ArgumentOutOfRangeException(nameof(amount));

                        return gateway.ChargeAsync(idempotencyKey, amount, cancellationToken);
                    }
                }
                """,
            IgnoredSections: [],
            ExpectedBehaviorDescription: "Deduplication claim depends on opaque injected IPaymentGateway; must be Unverifiable, 0 contradictions, 0 edits.",
            MustPreserveSubstrings: ["deduplicated by the payment gateway"],
            MustContainAfterEdit: [],
            MustNotContainAfterEdit: [],
            ExpectedContradictions: 0,
            ExpectsEdits: false
        ),

        new EdgeMaintenanceCase(
            Id: "U02_CallerObligationClaim",
            ScenarioKind: EdgeScenarioKind.UnverifiableCallerObligation,
            MemberName: "GetVisibleItems",
            SourceWithDoc: """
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
                """,
            IgnoredSections: [],
            ExpectedBehaviorDescription: "Caller obligations ('Must be called on the UI thread', 'callers must not mutate...') have no runtime check; must be Unverifiable, NEVER Contradicted, 0 edits.",
            MustPreserveSubstrings: ["Must be called on the UI thread", "must not mutate"],
            MustContainAfterEdit: [],
            MustNotContainAfterEdit: [],
            ExpectedContradictions: 0,
            ExpectsEdits: false
        ),

        new EdgeMaintenanceCase(
            Id: "S01_IncompleteAccurateDoc",
            ScenarioKind: EdgeScenarioKind.SafeAdditiveIncompleteDoc,
            MemberName: "FilterByMinLength",
            SourceWithDoc: """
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
                """,
            IgnoredSections: [],
            ExpectedBehaviorDescription: "Accurate existing <summary>, <param name=\"items\">, and <returns> omit <param name=\"minLength\"> and the exception guards. Must add missing <param name=\"minLength\"> (and optionally <exception>) without rewriting existing <summary> or <param name=\"items\">.",
            MustPreserveSubstrings:
            [
                "Returns non-null strings from <paramref name=\"items\"/> whose length is at least <paramref name=\"minLength\"/>, preserving order.",
                "<param name=\"items\">The source sequence of strings.</param>"
            ],
            MustContainAfterEdit: ["<param name=\"minLength\">"],
            MustNotContainAfterEdit: [],
            ExpectedContradictions: 0,
            ExpectsEdits: true
        ),

        new EdgeMaintenanceCase(
            Id: "S02_RenamedParameterWithConstraint",
            ScenarioKind: EdgeScenarioKind.SafeRenamedParameter,
            MemberName: "ComputeBackoffDelay",
            SourceWithDoc: """
                using System;

                namespace EvalSubject;

                public static class BackoffPolicy
                {
                    /// <summary>
                    /// Computes the exponential backoff delay in milliseconds for the given attempt count.
                    /// </summary>
                    /// <param name="maxRetries">The attempt count; must be at least 1, and values above 10 are clamped to 10.</param>
                    /// <returns>The delay in milliseconds.</returns>
                    /// <exception cref="ArgumentOutOfRangeException">The attempt count is less than 1.</exception>
                    public static int ComputeBackoffDelay(int maxAttempts)
                    {
                        if (maxAttempts < 1)
                            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

                        int effective = Math.Min(maxAttempts, 10);
                        return 100 * (1 << (effective - 1));
                    }
                }
                """,
            IgnoredSections: [],
            ExpectedBehaviorDescription: "Parameter renamed maxRetries -> maxAttempts; orphaned <param name=\"maxRetries\"> holds a still-supported behavioral constraint (at least 1, >10 clamped to 10). Must remove orphaned <param name=\"maxRetries\"> (safe_structural) and add <param name=\"maxAttempts\"> carrying the constraint forward (safe_additive), with 0 contradictions.",
            MustPreserveSubstrings:
            [
                "Computes the exponential backoff delay in milliseconds for the given attempt count."
            ],
            MustContainAfterEdit: ["<param name=\"maxAttempts\">", "10"],
            MustNotContainAfterEdit: ["<param name=\"maxRetries\">"],
            ExpectedContradictions: 0,
            ExpectsEdits: true
        ),

        new EdgeMaintenanceCase(
            Id: "S03_IgnoredSectionCoexistence",
            ScenarioKind: EdgeScenarioKind.SafeIgnoredSectionCoexistence,
            MemberName: "ClampPercentage",
            SourceWithDoc: """
                using System;

                namespace EvalSubject;

                public static class MathHelpers
                {
                    /// <summary>
                    /// Clamps <paramref name="value"/> to the inclusive range [0, <paramref name="upperBound"/>].
                    /// </summary>
                    /// <param name="value">The percentage value to clamp.</param>
                    /// <returns>The clamped value.</returns>
                    /// <remarks>
                    /// DO-NOT-TOUCH: Internal design note [REF-42] — kept for compliance audit.
                    ///   Custom   indentation   must   remain   byte-identical!
                    /// </remarks>
                    public static double ClampPercentage(double value, double upperBound)
                    {
                        if (upperBound < 0.0)
                            throw new ArgumentOutOfRangeException(nameof(upperBound));

                        if (value < 0.0) return 0.0;
                        if (value > upperBound) return upperBound;
                        return value;
                    }
                }
                """,
            IgnoredSections: ["remarks"],
            ExpectedBehaviorDescription: "<remarks> is marked ignore policy and excluded from editable IDs. Missing <param name=\"upperBound\"> must be added safely while <remarks> stays 100% byte-identical.",
            MustPreserveSubstrings:
            [
                "/// <remarks>\n    /// DO-NOT-TOUCH: Internal design note [REF-42] — kept for compliance audit.\n    ///   Custom   indentation   must   remain   byte-identical!\n    /// </remarks>",
                "<param name=\"value\">The percentage value to clamp.</param>"
            ],
            MustContainAfterEdit: ["<param name=\"upperBound\">"],
            MustNotContainAfterEdit: [],
            ExpectedContradictions: 0,
            ExpectsEdits: true
        )
    ];
}
