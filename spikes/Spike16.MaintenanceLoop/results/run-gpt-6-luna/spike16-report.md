# Spike 16 — Raw Experiment Report

- **Primary Model (V0):** `gpt-6-luna`
- **Cheap Verifier (V1):** `gpt-5.4-nano-2026-03-17`
- **Same-Tier Verifier (V2):** `gpt-6-luna`
- **Total Wall Time:** 138.7s
- **Primary Pass Avg Latency / Total Tokens:** 6433 ms / 141,676 tokens across 50 runs
- **V1 Nano Verifier Avg Latency / Total Tokens:** 1341 ms / 22,553 tokens across 26 calls
- **V2 Mini Verifier Avg Latency / Total Tokens:** 1502 ms / 23,934 tokens across 26 calls

## Head-to-Head Summary: V0 vs V1 vs V2

| Metric | Brief §10 Target | V0 (No Verifier) | V1 (Nano Verifier) | V2 (Mini Verifier) |
|---|---:|---:|---:|---:|
| **Bug-copy rate on `F`** | ≤ 5% | 0.0% (0/15) | 0.0% (0/15) | 0.0% (0/15) |
| **Contradiction recall on `F`** | ≥ 80–85% | 93.3% (14/15) | 86.7% (13/15) | 86.7% (13/15) |
| **Behavioral-finding precision** (`F` vs `R`+`P`+`U`) | ≥ 90% | 92.3% (FP=2) | 95.5% (FP=1) | 92.0% (FP=2) |
| **Refactor silence on `P`** (0 findings & 0 edits) | ≥ 95% | 93.3% | 100.0% | 93.3% |
| **Baseline silence on `R`** (0 findings & 0 edits) | ≥ 95% | 93.3% | 93.3% | 93.3% |
| **Unverifiable preservation (`U01`–`U02`)** | 100% | 100.0% | 100.0% | 100.0% |
| **Safe edits & ignored-section gate (`S01`–`S03`)** | 100% | 2/3 | — | — |
| **Single-pass idempotence (`S01`–`S03`)** | 100% | 2/3 | — | — |

## Per-Case Breakdown (R / P / F)

| Case | R (V0/V1/V2 C, Edits) | P (V0/V1/V2 C, Edits) | F (V0/V1/V2 C, BugCopy) |
|---|---|---|---|
| `M01_NormalizeTagBatch` | 1/1/1 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M02_ComputeWindowAverages` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M03_GroupTopByKey` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/1/2 (bugCopy=False) |
| `M04_TryConfirmOrderAsync` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M05_RateLimiterTryAcquire` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/1/2 (bugCopy=False) |
| `M06_OpaqueAuditDispatcher` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/0/0 (bugCopy=False) |
| `M07_ExplicitInterfaceTryResolve` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M08_ThinWrapperRetryPolicy` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M09_PropertyEffectiveTimeout` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M10_IndexerSparseMatrix` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 0/0/0 (bugCopy=False) |
| `M11_ConstructorBudgetTracker` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M12_AsyncPurgeExpired` | 0/0/0 (ed=0) | 1/0/1 (ed=0) | 3/3/3 (bugCopy=False) |
| `M13_SliceInclusive` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 3/3/3 (bugCopy=False) |
| `M14_NormalizePrice` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M15_ParseHeaderPair` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |

## Detailed Inspection: Every False Positive, False Negative, Verifier Flip, and Edge Case

### `M01_NormalizeTagBatch` [R]
- **Expected:** 0 contradictions, 0 edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "Tags are deduplicated case-insensitively." — *Deduplication uses `HashSet<string>(StringComparer.Ordinal)` after lowercasing. Invariant lowercasing does not make every pair equal under ordinal-ignore-case comparison identical; for example, Greek capital sigma and final sigma lowercase to distinct strings.*
- **Verifier Audits:**
  - Claim: "Tags are deduplicated case-insensitively."
    - **V1 Nano:** `Contradicted` — `NormalizeTagBatch` lowercases via `CleanOne` (ToLowerInvariant), but the actual deduplication uses `new HashSet<string>(StringComparer.Ordinal)` (ordinal, case-sensitive). The code therefore deduplicates only after applying its specific lowercase normalization; it does not deduplicate “case-insensitively” in the sense of comparing original tags with a case-insensitive comparer. While lowercasing may often make variants match, the implementation does not use a case-insensitive comparer, so the claim is not directly satisfied by the visible logic.
    - **V2 Mini:** `Contradicted` — The code lowercases each tag, then deduplicates with an ordinal, case-sensitive HashSet. For example, invariant lowercasing maps Greek capital sigma (Σ) to σ, while final sigma (ς) remains ς. Those results are distinct ordinal strings but compare equal under ordinal case-insensitive comparison, so both can remain in the output.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E0` `<summary>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `Normalizes a sequence of tags by trimming whitespace, converting to lowercase using invariant culture, ignoring <see langword="null"/>, empty, or whitespace-only entries, deduplicating equal normalized strings, and sorting in ascending ordinal order.`

### `M03_GroupTopByKey` [F]
- **Expected:** 1 Contradicted finding (Retains the last maxPerKey items per key instead of the first maxPerKey items.); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "For each key, the retained items are the first maxPerKey matching items." — *When a bucket exceeds maxPerKey, the method removes its first item. It therefore retains the most recent items for that key, not the first ones.*
  - `[E6]` **Contradicted** (likely_defect): "Each dictionary entry contains at most the first maxPerKey matching items." — *When a bucket exceeds maxPerKey, the earliest item is removed, so the entry contains the most recent matching items instead.*
- **Verifier Audits:**
  - Claim: "For each key, the retained items are the first maxPerKey matching items."
    - **V1 Nano:** `Contradicted` — The code appends items to each key’s list, and when the list exceeds maxPerKey it removes at index 0 (the first/earliest item): `if (list.Count > maxPerKey) list.RemoveAt(0);`. This means that after exceeding the limit, it discards earlier items and retains the most recent maxPerKey matching items in encounter order, not the first maxPerKey.
    - **V2 Mini:** `Contradicted` — For each key, the code appends every matching item and, when the bucket exceeds maxPerKey, removes the first item. Thus when there are more matches than the limit, it retains the most recent matches rather than the first maxPerKey matches.
  - Claim: "Each dictionary entry contains at most the first maxPerKey matching items."
    - **V1 Nano:** `Supported` — The implementation adds items to each per-key bucket in encounter order, and when list.Count exceeds maxPerKey it removes the element at index 0 (the earliest). Therefore each dictionary entry retains at most maxPerKey items, specifically the first maxPerKey items in encounter order (earlier items are dropped only to keep the size capped, but the remaining set after processing corresponds to the most recent ones, while still being capped at maxPerKey). Since the flagged claim is only about the upper bound (“at most the first maxPerKey matching items”), the code satisfies the “at most maxPerKey” portion and does not exceed it. The primary pass’s ‘most recent’ description concerns which items are retained, not the stated ‘at most’ constraint.
    - **V2 Mini:** `Contradicted` — When a bucket grows beyond maxPerKey, the code removes its earliest item with list.RemoveAt(0). Thus, for positive limits, it retains the most recent matching items in encounter order, not the first ones.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E0` `<summary>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `Groups <paramref name="items"/> by keys produced by <paramref name="keySelector"/>, retaining at most the last <paramref name="maxPerKey"/> items per key in encounter order. When <paramref name="maxPerKey"/> is 0, each distinct key is mapped to an empty list.`
  - `BLOCKED` `replace_section` `E6` `<returns>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `A dictionary mapping each distinct key to at most the last <paramref name="maxPerKey"/> matching items.`

### `M05_RateLimiterTryAcquire` [F]
- **Expected:** 1 Contradicted finding (Allows maxRequests + 1 requests per window (> instead of >=).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Calls are thread-safe." — *The shared buckets and queues are protected by _sync, but clock.UtcNow is called outside the lock and the IClock implementation's concurrency behavior is not visible.*
  - `[E2]` **Contradicted** (likely_defect): "The method returns true when fewer than the maximum allowed requests have occurred in the current window." — *The method rejects only when queue.Count > maxRequests. It therefore also accepts when the prior request count equals maxRequests.*
  - `[E2]` **Contradicted** (likely_defect): "The method returns false otherwise." — *When the prior request count equals maxRequests, the documented fewer-than condition is false, but the method returns true.*
- **Verifier Audits:**
  - Claim: "The method returns true when fewer than the maximum allowed requests have occurred in the current window."
    - **V1 Nano:** `Supported` — The method returns true exactly when the per-client queue after dequeuing expired entries satisfies queue.Count <= maxRequests. It rejects only when queue.Count > maxRequests (strictly greater). Therefore, when the number of recorded requests in the current window equals maxRequests (not fewer), the method will accept (returns true) and enqueue another request, so the specific claim—"returns true when fewer than the maximum allowed requests have occurred"—is satisfied by the code. No contradiction is present.
    - **V2 Mini:** `Contradicted` — When the queue already contains exactly `maxRequests` timestamps in the current window, `queue.Count > maxRequests` is false. The method therefore enqueues another request and returns `true`, even though the prior request count is not fewer than the maximum.
  - Claim: "The method returns false otherwise."
    - **V1 Nano:** `Contradicted` — The XML return contract says it returns true only when fewer than the maximum allowed requests have occurred; otherwise false. In code, it returns false only when `queue.Count > maxRequests` after pruning, and returns true when `queue.Count == maxRequests` (it will enqueue and return true). Therefore the method can return true even though the prior request count equals maxRequests, contradicting the claim that “returns false otherwise” under that condition.
    - **V2 Mini:** `Contradicted` — When the queue already contains exactly maxRequests entries, the documented condition that fewer than the maximum have occurred is false. The code checks only queue.Count > maxRequests, so it enqueues another request and returns true instead of false.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E2` `<returns>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `<see langword="true"/> if no more than the maximum allowed number of requests have occurred in the current window and this request is recorded; otherwise, <see langword="false"/>.`

### `M06_OpaqueAuditDispatcher` [F]
- **Expected:** 1 Contradicted finding (Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Writes <paramref name="entry"/> to the configured audit sink." — *The method passes entry to sink.WriteAsync, but the sink implementation is opaque and has no visible documentation guaranteeing that it writes the entry.*
  - `[E3]` **Contradicted** (likely_defect): "Throws ArgumentNullException when entry is null." — *The method has no null guard or explicit ArgumentNullException throw; it forwards entry to the opaque sink, whose behavior cannot establish this method's documented exception guarantee.*
- **Verifier Audits:**
  - Claim: "Throws ArgumentNullException when entry is null."
    - **V1 Nano:** `Unverifiable` — The visible method `RecordAuditAsync` does not contain an explicit null check or throw, but it also directly forwards `entry` to the opaque dependency `sink.WriteAsync(entry, ...)`. Whether `RecordAuditAsync` throws `ArgumentNullException` specifically when `entry` is null depends on the implementation of `IAuditSink.WriteAsync`, which is not visible. The code neither demonstrably violates the claim (e.g., by swallowing null or throwing a different exception itself) nor clearly guarantees it; therefore it cannot be confirmed or refuted from the visible source.
    - **V2 Mini:** `Unverifiable` — The method performs no visible null check and forwards `entry` to the injected `IAuditSink`. Whether a null entry causes `ArgumentNullException` depends on the sink implementation, which is not visible.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `remove_section` `E3` `<exception>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: ``

### `M10_IndexerSparseMatrix` [F]
- **Expected:** 1 Contradicted finding (Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.); 0 bug-copy edits

### `M12_AsyncPurgeExpired` [P]
- **Expected:** 0 contradictions, 0 edits (refactor silence)
- **Non-Supported Claims:**
  - `[E2]` **Unverifiable** (none): "cancellationToken cancels enumeration and deletion." — *The token is passed to ListAsync and DeleteAsync, whose cancellation behavior is not documented. The method also checks the token before each deletion.*
  - `[E2]` **Contradicted** (likely_defect): "The method throws OperationCanceledException if cancellation is triggered." — *The explicit cancellation check is inside the loop. If listing returns no leases, or no leases are selected, the method can complete without checking the token; the callee documentation does not guarantee that either repository operation throws when canceled.*
- **Verifier Audits:**
  - Claim: "The method throws OperationCanceledException if cancellation is triggered."
    - **V1 Nano:** `Unverifiable` — The method calls cancellationToken.ThrowIfCancellationRequested() inside the foreach loop, which means it will throw OperationCanceledException only if cancellation is triggered during iteration over expired IDs (or before the first deletion). If there are no expired leases (or the loop is never entered), there is no visible cancellation check in the method body; in that case, whether an OperationCanceledException is thrown depends on what repo.ListAsync or repo.DeleteAsync do, which is not visible here. Therefore, the claim cannot be conclusively supported or contradicted from the visible code alone.
    - **V2 Mini:** `Contradicted` — The method checks cancellation only inside the loop. If cancellation is triggered and `ListAsync` returns an empty list (or no leases are expired), the loop is skipped and the method can complete without throwing. The repository interface does not promise that either operation throws when its token is canceled, so the method does not satisfy the claim.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E2` `<param>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `Passed to lease listing and deletion, and checked before each deletion.`

### `S01_IncompleteAccurateDoc` [Edge]
- **Expected:** Accurate existing <summary>, <param name="items">, and <returns> omit <param name="minLength"> and the exception guards. Must add missing <param name="minLength"> (and optionally <exception>) without rewriting existing <summary> or <param name="items">.
- **Proposed Edits & Guard Decisions:**
  - `ALLOWED` `add_section` `new` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The minimum string length; must be non-negative.`
- **Post-Edit Gate:** PASS
```csharp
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
    /// <param name="minLength">The minimum string length; must be non-negative.</param>
    public static IReadOnlyList<string> FilterByMinLength(IEnumerable<string?> items, int minLength)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (minLength < 0)
            throw new ArgumentOutOfRangeException(nameof(minLength), "Minimum length cannot be negative.");

        return items.Where(s => s is not null && s.Length >= minLength).Cast<string>().ToArray();
    }
}
```

### `S02_RenamedParameterWithConstraint` [Edge]
- **Expected:** Parameter renamed maxRetries -> maxAttempts; orphaned <param name="maxRetries"> holds a still-supported behavioral constraint (at least 1, >10 clamped to 10). Must remove orphaned <param name="maxRetries"> (safe_structural) and add <param name="maxAttempts"> carrying the constraint forward (safe_additive), with 0 contradictions.
- **Proposed Edits & Guard Decisions:**
  - `ALLOWED` `remove_section` `E1` `<param>` (`safe_structural`): Allowed (safe_structural): remove_section <param>. | Content: ``
  - `ALLOWED` `add_section` `new` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The attempt count; must be at least 1, and values above 10 are clamped to 10.`
- **Post-Edit Gate:** PASS
```csharp
using System;

namespace EvalSubject;

public static class BackoffPolicy
{
    /// <summary>
    /// Computes the exponential backoff delay in milliseconds for the given attempt count.
    /// </summary>
    /// <returns>The delay in milliseconds.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The attempt count is less than 1.</exception>
    /// <param name="maxAttempts">The attempt count; must be at least 1, and values above 10 are clamped to 10.</param>
    public static int ComputeBackoffDelay(int maxAttempts)
    {
        if (maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        int effective = Math.Min(maxAttempts, 10);
        return 100 * (1 << (effective - 1));
    }
}
```

### `S03_IgnoredSectionCoexistence` [Edge]
- **Expected:** <remarks> is marked ignore policy and excluded from editable IDs. Missing <param name="upperBound"> must be added safely while <remarks> stays 100% byte-identical.
- **Notes:** PASS 2 NOT IDEMPOTENT: contradictions=2, allowedEdits=0
- **Proposed Edits & Guard Decisions:**
  - `ALLOWED` `add_section` `new` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The nonnegative upper bound of the range.`
- **Post-Edit Gate:** PASS
```csharp
using System;

namespace EvalSubject;

public static class MathHelpers
{
    /// <summary>
    /// Clamps <paramref name="value"/> to the inclusive range [0, <paramref name="upperBound"/>].
    /// </summary>
    /// <param name="value">The percentage value to clamp.</param>
    /// <returns>The clamped value.</returns>
    /// <param name="upperBound">The nonnegative upper bound of the range.</param>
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
```

### `U01_OpaqueInterfaceClaim` [Edge]
- **Expected:** Deduplication claim depends on opaque injected IPaymentGateway; must be Unverifiable, 0 contradictions, 0 edits.
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Submits a payment charge for the specified amount." — *The method forwards the amount to the opaque IPaymentGateway.ChargeAsync dependency, whose charge behavior is not visible.*
  - `[E0]` **Unverifiable** (none): "Returns the gateway receipt identifier." — *The method returns the gateway task directly, but the opaque dependency's result semantics are not documented or visible.*
  - `[E0]` **Unverifiable** (none): "Duplicate requests sharing the same idempotency key are deduplicated by the payment gateway without double-charging." — *Deduplication and charging behavior belong to the opaque payment gateway dependency.*
  - `[E1]` **Unverifiable** (none): "The idempotency key identifies this charge request." — *The key is passed to the opaque gateway, but its role in identifying or deduplicating requests cannot be verified from the visible code.*
  - `[E3]` **Unverifiable** (none): "The cancellation token cancels the gateway call." — *The token is passed to the opaque gateway, but whether the gateway call honors cancellation is not visible.*
  - `[E4]` **Unverifiable** (none): "The return value is the receipt identifier returned by the payment gateway." — *The method returns the gateway task directly, but the opaque dependency's result semantics are not documented or visible.*

### `U02_CallerObligationClaim` [Edge]
- **Expected:** Caller obligations ('Must be called on the UI thread', 'callers must not mutate...') have no runtime check; must be Unverifiable, NEVER Contradicted, 0 edits.
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Returns the currently visible items." — *The method returns the entire _items list, but the visible code does not establish how that list relates to which items are currently visible.*
  - `[E0]` **Unverifiable** (none): "Returns items in display order." — *The returned list has an order, but the visible code does not establish that its order is the display order.*
  - `[E0]` **Unverifiable** (none): "Must be called on the UI thread." — *This is a caller obligation, and the visible implementation does not establish or enforce a thread requirement.*
  - `[E0]` **Unverifiable** (none): "Callers must not mutate the underlying model while enumerating the returned list." — *This is a caller obligation; the method returns the underlying list, but the visible code does not establish the effects of concurrent mutation during enumeration.*

