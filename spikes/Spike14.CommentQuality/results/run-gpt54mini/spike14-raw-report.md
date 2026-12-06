# Spike 14 Raw Experiment Report

- **Generator:** `gpt-5.4-mini-2026-03-17`
- **Cheap Judge:** `gpt-5.4-nano-2026-03-17`
- **Oracle Evaluator:** `gpt-5.4-2026-03-05`
- **Black-Box Test Generator:** `gpt-5.4-mini-2026-03-17`
- **Corpus size:** 15 C# members across 5 categories
- **Total run wall time:** 125.4s

## 1. Pipeline Summary (A vs. B vs. C)

| Metric | Pipeline A (Single-Pass) | Pipeline B (Two-Step IR) | Pipeline C (Judge + Bounded Regen) |
|---|---:|---:|---:|
| Roslyn Deterministic XML Valid | 15/15 | 15/15 | 15/15 |
| Oracle All-5-Rubric Pass | 9/15 | 8/15 | 8/15 |
| Claim Coverage (total) | 35/59 (59.3%) | 42/59 (71.2%) | 30/59 (50.8%) |
| Incorrect / Invented Claims | 2 | 1 | 1 |
| Impl-Detail / Filler Leaks | 8 | 8 | 4 |
| Avg Doc Tokens (approx) | 152.5 | 189.0 | 149.8 |
| Claims Covered / 100 Doc Tokens | 1.53 | 1.48 | 1.34 |
| Black-Box Caught Defect (R pass, F fail) | 8/15 | 6/15 | 7/15 |
| Black-Box Missed Defect (R pass, F pass) | 2/15 | 0/15 | 2/15 |
| Black-Box Failed on Reference (R fail) | 1/15 | 3/15 | 2/15 |
| Black-Box Compile Errors | 4/15 | 6/15 | 4/15 |
| Total Prompt Tokens (all 15) | 22,042 | 34,904 | 117,028 |
| Total Completion Tokens (all 15) | 2,392 | 7,754 | 14,969 |
| Avg Total Tokens / Member | 1629 | 2844 | 8800 |
| Avg Serial Latency / Member (ms) | 1445 | 3921 | 8560 |
| LLM Calls (all 15) | 15 | 30 | 82 |

## 2. Judge & Regen Mechanics (Pipeline C)

- **Pass-1 pass rate (Cheap Judge `gpt-5.4-nano-2026-03-17`):** 2/15 (13.3%)
- **Pass-1 pass rate (Frontier Oracle `gpt-5.4-2026-03-05`):** 9/15 (60.0%)
- **Cases triggering Regen #1:** 13/15
- **Cases triggering Regen #2:** 13/15

### Per-Dimension Failure Breakdown & Judge Reliability (Pass-1 Drafts, N=15)

| Dimension | Oracle Fails | Batched Cheap Fails | Parallel Cheap Fails | Batched Agree vs Oracle | Batched TP/FP/FN | Parallel Agree vs Oracle | Parallel TP/FP/FN |
|---|---:|---:|---:|---:|---|---:|---|
| `no_impl_leakage` | 1 | 6 | 10 | 10/15 (67%) | TP=1 FP=5 FN=0 | 6/15 (40%) | TP=1 FP=9 FN=0 |
| `no_filler` | 2 | 9 | 11 | 6/15 (40%) | TP=1 FP=8 FN=1 | 4/15 (27%) | TP=1 FP=10 FN=1 |
| `evidence_grounded` | 1 | 2 | 7 | 12/15 (80%) | TP=0 FP=2 FN=1 | 7/15 (47%) | TP=0 FP=7 FN=1 |
| `testable_contract` | 4 | 9 | 2 | 8/15 (53%) | TP=3 FP=6 FN=1 | 13/15 (87%) | TP=2 FP=0 FN=2 |
| `csharp_xml_conventions` | 0 | 1 | 2 | 14/15 (93%) | TP=0 FP=1 FN=0 | 13/15 (87%) | TP=0 FP=2 FN=0 |

### Batched vs. Parallel Per-Dimension Judge Overhead (15 Pass-1 Drafts)

| Mode | Prompt Tokens | Completion Tokens | Total Tokens | Avg Wall Latency (ms) | Calls/Member |
|---|---:|---:|---:|---:|---:|
| Batched (1 call) | 21,222 | 2,959 | 24,181 | 1733 | 1 |
| Parallel (5 calls) | 45,225 | 2,728 | 47,953 | 1065 | 5 |

## 3. Per-Case Breakdown

| Case | Cat | Claims (A / B / C) | Err (A/B/C) | Leak (A/B/C) | DocTok (A/B/C) | C Regens | BlackBox (A / B / C) |
|---|---|---|---|---|---|---:|---|
| `M01_NormalizeTagBatch` | DataProcessing | 3/5 / 4/5 / 1/5 | 1/1/0 | 1/0/0 | 129/162/116 | 2 | CaughtDefect / FailedOnReference / FailedOnReference |
| `M02_ComputeWindowAverages` | DataProcessing | 2/4 / 4/4 / 2/4 | 1/0/0 | 1/1/0 | 237/277/205 | 2 | CaughtDefect / CaughtDefect / CaughtDefect |
| `M03_GroupTopByKey` | DataProcessing | 4/5 / 5/5 / 3/5 | 0/0/0 | 0/0/0 | 244/318/227 | 2 | CompileError / CompileError / CompileError |
| `M04_TryConfirmOrderAsync` | StatefulCoordinator | 2/4 / 4/4 / 2/4 | 0/0/0 | 0/1/0 | 167/203/165 | 2 | CompileError / CompileError / CompileError |
| `M05_RateLimiterTryAcquire` | StatefulCoordinator | 2/5 / 2/5 / 1/5 | 0/0/0 | 0/0/0 | 139/196/128 | 2 | CaughtDefect / CompileError / CaughtDefect |
| `M06_OpaqueAuditDispatcher` | StatefulCoordinator | 3/3 / 2/3 / 3/3 | 0/0/1 | 0/0/0 | 99/108/117 | 2 | CaughtDefect / CompileError / CompileError |
| `M07_ExplicitInterfaceTryResolve` | WrapperAndExplicitInterface | 1/4 / 2/4 / 1/4 | 0/0/0 | 0/0/0 | 131/196/113 | 2 | CaughtDefect / CaughtDefect / CaughtDefect |
| `M08_ThinWrapperRetryPolicy` | WrapperAndExplicitInterface | 2/4 / 2/4 / 2/4 | 0/0/0 | 2/5/2 | 144/195/174 | 2 | CompileError / CompileError / MissedDefect |
| `M09_PropertyEffectiveTimeout` | MemberKinds | 2/2 / 2/2 / 2/2 | 0/0/0 | 0/0/0 | 40/71/40 | 0 | CaughtDefect / CaughtDefect / CaughtDefect |
| `M10_IndexerSparseMatrix` | MemberKinds | 2/4 / 2/4 / 1/4 | 0/0/0 | 0/0/0 | 64/109/98 | 2 | CaughtDefect / CaughtDefect / CaughtDefect |
| `M11_ConstructorBudgetTracker` | MemberKinds | 1/4 / 1/4 / 3/4 | 0/0/0 | 2/1/2 | 112/105/126 | 2 | FailedOnReference / CaughtDefect / CaughtDefect |
| `M12_AsyncPurgeExpired` | MemberKinds | 1/3 / 3/3 / 1/3 | 0/0/0 | 2/0/0 | 118/176/110 | 2 | CaughtDefect / CompileError / CompileError |
| `M13_SliceInclusive` | BoundaryValidation | 3/4 / 2/4 / 2/4 | 0/0/0 | 0/0/0 | 211/178/202 | 2 | CompileError / FailedOnReference / CaughtDefect |
| `M14_NormalizePrice` | BoundaryValidation | 4/4 / 4/4 / 4/4 | 0/0/0 | 0/0/0 | 225/299/225 | 0 | MissedDefect / CaughtDefect / MissedDefect |
| `M15_ParseHeaderPair` | BoundaryValidation | 3/4 / 3/4 / 2/4 | 0/0/0 | 0/0/0 | 228/242/201 | 2 | MissedDefect / FailedOnReference / FailedOnReference |

## 4. Side-by-Side Generated Comments & Regen Details

### M01_NormalizeTagBatch (`Method`)
- **Planted defect (F):** Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).

**Pipeline A** (valid=True, docTokens=129, claims=3/5, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the non-null, non-whitespace tags from <paramref name="rawTags"/> after trimming and converting them to lowercase, with duplicate values removed using ordinal comparison. The returned tags are ordered in ascending ordinal order. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">The tag values to normalize.</param>
/// <returns>A read-only list of normalized tag strings sorted in ascending ordinal order.</returns>
```
- *Oracle Incorrect/Invented:* with duplicate values removed using ordinal comparison
- *Oracle Impl/Filler Leaks:* A read-only list of normalized tag strings sorted in ascending ordinal order.
- *Oracle Missed Claims:* Trims surrounding whitespace and converts tags to lowercase (invariant). | Deduplicates tags case-insensitively.

**Pipeline B** (valid=True, docTokens=162, claims=4/5, err=1, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns the distinct normalized tags from <paramref name="rawTags"/> in ordinal order, excluding null, empty, and whitespace-only entries. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// Input sequence of candidate tags to normalize. Null or whitespace-only elements are ignored; non-empty elements are trimmed and converted to lowercase before inclusion.
/// </param>
/// <returns>
/// A non-null read-only list containing the normalized tags from <paramref name="rawTags"/>. The returned list is empty when no input element produces a normalized tag.
/// </returns>
```
- *Oracle Incorrect/Invented:* A non-null read-only list containing the normalized tags from rawTags.
- *Oracle Missed Claims:* Trims surrounding whitespace and converts tags to lowercase (invariant).
- *BlackBox Diagnostic:* Exception: Item 0 expected 'foo', got 'bar'.

**Pipeline C** (valid=True, docTokens=116, claims=1/5, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns the normalized tags from <paramref name="rawTags"/> in a unique, sorted sequence. Empty and whitespace-only values are omitted, and <see cref="ArgumentNullException"/> is thrown if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">The tag values to normalize.</param>
/// <returns>
/// A read-only list of normalized tags with duplicates removed, or an empty list when no tags remain after normalization.
/// </returns>
```
- *Oracle Missed Claims:* Ignores null, empty, and whitespace-only entries. | Trims surrounding whitespace and converts tags to lowercase (invariant). | Deduplicates tags case-insensitively. | Returns results sorted in ascending ordinal (lexicographical) order.
- *BlackBox Diagnostic:* Exception: Expected third tag to be 'Gamma', got 'gamma'.

**Pipeline C Regen Trajectory:**
- Attempt 0 (129 tok): no_impl_leakage: Mentions how duplicates are removed (“using ordinal comparison”), which implies internal set-based dedup mechanics that a refactor could change while preserving behavior.
- Attempt 1 (115 tok): no_impl_leakage: The documentation mentions specific internal normalization behavior (trimming, lowercasing, ordering) that is not established as the externally required contract; it should focus on observable results only and avoid coupling to internal transformation specifics that could be refactored. ; evidence_grounded: It claims tags are ordered in ascending ordinal order and converted to lowercase, but the method also de-duplicates; the docs omit this observable behavior, making the contract incomplete and potentially misleading about uniqueness. ; testable_contract: Missing key observable rule: duplicate input tags (after cleaning) are deduplicated; also the docs do not state whether empty results are possible (they are) or how whitespace-only inputs are treated beyond 'non-null, non-whitespace'.
- Attempt 2 (116 tok): no_impl_leakage: Mentions the internal mechanics of unique sorting ("unique, sorted sequence"), which a refactor could change even if overall normalization semantics remain. ; evidence_grounded: States tags are returned in a "unique, sorted sequence" and that empty/whitespace-only values are omitted; while roughly supported, it also claims uniqueness explicitly as contract-level behavior even though the method returns an ordered list and the exact uniqueness semantics depend on post-cleaning normalization rules (not fully evidenced beyond the trim/lower helper). ; testable_contract: Does not specify sorting order direction and omits the normalization details (trim and lowercasing), which are necessary for precise black-box testing beyond "normalize".

### M02_ComputeWindowAverages (`Method`)
- **Planted defect (F):** Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.

**Pipeline A** (valid=True, docTokens=237, claims=2/4, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the sliding-window average for <paramref name="samples"/> using a window of <paramref name="windowSize"/> consecutive values. Returns an empty sequence when <paramref name="samples"/> contains fewer elements than the requested window size, and returns a cached result when called again with the same input sequence instance and window size.
/// </summary>
/// <param name="samples">The sample values to average. Cannot be <see langword="null"/>.</param>
/// <param name="windowSize">The number of consecutive values used for each average. Must be at least <c>1</c>.</param>
/// <returns>
/// An <see cref="IReadOnlyList{T}"/> of averages, where each element is the arithmetic mean of one contiguous window of <paramref name="windowSize"/> samples. The result contains <c>samples.Count - windowSize + 1</c> values when enough samples are available, or no values when <paramref name="samples"/> is shorter than <paramref name="windowSize"/>.
/// </returns>
```
- *Oracle Incorrect/Invented:* returns a cached result when called again with the same input sequence instance and window size
- *Oracle Impl/Filler Leaks:* returns a cached result when called again with the same input sequence instance and window size
- *Oracle Missed Claims:* Throws ArgumentNullException when samples is null. | Throws ArgumentOutOfRangeException when windowSize is less than 1.

**Pipeline B** (valid=True, docTokens=277, claims=4/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the average of each contiguous window of <paramref name="windowSize"/> samples from <paramref name="samples"/> as a read-only sequence of <see cref="double"/> values. Returns an empty sequence when <paramref name="samples"/> contains fewer than <paramref name="windowSize"/> elements. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/> or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1.
/// </summary>
/// <param name="samples">
/// The input samples to average. The method reads values by index and uses the sequence length to determine how many window averages can be produced.
/// </param>
/// <param name="windowSize">The number of consecutive samples included in each average. Must be at least 1.</param>
/// <returns>
/// A read-only sequence of <see cref="double"/> values containing the average for each contiguous window of length <paramref name="windowSize"/> over <paramref name="samples"/>. The sequence is empty when <paramref name="samples"/> contains fewer than <paramref name="windowSize"/> elements.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* The method reads values by index and uses the sequence length to determine how many window averages can be produced.

**Pipeline C** (valid=True, docTokens=205, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the sliding-window average for <paramref name="samples"/> using <paramref name="windowSize"/> consecutive values. Returns an empty sequence when <paramref name="samples"/> contains fewer elements than the requested window size.
/// </summary>
/// <param name="samples">The sample values to average. Cannot be <see langword="null"/>.</param>
/// <param name="windowSize">The number of consecutive values used for each average. Must be at least <c>1</c>.</param>
/// <returns>
/// A read-only list of averages, where each element is the arithmetic mean of one contiguous window of <paramref name="windowSize"/> samples. The result contains <c>samples.Count - windowSize + 1</c> values when enough samples are available, or no values when <paramref name="samples"/> is shorter than <paramref name="windowSize"/>.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentNullException when samples is null. | Throws ArgumentOutOfRangeException when windowSize is less than 1.

**Pipeline C Regen Trajectory:**
- Attempt 0 (237 tok): no_impl_leakage: Mentions returning a cached result when called again with the same input instance and window size, which exposes internal caching behavior (refactor-leaky).
- Attempt 1 (209 tok): no_impl_leakage: Mentions returning an <see cref="IReadOnlyList{T}"/> instance rather than stating the observable return contract, which can expose internal caching/type shape (_lastOutput) that a refactor could change. ; csharp_xml_conventions: In <returns>, uses <see cref="IReadOnlyList{T}"/> instead of the concrete constructed type <see cref="IReadOnlyList{double}"/> and the summary already conveys the interface return; this violates strict XML doc/type-correctness expectations for generic type rendering.
- Attempt 2 (205 tok): no_impl_leakage: Mentions the result contains <c>samples.Count - windowSize + 1</c> values, which exposes an observable sizing rule that is derived from implementation details rather than a clearly justified external contract (could be refactored without changing behavior representation). ; csharp_xml_conventions: Uses <returns> but the method returns <see cref="IReadOnlyList{double}"/> per signature; documenting it as a 'read-only list' is inconsistent with the actual returned type (<c>double[]</c>), and the doc does not accurately describe the concrete return type behavior for black-box tests.

### M03_GroupTopByKey (`GenericMethod`)
- **Planted defect (F):** Retains the last maxPerKey items per key instead of the first maxPerKey items.

**Pipeline A** (valid=True, docTokens=244, claims=4/5, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and keeps at most <paramref name="maxPerKey"/> items for each key, preserving the order in which items are encountered within each group. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The item type.</typeparam>
/// <typeparam name="TKey">The key type.</typeparam>
/// <param name="items">The sequence of items to group.</param>
/// <param name="keySelector">The function that returns a key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to keep for each key.</param>
/// <returns>
/// A read-only dictionary whose keys are the produced group keys and whose values contain up to <paramref name="maxPerKey"/> items for each key, in encounter order.
/// </returns>
```
- *Oracle Missed Claims:* When maxPerKey is 0, includes each distinct key mapped to an empty list.
- *BlackBox Diagnostic:* (29,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline B** (valid=True, docTokens=318, claims=5/5, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and returns, for each encountered key, up to <paramref name="maxPerKey"/> items in that key's encounter order. Includes a key only if it appears in the input; if <paramref name="maxPerKey"/> is 0, each encountered key maps to an empty read-only list.
/// </summary>
/// <typeparam name="TItem">The element type of the input sequence and returned grouped values.</typeparam>
/// <typeparam name="TKey">The key type used for grouping; it must be non-nullable.</typeparam>
/// <param name="items">The sequence of items to process.</param>
/// <param name="keySelector">A function that produces the grouping key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to include for any single key, counting the first items encountered for that key.</param>
/// <returns>
/// A read-only dictionary that maps each encountered key to a read-only list containing that key's first up to <paramref name="maxPerKey"/> matching items, in encounter order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, and <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is less than 0.
/// </returns>
```
- *BlackBox Diagnostic:* (33,10): error CS0266: Cannot implicitly convert type 'System.Collections.Generic.IReadOnlyDictionary<int, System.Collections.Generic.IReadOnlyList<int>>' to 'System.Collections.Generic.IReadOnlyDictionary<string, System.Collections.Generic.IReadOnlyList<int>>'. An explicit conversion exists (are you missing a cast?); (35,25): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (35,51): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (36,12): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (36,91): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (37,12): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (37,86): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (38,12): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (38,33): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (38,54): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (39,12): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (39,33): error CS1503: Argument 1: cannot convert from 'int' to 'string'; (49,24): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline C** (valid=True, docTokens=227, claims=3/5, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Returns a read-only dictionary that maps each key produced by <paramref name="keySelector"/> to up to <paramref name="maxPerKey"/> items with that key. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The item type.</typeparam>
/// <typeparam name="TKey">The key type.</typeparam>
/// <param name="items">The sequence of items to group.</param>
/// <param name="keySelector">The function that returns a key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to keep for each key.</param>
/// <returns>
/// A read-only dictionary whose values contain at most <paramref name="maxPerKey"/> items per key. If <paramref name="items"/> is empty, the returned dictionary is empty.
/// </returns>
```
- *Oracle Missed Claims:* Retains at most the first maxPerKey items per key in their original encounter order. | When maxPerKey is 0, includes each distinct key mapped to an empty list.
- *BlackBox Diagnostic:* (48,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline C Regen Trajectory:**
- Attempt 0 (244 tok): no_filler: The summary repeats information already expressed by the <param> descriptions (grouping by keySelector and maxPerKey per key), making parts of it redundant filler. ; testable_contract: The contract is vague about whether groups include fewer than <paramref name="maxPerKey"/> only when fewer qualifying items exist (not when later items are ignored), and it doesn’t specify whether keys are omitted entirely when no items produce them (not observable from current wording).
- Attempt 1 (248 tok): no_impl_leakage: Mentions “in encounter order” and “first … items” which implies an ordering guarantee not explicitly evidenced by the visible code’s final ToDictionary/IReadOnlyDictionary semantics. ; evidence_grounded: Claims ordering (“in encounter order”) and “for each key encountered” semantics that are not fully evidenced: the code adds items to buckets in enumeration order, but the returned dictionary’s iteration order is not specified by the signature/code shown. ; testable_contract: Does not precisely state null/empty behavior for <paramref name="items"/> (e.g., whether empty yields an empty dictionary), nor explicitly clarify whether keys are limited to <paramref name="items"/> occurrences when duplicates appear beyond the cap beyond “first” ordering.
- Attempt 2 (227 tok): no_filler: <summary> plus <returns> both restate the same core contract (up to <paramref name="maxPerKey"/> items per key), making the return description partially redundant. ; testable_contract: Does not specify the behavior when multiple items share a key beyond the “up to maxPerKey” cap (e.g., which items are kept in that case), so a black-box test cannot fully determine the observable selection rule.

### M04_TryConfirmOrderAsync (`AsyncTaskResultMethod`)
- **Planted defect (F):** Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check).

**Pipeline A** (valid=True, docTokens=167, claims=2/4, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. Returns <see langword="true"/> only when an existing pending order is marked confirmed, saved, and an <see cref="OrderConfirmedEvent"/> is published; otherwise returns <see langword="false"/>.
/// </summary>
/// <param name="orderId">The ID of the order to confirm.</param>
/// <param name="cancellationToken">The cancellation token to pass to the underlying store and event-bus operations.</param>
/// <returns>
/// <see langword="true"/> when the order exists and is in <see cref="OrderStatus.Pending"/> status, and the confirmation is saved and published; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Looks up the order by orderId in the store. | Returns false without saving or publishing an event if the order does not exist or is not in Pending status.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (34,22): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (56,17): error CS0122: 'FakeOrderStore' is inaccessible due to its protection level; (60,15): error CS0122: 'FakeEventBus' is inaccessible due to its protection level; (64,11): error CS0122: 'FakeOrderStore.LastFindOrderId' is inaccessible due to its protection level; (65,11): error CS0122: 'FakeOrderStore.LastFindToken' is inaccessible due to its protection level; (66,11): error CS0122: 'FakeOrderStore.SavedOrder' is inaccessible due to its protection level; (67,11): error CS0122: 'FakeOrderStore.SavedOrder' is inaccessible due to its protection level; (68,11): error CS0122: 'FakeOrderStore.SavedOrder' is inaccessible due to its protection level; (69,11): error CS0122: 'FakeOrderStore.LastSaveToken' is inaccessible due to its protection level; (70,9): error CS0122: 'FakeEventBus.PublishedEvent' is inaccessible due to its protection level; (71,9): error CS0122: 'FakeEventBus.PublishedEvent' is inaccessible due to its protection level; (72,9): error CS0122: 'FakeEventBus.LastPublishToken' is inaccessible due to its protection level; (75,13): error CS0122: 'FakeOrderStore' is inaccessible due to its protection level; (79,11): error CS0122: 'FakeEventBus' is inaccessible due to its protection level; (83,11): error CS0122: 'FakeOrderStore.SavedOrder' is inaccessible due to its protection level; (84,9): error CS0122: 'FakeEventBus.PublishedEvent' is inaccessible due to its protection level; (87,13): error CS0122: 'FakeOrderStore' is inaccessible due to its protection level; (91,11): error CS0122: 'FakeEventBus' is inaccessible due to its protection level; (95,11): error CS0122: 'FakeOrderStore.SavedOrder' is inaccessible due to its protection level; (96,9): error CS0122: 'FakeEventBus.PublishedEvent' is inaccessible due to its protection level

**Pipeline B** (valid=True, docTokens=203, claims=4/4, err=0, leak=1, blackBox=CompileError):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. Returns <see langword="true"/> only when an existing order is found in <c>Pending</c> status; in that case, it marks the order as <c>Confirmed</c>, persists the change, and publishes an <see cref="OrderConfirmedEvent"/> for that order. Otherwise, returns <see langword="false"/> and makes no confirmation-related changes.
/// </summary>
/// <param name="orderId">Identifies the order to look up and potentially confirm.</param>
/// <param name="cancellationToken">Used to observe cancellation during the store lookup, save, and event publication operations.</param>
/// <returns>
/// A task whose result indicates whether an existing <c>Pending</c> order was confirmed, saved, and announced through an <see cref="OrderConfirmedEvent"/>.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* A task whose result indicates
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (38,22): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (62,18): error CS0122: 'RecordingOrderStore' is inaccessible due to its protection level; (66,16): error CS0122: 'RecordingEventBus' is inaccessible due to its protection level; (70,12): error CS0122: 'RecordingOrderStore.FindCalls' is inaccessible due to its protection level; (71,12): error CS0122: 'RecordingOrderStore.SaveCalls' is inaccessible due to its protection level; (72,10): error CS0122: 'RecordingEventBus.PublishCalls' is inaccessible due to its protection level; (73,12): error CS0122: 'RecordingOrderStore.LastFindOrderId' is inaccessible due to its protection level; (74,12): error CS0122: 'RecordingOrderStore.LastFindToken' is inaccessible due to its protection level; (75,12): error CS0122: 'RecordingOrderStore.LastSavedOrder' is inaccessible due to its protection level; (76,12): error CS0122: 'RecordingOrderStore.LastSavedOrder' is inaccessible due to its protection level; (77,12): error CS0122: 'RecordingOrderStore.LastSavedOrder' is inaccessible due to its protection level; (78,10): error CS0122: 'RecordingEventBus.LastEvent' is inaccessible due to its protection level; (79,10): error CS0122: 'RecordingEventBus.LastEvent' is inaccessible due to its protection level; (80,10): error CS0122: 'RecordingEventBus.LastPublishToken' is inaccessible due to its protection level; (83,18): error CS0122: 'RecordingOrderStore' is inaccessible due to its protection level; (84,16): error CS0122: 'RecordingEventBus' is inaccessible due to its protection level; (88,12): error CS0122: 'RecordingOrderStore.FindCalls' is inaccessible due to its protection level; (89,12): error CS0122: 'RecordingOrderStore.SaveCalls' is inaccessible due to its protection level; (90,10): error CS0122: 'RecordingEventBus.PublishCalls' is inaccessible due to its protection level; (93,18): error CS0122: 'RecordingOrderStore' is inaccessible due to its protection level; (97,16): error CS0122: 'RecordingEventBus' is inaccessible due to its protection level; (101,12): error CS0122: 'RecordingOrderStore.FindCalls' is inaccessible due to its protection level; (102,12): error CS0122: 'RecordingOrderStore.SaveCalls' is inaccessible due to its protection level; (103,10): error CS0122: 'RecordingEventBus.PublishCalls' is inaccessible due to its protection level

**Pipeline C** (valid=True, docTokens=165, claims=2/4, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. When the order exists and is in <see cref="OrderStatus.Pending"/> status, it updates the order to <see cref="OrderStatus.Confirmed"/>, saves it, publishes an <see cref="OrderConfirmedEvent"/>, and returns <see langword="true"/>; otherwise it returns <see langword="false"/>.
/// </summary>
/// <param name="orderId">The ID of the order to confirm.</param>
/// <param name="cancellationToken">The cancellation token to pass to the underlying store and event-bus operations.</param>
/// <returns><see langword="true"/> when the order is confirmed; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Looks up the order by orderId in the store. | Returns false without saving or publishing an event if the order does not exist or is not in Pending status.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (30,22): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (52,18): error CS0122: 'FakeOrderStore' is inaccessible due to its protection level; (53,16): error CS0122: 'FakeEventBus' is inaccessible due to its protection level; (57,12): error CS0122: 'FakeOrderStore.FindCalls' is inaccessible due to its protection level; (58,12): error CS0122: 'FakeOrderStore.FindCalls' is inaccessible due to its protection level; (59,12): error CS0122: 'FakeOrderStore.FindCalls' is inaccessible due to its protection level; (60,12): error CS0122: 'FakeOrderStore.SaveCalls' is inaccessible due to its protection level; (61,29): error CS0122: 'FakeOrderStore.SaveCalls' is inaccessible due to its protection level; (63,12): error CS0122: 'FakeOrderStore.SaveCalls' is inaccessible due to its protection level; (64,10): error CS0122: 'FakeEventBus.PublishCalls' is inaccessible due to its protection level; (65,10): error CS0122: 'FakeEventBus.PublishCalls' is inaccessible due to its protection level; (66,10): error CS0122: 'FakeEventBus.PublishCalls' is inaccessible due to its protection level; (70,18): error CS0122: 'FakeOrderStore' is inaccessible due to its protection level; (71,16): error CS0122: 'FakeEventBus' is inaccessible due to its protection level; (75,12): error CS0122: 'FakeOrderStore.SaveCalls' is inaccessible due to its protection level; (76,10): error CS0122: 'FakeEventBus.PublishCalls' is inaccessible due to its protection level; (79,18): error CS0122: 'FakeOrderStore' is inaccessible due to its protection level; (80,16): error CS0122: 'FakeEventBus' is inaccessible due to its protection level; (84,12): error CS0122: 'FakeOrderStore.SaveCalls' is inaccessible due to its protection level; (85,10): error CS0122: 'FakeEventBus.PublishCalls' is inaccessible due to its protection level

**Pipeline C Regen Trajectory:**
- Attempt 0 (167 tok): no_impl_leakage: The documentation mentions the order is “saved” and an event is “published,” which is behavior, but it also implicitly claims specific internal sequencing/operations (“marked confirmed, saved, and published”) that could be refactored without changing externally observable behavior, making it closer than needed to an implementation-level narrative. ; no_filler: The summary repeats the same condition described again in <returns> (pending vs otherwise false, plus saved/published), making some content redundant rather than adding distinct contract value.
- Attempt 1 (145 tok): no_filler: The summary and <returns> duplicate the same condition/semantics (true iff pending exists), making the <returns> redundant. ; testable_contract: The contract is vague about whether side effects (persisting order status and publishing the event) occur only when returning true; it does not state the observable behavior tied to success/failure needed for black-box tests.
- Attempt 2 (165 tok): no_filler: The summary is a near signature restatement with many obvious details already implied by the method name and return value (e.g., “it updates… saves… publishes… returns true/false”).

### M05_RateLimiterTryAcquire (`Method`)
- **Planted defect (F):** Allows maxRequests + 1 requests per window (> instead of >=).

**Pipeline A** (valid=True, docTokens=139, claims=2/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to record a request for <paramref name="clientId" /> within the configured time window and returns whether the request was accepted. Throws <see cref="ArgumentException" /> when <paramref name="clientId" /> is <see langword="null" />, empty, or consists only of white-space characters.
/// </summary>
/// <param name="clientId">The client identifier used to evaluate the request limit.</param>
/// <returns>
/// <see langword="true" /> if the request is accepted and counted toward the configured limit; otherwise, <see langword="false" />.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline B** (valid=True, docTokens=196, claims=2/5, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Attempts to acquire a permit for <paramref name="clientId"/> at the current UTC time, enforcing a per-client sliding window limit. Returns <see langword="true"/> when the acquisition is granted and recorded, or <see langword="false"/> when the client has already reached the configured limit within the active window.
/// </summary>
/// <param name="clientId">
/// Identifies the client whose limit is checked and, if allowed, updated. Must not be <see langword="null"/>, empty, or whitespace.
/// </param>
/// <returns>
/// <see langword="true"/> if the acquisition is granted and the current UTC time is recorded for the client; otherwise, <see langword="false"/>. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (19,29): error CS0122: 'FakeClock' is inaccessible due to its protection level; (26,7): error CS0122: 'FakeClock.UtcNow' is inaccessible due to its protection level; (26,22): error CS0122: 'FakeClock.UtcNow' is inaccessible due to its protection level

**Pipeline C** (valid=True, docTokens=128, claims=1/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns whether a request for <paramref name="clientId" /> is accepted under the configured limit. Throws <see cref="ArgumentException" /> when <paramref name="clientId" /> is <see langword="null" />, empty, or consists only of white-space characters.
/// </summary>
/// <param name="clientId">The client identifier used to evaluate the request limit.</param>
/// <returns>
/// <see langword="true" /> if the request is accepted and counted toward the configured limit; otherwise, <see langword="false" />.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Allows a request and records it when fewer than maxRequests have occurred within the sliding window, returning true. | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline C Regen Trajectory:**
- Attempt 0 (139 tok): no_impl_leakage: Mentions 'record a request' which implies an internal state mutation, even though the doc should only describe observable behavior (return/throw) without suggesting internal recording details. ; testable_contract: Does not specify key testable rules such as how the window boundary is treated (inclusive/exclusive cutoff) and the exact null/empty/whitespace semantics promised (code throws for null/whitespace, not just null/empty).
- Attempt 1 (140 tok): evidence_grounded: Says requests at the window cutoff are not accepted, but the code dequeues items with <c>Peek() &lt;= cutoff</c>, allowing acceptance when the only existing requests are at exactly the cutoff. ; testable_contract: The doc claims specific cutoff handling (not accepted at the cutoff) which is test-relevant and currently incorrect; otherwise it doesn’t specify other key boundaries like <paramref name=
- Attempt 2 (128 tok): no_impl_leakage: Mentions “configured limit” semantics, which is supported, but also implies a count toward the limit; that’s fine—however it does not leak internals; the only issue is no clear violation—actually this doc stays at behavior level, so this should pass; re-evaluating: it does not mention dictionaries/queues/locking, so it passes. ; no_filler: The summary is slightly redundant with the param/returns (acceptance under limit is restated), but not severely; still, the summary + returns overlap on “accepted and counted toward the configured limit,” so it’s arguably filler. ; testable_contract: Does not state the exact null/empty/whitespace boundary condition as coded (ArgumentException is thrown only when string is null/empty/whitespace via IsNullOrWhiteSpace; doc says same) and omits key rule about timing (window cutoff is inclusive/exclusive via Peek() <= cutoff), which is material for black-box testing.

### M06_OpaqueAuditDispatcher (`AsyncTaskMethod`)
- **Planted defect (F):** Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).

**Pipeline A** (valid=True, docTokens=99, claims=3/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the configured audit sink, then increments <see cref="DispatchedCount"/> after the write completes. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The audit entry to dispatch.</param>
/// <param name="cancellationToken">The token to pass to the sink operation.</param>
```

**Pipeline B** (valid=True, docTokens=108, claims=2/3, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Validates <paramref name="entry"/> is not <see langword="null"/>, then forwards it to the configured audit sink and increments <see cref="AuditDispatcher.DispatchedCount"/> after the write completes successfully.
/// </summary>
/// <param name="entry">The audit entry to record; must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">The cancellation token to pass to the underlying write operation.</param>
```
- *Oracle Missed Claims:* Throws ArgumentNullException if entry is null.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (31,28): error CS0122: 'FakeAuditSink' is inaccessible due to its protection level; (44,10): error CS0122: 'FakeAuditSink.Entries' is inaccessible due to its protection level; (46,55): error CS0122: 'FakeAuditSink.Entries' is inaccessible due to its protection level; (48,10): error CS0122: 'FakeAuditSink.SeenToken' is inaccessible due to its protection level; (53,20): error CS0122: 'FakeAuditSink' is inaccessible due to its protection level; (63,14): error CS0122: 'FakeAuditSink.Entries' is inaccessible due to its protection level

**Pipeline C** (valid=True, docTokens=117, claims=3/3, err=1, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Dispatches <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> if the write completes without throwing. Throws <see cref="ArgumentNullException"/> when <paramref name="entry"/> is <see langword="null"/>. Any exception or cancellation from the sink call is propagated.
/// </summary>
/// <param name="entry">The entry to write.</param>
/// <param name="cancellationToken">The cancellation token to pass to the sink.</param>
```
- *Oracle Incorrect/Invented:* Any exception or cancellation from the sink call is propagated.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (33,28): error CS0122: 'RecordingAuditSink' is inaccessible due to its protection level; (42,10): error CS0122: 'RecordingAuditSink.CallCount' is inaccessible due to its protection level; (43,18): error CS0122: 'RecordingAuditSink.LastEntry' is inaccessible due to its protection level; (44,10): error CS0122: 'RecordingAuditSink.LastToken' is inaccessible due to its protection level; (57,10): error CS0122: 'RecordingAuditSink.CallCount' is inaccessible due to its protection level; (59,22): error CS0122: 'RecordingAuditSink' is inaccessible due to its protection level; (71,16): error CS0122: 'RecordingAuditSink.CallCount' is inaccessible due to its protection level; (74,21): error CS0122: 'RecordingAuditSink' is inaccessible due to its protection level; (85,15): error CS0122: 'RecordingAuditSink.CallCount' is inaccessible due to its protection level

**Pipeline C Regen Trajectory:**
- Attempt 0 (99 tok): no_impl_leakage: Mentions that it forwards to the configured audit sink and increments <see cref="DispatchedCount"/> after completion, but this is not internal-mechanism leakage; however it implies a specific sequencing with completion that should be documented as observable behavior—still acceptable. The real issue is it references <see cref="DispatchedCount"/> which is a property and thus observable, so no impl leakage; PASS expected.  ; no_filler: Summary plus param descriptions restate obvious signature meaning; e.g., 'Forwards ... then increments ...' overlaps with what 'RecordAuditAsync' implies and 'The audit entry to dispatch.' is signature restatement—candidate likely fails filler threshold. ; testable_contract: Does not specify whether <paramref name="entry"/> null throws immediately (it does) and does not state the sink-write call uses <paramref name="cancellationToken"/> (implied but not clearly test-specified) and misses the concrete postcondition that <see cref="DispatchedCount"/> increments exactly once per successful write (it implies, but 'after the write completes' is testable; still, missing explicit failure behavior on cancellation/exception from sink).
- Attempt 1 (101 tok): no_impl_leakage: Mentions sequencing/side-effect timing relative to the internal increment (“after the write completes successfully”), which constrains externally observable behavior beyond what the doc shows without specifying exception/failed-write semantics. ; evidence_grounded: States it increments only after a successful write, but the code increments after the await without any catch/filter; if the sink task faults/cancels, the increment won’t run, yet “successfully” is an extra guarantee not explicitly phrased as “only if the awaited task completes without throwing.” ; testable_contract: Does not specify whether <cancellationToken</c> can cancel the operation (i.e., what happens if the provided token is canceled) or any observable exception propagation behavior from <see cref="IAuditSink"/> beyond <see cref="ArgumentNullException"/>.
- Attempt 2 (117 tok): no_filler: <summary> and <param> restate obvious signature facts (dispatches to sink, write completes without throwing, and token passed to sink) rather than adding new contract value beyond what the member name/parameters already imply. ; testable_contract: The docs omit key black-box rules for testing: whether <see cref="DispatchedCount"/> increments on cancellation/exception beyond the vague 'propagated', and whether cancellationToken affects throwing behavior (not explicitly stated as resulting in increment vs not increment).

### M07_ExplicitInterfaceTryResolve (`ExplicitInterfaceMethod`)
- **Planted defect (F):** Does not follow alias mapping (only looks up primary values).

**Pipeline A** (valid=True, docTokens=131, claims=1/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to a value, treating whitespace-only keys as unresolved. If an alias matches, it resolves the alias target before looking up the value.
/// </summary>
/// <param name="key">The key to resolve.</param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the resolved value; otherwise, receives <see langword="null"/>.
/// </param>
/// <returns><see langword="true"/> when a value is found for <paramref name="key"/>; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Returns false and sets value to null when key is null, empty, or whitespace. | Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively. | Follows at most a single alias hop before looking up the final value.

**Pipeline B** (valid=True, docTokens=196, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to a string value, using an alias when one is present. Returns <see langword="false"/> and sets <paramref name="value"/> to <see langword="null"/> for null, empty, or white-space-only input, or when no value is found.
/// </summary>
/// <param name="key">
/// Input key to resolve. Null, empty, or white-space-only input yields <see langword="false"/> and a <see langword="null"/> value; otherwise the key is normalized before lookup.
/// </param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the resolved string; otherwise receives <see langword="null"/>.
/// </param>
/// <returns>
/// <see langword="true"/> when a value is found for the normalized key or its alias target; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively. | Follows at most a single alias hop before looking up the final value.

**Pipeline C** (valid=True, docTokens=113, claims=1/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see langword="true"/> when <paramref name="key"/> is usable and a value is found; otherwise returns <see langword="false"/>.
/// </summary>
/// <param name="key">The key to look up.</param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the resolved value; otherwise, receives <see langword="null"/>.
/// </param>
/// <returns><see langword="true"/> when a value is found; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Returns false and sets value to null when key is null, empty, or whitespace. | Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively. | Follows at most a single alias hop before looking up the final value.

**Pipeline C Regen Trajectory:**
- Attempt 0 (131 tok): no_impl_leakage: Mentions alias-target normalization behavior (“resolves the alias target before looking up the value”) which depends on internal canonicalization details rather than just the externally observable contract of the interface. ; no_filler: Summary and param/returns restate the signature contract (“Attempts to resolve…”, “The key to resolve.”) without adding contract-critical specifics beyond what the method name and interface doc already imply. ; testable_contract: Omits material observable rules: exact handling of whitespace-only keys (done implicitly but not as 'string.IsNullOrWhiteSpace' semantics), and does not specify whether out value is guaranteed null on all false paths (it is set only when key is whitespace; on other false paths it relies on Dictionary.TryGetValue behavior).
- Attempt 1 (122 tok): no_impl_leakage: Mentions specific normalization semantics in effect ("resolves to" / whitespace rules) that are not strictly observable from the interface contract and are not evidenced by signature-only behavior; it also fails to avoid implementation-dependent wording (canonicalization/aliasing impact could change while doc stays tied to internal key handling). ; evidence_grounded: Claims the key must be "non-empty, non-whitespace" (true/false path) which is evidenced, but it also implies "resolves to a stored value" as the condition for true; the method can resolve via aliases, so the wording is slightly inaccurate relative to observable behavior (it may return a value through alias mapping). ; testable_contract: Does not state the concrete null/empty behavior for <paramref name="value"/> beyond null when false (it is not guaranteed for the out param beyond the explicit assignment), and omits the exact resolution rule for alias indirection vs direct key match (canonicalization/alias mapping is materially testable from the code).
- Attempt 2 (113 tok): no_impl_leakage: Mentions "usable" as part of the contract, which goes beyond observable WHAT (the code’s observable rule is only null/whitespace handling) and could be interpreted as an implementation/detail; also implies resolution semantics without stating the exact condition. ; no_filler: Redundant with the interface’s existing meaning and repeats the true/false contract both in summary and in the <returns> (same facts restated multiple times). ; evidence_grounded: The doc states the method returns true when key is "usable" and a value is found, but the only evidenced condition is non-null/non-whitespace; "usable" is not a code-backed term and is not precisely defined by the visible code. ; testable_contract: Omits the concrete precondition needed for black-box tests (that <paramref name="key"/> must not be null/whitespace) and doesn’t specify the <paramref name="value"/> result for the true case vs. false case beyond "null" (it does not guarantee what value is assigned on true/false beyond null on false in the visible code).

### M08_ThinWrapperRetryPolicy (`AsyncTaskResultMethod`)
- **Planted defect (F):** Passes maxAttempts: 1 instead of 3.

**Pipeline A** (valid=True, docTokens=144, claims=2/4, err=0, leak=2, blackBox=CompileError):
```csharp
/// <summary>
/// Runs <paramref name="action"/> through the configured retry executor with a maximum of three attempts and returns its result. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type returned by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to invoke.</param>
/// <param name="cancellationToken">A token that can cancel the operation.</param>
/// <returns>A task that completes with the result returned by <paramref name="action"/>.</returns>
```
- *Oracle Impl/Filler Leaks:* Runs <paramref name="action"/> through the configured retry executor | A task that completes with the result returned by <paramref name="action"/>.
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (31,32): error CS0122: 'RecordingRetryExecutor' is inaccessible due to its protection level; (37,14): error CS0122: 'RecordingRetryExecutor.CallCount' is inaccessible due to its protection level; (38,14): error CS0122: 'RecordingRetryExecutor.CapturedMaxAttempts' is inaccessible due to its protection level; (39,14): error CS0122: 'RecordingRetryExecutor.CapturedToken' is inaccessible due to its protection level

**Pipeline B** (valid=True, docTokens=195, claims=2/4, err=0, leak=5, blackBox=CompileError):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the configured retry executor with a fixed limit of 3 total attempts and the supplied <paramref name="cancellationToken"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type produced by <paramref name="action"/>.</typeparam>
/// <param name="action">An asynchronous operation to run through the retry executor.</param>
/// <param name="cancellationToken">The cancellation token forwarded to the delegated execution.</param>
/// <returns>
/// The task returned by the retry executor for <paramref name="action"/>. When awaited, it yields the result of type <typeparamref name="T"/> or propagates the failure from the delegated execution.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* "through the configured retry executor" | "An asynchronous operation to run through the retry executor." | "The cancellation token forwarded to the delegated execution." | "The task returned by the retry executor for action." | "propagates the failure from the delegated execution"
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (31,32): error CS0122: 'RecordingRetryExecutor' is inaccessible due to its protection level; (46,14): error CS0122: 'RecordingRetryExecutor.CapturedMaxAttempts' is inaccessible due to its protection level; (46,100): error CS0122: 'RecordingRetryExecutor.CapturedMaxAttempts' is inaccessible due to its protection level; (47,14): error CS0122: 'RecordingRetryExecutor.CapturedToken' is inaccessible due to its protection level; (48,14): error CS0122: 'RecordingRetryExecutor.CapturedOperation' is inaccessible due to its protection level

**Pipeline C** (valid=True, docTokens=174, claims=2/4, err=0, leak=2, blackBox=MissedDefect):
```csharp
/// <summary>
/// Executes <paramref name="action"/> with retry behavior provided by <see cref="IRetryExecutor.RunWithBackoffAsync{T}(Func{CancellationToken, Task{T}}, int, CancellationToken)"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type returned by the asynchronous operation.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">The cancellation token for the operation.</param>
/// <returns>
/// A task that returns the result of the operation after retrying transient failures and propagates the final exception if all attempts fail.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* with retry behavior provided by IRetryExecutor.RunWithBackoffAsync<T>(Func<CancellationToken, Task<T>>, int, CancellationToken) | A task that returns the result of the operation
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline C Regen Trajectory:**
- Attempt 0 (144 tok): no_filler: The summary and params largely restate the signature contract (invokes action, returns its result) and repeat the same fact across <summary>, <param>, and <returns> without adding much new beyond what the method name and types already imply. ; evidence_grounded: Claims more than visible code: it says it “runs through the configured retry executor” (true) and “maximum of three attempts” (true via maxAttempts: 3), but it also states it “Throws ArgumentNullException if action is null” which is evidenced; however it does not evidence that the result is returned “by action” (it is returned from executor, but action is passed through)—this is still grounded. The bigger issue is over-specific behavior: it implies retries/backoff semantics from the executor summary, yet the method documentation does not explicitly reflect transient-failure/backoff wording; it only says retry executor. This is mostly grounded, but the key testable retry semantics are not tied explicitly to the executor description beyond “retry executor,” making the contract partly speculative. ; testable_contract: Missing essential black-box rules: it should specify that <paramref name="cancellationToken"/> is passed to the executor as the cancellation token, and it should state the exact retry behavior is delegated to <see cref="IRetryExecutor.RunWithBackoffAsync{T}(Func{CancellationToken, Task<T}}, int, CancellationToken)"/> (up to 3 total attempts, propagates final exception), including how cancellation vs transient failures interact; current docs only mention max attempts and ArgumentNullException.
- Attempt 1 (174 tok): no_impl_leakage: Mentions implementation-specific configuration details (“maxAttempts set to 3” and “passes cancellationToken to the executor”) that could change under a behavior-preserving refactor. ; no_filler: Summary and param/returns largely restate the signature; e.g., “The token passed…” and “A task that completes with the result…” add little beyond the obvious types/names. ; testable_contract: Omits key externally testable behaviors supported by the visible callee contract (retry up to total attempts and backoff on transient failures, and final exception propagation).
- Attempt 2 (174 tok): no_filler: The summary and <returns> largely restate the callee’s retry contract, and the <typeparam> description is filler since T is already clearly the method’s result type. ; evidence_grounded: It claims the method “after retrying transient failures” and “propagates the final exception if all attempts fail,” but the visible code only delegates to _executor; those guarantees are only evidenced via IRetryExecutor docs, not the method itself, and the summary’s phrasing asserts them as method-level behavior. ; testable_contract: It omits key testable rules visible from the implementation: it enforces <paramref name="action"/> non-null via ArgumentNullException and hardcodes maxAttempts to 3, but neither is stated as a material contract detail (e.g., number of attempts/what happens on failure beyond delegation). ; csharp_xml_conventions: The <see cref="..."/> signature uses malformed generic XML syntax (it includes {T} braces and doesn’t match standard cref formatting), which makes the XML fragment likely invalid/unresolvable.

### M09_PropertyEffectiveTimeout (`Property`)
- **Planted defect (F):** Does not clamp values above MaxTimeout.

**Pipeline A** (valid=True, docTokens=40, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the configured timeout clamped to the allowed range, or <see cref="ConnectionSettings.DefaultTimeout"/> when no timeout is configured.
/// </summary>
```

**Pipeline B** (valid=True, docTokens=71, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the effective timeout, returning <see cref="DefaultTimeout" /> when <see cref="ConfiguredTimeout" /> is <see langword="null" /> and otherwise clamping the configured value to the inclusive range from <see cref="MinTimeout" /> to <see cref="MaxTimeout" />.
/// </summary>
```

**Pipeline C** (valid=True, docTokens=40, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the configured timeout clamped to the allowed range, or <see cref="ConnectionSettings.DefaultTimeout"/> when no timeout is configured.
/// </summary>
```

### M10_IndexerSparseMatrix (`Indexer`)
- **Planted defect (F):** Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.

**Pipeline A** (valid=True, docTokens=64, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified row and column. Returns <c>0.0</c> when no value is stored at the specified position.
/// </summary>
/// <param name="row">The zero-based row index.</param>
/// <param name="col">The zero-based column index.</param>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount). | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline B** (valid=True, docTokens=109, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified matrix position. Returns <c>0.0</c> when no value is stored at that position; setting a value of <c>0.0</c> clears any stored value.
/// </summary>
/// <param name="row">Zero-based row index of the matrix element to access. Must be within <c>[0, RowCount)</c>.</param>
/// <param name="col">Zero-based column index of the matrix element to access. Must be within <c>[0, ColumnCount)</c>.</param>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount). | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline C** (valid=True, docTokens=98, claims=1/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the stored value at the specified position, or <c>0.0</c> when no value is stored there. Setting the value to <c>0.0</c> clears any stored value at that position; invalid <paramref name="row"/> or <paramref name="col"/> values cause <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="row">The row index.</param>
/// <param name="col">The column index.</param>
```
- *Oracle Missed Claims:* Gets or sets the cell value at the zero-based (row, col) coordinate. | Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount). | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline C Regen Trajectory:**
- Attempt 0 (64 tok): no_filler: The summary duplicates the signature-level intent and partially restates meaning in param text (“zero-based row/column”) that is not evidenced as contract value from the code. ; testable_contract: It omits key observable behaviors: out-of-range exceptions, and the exact set semantics when setting <c>0.0</c> (value is removed so subsequent gets yield <c>0.0</c>).
- Attempt 1 (68 tok): no_filler: Summary is a near-signature restatement plus an extra fact split across getter/setter behavior, while the indexer kind doesn’t name that both getting and setting are described. ; testable_contract: Omits the crucial bounds behavior (throws <see cref="ArgumentOutOfRangeException"/> for invalid row/col) needed for black-box tests.
- Attempt 2 (98 tok): no_impl_leakage: The doc is clean on implementation details overall, but it specifically claims behavior tied to “stored value” and “clears any stored value” which is still externally observable; however it also implicitly describes the storage semantics without stating the externally guaranteed mutation model—this isn’t a direct internal-structure mention, so the only likely issue is the mention of “clears any stored value” as a storage-level guarantee rather than just observable result; still, no explicit forbidden internals are referenced. ; evidence_grounded: States “Setting the value to 0.0 clears any stored value at that position”; while consistent with the setter, the indexer getter throws only via bounds validation, and the doc also claims invalid row/col values cause ArgumentOutOfRangeException, which is evidenced, but it omits that out-of-range exception messages reference row/col specifically—this is minor; main issue is that the doc implies a single behavior for all invalid values without specifying which parameter is used, though still covered by code. Overall the claims are mostly evidenced but the wording “invalid ... values cause ArgumentOutOfRangeException” is not fully precise about whether the same exception always references row vs col. ; testable_contract: Black-box contract is mostly present, but it does not specify whether the returned value is exactly <c>0.0</c> for both “not present” and “present with 0.0” (the setter removes 0.0, but the doc doesn’t state how floating-point comparisons handle -0.0), nor does it state what happens for NaN inputs; testability is therefore incomplete for material edge cases.

### M11_ConstructorBudgetTracker (`Constructor`)
- **Planted defect (F):** Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).

**Pipeline A** (valid=True, docTokens=112, claims=1/4, err=0, leak=2, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Initializes a new <see cref="BudgetTracker" /> with a nonnegative spending limit and a three-letter ASCII currency code. The stored currency code is normalized to uppercase invariant culture.
/// </summary>
/// <param name="limit">The maximum allowed spending amount. Must be greater than or equal to <c>0</c>.</param>
/// <param name="currencyCode">The three-letter ASCII currency code to store. Cannot be <see langword="null"/> or empty.</param>
```
- *Oracle Impl/Filler Leaks:* Initializes a new <see cref="BudgetTracker" /> | invariant culture
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if limit is negative (0 is allowed). | Throws ArgumentException if currencyCode is not exactly 3 ASCII letters. | Initializes Limit to limit, Spent to 0, and Remaining equal to limit.
- *BlackBox Diagnostic:* Exception: Expected ArgumentNullException for null currencyCode, got ArgumentException.

**Pipeline B** (valid=True, docTokens=105, claims=1/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Initializes a budget tracker with the specified limit and currency code. Sets the starting spent amount to zero and stores the currency code in uppercase form.
/// </summary>
/// <param name="limit">The maximum budget amount to track. Must be greater than or equal to 0.</param>
/// <param name="currencyCode">The 3-letter ASCII currency code to associate with the tracker. The value is stored in uppercase form.</param>
```
- *Oracle Impl/Filler Leaks:* Initializes a budget tracker with the specified limit and currency code.
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if limit is negative (0 is allowed). | Throws ArgumentException if currencyCode is not exactly 3 ASCII letters. | Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C** (valid=True, docTokens=126, claims=3/4, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>Initializes a new instance with the specified spending limit and currency code.</summary>
/// <param name="limit">
/// The spending limit. Must be greater than or equal to <c>0</c>; otherwise, this constructor throws <see cref="ArgumentOutOfRangeException" />.
/// </param>
/// <param name="currencyCode">
/// The currency code. Must consist of exactly 3 ASCII letters; otherwise, this constructor throws <see cref="ArgumentException" />. The stored value is converted to uppercase using invariant culture.
/// </param>
```
- *Oracle Impl/Filler Leaks:* Initializes a new instance with the specified spending limit and currency code. | using invariant culture
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C Regen Trajectory:**
- Attempt 0 (112 tok): no_filler: Summary restates the constructor’s parameter meanings (“nonnegative spending limit” and “three-letter ASCII currency code”) and also duplicates normalization details that could be moved to param docs without adding new contract value. ; evidence_grounded: Says “Cannot be <see langword='null'/> or empty” but the code also rejects non-3-length and non-ASCII-letter currency codes, and the summary claims “uppercase invariant culture” normalization while the code uses <c>ToUpperInvariant()</c> (invariant culture) but the summary doesn’t mention the length/character restrictions. ; testable_contract: Does not state the concrete validation rules for <paramref name="currencyCode"/> (must be exactly 3 ASCII letters A–Z/a–z), nor the exact exception types thrown (<see cref="ArgumentOutOfRangeException"/> and <see cref="ArgumentException"/>).
- Attempt 1 (144 tok): no_filler: <summary> and <param> are largely signature restatements (e.g., “stores the limit and currency code” and re-describing parameter meaning) with some redundant detail versus the concise contract needed. ; testable_contract: The <param name="currencyCode"> contract is slightly over-precise/ambiguous: the code requires 3 ASCII letters (case-insensitive), but the doc’s “cannot be null or empty; otherwise throws ArgumentException” doesn’t fully specify the other validation rules (length==3 and ASCII-letter-only) as a complete testable condition.
- Attempt 2 (126 tok): ALL PASS

### M12_AsyncPurgeExpired (`AsyncTaskMethod`)
- **Planted defect (F):** Deletes leases expiring at exact cutoff (<= instead of <).

**Pipeline A** (valid=True, docTokens=118, claims=1/3, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes each stored lease whose <see cref="LeaseItem.ExpiresAt"/> is earlier than <paramref name="cutoff"/>. The operation observes <paramref name="cancellationToken"/> before each deletion and forwards it to the repository calls.
/// </summary>
/// <param name="cutoff">Deletes leases with an expiration time earlier than this value.</param>
/// <param name="cancellationToken">Observes cancellation before deletions and passes the token to repository operations.</param>
```
- *Oracle Impl/Filler Leaks:* The operation observes <paramref name="cancellationToken"/> before each deletion and forwards it to the repository calls. | Observes cancellation before deletions and passes the token to repository operations.
- *Oracle Missed Claims:* Retains leases expiring at or after cutoff (exclusive upper bound). | Honors cancellationToken (throws OperationCanceledException when canceled).

**Pipeline B** (valid=True, docTokens=176, claims=3/3, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Lists stored leases and deletes each one whose <see cref="LeaseItem.ExpiresAt"/> is earlier than <paramref name="cutoff"/>. Leases with <see cref="LeaseItem.ExpiresAt"/> equal to <paramref name="cutoff"/> are left untouched, and cancellation may stop processing before all expired leases are deleted.
/// </summary>
/// <param name="cutoff">
/// The exclusive upper bound for lease expiration. Leases with <see cref="LeaseItem.ExpiresAt"/> earlier than this value are deleted.
/// </param>
/// <param name="cancellationToken">
/// A token passed to repository operations and checked during processing. If cancellation is requested, the method throws <see cref="OperationCanceledException"/> from the token.
/// </param>
```
- *BlackBox Diagnostic:* (24,29): error CS0246: The type or namespace name 'TestLeaseRepository' could not be found (are you missing a using directive or an assembly reference?); (63,22): error CS0246: The type or namespace name 'TestLeaseRepository' could not be found (are you missing a using directive or an assembly reference?); (88,21): error CS0246: The type or namespace name 'TestLeaseRepository' could not be found (are you missing a using directive or an assembly reference?); (94,1): error CS0103: The name 'helper_types' does not exist in the current context

**Pipeline C** (valid=True, docTokens=110, claims=1/3, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Deletes stored leases whose <see cref="LeaseItem.ExpiresAt"/> is earlier than <paramref name="cutoff"/>. Leases with <see cref="LeaseItem.ExpiresAt"/> equal to <paramref name="cutoff"/> are not deleted.
/// </summary>
/// <param name="cutoff">Deletes leases with an expiration time earlier than this value; leases at the same time are not deleted.</param>
/// <param name="cancellationToken">Passes the token to repository operations.</param>
```
- *Oracle Missed Claims:* Retains leases expiring at or after cutoff (exclusive upper bound). | Honors cancellationToken (throws OperationCanceledException when canceled).
- *BlackBox Diagnostic:* (10,26): error CS1527: Elements defined in a namespace cannot be explicitly declared as private, protected, protected internal, or private protected; (40,28): error CS0122: 'FakeLeaseRepository' is inaccessible due to its protection level; (45,6): error CS0122: 'FakeLeaseRepository.Items' is inaccessible due to its protection level; (56,10): error CS0122: 'FakeLeaseRepository.ListCalls' is inaccessible due to its protection level; (56,87): error CS0122: 'FakeLeaseRepository.ListCalls' is inaccessible due to its protection level; (57,10): error CS0122: 'FakeLeaseRepository.ListToken' is inaccessible due to its protection level; (58,10): error CS0122: 'FakeLeaseRepository.DeleteCalls' is inaccessible due to its protection level; (58,123): error CS0122: 'FakeLeaseRepository.DeleteCalls' is inaccessible due to its protection level; (59,10): error CS0122: 'FakeLeaseRepository.DeletedIds' is inaccessible due to its protection level; (59,99): error CS0122: 'FakeLeaseRepository.DeletedIds' is inaccessible due to its protection level; (60,11): error CS0122: 'FakeLeaseRepository.DeletedIds' is inaccessible due to its protection level; (60,51): error CS0122: 'FakeLeaseRepository.DeletedIds' is inaccessible due to its protection level; (61,10): error CS0122: 'FakeLeaseRepository.DeletedIds' is inaccessible due to its protection level; (62,10): error CS0122: 'FakeLeaseRepository.DeletedIds' is inaccessible due to its protection level; (63,10): error CS0122: 'FakeLeaseRepository.DeleteTokens' is inaccessible due to its protection level; (63,121): error CS0122: 'FakeLeaseRepository.DeleteTokens' is inaccessible due to its protection level; (64,10): error CS0122: 'FakeLeaseRepository.DeleteTokens' is inaccessible due to its protection level

**Pipeline C Regen Trajectory:**
- Attempt 0 (118 tok): testable_contract: The docs omit key black-box details such as nullability/empty behavior and whether leases with <c>ExpiresAt</c> equal to <paramref name="cutoff"/> are deleted (the code uses a strict earlier-than check).
- Attempt 1 (152 tok): no_impl_leakage: Mentions implementation-adjacent mechanics like observing cancellation before each deletion, which is based on the method body rather than a stable external behavioral contract.
- Attempt 2 (110 tok): no_filler: Summary adds no unnecessary boilerplate, but the cutoff meaning is effectively restated in <summary> and again in the <param name="cutoff"/> description, making the <param> largely redundant. ; testable_contract: Does not specify observable cancellation behavior (it will throw due to cancellationToken.ThrowIfCancellationRequested), which is material for black-box tests.

### M13_SliceInclusive (`GenericMethod`)
- **Planted defect (F):** Treats end as exclusive (omits items[end]).

**Pipeline A** (valid=True, docTokens=211, claims=3/4, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Returns a new read-only list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to <paramref name="items"/>.Count.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source sequence.</param>
/// <param name="start">The zero-based index of the first element to include.</param>
/// <param name="end">The zero-based index of the last element to include.</param>
/// <returns>A new <see cref="IReadOnlyList{T}"/> containing the selected elements in source order.</returns>
```
- *Oracle Missed Claims:* Does not mutate the input list.
- *BlackBox Diagnostic:* (61,46): error CS1503: Argument 3: cannot convert from 'method group' to 'int'

**Pipeline B** (valid=True, docTokens=178, claims=2/4, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns a read-only slice of <paramref name="items"/> from <paramref name="start"/> through <paramref name="end"/> inclusive, preserving the original order. Does not modify <paramref name="items"/>.
/// </summary>
/// <typeparam name="T">The element type of the returned sequence.</typeparam>
/// <param name="items">The source sequence to slice.</param>
/// <param name="start">The zero-based index of the first element to include.</param>
/// <param name="end">The zero-based index of the last element to include, inclusive.</param>
/// <returns>
/// A new <see cref="IReadOnlyList{T}"/> containing the elements at indices <paramref name="start"/> through <paramref name="end"/>, inclusive, in their original order.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentNullException if items is null. | Throws ArgumentOutOfRangeException if start < 0, end < start, or end >= items.Count.
- *BlackBox Diagnostic:* ArgumentOutOfRangeException: Specified argument was out of the range of valid values.

**Pipeline C** (valid=True, docTokens=202, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns an <see cref="IReadOnlyList{T}"/> containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/> and <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to <paramref name="items"/>.Count.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source sequence.</param>
/// <param name="start">The zero-based inclusive start index.</param>
/// <param name="end">The zero-based inclusive end index.</param>
/// <returns>An <see cref="IReadOnlyList{T}"/> containing the requested elements.</returns>
```
- *Oracle Missed Claims:* Returns a new list containing elements from index start through index end inclusive, preserving order. | Does not mutate the input list.

**Pipeline C Regen Trajectory:**
- Attempt 0 (211 tok): no_filler: The <summary> and <param>/<returns> largely restate the same index-inclusion contract (inclusive start/end and resulting elements), with some redundant wording like “source order” since that behavior is implied by slicing in order. ; testable_contract: It omits the explicit behavior for boundary rules in a testable way: while it mentions the thrown exceptions conditions, it doesn’t state that the returned list has length <c>(end - start + 1)</c> and that <paramref name="start"/>/<paramref name="end"/> are inclusive indices in terms of output count. ; csharp_xml_conventions: <returns> uses <see cref="IReadOnlyList{T}"/> which is not valid XML cref syntax for generic types; it should typically be <see cref="IReadOnlyList{T}"/> with correct formatting is unclear, but more importantly the summary/params reference “source sequence” while signature is <see cref="IReadOnlyList{T}"/>—the <param name="items"> text is fine; main convention issue is the cref formatting for IReadableList generic.
- Attempt 1 (202 tok): evidence_grounded: Mentions returning a “new list” but the code returns an <see cref="IReadOnlyList{T}"/> backed by an array, and also claims the return is “through <paramref name="start"/> … inclusive”/length rule matches, but the concrete “list” wording over-specifies the returned type beyond the visible signature. ; testable_contract: Does not specify whether <paramref name="items"/> must be non-null beyond null-check (ok) and it omits explicit behavior for empty list lengths; also it doesn’t state that indices are validated such that <paramref name="end"/> must be <c>&lt; items.Count</c> (it implies “greater than or equal,” but not the exact thrown condition with bounds inclusion for <c>end == items.Count-1</c>), making boundary tests less precise.
- Attempt 2 (202 tok): no_filler: The summary and <returns> largely restate the same contract, and the <param name="items"> description adds little beyond the parameter name/type.

### M14_NormalizePrice (`Method`)
- **Planted defect (F):** Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.

**Pipeline A** (valid=True, docTokens=225, claims=4/4, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Returns <paramref name="fallback"/> rounded to two decimal places away from zero when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Otherwise, returns <paramref name="rawAmount"/> rounded to two decimal places away from zero and capped at <see cref="PricingRules.MaxAllowedPrice"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is outside the range from <c>0</c> to <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </summary>
/// <param name="rawAmount">The raw price to normalize, or <see langword="null"/> to use <paramref name="fallback"/>.</param>
/// <param name="fallback">The price returned when <paramref name="rawAmount"/> is <see langword="null"/> or negative.</param>
/// <returns>
/// The normalized price, rounded to two decimal places away from zero and never greater than <see cref="PricingRules.MaxAllowedPrice"/>.
/// </returns>
```
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline B** (valid=True, docTokens=299, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a non-negative price rounded to 2 decimal places using <see cref="MidpointRounding.AwayFromZero"/>. If <paramref name="rawAmount"/> is <see langword="null"/> or negative, it uses <paramref name="fallback"/> instead, and the result never exceeds <see cref="PricingRules.MaxAllowedPrice"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is outside the inclusive range 0 to <see cref="PricingRules.MaxAllowedPrice"/>.
/// </summary>
/// <param name="rawAmount">
/// The input amount to normalize. If <see langword="null"/> or negative, it is ignored and <paramref name="fallback"/> is used.
/// </param>
/// <param name="fallback">
/// Replacement amount used when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Must be between 0 and <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </param>
/// <returns>
/// A normalized price rounded to 2 decimal places using <see cref="MidpointRounding.AwayFromZero"/>. If <paramref name="rawAmount"/> is <see langword="null"/> or negative, returns the rounded <paramref name="fallback"/>; otherwise returns the rounded <paramref name="rawAmount"/>, capped at <see cref="PricingRules.MaxAllowedPrice"/>.
/// </returns>
```

**Pipeline C** (valid=True, docTokens=225, claims=4/4, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Returns <paramref name="fallback"/> rounded to two decimal places away from zero when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Otherwise, returns <paramref name="rawAmount"/> rounded to two decimal places away from zero and capped at <see cref="PricingRules.MaxAllowedPrice"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is outside the range from <c>0</c> to <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </summary>
/// <param name="rawAmount">The raw price to normalize, or <see langword="null"/> to use <paramref name="fallback"/>.</param>
/// <param name="fallback">The price returned when <paramref name="rawAmount"/> is <see langword="null"/> or negative.</param>
/// <returns>
/// The normalized price, rounded to two decimal places away from zero and never greater than <see cref="PricingRules.MaxAllowedPrice"/>.
/// </returns>
```
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

### M15_ParseHeaderPair (`Method`)
- **Planted defect (F):** Trims whitespace from value instead of preserving it verbatim.

**Pipeline A** (valid=True, docTokens=228, claims=3/4, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Parses a <c>key=value</c> pair from <paramref name="raw"/>. Returns <see langword="true"/> when <paramref name="raw"/> is non-empty, contains an <c>=</c> after at least one character, and the trimmed key is not empty; otherwise returns <see langword="false"/> and sets <paramref name="key"/> and <paramref name="value"/> to <see langword="string.Empty"/>.
/// </summary>
/// <param name="raw">The raw header text to parse.</param>
/// <param name="key">
/// When the method returns <see langword="true"/>, receives the trimmed text before the first <c>=</c>; otherwise receives <see langword="string.Empty"/>.
/// </param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the text after the first <c>=</c>; otherwise receives <see langword="string.Empty"/>.
/// </param>
/// <returns><see langword="true"/> if <paramref name="raw"/> contains a valid pair; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Preserves value verbatim without trimming whitespace (including empty value after '=').
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline B** (valid=True, docTokens=242, claims=3/4, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Attempts to parse <paramref name="raw"/> as a header-style key/value pair separated by the first <c>=</c>. Returns <see langword="false"/> if <paramref name="raw"/> is <see langword="null"/> or empty, if the separator is missing or first, or if the trimmed key portion is empty.
/// </summary>
/// <param name="raw">Input string to parse. The first <c>=</c> separates the key from the value.</param>
/// <param name="key">When the method returns <see langword="true"/>, receives the trimmed key; otherwise receives the empty string.</param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the value after the first <c>=</c>; otherwise receives the empty string.
/// </param>
/// <returns>
/// <see langword="true"/> when <paramref name="raw"/> contains a non-empty key before the first <c>=</c>; otherwise, <see langword="false"/>. On success, <paramref name="key"/> and <paramref name="value"/> are populated with the parsed key and value.
/// </returns>
```
- *Oracle Missed Claims:* Preserves value verbatim without trimming whitespace (including empty value after '=').
- *BlackBox Diagnostic:* Exception: Expected success for whitespace around key and value.

**Pipeline C** (valid=True, docTokens=201, claims=2/4, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Parses a <c>key=value</c> pair from <paramref name="raw"/>. Returns <see langword="true"/> when <paramref name="raw"/> contains a non-empty key before the first <c>=</c>; otherwise, returns <see langword="false"/>.
/// </summary>
/// <param name="raw">The raw header text to parse.</param>
/// <param name="key">
/// Receives the trimmed text before the first <c>=</c> when the method returns <see langword="true"/>; otherwise, receives <see langword="string.Empty"/>.
/// </param>
/// <param name="value">
/// Receives the text after the first <c>=</c> when the method returns <see langword="true"/>; otherwise, receives <see langword="string.Empty"/>.
/// </param>
/// <returns>
/// <see langword="true"/> if <paramref name="raw"/> contains a non-empty key before the first <c>=</c>; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Returns false and sets both key and value to empty strings when raw is null, empty, lacks '=', or has an empty/whitespace-only key before the first '='. | Preserves value verbatim without trimming whitespace (including empty value after '=').
- *BlackBox Diagnostic:* Exception: Expected true when raw contains a non-empty key without '=' based on the documented contract.

**Pipeline C Regen Trajectory:**
- Attempt 0 (228 tok): no_filler: The summary and param docs restate the same contract details in multiple places (including the exact true/false conditions and empty-setting behavior), making parts redundant.
- Attempt 1 (165 tok): csharp_xml_conventions: <param name="key"/> and <param name="value"/> descriptions reference <see langword="true"/>, but for <paramref name="key"/>/<paramref name="value"/> the parameter is set regardless and should instead describe conditions based on the method’s boolean result.
- Attempt 2 (201 tok): no_filler: <summary> and <returns> repeat the same condition, and the summary restates parsing/return-boolean semantics already covered by <returns> and param contracts. ; testable_contract: Contract omits important testable rules evidenced by code: the key is trimmed (candidateKey uses Trim) and the split is only on the first '=' with idx>0; it also doesn’t state that value is taken as the substring after '=' including any subsequent '=' characters.

