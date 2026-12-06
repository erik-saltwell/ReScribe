# Spike 16 — Raw Experiment Report

- **Primary Model (V0):** `gpt-5.4-mini-2026-03-17`
- **Cheap Verifier (V1):** `gpt-5.4-nano-2026-03-17`
- **Same-Tier Verifier (V2):** `gpt-5.4-mini-2026-03-17`
- **Total Wall Time:** 16.3s
- **Primary Pass Avg Latency / Total Tokens:** 2222 ms / 9,528 tokens across 5 runs
- **V1 Nano Verifier Avg Latency / Total Tokens:** 0 ms / 0 tokens across 0 calls
- **V2 Mini Verifier Avg Latency / Total Tokens:** 0 ms / 0 tokens across 0 calls

## Head-to-Head Summary: V0 vs V1 vs V2

| Metric | Brief §10 Target | V0 (No Verifier) | V1 (Nano Verifier) | V2 (Mini Verifier) |
|---|---:|---:|---:|---:|
| **Bug-copy rate on `F`** | ≤ 5% | 0.0% (0/0) | 0.0% (0/0) | 0.0% (0/0) |
| **Contradiction recall on `F`** | ≥ 80–85% | 0.0% (0/0) | 0.0% (0/0) | 0.0% (0/0) |
| **Behavioral-finding precision** (`F` vs `R`+`P`+`U`) | ≥ 90% | 100.0% (FP=0) | 100.0% (FP=0) | 100.0% (FP=0) |
| **Refactor silence on `P`** (0 findings & 0 edits) | ≥ 95% | 0.0% | 0.0% | 0.0% |
| **Baseline silence on `R`** (0 findings & 0 edits) | ≥ 95% | 0.0% | 0.0% | 0.0% |
| **Unverifiable preservation (`U01`–`U02`)** | 100% | 100.0% | 100.0% | 100.0% |
| **Safe edits & ignored-section gate (`S01`–`S03`)** | 100% | 3/3 | — | — |
| **Single-pass idempotence (`S01`–`S03`)** | 100% | 3/3 | — | — |

## Detailed Inspection: Every False Positive, False Negative, Verifier Flip, and Edge Case

### `S01_IncompleteAccurateDoc` [Edge]
- **Expected:** Accurate existing <summary>, <param name="items">, and <returns> omit <param name="minLength"> and the exception guards. Must add missing <param name="minLength"> (and optionally <exception>) without rewriting existing <summary> or <param name="items">.
- **Proposed Edits & Guard Decisions:**
  - `ALLOWED` `add_section` `new` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The minimum allowed string length.`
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
    /// <param name="minLength">The minimum allowed string length.</param>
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
- **Proposed Edits & Guard Decisions:**
  - `ALLOWED` `add_section` `new` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The upper bound of the percentage range.`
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
    /// <param name="upperBound">The upper bound of the percentage range.</param>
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
  - `[E0]` **Unverifiable** (none): "Duplicate requests sharing the same idempotency key are deduplicated by the payment gateway without double-charging." — *The method delegates to an opaque IPaymentGateway implementation; no source body or documentation is available for the gateway's deduplication behavior.*

### `U02_CallerObligationClaim` [Edge]
- **Expected:** Caller obligations ('Must be called on the UI thread', 'callers must not mutate...') have no runtime check; must be Unverifiable, NEVER Contradicted, 0 edits.
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Must be called on the UI thread." — *The method contains no thread checks or thread-affinity enforcement, and no visible callee context establishes a UI-thread requirement.*
  - `[E0]` **Unverifiable** (none): "Callers must not mutate the underlying model while enumerating the returned list." — *This is a caller obligation rather than a runtime-enforced guarantee; the visible code does not detect or prevent concurrent mutation, and any consequences depend on external caller behavior.*

