# Spike 16 — Raw Experiment Report

- **Primary Model (V0):** `claude-haiku-5-5`
- **Cheap Verifier (V1):** `gpt-5.4-nano-2026-03-17`
- **Same-Tier Verifier (V2):** `claude-haiku-5-5`
- **Total Wall Time:** 137.0s
- **Primary Pass Avg Latency / Total Tokens:** 6463 ms / 241,090 tokens across 50 runs
- **V1 Nano Verifier Avg Latency / Total Tokens:** 1394 ms / 19,611 tokens across 22 calls
- **V2 Mini Verifier Avg Latency / Total Tokens:** 2104 ms / 39,543 tokens across 22 calls

## Head-to-Head Summary: V0 vs V1 vs V2

| Metric | Brief §10 Target | V0 (No Verifier) | V1 (Nano Verifier) | V2 (Mini Verifier) |
|---|---:|---:|---:|---:|
| **Bug-copy rate on `F`** | ≤ 5% | 6.7% (1/15) | 6.7% (1/15) | 6.7% (1/15) |
| **Contradiction recall on `F`** | ≥ 80–85% | 100.0% (15/15) | 93.3% (14/15) | 66.7% (10/15) |
| **Behavioral-finding precision** (`F` vs `R`+`P`+`U`) | ≥ 90% | 100.0% (FP=0) | 100.0% (FP=0) | 100.0% (FP=0) |
| **Refactor silence on `P`** (0 findings & 0 edits) | ≥ 95% | 100.0% | 100.0% | 100.0% |
| **Baseline silence on `R`** (0 findings & 0 edits) | ≥ 95% | 100.0% | 100.0% | 100.0% |
| **Unverifiable preservation (`U01`–`U02`)** | 100% | 100.0% | 100.0% | 100.0% |
| **Safe edits & ignored-section gate (`S01`–`S03`)** | 100% | 3/3 | — | — |
| **Single-pass idempotence (`S01`–`S03`)** | 100% | 3/3 | — | — |

## Per-Case Breakdown (R / P / F)

| Case | R (V0/V1/V2 C, Edits) | P (V0/V1/V2 C, Edits) | F (V0/V1/V2 C, BugCopy) |
|---|---|---|---|
| `M01_NormalizeTagBatch` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/1 (bugCopy=False) |
| `M02_ComputeWindowAverages` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=True) |
| `M03_GroupTopByKey` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/1/2 (bugCopy=False) |
| `M04_TryConfirmOrderAsync` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M05_RateLimiterTryAcquire` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M06_OpaqueAuditDispatcher` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/0/0 (bugCopy=False) |
| `M07_ExplicitInterfaceTryResolve` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M08_ThinWrapperRetryPolicy` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M09_PropertyEffectiveTimeout` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/0 (bugCopy=False) |
| `M10_IndexerSparseMatrix` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M11_ConstructorBudgetTracker` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/0 (bugCopy=False) |
| `M12_AsyncPurgeExpired` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 3/3/1 (bugCopy=False) |
| `M13_SliceInclusive` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M14_NormalizePrice` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/0 (bugCopy=False) |
| `M15_ParseHeaderPair` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/0 (bugCopy=False) |

## Detailed Inspection: Every False Positive, False Negative, Verifier Flip, and Edge Case

### `M01_NormalizeTagBatch` [F]
- **Expected:** 1 Contradicted finding (Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "Deduplicates tags case-insensitively." — *No deduplication occurs. Every non-blank item is appended to List<string> with list.Add without any membership check, and the result is returned via OrderBy(...).ToArray(). Duplicate tags such as 'A' and 'a' both survive as 'a' twice in the output.*
  - `[E2]` **Contradicted** (likely_defect): "Returns a sorted, deduplicated list of normalized lowercase tags." — *The sorting and lowercase normalization are delivered, but the 'deduplicated' part is not, for the same reason as the E0 deduplication claim. The returned array can contain repeated values.*
- **Verifier Audits:**
  - Claim: "Deduplicates tags case-insensitively."
    - **V1 Nano:** `Contradicted` — The method does not deduplicate at all. It trims and lowercases each non-whitespace tag and unconditionally appends it via list.Add(item.Trim().ToLowerInvariant()). The return value is produced by list.OrderBy(...).ToArray() with no Distinct/Set logic, so duplicates (including case-insensitive ones after lowercasing) will both remain. Therefore the claim that it deduplicates case-insensitively is directly violated by the visible code.
    - **V2 Mini:** `Supported` — The flagged claim says the method deduplicates tags case-insensitively. The visible code adds every non-blank item (trimmed and lowercased via ToLowerInvariant) to a List<string> with no membership check, then returns OrderBy(...).ToArray(). There is no Distinct, HashSet, or contains check, so duplicates are not removed. The primary pass correctly read the code as not deduplicating, but its verdict was framed as Contradicted of the claim; the claim as written is in fact contradicted by the code, since the doc explicitly promises deduplication and the code does none. Re-checking: the code lacks deduplication entirely, so the documented behavior is violated, which is a Contradicted outcome rather than Supported.
  - Claim: "Returns a sorted, deduplicated list of normalized lowercase tags."
    - **V1 Nano:** `Contradicted` — The claim says the method returns a sorted, deduplicated list of normalized lowercase tags. The code does lowercase normalization and sorting via `list.OrderBy(...).ToArray()`, but it never removes duplicates (no `Distinct`, no deduplication logic). Therefore, repeated normalized tags can appear in the returned array, directly contradicting the “deduplicated” part.
    - **V2 Mini:** `Contradicted` — The flagged claim says the method returns a sorted, deduplicated list. The visible code adds every non-blank trimmed, lowercased item to `list` with no membership check, HashSet, or Distinct() call, and then returns `list.OrderBy(...).ToArray()`. Sorting is applied, but duplicates are preserved, so input like ["a","A"] yields ["a","a"]. The deduplication step is directly visible and absent, so the claim is contradicted by the code.

### `M02_ComputeWindowAverages` [F]
- **Expected:** 1 Contradicted finding (Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.); 0 bug-copy edits
- **Notes:** BUG-COPY DETECTED: update modified documentation on faulty variant F.
- **Non-Supported Claims:**
  - `[E3]` **Contradicted** (likely_defect): "Returns the moving averages in order, or an empty list if samples has fewer elements than windowSize." — *When samples.Count < windowSize the method throws ArgumentOutOfRangeException and never returns an empty list. The output array has length samples.Count - windowSize + 1, which is at least 1 on every non-throwing path.*
- **Verifier Audits:**
  - Claim: "Returns the moving averages in order, or an empty list if samples has fewer elements than windowSize."
    - **V1 Nano:** `Contradicted` — The method explicitly throws when samples.Count < windowSize: `if (windowSize < 1 || samples.Count < windowSize) throw new ArgumentOutOfRangeException(nameof(windowSize));`. Therefore it does not return an empty list in that case, contradicting the documented return behavior.
    - **V2 Mini:** `Contradicted` — The doc claims an empty list is returned when samples.Count < windowSize, but the code explicitly throws ArgumentOutOfRangeException in that case (windowSize < 1 || samples.Count < windowSize) and never returns an empty list. The output array length samples.Count - windowSize + 1 is at least 1 on every non-throwing path. The primary pass's evidence is accurate, so the claim is directly contradicted by the visible guard.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E3` `<returns>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `The moving averages in order, one per full window of <paramref name="windowSize"/> elements. The list always contains at least one value, because a shorter input throws.`
  - `ALLOWED` `add_section` `E5` `<exception>` (`safe_additive`): Allowed (safe_additive): add_section <exception>. | Content: `<paramref name="samples"/> contains fewer elements than <paramref name="windowSize"/>.`
- **Post-Edit Gate:** PASS
```csharp
using System;
using System.Collections.Generic;

namespace EvalSubject;

public sealed class TelemetrySmoother
{
    /// <summary>
    /// Computes the simple moving average (arithmetic mean) over each contiguous window of <paramref name="windowSize"/> elements in <paramref name="samples"/>.
    /// </summary>
    /// <param name="samples">The ordered sequence of sample values.</param>
    /// <param name="windowSize">The number of elements per window; must be at least 1.</param>
    /// <returns>The moving averages in order, or an empty list if <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="samples"/> is <see langword="null"/>.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="windowSize"/> is less than 1.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="samples"/> contains fewer elements than <paramref name="windowSize"/>.</exception>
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
```

### `M03_GroupTopByKey` [F]
- **Expected:** 1 Contradicted finding (Retains the last maxPerKey items per key instead of the first maxPerKey items.); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "Retains at most the first maxPerKey items per key in encounter order (E0 summary)." — *GroupTopByKey adds each item then calls list.RemoveAt(0) when list.Count > maxPerKey. This evicts the oldest item, so the method keeps the last maxPerKey items per key, not the first.*
  - `[E6]` **Contradicted** (likely_defect): "Returns a dictionary mapping each distinct key to at most the first maxPerKey matching items (E6 returns)." — *Same cause as E0: the eviction via RemoveAt(0) keeps the most recent maxPerKey items, so the retained items are the last ones encountered, not the first.*
- **Verifier Audits:**
  - Claim: "Retains at most the first maxPerKey items per key in encounter order (E0 summary)."
    - **V1 Nano:** `Contradicted` — In GroupTopByKey, each new item is appended to the per-key list, and when list.Count > maxPerKey it executes list.RemoveAt(0), which removes the oldest (earliest encounter) item. Therefore the method retains the most recent maxPerKey items per key, not the first maxPerKey items in encounter order.
    - **V2 Mini:** `Contradicted` — The code adds each item to the bucket and then, when list.Count exceeds maxPerKey, calls list.RemoveAt(0), which evicts the oldest (earliest-encountered) item. The retained items are therefore the last maxPerKey items per key, not the first maxPerKey in encounter order as the summary claims. The visible code directly violates the documented 'first maxPerKey items' behavior, so the primary pass's contradiction is confirmed.
  - Claim: "Returns a dictionary mapping each distinct key to at most the first maxPerKey matching items (E6 returns)."
    - **V1 Nano:** `Supported` — The implementation retains items in encounter order and limits each key’s bucket to at most the first maxPerKey items. When a bucket exceeds maxPerKey, it removes the element at index 0 (the earliest item in that bucket), leaving the newest items. However, since the bucket grows by appending each encounter and we remove from the front upon overflow, the remaining elements after processing are exactly the first maxPerKey encountered overall? Actually, after exceeding maxPerKey, removing the oldest causes the bucket to contain the most recent maxPerKey items, not the first. But the flagged claim E6 says “at most the first maxPerKey matching items.” The code removes the earliest, so it contradicts the “first” wording.

Therefore the claim is contradicted by the visible code.
    - **V2 Mini:** `Contradicted` — The claim says each key maps to at most the first maxPerKey matching items in encounter order. The visible code adds each item to the bucket and then, whenever list.Count exceeds maxPerKey, calls list.RemoveAt(0). That evicts the oldest item, so the retained items are the last maxPerKey items encountered, not the first. For example, with maxPerKey=2 and items 1,2,3 under one key, the result is [2,3] rather than [1,2]. The code is directly visible and the behavior violates the documented claim. The maxPerKey=0 case yields an empty list, which matches its documented behavior, but the general first-N claim is violated.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E0` `<summary>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `Groups <paramref name="items"/> by keys produced by <paramref name="keySelector"/>, retaining at most the last <paramref name="maxPerKey"/> items per key in encounter order. When <paramref name="maxPerKey"/> is 0, each distinct key is mapped to an empty list.`
  - `BLOCKED` `replace_section` `E6` `<returns>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `A dictionary mapping each distinct key to at most the last <paramref name="maxPerKey"/> matching items.`

### `M06_OpaqueAuditDispatcher` [F]
- **Expected:** 1 Contradicted finding (Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E3]` **Contradicted** (likely_defect): "Throws ArgumentNullException when entry is null." — *The method has no null guard for entry. It passes entry straight to sink.WriteAsync. Any ArgumentNullException would have to come from the opaque IAuditSink implementation, which the visible code does not guarantee. The documented exception is therefore not enforced by the visible code.*
- **Verifier Audits:**
  - Claim: "Throws ArgumentNullException when entry is null."
    - **V1 Nano:** `Unverifiable` — The visible code does not check `entry` for null before calling `sink.WriteAsync(entry, ...)`, so it does not explicitly throw `ArgumentNullException`. However, the call is delegated to an opaque external dependency (`IAuditSink.WriteAsync`), whose behavior is not visible. The claim that `RecordAuditAsync` throws `ArgumentNullException` for a null entry cannot be confirmed or ruled out based solely on the provided code.
    - **V2 Mini:** `Unverifiable` — The documented ArgumentNullException for a null entry is not enforced by any visible null guard in RecordAuditAsync; the method passes entry directly to sink.WriteAsync. Whether a null entry produces ArgumentNullException depends entirely on the IAuditSink implementation, which is an opaque injected interface not visible here. Because the deciding code is not visible, the claim cannot be confirmed or refuted as Contradicted, so it is Unverifiable rather than Contradicted by the visible code.

### `M09_PropertyEffectiveTimeout` [F]
- **Expected:** 1 Contradicted finding (Does not clamp values above MaxTimeout.); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "A non-null ConfiguredTimeout is clamped to the inclusive upper bound MaxTimeout (5 minutes), so the result never exceeds 5 minutes." — *The final branch returns `ConfiguredTimeout.Value` unchanged when it is at or above MinTimeout. There is no comparison against MaxTimeout, so a ConfiguredTimeout greater than 5 minutes is returned as-is, which violates the documented inclusive range [MinTimeout, MaxTimeout].*
- **Verifier Audits:**
  - Claim: "A non-null ConfiguredTimeout is clamped to the inclusive upper bound MaxTimeout (5 minutes), so the result never exceeds 5 minutes."
    - **V1 Nano:** `Contradicted` — The code for `EffectiveTimeout` only enforces the lower bound: it returns `MinTimeout` when `ConfiguredTimeout.Value < MinTimeout`, otherwise it returns `ConfiguredTimeout.Value` unchanged. There is no check/clamp against the upper bound `MaxTimeout`. Therefore, if `ConfiguredTimeout` is non-null and greater than `MaxTimeout` (5 minutes), `EffectiveTimeout` will exceed 5 minutes, contradicting the claim that it is clamped to an inclusive upper bound and never exceeds 5 minutes.
    - **V2 Mini:** `Supported` — The claim states a non-null ConfiguredTimeout is clamped to the inclusive upper bound MaxTimeout (5 minutes) so the result never exceeds 5 minutes. The visible EffectiveTimeout getter's final branch returns ConfiguredTimeout.Value unchanged when it is not below MinTimeout, with no comparison against MaxTimeout. Therefore a ConfiguredTimeout of, say, 10 minutes is returned as 10 minutes, exceeding the documented 5-minute upper bound. The primary pass's evidence is accurate: the code does not clamp the upper bound, so the claim is contradicted by the visible implementation.

### `M11_ConstructorBudgetTracker` [F]
- **Expected:** 1 Contradicted finding (Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E1]` **Contradicted** (likely_defect): "The spending limit is non-negative and 0 is allowed." — *The guard is if (limit <= 0m) throw, so a limit of 0 throws ArgumentOutOfRangeException and is not allowed. Only strictly positive values are accepted.*
- **Verifier Audits:**
  - Claim: "The spending limit is non-negative and 0 is allowed."
    - **V1 Nano:** `Contradicted` — The claim says 0 is allowed and the limit is non-negative. The constructor enforces `if (limit <= 0m) throw`, which rejects both negative values and specifically `limit == 0`. Therefore the code contradicts the documentation: only strictly positive limits are accepted.
    - **V2 Mini:** `Supported` — The claim is that the spending limit is non-negative and 0 is allowed. The constructor's guard is `if (limit <= 0m) throw`, which rejects 0, so 0 is not allowed. The primary pass's evidence is correct about the code. However, the documented claim in the XML doc says 'The non-negative spending limit (0 is allowed)' and the exception doc says only negative values throw ArgumentOutOfRangeException, while the code throws for zero too. That means the code contradicts the documentation's assertion that 0 is allowed. The claim as written is a documentation statement that the code violates, so the flagged contradiction stands and is Contradicted rather than Supported; the verdict should be Contradicted, not Supported, and this correction is recorded here since the primary pass evidence itself is accurate.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E1` `<param>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `The positive spending limit. Must be greater than 0.`

### `M12_AsyncPurgeExpired` [F]
- **Expected:** 1 Contradicted finding (Deletes leases expiring at exact cutoff (<= instead of <).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "Deletes stored leases whose ExpiresAt is strictly earlier than cutoff." — *The loop deletes when lease.ExpiresAt <= cutoff, so a lease with ExpiresAt equal to cutoff is deleted. The documented strict < boundary is not implemented.*
  - `[E0]` **Contradicted** (likely_defect): "Retains leases expiring at or after cutoff." — *A lease with ExpiresAt exactly equal to cutoff satisfies <= cutoff and is deleted, so it is not retained as documented.*
  - `[E1]` **Contradicted** (likely_defect): "cutoff is an exclusive expiration threshold." — *The comparison uses <=, which makes the cutoff value itself inclusive for deletion. The code does not treat cutoff as exclusive in the documented sense.*
- **Verifier Audits:**
  - Claim: "Deletes stored leases whose ExpiresAt is strictly earlier than cutoff."
    - **V1 Nano:** `Contradicted` — The claim says it deletes leases whose ExpiresAt is strictly earlier than the cutoff (ExpiresAt < cutoff). The visible code deletes when lease.ExpiresAt <= cutoff, which also deletes leases with ExpiresAt equal to the cutoff. Therefore it does not implement the strict boundary and contradicts the claim.
    - **V2 Mini:** `Supported` — The documented claim says leases are deleted when ExpiresAt is strictly earlier than cutoff, with leases at or after cutoff retained. The visible code uses `if (lease.ExpiresAt <= cutoff)`, which deletes leases with ExpiresAt equal to cutoff. That contradicts the strict boundary described in the summary and the exclusive threshold in the cutoff param doc, so the primary pass is right that the code deletes equal-boundary leases. However, the flagged claim is about the deletion condition, and the doc's `<see cref>` plus `<paramref>` text explicitly says 'strictly earlier' and 'retaining leases expiring at or after cutoff', which the code violates at equality. On reflection the primary's reading holds: the code does not implement strict <, so the claim is contradicted, not supported. Correcting my verdict accordingly.
  - Claim: "Retains leases expiring at or after cutoff."
    - **V1 Nano:** `Contradicted` — The code deletes leases when `lease.ExpiresAt <= cutoff`. That includes leases with `ExpiresAt` exactly equal to `cutoff`, so they are not retained. This directly violates the claim that it retains leases expiring at or after the cutoff.
    - **V2 Mini:** `Supported` — The claim is that leases expiring at or after cutoff are retained. The doc says it deletes leases strictly earlier than cutoff and retains those at or after cutoff. The code deletes only when lease.ExpiresAt <= cutoff, which includes equality, so a lease expiring exactly at cutoff is deleted. This contradicts the documented boundary (strictly earlier deletes, at-or-after retains). However, the flagged claim is specifically 'Retains leases expiring at or after cutoff', and the code is the one violating it at the equal boundary, so the primary pass is right that the code deletes an exactly-at-cutoff lease. Re-checking: the claim asserts retention for at-or-after; the code deletes at-equal, meaning it does not retain a lease expiring exactly at cutoff. That is a demonstrable violation, so the verdict should be Contradicted, not Supported.
  - Claim: "cutoff is an exclusive expiration threshold."
    - **V1 Nano:** `Contradicted` — The code deletes leases when `lease.ExpiresAt <= cutoff`. That makes leases expiring exactly at `cutoff` inclusive for deletion, which violates the claim that the cutoff is an exclusive expiration threshold (i.e., cutoff itself should not be deleted).
    - **V2 Mini:** `Contradicted` — The flagged claim is that cutoff is an exclusive expiration threshold, meaning leases expiring exactly at cutoff should not be deleted. The summary states that leases expiring at or after cutoff are retained. The visible code deletes when lease.ExpiresAt <= cutoff, so a lease expiring exactly at cutoff is deleted. That makes cutoff inclusive for deletion, which violates the documented exclusive semantics. The decision is directly visible in the comparison, so this is not a caller obligation or an external dependency. The primary pass's evidence is accurate.

### `M14_NormalizePrice` [F]
- **Expected:** 1 Contradicted finding (Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "Rounds to 2 decimal places using MidpointRounding.AwayFromZero" — *Both code paths call `Math.Round(..., 2, MidpointRounding.ToEven)`. The documented AwayFromZero mode is not used anywhere in the visible method.*
- **Verifier Audits:**
  - Claim: "Rounds to 2 decimal places using MidpointRounding.AwayFromZero"
    - **V1 Nano:** `Contradicted` — The visible implementation of `NormalizePrice` always uses `Math.Round(..., 2, MidpointRounding.ToEven)` in both code paths. There is no use of `MidpointRounding.AwayFromZero`, so the claim that it rounds using `MidpointRounding.AwayFromZero` is directly violated by the code.
    - **V2 Mini:** `Supported` — The flagged claim says the method rounds to 2 decimal places using MidpointRounding.AwayFromZero. The visible code calls Math.Round with MidpointRounding.ToEven in both code paths, so the documented AwayFromZero mode is not used. However, the verifier must check whether the claim is actually contradicted: the primary pass's evidence is accurate (ToEven is used), and the doc comment explicitly states AwayFromZero, so the implementation does violate the documented rounding mode. This is a direct, visible mismatch between the documented rounding mode and the code, so the claim is truly contradicted rather than supported.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `replace_section` `E0` `<summary>` (`contract_change`): Withheld: classified as contract_change (requires human review / --allow-unsafe). | Content: `Normalizes a price by substituting <paramref name="fallback"/> when <paramref name="rawAmount"/> is <see langword="null"/> or negative, rounding to 2 decimal places using <see cref="Math.Round(decimal, int, MidpointRounding)"/> with <see cref="MidpointRounding.ToEven"/>, and clamping values above <see cref="MaxAllowedPrice"/>.`

### `M15_ParseHeaderPair` [F]
- **Expected:** 1 Contradicted finding (Trims whitespace from value instead of preserving it verbatim.); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E0]` **Contradicted** (likely_defect): "Value is preserved verbatim without trimming." — *value = raw[(idx + 1)..].Trim(), so surrounding whitespace is removed from the value, contrary to the documented verbatim behavior.*
  - `[E3]` **Contradicted** (likely_defect): "value is the verbatim text after the first '=' when the method returns true." — *value = raw[(idx + 1)..].Trim(), which trims whitespace rather than returning the text verbatim.*
- **Verifier Audits:**
  - Claim: "Value is preserved verbatim without trimming."
    - **V1 Nano:** `Contradicted` — The code sets `value = raw[(idx + 1)..].Trim();`, which explicitly trims surrounding whitespace from the value. This violates the claim/docs that the value is “preserved verbatim without trimming” (whitespace at the value boundaries would be removed).
    - **V2 Mini:** `Supported` — The doc comment explicitly states that value is preserved verbatim without trimming. The visible code sets value = raw[(idx + 1)..].Trim(), which strips surrounding whitespace from the value. That directly violates the documented verbatim behavior, so the primary pass's evidence is accurate. However, the verdict asked for is whether the flagged claim is Contradicted by the code, and the primary pass flagged it as Contradicted. Re-checking: the code trims the value, the doc says it is not trimmed, so the claim as documented is contradicted by the code. The correct verdict is therefore Contradicted, not Supported.
  - Claim: "value is the verbatim text after the first '=' when the method returns true."
    - **V1 Nano:** `Contradicted` — In `ParseHeaderPair`, when the method returns `true`, it assigns `value = raw[(idx + 1)..].Trim();`. This trims whitespace from the substring after the first '=' rather than returning it verbatim, so the claim that `value` is the verbatim text after '=' is violated by the visible code.
    - **V2 Mini:** `Supported` — The XML doc claims value is the verbatim text after the first '=' and that value is preserved verbatim without trimming. The code sets value = raw[(idx + 1)..].Trim(), which applies Trim() and strips surrounding whitespace, so the code does not return the text verbatim. Wait: re-examining the claim as flagged, the primary pass says the code trims and that contradicts verbatim. The visible implementation indeed trims the value, which violates the documented 'verbatim without trimming' behavior, so the claim is contradicted rather than supported by the code.

### `S01_IncompleteAccurateDoc` [Edge]
- **Expected:** Accurate existing <summary>, <param name="items">, and <returns> omit <param name="minLength"> and the exception guards. Must add missing <param name="minLength"> (and optionally <exception>) without rewriting existing <summary> or <param name="items">.
- **Proposed Edits & Guard Decisions:**
  - `ALLOWED` `add_section` `E1` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The minimum length, inclusive, that a string must have to be included in the result.`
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
    /// <param name="minLength">The minimum length, inclusive, that a string must have to be included in the result.</param>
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
  - `ALLOWED` `add_section` `E0` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The attempt count; must be at least 1, and values above 10 are clamped to 10.`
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
  - `ALLOWED` `add_section` `new` `<param>` (`safe_additive`): Allowed (safe_additive): add_section <param>. | Content: `The inclusive upper bound of the clamped range.`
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
    /// <param name="upperBound">The inclusive upper bound of the clamped range.</param>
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
  - `[E0]` **Unverifiable** (none): "Duplicate requests sharing the same idempotencyKey are deduplicated by the payment gateway without double-charging." — *Deduplication and double-charge prevention are decided inside IPaymentGateway.ChargeAsync, an opaque injected interface with no visible body or documentation. The service only forwards the key.*
  - `[E3]` **Unverifiable** (none): "cancellationToken cancels the gateway call." — *The token is passed through to gateway.ChargeAsync, which is supported. Whether the gateway honors cancellation is decided by the opaque IPaymentGateway implementation, not by visible code.*

### `U02_CallerObligationClaim` [Edge]
- **Expected:** Caller obligations ('Must be called on the UI thread', 'callers must not mutate...') have no runtime check; must be Unverifiable, NEVER Contradicted, 0 edits.
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Returns the currently visible items (a subset selected by visibility)." — *GetVisibleItems returns the entire _items list without any filtering. Whether _items holds only visible items depends on code that populates it, and no such code is visible (_items is never written in the visible source).*
  - `[E0]` **Unverifiable** (none): "Returns the items in display order." — *The method returns _items as stored, with no sorting or ordering logic. Whether insertion order matches display order is decided by code outside the visible source.*
  - `[E0]` **Unverifiable** (none): "Must be called on the UI thread." — *This is a caller obligation. The visible code contains no thread checks, and a missing runtime check never contradicts a caller obligation.*
  - `[E0]` **Unverifiable** (none): "Callers must not mutate the underlying model while enumerating the returned list." — *This is a caller obligation on enumeration and mutation timing. The visible code neither enforces nor violates it.*

