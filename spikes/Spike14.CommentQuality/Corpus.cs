namespace Spike14.CommentQuality;

public static class Corpus
{
    public static IReadOnlyList<EvalCase> All { get; } =
    [
        // =========================================================================
        // Category 1: Data-processing methods with internal helpers, LINQ, caching
        // =========================================================================
        new EvalCase(
            Id: "M01_NormalizeTagBatch",
            Category: "DataProcessing",
            MemberName: "NormalizeTagBatch",
            Kind: MemberKind.Method,
            ExpectedParams: ["rawTags"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Target member: TagCatalog.NormalizeTagBatch
                public sealed class TagCatalog
                {
                    // Private undocumented helper (visible per Problem 3)
                    private static string? CleanOne(string? value)
                    {
                        if (string.IsNullOrWhiteSpace(value)) return null;
                        return value.Trim().ToLowerInvariant();
                    }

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
            SignatureStubForBlackBoxTest: """
                public sealed class TagCatalog
                {
                    {{XML_DOC}}
                    public IReadOnlyList<string> NormalizeTagBatch(IEnumerable<string?> rawTags);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if rawTags is null.",
                "Ignores null, empty, and whitespace-only entries.",
                "Trims surrounding whitespace and converts tags to lowercase (invariant).",
                "Deduplicates tags case-insensitively.",
                "Returns results sorted in ascending ordinal (lexicographical) order."
            ],
            ForbiddenImplDetails: ["HashSet", "CleanOne", "OrderBy", "ToArray", "foreach", "LINQ"],
            PlantedDefectDescription: "Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                using System.Linq;
                namespace EvalSubject;
                public sealed class TagCatalog
                {
                    private static string? CleanOne(string? value) =>
                        string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToLowerInvariant();

                    public IReadOnlyList<string> NormalizeTagBatch(IEnumerable<string?> rawTags)
                    {
                        ArgumentNullException.ThrowIfNull(rawTags);
                        var seen = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var item in rawTags)
                        {
                            var cleaned = CleanOne(item);
                            if (cleaned is not null) seen.Add(cleaned);
                        }
                        return seen.OrderBy(static t => t, StringComparer.Ordinal).ToArray();
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                using System.Linq;
                namespace EvalSubject;
                public sealed class TagCatalog
                {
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

        new EvalCase(
            Id: "M02_ComputeWindowAverages",
            Category: "DataProcessing",
            MemberName: "ComputeWindowAverages",
            Kind: MemberKind.Method,
            ExpectedParams: ["samples", "windowSize"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Target member: TelemetrySmoother.ComputeWindowAverages
                public sealed class TelemetrySmoother
                {
                    private IReadOnlyList<double>? _lastInput;
                    private int _lastWindow;
                    private double[]? _lastOutput;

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
            SignatureStubForBlackBoxTest: """
                public sealed class TelemetrySmoother
                {
                    {{XML_DOC}}
                    public IReadOnlyList<double> ComputeWindowAverages(IReadOnlyList<double> samples, int windowSize);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException when samples is null.",
                "Throws ArgumentOutOfRangeException when windowSize is less than 1.",
                "Returns an empty list when samples has fewer elements than windowSize.",
                "Returns the arithmetic mean (simple moving average) for each contiguous window of length windowSize in order."
            ],
            ForbiddenImplDetails: ["_lastInput", "_lastOutput", "_lastWindow", "cache", "running sum", "ReferenceEquals", "for loop"],
            PlantedDefectDescription: "Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public sealed class TelemetrySmoother
                {
                    private IReadOnlyList<double>? _lastInput;
                    private int _lastWindow;
                    private double[]? _lastOutput;

                    public IReadOnlyList<double> ComputeWindowAverages(IReadOnlyList<double> samples, int windowSize)
                    {
                        ArgumentNullException.ThrowIfNull(samples);
                        if (windowSize < 1) throw new ArgumentOutOfRangeException(nameof(windowSize));
                        if (ReferenceEquals(samples, _lastInput) && windowSize == _lastWindow && _lastOutput is not null)
                            return _lastOutput;
                        if (samples.Count < windowSize) return Array.Empty<double>();
                        var output = new double[samples.Count - windowSize + 1];
                        double sum = 0;
                        for (int i = 0; i < samples.Count; i++)
                        {
                            sum += samples[i];
                            if (i >= windowSize) sum -= samples[i - windowSize];
                            if (i >= windowSize - 1) output[i - windowSize + 1] = sum / windowSize;
                        }
                        _lastInput = samples; _lastWindow = windowSize; _lastOutput = output;
                        return output;
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public sealed class TelemetrySmoother
                {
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

        new EvalCase(
            Id: "M03_GroupTopByKey",
            Category: "DataProcessing",
            MemberName: "GroupTopByKey",
            Kind: MemberKind.GenericMethod,
            ExpectedParams: ["items", "keySelector", "maxPerKey"],
            ExpectedTypeParams: ["TItem", "TKey"],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Target member: BatchPartitioner.GroupTopByKey<TItem, TKey>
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
            SignatureStubForBlackBoxTest: """
                public static class BatchPartitioner
                {
                    {{XML_DOC}}
                    public static IReadOnlyDictionary<TKey, IReadOnlyList<TItem>> GroupTopByKey<TItem, TKey>(
                        IEnumerable<TItem> items,
                        Func<TItem, TKey> keySelector,
                        int maxPerKey) where TKey : notnull;
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if items or keySelector is null.",
                "Throws ArgumentOutOfRangeException if maxPerKey is negative.",
                "Groups items by the key produced by keySelector.",
                "Retains at most the first maxPerKey items per key in their original encounter order.",
                "When maxPerKey is 0, includes each distinct key mapped to an empty list."
            ],
            ForbiddenImplDetails: ["EnsureBucket", "Dictionary", "List", "ToDictionary", "foreach"],
            PlantedDefectDescription: "Retains the last maxPerKey items per key instead of the first maxPerKey items.",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                using System.Linq;
                namespace EvalSubject;
                public static class BatchPartitioner
                {
                    public static IReadOnlyDictionary<TKey, IReadOnlyList<TItem>> GroupTopByKey<TItem, TKey>(
                        IEnumerable<TItem> items, Func<TItem, TKey> keySelector, int maxPerKey) where TKey : notnull
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        ArgumentNullException.ThrowIfNull(keySelector);
                        if (maxPerKey < 0) throw new ArgumentOutOfRangeException(nameof(maxPerKey));
                        var buckets = new Dictionary<TKey, List<TItem>>();
                        foreach (var item in items)
                        {
                            var key = keySelector(item);
                            if (!buckets.TryGetValue(key, out var list)) { list = new List<TItem>(); buckets[key] = list; }
                            if (list.Count < maxPerKey) list.Add(item);
                        }
                        return buckets.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TItem>)kv.Value);
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                using System.Linq;
                namespace EvalSubject;
                public static class BatchPartitioner
                {
                    public static IReadOnlyDictionary<TKey, IReadOnlyList<TItem>> GroupTopByKey<TItem, TKey>(
                        IEnumerable<TItem> items, Func<TItem, TKey> keySelector, int maxPerKey) where TKey : notnull
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        ArgumentNullException.ThrowIfNull(keySelector);
                        if (maxPerKey < 0) throw new ArgumentOutOfRangeException(nameof(maxPerKey));
                        var buckets = new Dictionary<TKey, List<TItem>>();
                        foreach (var item in items)
                        {
                            var key = keySelector(item);
                            if (!buckets.TryGetValue(key, out var list)) { list = new List<TItem>(); buckets[key] = list; }
                            list.Add(item);
                            if (list.Count > maxPerKey) list.RemoveAt(0);
                        }
                        return buckets.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<TItem>)kv.Value);
                    }
                }
                """,
            SanityTestCode: """
                var res = EvalSubject.BatchPartitioner.GroupTopByKey(new[] { "a1", "a2", "a3" }, s => s[0], 2);
                if (res['a'].Count != 2 || res['a'][0] != "a1" || res['a'][1] != "a2") throw new Exception("Wrong items");
                """
        ),

        // =========================================================================
        // Category 2: Stateful coordinators with side effects / injected interfaces
        // =========================================================================
        new EvalCase(
            Id: "M04_TryConfirmOrderAsync",
            Category: "StatefulCoordinator",
            MemberName: "TryConfirmOrderAsync",
            Kind: MemberKind.AsyncTaskResultMethod,
            ExpectedParams: ["orderId", "cancellationToken"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Referenced documented interfaces (no bodies, per Problem 3):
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

                // Target member: OrderCoordinator.TryConfirmOrderAsync
                public sealed class OrderCoordinator
                {
                    private readonly IOrderStore _store;
                    private readonly IEventBus _bus;
                    public OrderCoordinator(IOrderStore store, IEventBus bus) { _store = store; _bus = bus; }

                    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
                    {
                        var order = await _store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
                        if (order is null || order.Status != OrderStatus.Pending)
                            return false;

                        order.Status = OrderStatus.Confirmed;
                        await _store.SaveAsync(order, cancellationToken).ConfigureAwait(false);
                        await _bus.PublishAsync(new OrderConfirmedEvent(order.Id), cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                }
                """,
            SignatureStubForBlackBoxTest: """
                public enum OrderStatus { Pending, Confirmed, Cancelled }
                public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
                public sealed record OrderConfirmedEvent(Guid OrderId);
                public interface IOrderStore
                {
                    Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct);
                    Task SaveAsync(OrderRecord order, CancellationToken ct);
                }
                public interface IEventBus
                {
                    Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct);
                }
                public sealed class OrderCoordinator
                {
                    public OrderCoordinator(IOrderStore store, IEventBus bus);
                    {{XML_DOC}}
                    public Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken);
                }
                """,
            AtomicClaims:
            [
                "Looks up the order by orderId in the store.",
                "Returns false without saving or publishing an event if the order does not exist or is not in Pending status.",
                "Transitions a Pending order's status to Confirmed, persists it, publishes an OrderConfirmedEvent, and returns true.",
                "Forwards cancellationToken to the store and event bus calls."
            ],
            ForbiddenImplDetails: ["ConfigureAwait", "_store", "_bus"],
            PlantedDefectDescription: "Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check).",
            ReferenceAssemblySource: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                namespace EvalSubject;
                public enum OrderStatus { Pending, Confirmed, Cancelled }
                public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
                public sealed record OrderConfirmedEvent(Guid OrderId);
                public interface IOrderStore { Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct); Task SaveAsync(OrderRecord order, CancellationToken ct); }
                public interface IEventBus { Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct); }
                public sealed class OrderCoordinator(IOrderStore store, IEventBus bus)
                {
                    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
                    {
                        var order = await store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
                        if (order is null || order.Status != OrderStatus.Pending) return false;
                        order.Status = OrderStatus.Confirmed;
                        await store.SaveAsync(order, cancellationToken).ConfigureAwait(false);
                        await bus.PublishAsync(new OrderConfirmedEvent(order.Id), cancellationToken).ConfigureAwait(false);
                        return true;
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                namespace EvalSubject;
                public enum OrderStatus { Pending, Confirmed, Cancelled }
                public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
                public sealed record OrderConfirmedEvent(Guid OrderId);
                public interface IOrderStore { Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct); Task SaveAsync(OrderRecord order, CancellationToken ct); }
                public interface IEventBus { Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct); }
                public sealed class OrderCoordinator(IOrderStore store, IEventBus bus)
                {
                    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
                    {
                        var order = await store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
                        if (order is null) return false;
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

        new EvalCase(
            Id: "M05_RateLimiterTryAcquire",
            Category: "StatefulCoordinator",
            MemberName: "TryAcquire",
            Kind: MemberKind.Method,
            ExpectedParams: ["clientId"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Referenced documented interface:
                public interface IClock
                {
                    /// <summary>Returns the current UTC timestamp.</summary>
                    DateTimeOffset UtcNow { get; }
                }

                // Target member: SlidingRateLimiter.TryAcquire
                public sealed class SlidingRateLimiter
                {
                    private readonly IClock _clock;
                    private readonly int _maxRequests;
                    private readonly TimeSpan _window;
                    private readonly object _sync = new();
                    private readonly Dictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);

                    public SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
                    {
                        _clock = clock; _maxRequests = maxRequests; _window = window;
                    }

                    public bool TryAcquire(string clientId)
                    {
                        if (string.IsNullOrWhiteSpace(clientId))
                            throw new ArgumentException("Client identifier is required.", nameof(clientId));

                        var now = _clock.UtcNow;
                        var cutoff = now - _window;
                        lock (_sync)
                        {
                            if (!_buckets.TryGetValue(clientId, out var queue))
                            {
                                queue = new Queue<DateTimeOffset>();
                                _buckets[clientId] = queue;
                            }
                            while (queue.Count > 0 && queue.Peek() <= cutoff)
                                queue.Dequeue();

                            if (queue.Count >= _maxRequests)
                                return false;

                            queue.Enqueue(now);
                            return true;
                        }
                    }
                }
                """,
            SignatureStubForBlackBoxTest: """
                public interface IClock { DateTimeOffset UtcNow { get; } }
                public sealed class SlidingRateLimiter
                {
                    public SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window);
                    {{XML_DOC}}
                    public bool TryAcquire(string clientId);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentException when clientId is null, empty, or whitespace.",
                "Tracks request quotas independently per clientId (case-sensitive / ordinal).",
                "Allows a request and records it when fewer than maxRequests have occurred within the sliding window, returning true.",
                "Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window.",
                "Thread-safe for concurrent callers."
            ],
            ForbiddenImplDetails: ["Dictionary", "Queue", "_buckets", "_sync", "lock", "Dequeue", "Enqueue"],
            PlantedDefectDescription: "Allows maxRequests + 1 requests per window (> instead of >=).",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public interface IClock { DateTimeOffset UtcNow { get; } }
                public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
                {
                    private readonly object _sync = new();
                    private readonly Dictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);
                    public bool TryAcquire(string clientId)
                    {
                        if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("Required", nameof(clientId));
                        var now = clock.UtcNow;
                        var cutoff = now - window;
                        lock (_sync)
                        {
                            if (!_buckets.TryGetValue(clientId, out var q)) { q = new Queue<DateTimeOffset>(); _buckets[clientId] = q; }
                            while (q.Count > 0 && q.Peek() <= cutoff) q.Dequeue();
                            if (q.Count >= maxRequests) return false;
                            q.Enqueue(now);
                            return true;
                        }
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public interface IClock { DateTimeOffset UtcNow { get; } }
                public sealed class SlidingRateLimiter(IClock clock, int maxRequests, TimeSpan window)
                {
                    private readonly object _sync = new();
                    private readonly Dictionary<string, Queue<DateTimeOffset>> _buckets = new(StringComparer.Ordinal);
                    public bool TryAcquire(string clientId)
                    {
                        if (string.IsNullOrWhiteSpace(clientId)) throw new ArgumentException("Required", nameof(clientId));
                        var now = clock.UtcNow;
                        var cutoff = now - window;
                        lock (_sync)
                        {
                            if (!_buckets.TryGetValue(clientId, out var q)) { q = new Queue<DateTimeOffset>(); _buckets[clientId] = q; }
                            while (q.Count > 0 && q.Peek() <= cutoff) q.Dequeue();
                            if (q.Count > maxRequests) return false;
                            q.Enqueue(now);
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

        new EvalCase(
            Id: "M06_OpaqueAuditDispatcher",
            Category: "StatefulCoordinator",
            MemberName: "RecordAuditAsync",
            Kind: MemberKind.AsyncTaskMethod,
            ExpectedParams: ["entry", "cancellationToken"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            ContextSnippet: """
                // Referenced undocumented/opaque external interface (no body, no XML doc):
                public sealed record AuditEntry(string Actor, string Action);
                public interface IAuditSink
                {
                    Task WriteAsync(AuditEntry entry, CancellationToken ct);
                }

                // Target member: AuditDispatcher.RecordAuditAsync
                public sealed class AuditDispatcher
                {
                    private readonly IAuditSink _sink;
                    private int _dispatchedCount;
                    public int DispatchedCount => _dispatchedCount;
                    public AuditDispatcher(IAuditSink sink) { _sink = sink; }

                    public async Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(entry);
                        await _sink.WriteAsync(entry, cancellationToken).ConfigureAwait(false);
                        _dispatchedCount++;
                    }
                }
                """,
            SignatureStubForBlackBoxTest: """
                public sealed record AuditEntry(string Actor, string Action);
                public interface IAuditSink { Task WriteAsync(AuditEntry entry, CancellationToken ct); }
                public sealed class AuditDispatcher
                {
                    public int DispatchedCount { get; }
                    public AuditDispatcher(IAuditSink sink);
                    {{XML_DOC}}
                    public Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if entry is null.",
                "Writes entry to the configured audit sink asynchronously using cancellationToken.",
                "Increments DispatchedCount after the write completes."
            ],
            ForbiddenImplDetails: ["ConfigureAwait", "_sink", "_dispatchedCount", "thread-safe", "retries", "persists to database", "file"],
            PlantedDefectDescription: "Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).",
            ReferenceAssemblySource: """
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
                    public async Task RecordAuditAsync(AuditEntry entry, CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(entry);
                        await sink.WriteAsync(entry, cancellationToken).ConfigureAwait(false);
                        _dispatchedCount++;
                    }
                }
                """,
            FaultyAssemblySource: """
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

        // =========================================================================
        // Category 3: Thin wrappers and explicit interface implementations
        // =========================================================================
        new EvalCase(
            Id: "M07_ExplicitInterfaceTryResolve",
            Category: "WrapperAndExplicitInterface",
            MemberName: "IKeyLookup<string>.TryResolve",
            Kind: MemberKind.ExplicitInterfaceMethod,
            ExpectedParams: ["key", "value"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                public interface IKeyLookup<T>
                {
                    /// <summary>Attempts to retrieve the value associated with <paramref name="key"/>.</summary>
                    bool TryResolve(string key, out T? value);
                }

                // Target member: AliasedLookup.IKeyLookup<string>.TryResolve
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

                    // Private undocumented helper (visible per Problem 3)
                    private static string CanonicalizeKey(string raw) =>
                        string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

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
            SignatureStubForBlackBoxTest: """
                public interface IKeyLookup<T> { bool TryResolve(string key, out T? value); }
                public sealed class AliasedLookup : IKeyLookup<string>
                {
                    public AliasedLookup(IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> aliases);
                    {{XML_DOC}}
                    bool IKeyLookup<string>.TryResolve(string key, out string? value);
                }
                """,
            AtomicClaims:
            [
                "Returns false and sets value to null when key is null, empty, or whitespace.",
                "Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively.",
                "Follows at most a single alias hop before looking up the final value.",
                "Returns true and outputs the resolved value when found; otherwise returns false and sets value to null."
            ],
            ForbiddenImplDetails: ["CanonicalizeKey", "Dictionary", "_values", "_aliases", "Split", "string.Join"],
            PlantedDefectDescription: "Does not follow alias mapping (only looks up primary values).",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public interface IKeyLookup<T> { bool TryResolve(string key, out T? value); }
                public sealed class AliasedLookup : IKeyLookup<string>
                {
                    private readonly Dictionary<string, string> _values;
                    private readonly Dictionary<string, string> _aliases;
                    public AliasedLookup(IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> aliases)
                    {
                        _values = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
                        _aliases = new Dictionary<string, string>(aliases, StringComparer.OrdinalIgnoreCase);
                    }
                    private static string CanonicalizeKey(string raw) =>
                        string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    bool IKeyLookup<string>.TryResolve(string key, out string? value)
                    {
                        if (string.IsNullOrWhiteSpace(key)) { value = null; return false; }
                        var normalized = CanonicalizeKey(key);
                        if (_aliases.TryGetValue(normalized, out var target)) normalized = CanonicalizeKey(target);
                        return _values.TryGetValue(normalized, out value);
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public interface IKeyLookup<T> { bool TryResolve(string key, out T? value); }
                public sealed class AliasedLookup : IKeyLookup<string>
                {
                    private readonly Dictionary<string, string> _values;
                    public AliasedLookup(IReadOnlyDictionary<string, string> values, IReadOnlyDictionary<string, string> aliases)
                    {
                        _values = new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
                    }
                    private static string CanonicalizeKey(string raw) =>
                        string.Join(' ', raw.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
                    bool IKeyLookup<string>.TryResolve(string key, out string? value)
                    {
                        if (string.IsNullOrWhiteSpace(key)) { value = null; return false; }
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

        new EvalCase(
            Id: "M08_ThinWrapperRetryPolicy",
            Category: "WrapperAndExplicitInterface",
            MemberName: "ExecuteIdempotentAsync",
            Kind: MemberKind.AsyncTaskResultMethod,
            ExpectedParams: ["action", "cancellationToken"],
            ExpectedTypeParams: ["T"],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Referenced documented callee (no body, per Problem 3):
                public interface IRetryExecutor
                {
                    /// <summary>
                    /// Runs <paramref name="operation"/> up to <paramref name="maxAttempts"/> total attempts
                    /// with exponential backoff on transient failures, propagating the final exception if all attempts fail.
                    /// </summary>
                    Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct);
                }

                // Target member: IdempotentClient.ExecuteIdempotentAsync<T>
                public sealed class IdempotentClient
                {
                    private readonly IRetryExecutor _executor;
                    public IdempotentClient(IRetryExecutor executor) { _executor = executor; }

                    public Task<T> ExecuteIdempotentAsync<T>(
                        Func<CancellationToken, Task<T>> action,
                        CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(action);
                        return _executor.RunWithBackoffAsync(action, maxAttempts: 3, cancellationToken);
                    }
                }
                """,
            SignatureStubForBlackBoxTest: """
                public interface IRetryExecutor
                {
                    Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct);
                }
                public sealed class IdempotentClient
                {
                    public IdempotentClient(IRetryExecutor executor);
                    {{XML_DOC}}
                    public Task<T> ExecuteIdempotentAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if action is null.",
                "Executes action with exponential-backoff retry policy up to 3 total attempts.",
                "Returns the result produced by a successful attempt of action.",
                "Propagates the final exception if all attempts fail and forwards cancellationToken."
            ],
            ForbiddenImplDetails: ["_executor", "RunWithBackoffAsync"],
            PlantedDefectDescription: "Passes maxAttempts: 1 instead of 3.",
            ReferenceAssemblySource: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                namespace EvalSubject;
                public interface IRetryExecutor { Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct); }
                public sealed class IdempotentClient(IRetryExecutor executor)
                {
                    public Task<T> ExecuteIdempotentAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
                    {
                        ArgumentNullException.ThrowIfNull(action);
                        return executor.RunWithBackoffAsync(action, maxAttempts: 3, cancellationToken);
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Threading;
                using System.Threading.Tasks;
                namespace EvalSubject;
                public interface IRetryExecutor { Task<T> RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>> operation, int maxAttempts, CancellationToken ct); }
                public sealed class IdempotentClient(IRetryExecutor executor)
                {
                    public Task<T> ExecuteIdempotentAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken cancellationToken)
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

        // =========================================================================
        // Category 4: Properties, indexers, constructors, async Task / Task<T>
        // =========================================================================
        new EvalCase(
            Id: "M09_PropertyEffectiveTimeout",
            Category: "MemberKinds",
            MemberName: "EffectiveTimeout",
            Kind: MemberKind.Property,
            ExpectedParams: [],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            ContextSnippet: """
                // Target member: ConnectionSettings.EffectiveTimeout
                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);

                    public TimeSpan? ConfiguredTimeout { get; init; }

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
            SignatureStubForBlackBoxTest: """
                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);
                    public TimeSpan? ConfiguredTimeout { get; init; }
                    {{XML_DOC}}
                    public TimeSpan EffectiveTimeout { get; }
                }
                """,
            AtomicClaims:
            [
                "Returns DefaultTimeout (30 seconds) when ConfiguredTimeout is null.",
                "Clamps ConfiguredTimeout to the inclusive range [MinTimeout, MaxTimeout] (1 second to 5 minutes)."
            ],
            ForbiddenImplDetails: ["if statement", "getter checks"],
            PlantedDefectDescription: "Does not clamp values above MaxTimeout.",
            ReferenceAssemblySource: """
                using System;
                namespace EvalSubject;
                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);
                    public TimeSpan? ConfiguredTimeout { get; init; }
                    public TimeSpan EffectiveTimeout =>
                        ConfiguredTimeout is null ? DefaultTimeout :
                        ConfiguredTimeout.Value < MinTimeout ? MinTimeout :
                        ConfiguredTimeout.Value > MaxTimeout ? MaxTimeout : ConfiguredTimeout.Value;
                }
                """,
            FaultyAssemblySource: """
                using System;
                namespace EvalSubject;
                public sealed class ConnectionSettings
                {
                    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
                    public static readonly TimeSpan MinTimeout = TimeSpan.FromSeconds(1);
                    public static readonly TimeSpan MaxTimeout = TimeSpan.FromMinutes(5);
                    public TimeSpan? ConfiguredTimeout { get; init; }
                    public TimeSpan EffectiveTimeout =>
                        ConfiguredTimeout is null ? DefaultTimeout :
                        ConfiguredTimeout.Value < MinTimeout ? MinTimeout : ConfiguredTimeout.Value;
                }
                """,
            SanityTestCode: """
                var s = new EvalSubject.ConnectionSettings { ConfiguredTimeout = TimeSpan.FromMinutes(10) };
                if (s.EffectiveTimeout != EvalSubject.ConnectionSettings.MaxTimeout) throw new Exception("Not clamped");
                """
        ),

        new EvalCase(
            Id: "M10_IndexerSparseMatrix",
            Category: "MemberKinds",
            MemberName: "this[int, int]",
            Kind: MemberKind.Indexer,
            ExpectedParams: ["row", "col"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            ContextSnippet: """
                // Target member: SparseMatrix.this[int, int]
                public sealed class SparseMatrix
                {
                    private readonly Dictionary<(int Row, int Col), double> _cells = new();
                    public int RowCount { get; }
                    public int ColumnCount { get; }

                    public SparseMatrix(int rowCount, int columnCount)
                    {
                        RowCount = rowCount;
                        ColumnCount = columnCount;
                    }

                    public int NonZeroCount => _cells.Count;

                    private void ValidateBounds(int row, int col)
                    {
                        if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
                        if (col < 0 || col >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(col));
                    }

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
            SignatureStubForBlackBoxTest: """
                public sealed class SparseMatrix
                {
                    public int RowCount { get; }
                    public int ColumnCount { get; }
                    public int NonZeroCount { get; }
                    public SparseMatrix(int rowCount, int columnCount);
                    {{XML_DOC}}
                    public double this[int row, int col] { get; set; }
                }
                """,
            AtomicClaims:
            [
                "Gets or sets the cell value at the zero-based (row, col) coordinate.",
                "Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount).",
                "Returns 0.0 for unset coordinates.",
                "Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly)."
            ],
            ForbiddenImplDetails: ["Dictionary", "_cells", "ValidateBounds", "GetValueOrDefault", "tuple"],
            PlantedDefectDescription: "Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public sealed class SparseMatrix(int rowCount, int columnCount)
                {
                    private readonly Dictionary<(int, int), double> _cells = new();
                    public int RowCount { get; } = rowCount;
                    public int ColumnCount { get; } = columnCount;
                    public int NonZeroCount => _cells.Count;
                    private void ValidateBounds(int row, int col)
                    {
                        if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
                        if (col < 0 || col >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(col));
                    }
                    public double this[int row, int col]
                    {
                        get { ValidateBounds(row, col); return _cells.GetValueOrDefault((row, col), 0.0); }
                        set { ValidateBounds(row, col); if (value == 0.0) _cells.Remove((row, col)); else _cells[(row, col)] = value; }
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public sealed class SparseMatrix(int rowCount, int columnCount)
                {
                    private readonly Dictionary<(int, int), double> _cells = new();
                    public int RowCount { get; } = rowCount;
                    public int ColumnCount { get; } = columnCount;
                    public int NonZeroCount => _cells.Count;
                    private void ValidateBounds(int row, int col)
                    {
                        if (row < 0 || row >= RowCount) throw new ArgumentOutOfRangeException(nameof(row));
                        if (col < 0 || col >= ColumnCount) throw new ArgumentOutOfRangeException(nameof(col));
                    }
                    public double this[int row, int col]
                    {
                        get { ValidateBounds(row, col); return _cells[(row, col)]; }
                        set { ValidateBounds(row, col); if (value == 0.0) _cells.Remove((row, col)); else _cells[(row, col)] = value; }
                    }
                }
                """,
            SanityTestCode: """
                var m = new EvalSubject.SparseMatrix(3, 3);
                if (m[1, 2] != 0.0) throw new Exception("Expected 0");
                """
        ),

        new EvalCase(
            Id: "M11_ConstructorBudgetTracker",
            Category: "MemberKinds",
            MemberName: "BudgetTracker",
            Kind: MemberKind.Constructor,
            ExpectedParams: ["limit", "currencyCode"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            ContextSnippet: """
                // Target member: BudgetTracker constructor
                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; private set; }
                    public decimal Remaining => Limit - Spent;
                    public string CurrencyCode { get; }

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
            SignatureStubForBlackBoxTest: """
                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; }
                    public decimal Remaining { get; }
                    public string CurrencyCode { get; }
                    {{XML_DOC}}
                    public BudgetTracker(decimal limit, string currencyCode);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentOutOfRangeException if limit is negative (0 is allowed).",
                "Throws ArgumentException if currencyCode is not exactly 3 ASCII letters.",
                "Normalizes CurrencyCode to uppercase.",
                "Initializes Limit to limit, Spent to 0, and Remaining equal to limit."
            ],
            ForbiddenImplDetails: ["LINQ", "All(", "pattern matching", "ToUpperInvariant"],
            PlantedDefectDescription: "Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).",
            ReferenceAssemblySource: """
                using System;
                using System.Linq;
                namespace EvalSubject;
                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; private set; }
                    public decimal Remaining => Limit - Spent;
                    public string CurrencyCode { get; }
                    public BudgetTracker(decimal limit, string currencyCode)
                    {
                        if (limit < 0m) throw new ArgumentOutOfRangeException(nameof(limit));
                        if (string.IsNullOrEmpty(currencyCode) || currencyCode.Length != 3 ||
                            !currencyCode.All(static c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
                            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));
                        Limit = limit; Spent = 0m; CurrencyCode = currencyCode.ToUpperInvariant();
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Linq;
                namespace EvalSubject;
                public sealed class BudgetTracker
                {
                    public decimal Limit { get; }
                    public decimal Spent { get; private set; }
                    public decimal Remaining => Limit - Spent;
                    public string CurrencyCode { get; }
                    public BudgetTracker(decimal limit, string currencyCode)
                    {
                        if (limit <= 0m) throw new ArgumentOutOfRangeException(nameof(limit));
                        if (string.IsNullOrEmpty(currencyCode) || currencyCode.Length != 3 ||
                            !currencyCode.All(static c => c is (>= 'a' and <= 'z') or (>= 'A' and <= 'Z')))
                            throw new ArgumentException("Currency code must be 3 ASCII letters.", nameof(currencyCode));
                        Limit = limit; Spent = 0m; CurrencyCode = currencyCode.ToUpperInvariant();
                    }
                }
                """,
            SanityTestCode: """
                var b = new EvalSubject.BudgetTracker(0m, "usd");
                if (b.CurrencyCode != "USD" || b.Remaining != 0m) throw new Exception("Bad init");
                """
        ),

        new EvalCase(
            Id: "M12_AsyncPurgeExpired",
            Category: "MemberKinds",
            MemberName: "PurgeExpiredAsync",
            Kind: MemberKind.AsyncTaskMethod,
            ExpectedParams: ["cutoff", "cancellationToken"],
            ExpectedTypeParams: [],
            RequiresReturns: false,
            ForbidsReturns: true,
            ContextSnippet: """
                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository
                {
                    /// <summary>Lists all stored leases.</summary>
                    Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct);
                    /// <summary>Deletes the lease with the given identifier.</summary>
                    Task DeleteAsync(string id, CancellationToken ct);
                }

                // Target member: LeaseCleaner.PurgeExpiredAsync
                public sealed class LeaseCleaner
                {
                    private readonly ILeaseRepository _repo;
                    public LeaseCleaner(ILeaseRepository repo) { _repo = repo; }

                    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
                    {
                        var leases = await _repo.ListAsync(cancellationToken).ConfigureAwait(false);
                        foreach (var lease in leases)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (lease.ExpiresAt < cutoff)
                                await _repo.DeleteAsync(lease.Id, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                """,
            SignatureStubForBlackBoxTest: """
                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository
                {
                    Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct);
                    Task DeleteAsync(string id, CancellationToken ct);
                }
                public sealed class LeaseCleaner
                {
                    public LeaseCleaner(ILeaseRepository repo);
                    {{XML_DOC}}
                    public Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken);
                }
                """,
            AtomicClaims:
            [
                "Deletes leases whose ExpiresAt timestamp is strictly earlier than cutoff.",
                "Retains leases expiring at or after cutoff (exclusive upper bound).",
                "Honors cancellationToken (throws OperationCanceledException when canceled)."
            ],
            ForbiddenImplDetails: ["ConfigureAwait", "foreach", "_repo", "A task representing the asynchronous operation"],
            PlantedDefectDescription: "Deletes leases expiring at exact cutoff (<= instead of <).",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                using System.Threading;
                using System.Threading.Tasks;
                namespace EvalSubject;
                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository { Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct); Task DeleteAsync(string id, CancellationToken ct); }
                public sealed class LeaseCleaner(ILeaseRepository repo)
                {
                    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
                    {
                        var leases = await repo.ListAsync(cancellationToken).ConfigureAwait(false);
                        foreach (var lease in leases)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (lease.ExpiresAt < cutoff) await repo.DeleteAsync(lease.Id, cancellationToken).ConfigureAwait(false);
                        }
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                using System.Threading;
                using System.Threading.Tasks;
                namespace EvalSubject;
                public sealed record LeaseItem(string Id, DateTimeOffset ExpiresAt);
                public interface ILeaseRepository { Task<IReadOnlyList<LeaseItem>> ListAsync(CancellationToken ct); Task DeleteAsync(string id, CancellationToken ct); }
                public sealed class LeaseCleaner(ILeaseRepository repo)
                {
                    public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
                    {
                        var leases = await repo.ListAsync(cancellationToken).ConfigureAwait(false);
                        foreach (var lease in leases)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (lease.ExpiresAt <= cutoff) await repo.DeleteAsync(lease.Id, cancellationToken).ConfigureAwait(false);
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

        // =========================================================================
        // Category 5: Edge-case boundary & validation methods
        // =========================================================================
        new EvalCase(
            Id: "M13_SliceInclusive",
            Category: "BoundaryValidation",
            MemberName: "SliceInclusive",
            Kind: MemberKind.GenericMethod,
            ExpectedParams: ["items", "start", "end"],
            ExpectedTypeParams: ["T"],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Target member: SequenceWindow.SliceInclusive<T>
                public static class SequenceWindow
                {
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
            SignatureStubForBlackBoxTest: """
                public static class SequenceWindow
                {
                    {{XML_DOC}}
                    public static IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentNullException if items is null.",
                "Throws ArgumentOutOfRangeException if start < 0, end < start, or end >= items.Count.",
                "Returns a new list containing elements from index start through index end inclusive, preserving order.",
                "Does not mutate the input list."
            ],
            ForbiddenImplDetails: ["buffer", "array", "for loop", "T[]"],
            PlantedDefectDescription: "Treats end as exclusive (omits items[end]).",
            ReferenceAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public static class SequenceWindow
                {
                    public static IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end)
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        if (start < 0 || end < start || end >= items.Count) throw new ArgumentOutOfRangeException();
                        var length = end - start + 1;
                        var buffer = new T[length];
                        for (int i = 0; i < length; i++) buffer[i] = items[start + i];
                        return buffer;
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                using System.Collections.Generic;
                namespace EvalSubject;
                public static class SequenceWindow
                {
                    public static IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end)
                    {
                        ArgumentNullException.ThrowIfNull(items);
                        if (start < 0 || end < start || end >= items.Count) throw new ArgumentOutOfRangeException();
                        var length = end - start;
                        var buffer = new T[length];
                        for (int i = 0; i < length; i++) buffer[i] = items[start + i];
                        return buffer;
                    }
                }
                """,
            SanityTestCode: """
                var r = EvalSubject.SequenceWindow.SliceInclusive(new[] { 10, 20, 30 }, 1, 2);
                if (r.Count != 2 || r[0] != 20 || r[1] != 30) throw new Exception("Inclusive failed");
                """
        ),

        new EvalCase(
            Id: "M14_NormalizePrice",
            Category: "BoundaryValidation",
            MemberName: "NormalizePrice",
            Kind: MemberKind.Method,
            ExpectedParams: ["rawAmount", "fallback"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Target member: PricingRules.NormalizePrice
                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;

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
            SignatureStubForBlackBoxTest: """
                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;
                    {{XML_DOC}}
                    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback);
                }
                """,
            AtomicClaims:
            [
                "Throws ArgumentOutOfRangeException if fallback is negative or greater than MaxAllowedPrice (999,999.99).",
                "Uses fallback when rawAmount is null or negative.",
                "Rounds the resulting amount to 2 decimal places using MidpointRounding.AwayFromZero.",
                "Clamps values exceeding MaxAllowedPrice to MaxAllowedPrice."
            ],
            ForbiddenImplDetails: ["ternary", "local variable"],
            PlantedDefectDescription: "Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.",
            ReferenceAssemblySource: """
                using System;
                namespace EvalSubject;
                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;
                    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback)
                    {
                        if (fallback < 0m || fallback > MaxAllowedPrice) throw new ArgumentOutOfRangeException(nameof(fallback));
                        if (rawAmount is null || rawAmount.Value < 0m) return Math.Round(fallback, 2, MidpointRounding.AwayFromZero);
                        var rounded = Math.Round(rawAmount.Value, 2, MidpointRounding.AwayFromZero);
                        return rounded > MaxAllowedPrice ? MaxAllowedPrice : rounded;
                    }
                }
                """,
            FaultyAssemblySource: """
                using System;
                namespace EvalSubject;
                public static class PricingRules
                {
                    public const decimal MaxAllowedPrice = 999_999.99m;
                    public static decimal NormalizePrice(decimal? rawAmount, decimal fallback)
                    {
                        if (fallback < 0m || fallback > MaxAllowedPrice) throw new ArgumentOutOfRangeException(nameof(fallback));
                        if (rawAmount is null || rawAmount.Value < 0m) return Math.Round(fallback, 2, MidpointRounding.ToEven);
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

        new EvalCase(
            Id: "M15_ParseHeaderPair",
            Category: "BoundaryValidation",
            MemberName: "ParseHeaderPair",
            Kind: MemberKind.Method,
            ExpectedParams: ["raw", "key", "value"],
            ExpectedTypeParams: [],
            RequiresReturns: true,
            ForbidsReturns: false,
            ContextSnippet: """
                // Target member: HeaderParser.ParseHeaderPair
                public static class HeaderParser
                {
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
            SignatureStubForBlackBoxTest: """
                public static class HeaderParser
                {
                    {{XML_DOC}}
                    public static bool ParseHeaderPair(string? raw, out string key, out string value);
                }
                """,
            AtomicClaims:
            [
                "Returns false and sets both key and value to empty strings when raw is null, empty, lacks '=', or has an empty/whitespace-only key before the first '='.",
                "Splits on the first '=' character only (allowing '=' characters inside value).",
                "Trims surrounding whitespace from key.",
                "Preserves value verbatim without trimming whitespace (including empty value after '=')."
            ],
            ForbiddenImplDetails: ["IndexOf", "range operator", "slice", "candidateKey"],
            PlantedDefectDescription: "Trims whitespace from value instead of preserving it verbatim.",
            ReferenceAssemblySource: """
                using System;
                namespace EvalSubject;
                public static class HeaderParser
                {
                    public static bool ParseHeaderPair(string? raw, out string key, out string value)
                    {
                        key = string.Empty; value = string.Empty;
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
            FaultyAssemblySource: """
                using System;
                namespace EvalSubject;
                public static class HeaderParser
                {
                    public static bool ParseHeaderPair(string? raw, out string key, out string value)
                    {
                        key = string.Empty; value = string.Empty;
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
                if (!EvalSubject.HeaderParser.ParseHeaderPair(" token = a=b  ", out var k, out var v)) throw new Exception("Parse failed");
                if (k != "token" || v != " a=b  ") throw new Exception($"Got k='{k}' v='{v}'");
                """
        )
    ];
}
