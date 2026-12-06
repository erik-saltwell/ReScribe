# Spike 14 Raw Experiment Report

- **Generator:** `gpt-6-luna`
- **Judge:** `gpt-6-luna`
- **Oracle Evaluator:** `gpt-5.4-2026-03-05`
- **Black-Box Test Generator:** `gpt-5.4-mini-2026-03-17`
- **Corpus size:** 15 C# members across 5 categories
- **Total run wall time:** 234.6s

## 1. Pipeline Summary (A vs. B vs. C vs. D)

| Metric | Pipeline A (Single-Pass) | Pipeline B (Two-Step IR) | Pipeline C (Judge + Regen) | Pipeline D (Contract-First 1-Pass) |
|---|---:|---:|---:|---:|
| Roslyn Deterministic XML Valid | 15/15 | 15/15 | 14/15 | 15/15 |
| Oracle All-5-Rubric Pass | 11/15 | 12/15 | 10/15 | 12/15 |
| Claim Coverage (total) | 50/59 (84.7%) | 45/59 (76.3%) | 49/59 (83.1%) | 49/59 (83.1%) |
| Incorrect / Invented Claims | 2 | 7 | 4 | 3 |
| Impl-Detail / Filler Leaks | 5 | 15 | 5 | 9 |
| Avg Doc Tokens (approx) | 159.9 | 165.9 | 151.7 | 139.9 |
| Claims Covered / 100 Doc Tokens | 2.08 | 1.81 | 2.15 | 2.34 |
| Black-Box Caught Defect (R pass, F fail) | 13/15 | 10/15 | 13/15 | 12/15 |
| Black-Box Missed Defect (R pass, F pass) | 0/15 | 2/15 | 0/15 | 0/15 |
| Black-Box Failed on Reference (R fail) | 1/15 | 1/15 | 2/15 | 1/15 |
| Black-Box Compile Errors | 1/15 | 2/15 | 0/15 | 2/15 |
| Total Prompt Tokens (all 15) | 22,042 | 33,671 | 87,384 | 24,007 |
| Total Completion Tokens (all 15) | 5,812 | 12,805 | 36,794 | 10,515 |
| Avg Total Tokens / Member | 1857 | 3098 | 8279 | 2301 |
| Avg Serial Latency / Member (ms) | 3040 | 6204 | 16461 | 4478 |
| LLM Calls (all 15) | 15 | 30 | 62 | 15 |

## 2. Judge & Regen Mechanics (Pipeline C)

- **Pass-1 pass rate (Cheap Judge `gpt-6-luna`):** 4/15 (26.7%)
- **Pass-1 pass rate (Frontier Oracle `gpt-5.4-2026-03-05`):** 11/15 (73.3%)
- **Cases triggering Regen #1:** 11/15
- **Cases triggering Regen #2:** 5/15

### Per-Dimension Failure Breakdown & Judge Reliability (Pass-1 Drafts, N=15)

| Dimension | Oracle Fails | Batched Cheap Fails | Parallel Cheap Fails | Batched Agree vs Oracle | Batched TP/FP/FN | Parallel Agree vs Oracle | Parallel TP/FP/FN |
|---|---:|---:|---:|---:|---|---:|---|
| `no_impl_leakage` | 2 | 0 | 1 | 13/15 (87%) | TP=0 FP=0 FN=2 | 12/15 (80%) | TP=0 FP=1 FN=2 |
| `no_filler` | 2 | 11 | 8 | 4/15 (27%) | TP=1 FP=10 FN=1 | 5/15 (33%) | TP=0 FP=8 FN=2 |
| `evidence_grounded` | 1 | 1 | 1 | 13/15 (87%) | TP=0 FP=1 FN=1 | 13/15 (87%) | TP=0 FP=1 FN=1 |
| `testable_contract` | 0 | 3 | 1 | 12/15 (80%) | TP=0 FP=3 FN=0 | 14/15 (93%) | TP=0 FP=1 FN=0 |
| `csharp_xml_conventions` | 0 | 0 | 0 | 15/15 (100%) | TP=0 FP=0 FN=0 | 15/15 (100%) | TP=0 FP=0 FN=0 |

### Batched vs. Parallel Per-Dimension Judge Overhead (15 Pass-1 Drafts)

| Mode | Prompt Tokens | Completion Tokens | Total Tokens | Avg Wall Latency (ms) | Calls/Member |
|---|---:|---:|---:|---:|---:|
| Batched (1 call) | 21,336 | 9,566 | 30,902 | 4048 | 1 |
| Parallel (5 calls) | 45,795 | 10,652 | 56,447 | 2182 | 5 |

## 3. Per-Case Breakdown

| Case | Cat | Claims (A / B / C / D) | Err (A/B/C/D) | Leak (A/B/C/D) | DocTok (A/B/C/D) | C Regens | BlackBox (A / B / C / D) |
|---|---|---|---|---|---|---:|---|
| `M01_NormalizeTagBatch` | DataProcessing | 4/5 / 3/5 / 3/5 / 2/5 | 1/1/1/1 | 0/2/0/1 | 104/130/119/106 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / FailedOnReference |
| `M02_ComputeWindowAverages` | DataProcessing | 4/4 / 4/4 / 4/4 / 4/4 | 0/1/0/0 | 0/1/1/0 | 167/266/189/164 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M03_GroupTopByKey` | DataProcessing | 5/5 / 5/5 / 5/5 / 5/5 | 1/1/2/0 | 1/0/0/1 | 268/306/278/205 | 2 | CaughtDefect / CaughtDefect / CaughtDefect / CompileError |
| `M04_TryConfirmOrderAsync` | StatefulCoordinator | 2/4 / 3/4 / 2/4 / 4/4 | 0/0/0/1 | 0/0/0/0 | 162/162/112/126 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M05_RateLimiterTryAcquire` | StatefulCoordinator | 2/5 / 1/5 / 3/5 / 3/5 | 0/1/1/0 | 0/3/1/1 | 170/140/216/146 | 2 | CaughtDefect / CaughtDefect / FailedOnReference / CaughtDefect |
| `M06_OpaqueAuditDispatcher` | StatefulCoordinator | 3/3 / 3/3 / 3/3 / 3/3 | 0/1/0/1 | 0/1/0/0 | 107/122/104/112 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M07_ExplicitInterfaceTryResolve` | WrapperAndExplicitInterface | 3/4 / 4/4 / 3/4 / 4/4 | 0/0/0/0 | 0/0/0/0 | 180/151/180/143 | 0 | CaughtDefect / FailedOnReference / CaughtDefect / CaughtDefect |
| `M08_ThinWrapperRetryPolicy` | WrapperAndExplicitInterface | 4/4 / 3/4 / 4/4 / 3/4 | 0/0/0/0 | 2/3/2/3 | 166/168/166/179 | 0 | FailedOnReference / CompileError / FailedOnReference / CaughtDefect |
| `M09_PropertyEffectiveTimeout` | MemberKinds | 2/2 / 2/2 / 2/2 / 2/2 | 0/0/0/0 | 0/0/0/0 | 55/39/55/59 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M10_IndexerSparseMatrix` | MemberKinds | 3/4 / 2/4 / 3/4 / 3/4 | 0/0/0/0 | 0/0/0/0 | 134/124/134/94 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M11_ConstructorBudgetTracker` | MemberKinds | 4/4 / 3/4 / 3/4 / 3/4 | 0/0/0/0 | 0/2/0/1 | 144/141/95/141 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M12_AsyncPurgeExpired` | MemberKinds | 2/3 / 3/3 / 2/3 / 2/3 | 0/2/0/0 | 2/3/1/2 | 110/177/83/115 | 2 | CompileError / CompileError / CaughtDefect / CompileError |
| `M13_SliceInclusive` | BoundaryValidation | 4/4 / 2/4 / 4/4 / 3/4 | 0/0/0/0 | 0/0/0/0 | 205/212/181/165 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M14_NormalizePrice` | BoundaryValidation | 4/4 / 4/4 / 4/4 / 4/4 | 0/0/0/0 | 0/0/0/0 | 197/186/190/192 | 2 | CaughtDefect / MissedDefect / CaughtDefect / CaughtDefect |
| `M15_ParseHeaderPair` | BoundaryValidation | 4/4 / 3/4 / 4/4 / 4/4 | 0/0/0/0 | 0/0/0/0 | 230/164/174/151 | 2 | CaughtDefect / MissedDefect / CaughtDefect / CaughtDefect |

## 4. Side-by-Side Generated Comments & Regen Details

### M01_NormalizeTagBatch (`Method`)
- **Planted defect (F):** Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).

**Pipeline A** (valid=True, docTokens=104, claims=4/5, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Trims each non-null, non-whitespace tag and converts it to invariant lowercase; ignores null or whitespace-only entries. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">The tags to normalize.</param>
/// <returns>The normalized tags, deduplicated using ordinal equality and ordered ascending by ordinal comparison.</returns>
```
- *Oracle Incorrect/Invented:* deduplicated using ordinal equality
- *Oracle Missed Claims:* Deduplicates tags case-insensitively.

**Pipeline B** (valid=True, docTokens=130, claims=3/5, err=1, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the normalized tags in ordinal ascending order with ordinal duplicates removed. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// The sequence of nullable tags to enumerate; null and whitespace-only values are omitted, and each remaining value is trimmed and converted to lowercase invariantly.
/// </param>
/// <returns>A non-null read-only list of the normalized tags, or an empty list if no eligible tags remain.</returns>
```
- *Oracle Incorrect/Invented:* Returns the normalized tags in ordinal ascending order with ordinal duplicates removed.
- *Oracle Impl/Filler Leaks:* The sequence of nullable tags to enumerate | A non-null read-only list of the normalized tags, or an empty list if no eligible tags remain.
- *Oracle Missed Claims:* Ignores null, empty, and whitespace-only entries. | Deduplicates tags case-insensitively.

**Pipeline C** (valid=True, docTokens=119, claims=3/5, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Trims each non-null, non-whitespace tag and converts it to invariant lowercase; ignores null or whitespace-only entries. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">A possibly empty sequence of tag values.</param>
/// <returns>
/// The normalized tags, deduplicated using ordinal equality and ordered ascending by ordinal comparison; an empty input produces an empty result.
/// </returns>
```
- *Oracle Incorrect/Invented:* The normalized tags, deduplicated using ordinal equality
- *Oracle Missed Claims:* Ignores null, empty, and whitespace-only entries. | Deduplicates tags case-insensitively.

**Pipeline D** (valid=True, docTokens=106, claims=2/5, err=1, leak=1, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns normalized, non-null tags deduplicated by ordinal equality and sorted in ascending ordinal order. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">The sequence of tags to normalize; null and whitespace-only elements are ignored.</param>
/// <returns>The normalized tags, or an empty list if no non-null tags remain.</returns>
```
- *Oracle Incorrect/Invented:* deduplicated by ordinal equality
- *Oracle Impl/Filler Leaks:* The normalized tags, or an empty list if no non-null tags remain.
- *Oracle Missed Claims:* Ignores null, empty, and whitespace-only entries. | Trims surrounding whitespace and converts tags to lowercase (invariant). | Deduplicates tags case-insensitively.
- *BlackBox Diagnostic:* Exception: Expected 3 normalized tags, got 2.

**Pipeline C Regen Trajectory:**
- Attempt 0 (104 tok): no_filler: The parameter description “The tags to normalize” restates the parameter name without adding contract value. ; testable_contract: The documentation does not state that an empty input produces an empty result.
- Attempt 1 (119 tok): ALL PASS

### M02_ComputeWindowAverages (`Method`)
- **Planted defect (F):** Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.

**Pipeline A** (valid=True, docTokens=167, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the arithmetic mean of each contiguous window of <paramref name="windowSize"/> samples, in input order. Returns an empty list when <paramref name="samples"/> contains fewer than <paramref name="windowSize"/> values; throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/> or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than <c>1</c>.
/// </summary>
/// <param name="samples">The input samples to average.</param>
/// <param name="windowSize">The number of consecutive samples in each window.</param>
/// <returns>The window averages, with one value for each complete window.</returns>
```

**Pipeline B** (valid=True, docTokens=266, claims=4/4, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the arithmetic mean of each contiguous window of <paramref name="windowSize"/> samples, ordered by starting index; the result contains <c>samples.Count - windowSize + 1</c> averages when enough samples are available, and is empty otherwise. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1. After a non-empty computation, a call with the same <paramref name="samples"/> object and <paramref name="windowSize"/> returns the same result object, even if the samples have changed; an empty result does not replace that prior result.
/// </summary>
/// <param name="samples">The ordered values to average in contiguous windows.</param>
/// <param name="windowSize">The number of consecutive samples in each window; must be at least 1.</param>
/// <returns>
/// A non-null read-only list of window averages, or an empty list when <paramref name="samples"/> contains fewer values than <paramref name="windowSize"/>.
/// </returns>
```
- *Oracle Incorrect/Invented:* After a non-empty computation, a call with the same samples object and windowSize returns the same result object, even if the samples have changed; an empty result does not replace that prior result.
- *Oracle Impl/Filler Leaks:* After a non-empty computation, a call with the same <paramref name="samples"/> object and <paramref name="windowSize"/> returns the same result object, even if the samples have changed; an empty result does not replace that prior result.

**Pipeline C** (valid=True, docTokens=189, claims=4/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the arithmetic mean of each contiguous window of <paramref name="windowSize"/> samples, in input order. Returns an empty list when <paramref name="samples"/> contains fewer than <paramref name="windowSize"/> values; throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/> or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than <c>1</c>.
/// </summary>
/// <param name="samples">The input samples to average.</param>
/// <param name="windowSize">The number of consecutive samples in each window.</param>
/// <returns>
/// A list with <c>samples.Count - windowSize + 1</c> values when <paramref name="samples"/> contains at least <paramref name="windowSize"/> values.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* A list with samples.Count - windowSize + 1 values when samples contains at least windowSize values.

**Pipeline D** (valid=True, docTokens=164, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the arithmetic mean of each contiguous window of samples, in input order; returns an empty result when samples contains fewer values than windowSize. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1.
/// </summary>
/// <param name="samples">The ordered values to average.</param>
/// <param name="windowSize">The number of consecutive values in each window; must be at least 1.</param>
/// <returns>The averages of the contiguous windows in input order, or an empty list if no complete window fits.</returns>
```

**Pipeline C Regen Trajectory:**
- Attempt 0 (167 tok): no_filler: The <returns> text repeats the summary’s statement that the result contains averages for each complete window.
- Attempt 1 (189 tok): ALL PASS

### M03_GroupTopByKey (`GenericMethod`)
- **Planted defect (F):** Retains the last maxPerKey items per key instead of the first maxPerKey items.

**Pipeline A** (valid=True, docTokens=268, claims=5/5, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Groups items by the key returned by <paramref name="keySelector"/> and returns up to the first <paramref name="maxPerKey"/> items for each key, preserving input order within each group. The selector is invoked once per item; when <paramref name="maxPerKey"/> is <c>0</c>, encountered keys map to empty lists. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/>, <paramref name="keySelector"/>, or a selected key is <see langword="null"/>, and <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of the items being grouped.</typeparam>
/// <typeparam name="TKey">The non-null type of keys returned by <paramref name="keySelector"/>.</typeparam>
/// <param name="items">The items to group.</param>
/// <param name="keySelector">The function that selects a key for each item.</param>
/// <param name="maxPerKey">The maximum number of items retained for each key; zero retains none.</param>
/// <returns>A read-only dictionary mapping each encountered key to its retained items.</returns>
```
- *Oracle Incorrect/Invented:* "Throws ArgumentNullException if ... a selected key is null"
- *Oracle Impl/Filler Leaks:* "The selector is invoked once per item"

**Pipeline B** (valid=True, docTokens=306, claims=5/5, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Groups encountered items by the keys returned by <paramref name="keySelector"/>, retaining the first <paramref name="maxPerKey"/> items per key in enumeration order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of items in the input sequence and returned groups.</typeparam>
/// <typeparam name="TKey">The non-nullable key type produced by <paramref name="keySelector"/>.</typeparam>
/// <param name="items">The sequence to enumerate; <paramref name="keySelector"/> is invoked once for each encountered item.</param>
/// <param name="keySelector">Produces the grouping key for each encountered item.</param>
/// <param name="maxPerKey">
/// The maximum number of items retained per key. Zero is allowed and produces an empty group for every encountered key.
/// </param>
/// <returns>
/// A read-only dictionary containing each encountered key and a read-only list of up to <paramref name="maxPerKey"/> items for that key, in input enumeration order. The dictionary is empty when <paramref name="items"/> is empty.
/// </returns>
```
- *Oracle Incorrect/Invented:* <paramref name="keySelector"/> is invoked once for each encountered item.

**Pipeline C** (valid=True, docTokens=278, claims=5/5, err=2, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Groups items by the key returned by <paramref name="keySelector"/> and returns up to the first <paramref name="maxPerKey"/> items for each key, preserving input order within each group. The selector is invoked once per item; when <paramref name="maxPerKey"/> is <c>0</c>, encountered keys map to empty lists. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/>, <paramref name="keySelector"/>, or a selected key is <see langword="null"/>, and <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of the items being grouped.</typeparam>
/// <typeparam name="TKey">The non-null type of keys returned by <paramref name="keySelector"/>.</typeparam>
/// <param name="items">The sequence whose items are grouped.</param>
/// <param name="keySelector">Selects the grouping key for each item.</param>
/// <param name="maxPerKey">The maximum number of items retained for each key.</param>
/// <returns>
/// A read-only dictionary mapping each encountered key to its retained items; an empty input produces an empty dictionary.
/// </returns>
```
- *Oracle Incorrect/Invented:* "The selector is invoked once per item" | "Throws ArgumentNullException if ... a selected key is null"

**Pipeline D** (valid=True, docTokens=205, claims=5/5, err=0, leak=1, blackBox=CompileError):
```csharp
/// <summary>
/// Groups items by the keys selected from them, retaining at most <paramref name="maxPerKey"/> items per key in enumeration order. Includes encountered keys with empty lists when the limit is zero; throws for null arguments or a negative limit.
/// </summary>
/// <typeparam name="TItem">The type of the items.</typeparam>
/// <typeparam name="TKey">The non-null key type used to group items.</typeparam>
/// <param name="items">The items to enumerate and group.</param>
/// <param name="keySelector">The function that selects a grouping key for each item.</param>
/// <param name="maxPerKey">The maximum number of items retained for each key; zero retains none.</param>
/// <returns>
/// A dictionary whose keys are the selected keys and whose values contain up to <paramref name="maxPerKey"/> matching items in enumeration order.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* A dictionary whose keys are the selected keys and whose values contain up to <paramref name="maxPerKey"/> matching items in enumeration order.
- *BlackBox Diagnostic:* (52,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline C Regen Trajectory:**
- Attempt 0 (268 tok): no_filler: The parameter descriptions largely restate facts already given in the summary, such as what is grouped and how keys are selected. ; testable_contract: It does not specify that an empty input produces an empty dictionary.
- Attempt 1 (269 tok): no_filler: The summary repeats the null and nonnegative preconditions already stated in the corresponding <param> tags.
- Attempt 2 (278 tok): ALL PASS

### M04_TryConfirmOrderAsync (`AsyncTaskResultMethod`)
- **Planted defect (F):** Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check).

**Pipeline A** (valid=True, docTokens=162, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see langword="false"/> if no order with <paramref name="orderId"/> exists or its status is not <see cref="OrderStatus.Pending"/>. Otherwise, marks the order confirmed, saves it, publishes an <see cref="OrderConfirmedEvent"/> for its ID, and returns <see langword="true"/> after both operations complete.
/// </summary>
/// <param name="orderId">ID of the order to confirm.</param>
/// <param name="cancellationToken">Token passed to the order store and event bus operations.</param>
/// <returns>
/// <see langword="true"/> if the order was pending and both the save and event publication completed; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Looks up the order by orderId in the store. | Returns false without saving or publishing an event if the order does not exist or is not in Pending status.

**Pipeline B** (valid=True, docTokens=162, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to confirm a pending order by saving it with <c>Confirmed</c> status and then publishing an <see cref="OrderConfirmedEvent"/> containing its ID. Returns <see langword="false"/> when no order is found or its status is not <c>Pending</c>.
/// </summary>
/// <param name="orderId">ID used to look up the order.</param>
/// <param name="cancellationToken">Cancellation token passed to the lookup, save, and event publication calls.</param>
/// <returns>
/// <see langword="true"/> after the confirmed order is saved and its event is published; otherwise, <see langword="false"/> when the lookup returns no order or the order is not pending.
/// </returns>
```
- *Oracle Missed Claims:* Returns false without saving or publishing an event if the order does not exist or is not in Pending status.

**Pipeline C** (valid=True, docTokens=112, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// For a pending order, marks it confirmed, saves it, and publishes an <see cref="OrderConfirmedEvent"/> for its ID.
/// </summary>
/// <param name="orderId">ID of the order to confirm.</param>
/// <param name="cancellationToken">Token passed to the order store and event bus operations.</param>
/// <returns>
/// <see langword="true"/> if the order was pending and both the save and event publication completed; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Looks up the order by orderId in the store. | Returns false without saving or publishing an event if the order does not exist or is not in Pending status.

**Pipeline D** (valid=True, docTokens=126, claims=4/4, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Confirms and saves an existing Pending order, then publishes an OrderConfirmedEvent for it. Returns false when the order is missing or is not Pending; exceptions from the store or event bus are not handled.
/// </summary>
/// <param name="orderId">ID of the order to look up.</param>
/// <param name="cancellationToken">Token passed to each store and event-bus operation.</param>
/// <returns>A value indicating whether a Pending order was saved as Confirmed and its confirmation event was published.</returns>
```
- *Oracle Incorrect/Invented:* exceptions from the store or event bus are not handled

**Pipeline C Regen Trajectory:**
- Attempt 0 (162 tok): no_filler: The summary already states the true/false outcomes and completion conditions that the <returns> section repeats.
- Attempt 1 (112 tok): ALL PASS

### M05_RateLimiterTryAcquire (`Method`)
- **Planted defect (F):** Allows maxRequests + 1 requests per window (> instead of >=).

**Pipeline A** (valid=True, docTokens=170, claims=2/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Grants an acquisition if the number of previously granted acquisitions for <paramref name="clientId"/> with timestamps strictly later than the current UTC time minus the configured window is below the configured maximum; otherwise returns <see langword="false"/>. Timestamps at the cutoff are excluded. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
/// <param name="clientId">The client identifier; identifiers are compared using ordinal, case-sensitive comparison.</param>
/// <returns><see langword="true"/> if the acquisition is granted; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline B** (valid=True, docTokens=140, claims=1/5, err=1, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Determines whether the client can acquire a request under the configured sliding window; client identifiers are compared ordinally, and requests timestamped at or before the window cutoff are expired. Reads the current UTC time and throws ArgumentException if clientId is null, empty, or whitespace; a client entry may be created even when acquisition is denied.
/// </summary>
/// <param name="clientId">The client identifier whose unexpired requests are checked.</param>
/// <returns>true if the request is acquired and recorded; otherwise, false.</returns>
```
- *Oracle Incorrect/Invented:* a client entry may be created even when acquisition is denied
- *Oracle Impl/Filler Leaks:* requests timestamped at or before the window cutoff are expired | Reads the current UTC time | a client entry may be created even when acquisition is denied
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Allows a request and records it when fewer than maxRequests have occurred within the sliding window, returning true. | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline C** (valid=True, docTokens=216, claims=3/5, err=1, leak=1, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Checks whether <paramref name="clientId"/> can acquire a request by comparing prior grants still counted for that identifier with the configured maximum. On a nondecreasing clock, prior grants timestamped at or before the current UTC time minus the configured window are excluded; if the clock moves backward, such grants may remain counted when later-timestamped grants precede them in acquisition order. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
/// <param name="clientId">The client identifier; identifiers are compared using ordinal, case-sensitive comparison.</param>
/// <returns>
/// Returns <see langword="true"/> and records a grant at the current UTC time when capacity is available; otherwise, returns <see langword="false"/> and records no new grant.
/// </returns>
```
- *Oracle Incorrect/Invented:* On a nondecreasing clock, prior grants timestamped at or before the current UTC time minus the configured window are excluded; if the clock moves backward, such grants may remain counted when later-timestamped grants precede them in acquisition order.
- *Oracle Impl/Filler Leaks:* On a nondecreasing clock, prior grants timestamped at or before the current UTC time minus the configured window are excluded; if the clock moves backward, such grants may remain counted when later-timestamped grants precede them in acquisition order.
- *Oracle Missed Claims:* Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.
- *BlackBox Diagnostic:* Exception: Identifiers must be compared ordinally and case-sensitively.

**Pipeline D** (valid=True, docTokens=146, claims=3/5, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to admit a request for <paramref name="clientId"/> using the configured sliding window. After removing timestamps at or before the window cutoff, returns <see langword="false"/> if the remaining count meets or exceeds the configured maximum; otherwise records the current UTC timestamp and returns <see langword="true"/>. Throws <see cref="ArgumentException"/> for a null, empty, or whitespace-only client identifier.
/// </summary>
/// <param name="clientId">Identifies the client whose request limit is checked.</param>
/// <returns>Whether the request is admitted.</returns>
```
- *Oracle Impl/Filler Leaks:* After removing timestamps at or before the window cutoff
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Thread-safe for concurrent callers.

**Pipeline C Regen Trajectory:**
- Attempt 0 (170 tok): no_filler: The <returns> repeats the false outcome already stated in the summary. ; evidence_grounded: The timestamp-count claim can be inaccurate if the clock moves backward, because older timestamps behind a newer queue entry are not removed.
- Attempt 1 (195 tok): testable_contract: It does not explicitly state that a successful acquisition records a grant, or that a rejected acquisition leaves the grant history unchanged.
- Attempt 2 (216 tok): ALL PASS

### M06_OpaqueAuditDispatcher (`AsyncTaskMethod`)
- **Planted defect (F):** Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).

**Pipeline A** (valid=True, docTokens=107, claims=3/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the audit sink and increments <see cref="DispatchedCount"/> after the sink call completes successfully. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The audit entry to forward; must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">The token passed to the audit sink.</param>
```

**Pipeline B** (valid=True, docTokens=122, claims=3/3, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Writes <paramref name="entry"/> through the configured sink and increments <see cref="DispatchedCount"/> only after the write completes successfully; a failed write does not increment the count. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The non-null audit entry to submit.</param>
/// <param name="cancellationToken">The cancellation token passed unchanged to the sink's write operation.</param>
```
- *Oracle Incorrect/Invented:* a failed write does not increment the count
- *Oracle Impl/Filler Leaks:* the cancellation token passed unchanged to the sink's write operation

**Pipeline C** (valid=True, docTokens=104, claims=3/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the audit sink and increments <see cref="DispatchedCount"/> after the sink call completes successfully. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The actor and action represented by the audit entry.</param>
/// <param name="cancellationToken">The token passed to the audit sink.</param>
```

**Pipeline D** (valid=True, docTokens=112, claims=3/3, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards the audit entry and cancellation token to the configured sink, then increments DispatchedCount only after the sink completes successfully. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/> and propagates sink failures.
/// </summary>
/// <param name="entry">The non-null audit entry to forward.</param>
/// <param name="cancellationToken">The cancellation token forwarded to the sink.</param>
```
- *Oracle Incorrect/Invented:* propagates sink failures

**Pipeline C Regen Trajectory:**
- Attempt 0 (107 tok): no_filler: The <param name="entry"> text repeats that the entry is forwarded and must be non-null, both already stated in the summary.
- Attempt 1 (104 tok): ALL PASS

### M07_ExplicitInterfaceTryResolve (`ExplicitInterfaceMethod`)
- **Planted defect (F):** Does not follow alias mapping (only looks up primary values).

**Pipeline A** (valid=True, docTokens=180, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Resolves <paramref name="key"/> after trimming it and collapsing whitespace; matching is case-insensitive, and a matching alias is resolved before looking up the value.
/// </summary>
/// <param name="key">
/// The key to resolve; leading and trailing whitespace is ignored and consecutive whitespace is treated as a single space. A <see langword="null"/> or whitespace-only key is not resolved.
/// </param>
/// <param name="value">
/// Receives the resolved value when the method returns <see langword="true"/>; receives <see langword="null"/> when it returns <see langword="false"/>.
/// </param>
/// <returns>
/// <see langword="true"/> if a value is found for the normalized key or its alias; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Follows at most a single alias hop before looking up the final value.

**Pipeline B** (valid=True, docTokens=151, claims=4/4, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to an associated value, following a matching alias as a one-step redirect. Key matching is case-insensitive after trimming leading and trailing whitespace and collapsing consecutive whitespace; null, empty, or whitespace-only keys are not resolved.
/// </summary>
/// <param name="key">The key to resolve.</param>
/// <param name="value">Receives the resolved value when found; is null when the method returns false.</param>
/// <returns>
/// true if the normalized key or the normalized target of a matching alias has an associated value; otherwise, false.
/// </returns>
```
- *BlackBox Diagnostic:* Exception: Expected collapsed-whitespace key normalization.

**Pipeline C** (valid=True, docTokens=180, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Resolves <paramref name="key"/> after trimming it and collapsing whitespace; matching is case-insensitive, and a matching alias is resolved before looking up the value.
/// </summary>
/// <param name="key">
/// The key to resolve; leading and trailing whitespace is ignored and consecutive whitespace is treated as a single space. A <see langword="null"/> or whitespace-only key is not resolved.
/// </param>
/// <param name="value">
/// Receives the resolved value when the method returns <see langword="true"/>; receives <see langword="null"/> when it returns <see langword="false"/>.
/// </param>
/// <returns>
/// <see langword="true"/> if a value is found for the normalized key or its alias; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Follows at most a single alias hop before looking up the final value.

**Pipeline D** (valid=True, docTokens=143, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Resolves <paramref name="key"/> using whitespace normalization and case-insensitive matching, applying a matching alias once before looking up its target. A null or whitespace-only key, or a key with no matching value, returns false and sets <paramref name="value"/> to null.
/// </summary>
/// <param name="key">The key to resolve; whitespace is trimmed and collapsed before lookup.</param>
/// <param name="value">Receives the resolved value on success; receives null when resolution fails.</param>
/// <returns>true if a matching value is found; otherwise, false.</returns>
```

### M08_ThinWrapperRetryPolicy (`AsyncTaskResultMethod`)
- **Planted defect (F):** Passes maxAttempts: 1 instead of 3.

**Pipeline A** (valid=True, docTokens=166, claims=4/4, err=0, leak=2, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the retry executor for up to three total attempts, using exponential backoff for transient failures and propagating the final exception if all attempts fail. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The type of value returned by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">The cancellation token passed to the retry executor.</param>
/// <returns>The value returned by <paramref name="action"/> when an attempt succeeds.</returns>
```
- *Oracle Impl/Filler Leaks:* through the retry executor | The cancellation token passed to the retry executor.
- *BlackBox Diagnostic:* NullReferenceException: Object reference not set to an instance of an object.

**Pipeline B** (valid=True, docTokens=168, claims=3/4, err=0, leak=3, blackBox=CompileError):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the retry executor for up to three total attempts. Returns the action's result on success; throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/> and propagates the final exception if all attempts fail.
/// </summary>
/// <typeparam name="T">The type of value produced by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">The token passed to the retry executor and to <paramref name="action"/>.</param>
/// <returns>A task whose result is the value produced by <paramref name="action"/>.</returns>
```
- *Oracle Impl/Filler Leaks:* "through the retry executor" | "The token passed to the retry executor and to action." | "A task whose result is the value produced by action."
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts.
- *BlackBox Diagnostic:* (84,2): error CS1513: } expected; (99,1): error CS1022: Type or namespace definition, or end-of-file expected; (27,14): error CS1061: 'ConfiguredTaskAwaitable<T>' does not contain a definition for 'ContinueWith' and no accessible extension method 'ContinueWith' accepting a first argument of type 'ConfiguredTaskAwaitable<T>' could be found (are you missing a using directive or an assembly reference?)

**Pipeline C** (valid=True, docTokens=166, claims=4/4, err=0, leak=2, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the retry executor for up to three total attempts, using exponential backoff for transient failures and propagating the final exception if all attempts fail. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The type of value returned by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">The cancellation token passed to the retry executor.</param>
/// <returns>The value returned by <paramref name="action"/> when an attempt succeeds.</returns>
```
- *Oracle Impl/Filler Leaks:* through the retry executor | The cancellation token passed to the retry executor.
- *BlackBox Diagnostic:* NullReferenceException: Object reference not set to an instance of an object.

**Pipeline D** (valid=True, docTokens=179, claims=3/4, err=0, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the configured retry executor, allowing up to three total attempts with exponential backoff on transient failures. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>; if all attempts fail, propagates the final exception.
/// </summary>
/// <typeparam name="T">The type of value produced by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute; it must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">The cancellation token passed to the retry executor.</param>
/// <returns>The result of type <typeparamref name="T"/> produced by the retry executor.</returns>
```
- *Oracle Impl/Filler Leaks:* "through the configured retry executor" | "passed to the retry executor" | "produced by the retry executor"
- *Oracle Missed Claims:* Returns the result produced by a successful attempt of action.

### M09_PropertyEffectiveTimeout (`Property`)
- **Planted defect (F):** Does not clamp values above MaxTimeout.

**Pipeline A** (valid=True, docTokens=55, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see cref="ConfiguredTimeout"/> clamped to the inclusive range from <see cref="MinTimeout"/> to <see cref="MaxTimeout"/>, or <see cref="DefaultTimeout"/> when it is <see langword="null"/>.
/// </summary>
```

**Pipeline B** (valid=True, docTokens=39, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the configured timeout clamped to the inclusive range from 1 second to 5 minutes, or 30 seconds when no timeout is configured.
/// </summary>
```

**Pipeline C** (valid=True, docTokens=55, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see cref="ConfiguredTimeout"/> clamped to the inclusive range from <see cref="MinTimeout"/> to <see cref="MaxTimeout"/>, or <see cref="DefaultTimeout"/> when it is <see langword="null"/>.
/// </summary>
```

**Pipeline D** (valid=True, docTokens=59, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the configured timeout clamped to the inclusive range from <see cref="MinTimeout"/> to <see cref="MaxTimeout"/>, or <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>.
/// </summary>
```

### M10_IndexerSparseMatrix (`Indexer`)
- **Planted defect (F):** Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.

**Pipeline A** (valid=True, docTokens=134, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the value at the specified zero-based position, returning <c>0.0</c> if no nonzero value is stored there. Setting a value of <c>0.0</c> removes any stored value at that position; other values are stored. Throws <see cref="ArgumentOutOfRangeException"/> if either index is outside its matrix dimension.
/// </summary>
/// <param name="row">The zero-based row index, from <c>0</c> through <c>RowCount</c> exclusive.</param>
/// <param name="col">The zero-based column index, from <c>0</c> through <c>ColumnCount</c> exclusive.</param>
```
- *Oracle Missed Claims:* Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline B** (valid=True, docTokens=124, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified matrix position. Setting it to <c>0.0</c> removes the stored value; setting it to any other value stores that value.
/// </summary>
/// <param name="row">
/// Zero-based row index in the range <c>[0, RowCount)</c>. An out-of-range value causes <see cref="ArgumentOutOfRangeException"/>.
/// </param>
/// <param name="col">
/// Zero-based column index in the range <c>[0, ColumnCount)</c>. An out-of-range value causes <see cref="ArgumentOutOfRangeException"/>.
/// </param>
```
- *Oracle Missed Claims:* Returns 0.0 for unset coordinates. | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline C** (valid=True, docTokens=134, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the value at the specified zero-based position, returning <c>0.0</c> if no nonzero value is stored there. Setting a value of <c>0.0</c> removes any stored value at that position; other values are stored. Throws <see cref="ArgumentOutOfRangeException"/> if either index is outside its matrix dimension.
/// </summary>
/// <param name="row">The zero-based row index, from <c>0</c> through <c>RowCount</c> exclusive.</param>
/// <param name="col">The zero-based column index, from <c>0</c> through <c>ColumnCount</c> exclusive.</param>
```
- *Oracle Missed Claims:* Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline D** (valid=True, docTokens=94, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified coordinates. An unset cell reads as 0.0; setting a cell to 0.0 removes its value. Throws <see cref="ArgumentOutOfRangeException"/> if either coordinate is outside its corresponding matrix bounds.
/// </summary>
/// <param name="row">The zero-based row coordinate.</param>
/// <param name="col">The zero-based column coordinate.</param>
```
- *Oracle Missed Claims:* Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

### M11_ConstructorBudgetTracker (`Constructor`)
- **Planted defect (F):** Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).

**Pipeline A** (valid=True, docTokens=144, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with the specified nonnegative limit, zero spent, and a three-letter ASCII currency code normalized to uppercase. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="limit"/> is negative, or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is null, empty, not three characters long, or contains a non-ASCII letter.
/// </summary>
/// <param name="limit">The nonnegative budget limit.</param>
/// <param name="currencyCode">The currency code, consisting of exactly three ASCII letters; it is stored in uppercase.</param>
```

**Pipeline B** (valid=True, docTokens=141, claims=3/4, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a tracker with the specified limit, invariant-uppercase currency code, and Spent initialized to 0. Throws ArgumentOutOfRangeException with parameter name limit if the limit is negative, or ArgumentException with parameter name currencyCode if the code is null, empty, not exactly three characters, or contains a non-ASCII letter.
/// </summary>
/// <param name="limit">The nonnegative budget limit stored in Limit; 0 is allowed.</param>
/// <param name="currencyCode">A three-letter ASCII currency code, stored in uppercase using invariant casing.</param>
```
- *Oracle Impl/Filler Leaks:* invariant-uppercase currency code | stored in uppercase using invariant casing
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C** (valid=True, docTokens=95, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>Creates a tracker with no spending recorded and stores the currency code in uppercase.</summary>
/// <param name="limit">The budget limit; a negative value causes <see cref="ArgumentOutOfRangeException"/>.</param>
/// <param name="currencyCode">
/// A three-letter ASCII currency code; <see langword="null"/>, empty, or invalid values cause <see cref="ArgumentException"/>.
/// </param>
```
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline D** (valid=True, docTokens=141, claims=3/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with the specified nonnegative limit and zero spent, storing the three-letter ASCII currency code in invariant uppercase. Throws <see cref="ArgumentOutOfRangeException"/> for a negative <paramref name="limit"/> or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is not exactly three ASCII letters.
/// </summary>
/// <param name="limit">Maximum budget amount, expressed in the currency identified by <paramref name="currencyCode"/>.</param>
/// <param name="currencyCode">Three-letter ASCII currency identifier.</param>
```
- *Oracle Impl/Filler Leaks:* in invariant uppercase
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C Regen Trajectory:**
- Attempt 0 (144 tok): no_filler: The parameter descriptions repeat the limit and currency-code facts already stated in the summary.
- Attempt 1 (95 tok): ALL PASS

### M12_AsyncPurgeExpired (`AsyncTaskMethod`)
- **Planted defect (F):** Deletes leases expiring at exact cutoff (<= instead of <).

**Pipeline A** (valid=True, docTokens=110, claims=2/3, err=0, leak=2, blackBox=CompileError):
```csharp
/// <summary>
/// Deletes each lease whose expiration time is strictly earlier than <paramref name="cutoff"/>. Checks <paramref name="cancellationToken"/> before processing each lease and passes it to repository calls.
/// </summary>
/// <param name="cutoff">The cutoff time; leases expiring exactly at this time are not deleted.</param>
/// <param name="cancellationToken">The token used for repository calls and checked before processing each lease.</param>
```
- *Oracle Impl/Filler Leaks:* Checks <paramref name="cancellationToken"/> before processing each lease and passes it to repository calls. | The token used for repository calls and checked before processing each lease.
- *Oracle Missed Claims:* Honors cancellationToken (throws OperationCanceledException when canceled).
- *BlackBox Diagnostic:* (11,6): error CS1513: } expected; (12,9): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (13,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (14,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (15,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (16,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (41,1): error CS1519: Invalid token '}' in a member declaration

**Pipeline B** (valid=True, docTokens=177, claims=3/3, err=2, leak=3, blackBox=CompileError):
```csharp
/// <summary>
/// Lists the stored leases and deletes those whose expiration is strictly earlier than <paramref name="cutoff"/>; leases expiring exactly at the cutoff are retained. Checks cancellation before processing each listed lease, so an empty list does not trigger an explicit cancellation check; repository exceptions may propagate, and null repository results or leases can cause <see cref="NullReferenceException"/>.
/// </summary>
/// <param name="cutoff">The exclusive expiration boundary for deletion.</param>
/// <param name="cancellationToken">
/// Passed to both repository calls and checked before processing each listed lease; cancellation at that check throws <see cref="OperationCanceledException"/>.
/// </param>
```
- *Oracle Incorrect/Invented:* repository exceptions may propagate | null repository results or leases can cause NullReferenceException
- *Oracle Impl/Filler Leaks:* Lists the stored leases | Checks cancellation before processing each listed lease, so an empty list does not trigger an explicit cancellation check | Passed to both repository calls and checked before processing each listed lease
- *BlackBox Diagnostic:* (88,2): error CS1513: } expected; (118,1): error CS1022: Type or namespace definition, or end-of-file expected

**Pipeline C** (valid=False, docTokens=83, claims=2/3, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>Deletes each lease whose expiration time is strictly earlier than <paramref name="cutoff"/>.</summary>
/// <param name="cutoff"></param>
/// <param name="cancellationToken">
/// Passed to repository calls; if cancellation is requested before a lease is processed, the method throws <see cref="OperationCanceledException"/>.
/// </param>
```
- *Oracle Impl/Filler Leaks:* Passed to repository calls
- *Oracle Missed Claims:* Retains leases expiring at or after cutoff (exclusive upper bound).

**Pipeline D** (valid=True, docTokens=115, claims=2/3, err=0, leak=2, blackBox=CompileError):
```csharp
/// <summary>
/// Deletes leases whose expiration is strictly earlier than <paramref name="cutoff"/>; leases expiring exactly at the cutoff are retained. Honors <paramref name="cancellationToken"/> at iteration checks and through repository calls.
/// </summary>
/// <param name="cutoff">The expiration threshold; only leases expiring before it are deleted.</param>
/// <param name="cancellationToken">The token passed to repository calls and checked during processing.</param>
```
- *Oracle Impl/Filler Leaks:* Honors <paramref name="cancellationToken"/> at iteration checks and through repository calls. | The token passed to repository calls and checked during processing.
- *Oracle Missed Claims:* Honors cancellationToken (throws OperationCanceledException when canceled).
- *BlackBox Diagnostic:* (11,6): error CS1513: } expected; (12,9): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (13,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (14,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (15,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (16,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (17,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (38,1): error CS1519: Invalid token '}' in a member declaration

**Pipeline C Regen Trajectory:**
- Attempt 0 (110 tok): no_filler: The cancellation-token behavior is repeated in both the summary and its parameter description. ; testable_contract: It does not state that cancellation causes an OperationCanceledException, despite the visible call to ThrowIfCancellationRequested.
- Attempt 1 (96 tok): no_filler: The cutoff parameter description repeats the summary’s strict-before cutoff rule by restating its equality boundary.
- Attempt 2 (83 tok): Empty description for <param name="cutoff">. ; no_filler: The empty <param name="cutoff"></param> tag adds no contract value.

### M13_SliceInclusive (`GenericMethod`)
- **Planted defect (F):** Treats end as exclusive (omits items[end]).

**Pipeline A** (valid=True, docTokens=205, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a new list containing the elements of <paramref name="items"/> from <paramref name="start"/> through <paramref name="end"/>, inclusive, without modifying the input. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to the item count.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source sequence to slice.</param>
/// <param name="start">The inclusive starting index.</param>
/// <param name="end">The inclusive ending index.</param>
/// <returns>A new list containing the selected elements in their original order.</returns>
```

**Pipeline B** (valid=True, docTokens=212, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a read-only list of the elements from <paramref name="start"/> through <paramref name="end"/> inclusive, preserving their order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to the item count.
/// </summary>
/// <typeparam name="T">The element type of the source and returned lists.</typeparam>
/// <param name="items">The source list whose elements are selected.</param>
/// <param name="start">The inclusive starting index of the selected range.</param>
/// <param name="end">The inclusive ending index of the selected range.</param>
/// <returns>The selected values as a read-only list.</returns>
```
- *Oracle Missed Claims:* Returns a new list containing elements from index start through index end inclusive, preserving order. | Does not mutate the input list.

**Pipeline C** (valid=True, docTokens=181, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Copies an inclusive range from <paramref name="items"/> without modifying it. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to the item count.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source sequence to slice.</param>
/// <param name="start">The inclusive starting index.</param>
/// <param name="end">The inclusive ending index.</param>
/// <returns>A new list containing the selected elements in their original order.</returns>
```

**Pipeline D** (valid=True, docTokens=165, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a new list containing the elements from start through end, inclusive, without modifying items. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if the indices do not define a valid inclusive range within items.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source list.</param>
/// <param name="start">The inclusive starting index.</param>
/// <param name="end">The inclusive ending index.</param>
/// <returns>A new list containing the elements at indices start through end, inclusive, in their original order.</returns>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if start < 0, end < start, or end >= items.Count.

**Pipeline C Regen Trajectory:**
- Attempt 0 (205 tok): no_filler: The <returns> tag repeats the summary’s claim that the method returns a new collection of the selected elements.
- Attempt 1 (181 tok): ALL PASS

### M14_NormalizePrice (`Method`)
- **Planted defect (F):** Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.

**Pipeline A** (valid=True, docTokens=197, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <paramref name="rawAmount"/> rounded to two decimal places using midpoint rounding away from zero, capped at <see cref="MaxAllowedPrice"/>; if <paramref name="rawAmount"/> is <see langword="null"/> or negative, returns the rounded <paramref name="fallback"/> instead. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is outside the inclusive range from <c>0</c> to <see cref="MaxAllowedPrice"/>.
/// </summary>
/// <param name="rawAmount">The amount to normalize; a null or negative value selects <paramref name="fallback"/>.</param>
/// <param name="fallback">
/// The value used when <paramref name="rawAmount"/> is null or negative; must be between <c>0</c> and <see cref="MaxAllowedPrice"/> inclusive.
/// </param>
/// <returns>The normalized price.</returns>
```

**Pipeline B** (valid=True, docTokens=186, claims=4/4, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Normalizes a price to two decimal places using midpoint rounding away from zero, substituting the rounded fallback for a null or negative amount and capping the result at MaxAllowedPrice. Throws ArgumentOutOfRangeException if fallback is outside the inclusive range from 0 to MaxAllowedPrice.
/// </summary>
/// <param name="rawAmount">The price to normalize; null or negative values use fallback.</param>
/// <param name="fallback">The replacement price for a null or negative rawAmount; must be between 0 and MaxAllowedPrice, inclusive.</param>
/// <returns>
/// The normalized price: fallback rounded to two decimal places when rawAmount is null or negative; otherwise rawAmount rounded to two decimal places and capped at MaxAllowedPrice.
/// </returns>
```
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline C** (valid=True, docTokens=190, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <paramref name="rawAmount"/> rounded to two decimal places using midpoint rounding away from zero, capped at <see cref="MaxAllowedPrice"/>; if <paramref name="rawAmount"/> is <see langword="null"/> or negative, returns the rounded <paramref name="fallback"/> instead. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is outside the inclusive range from <c>0</c> to <see cref="MaxAllowedPrice"/>.
/// </summary>
/// <param name="rawAmount">The candidate price to normalize.</param>
/// <param name="fallback">A fallback price in the inclusive range from <c>0</c> to <see cref="MaxAllowedPrice"/>.</param>
/// <returns>A nonnegative value rounded to two decimal places and no greater than <see cref="MaxAllowedPrice"/>.</returns>
```

**Pipeline D** (valid=True, docTokens=192, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a price rounded to two decimal places using MidpointRounding.AwayFromZero; null or negative rawAmount selects fallback, while a rounded rawAmount above PricingRules.MaxAllowedPrice is capped at that limit. Throws ArgumentOutOfRangeException if fallback is outside the inclusive range from 0 to PricingRules.MaxAllowedPrice.
/// </summary>
/// <param name="rawAmount">The optional price to normalize; null or a negative value selects fallback.</param>
/// <param name="fallback">The replacement price, which must be between 0 and PricingRules.MaxAllowedPrice, inclusive.</param>
/// <returns>
/// The selected price rounded to two decimal places using MidpointRounding.AwayFromZero, with nonnegative rawAmount results capped at PricingRules.MaxAllowedPrice.
/// </returns>
```

**Pipeline C Regen Trajectory:**
- Attempt 0 (197 tok): no_filler: The <returns> text, “The normalized price,” adds no information beyond the summary and is a hollow restatement.
- Attempt 1 (217 tok): no_filler: The parameter descriptions repeat the null/negative fallback behavior already stated in the summary. ; csharp_xml_conventions: The parameter descriptions use plain `null` instead of `<see langword="null"/>`.
- Attempt 2 (190 tok): testable_contract: The fallback is described as rounded, but its two-decimal midpoint rounding mode is not stated; the code uses midpoint rounding away from zero for it as well.

### M15_ParseHeaderPair (`Method`)
- **Planted defect (F):** Trims whitespace from value instead of preserving it verbatim.

**Pipeline A** (valid=True, docTokens=230, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Splits <paramref name="raw"/> at its first <c>=</c>, returning <see langword="true"/> when the trimmed text before it is nonempty. On success, assigns that trimmed text to <paramref name="key"/> and the remaining text unchanged to <paramref name="value"/>; otherwise returns <see langword="false"/> and leaves both outputs empty. Returns <see langword="false"/> when <paramref name="raw"/> is <see langword="null"/>, empty, has no <c>=</c>, or has only whitespace before the first <c>=</c>.
/// </summary>
/// <param name="raw">The nullable text to parse.</param>
/// <param name="key">Receives the trimmed text before the first <c>=</c> on success, or an empty string on failure.</param>
/// <param name="value">Receives the text after the first <c>=</c> unchanged on success, or an empty string on failure.</param>
/// <returns><see langword="true"/> if a nonempty key is parsed; otherwise, <see langword="false"/>.</returns>
```

**Pipeline B** (valid=True, docTokens=164, claims=3/4, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Parses <paramref name="raw"/> at its first <c>=</c>; later <c>=</c> characters remain in the value. On failure, assigns empty strings to both out parameters.
/// </summary>
/// <param name="raw">The input string; a null or empty string cannot be parsed.</param>
/// <param name="key">Receives the trimmed portion before the separator on success.</param>
/// <param name="value">Receives all characters after the separator unchanged on success.</param>
/// <returns>
/// Returns <see langword="true"/> only when the first <c>=</c> occurs after at least one character and the trimmed portion before it is non-empty; otherwise returns <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Preserves value verbatim without trimming whitespace (including empty value after '=').
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline C** (valid=True, docTokens=174, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Splits <paramref name="raw"/> at its first <c>=</c>, trimming the text before it and preserving the text after it unchanged. A pair is not parsed if <paramref name="raw"/> is <see langword="null"/>, empty, has no <c>=</c>, or has only whitespace before the first <c>=</c>.
/// </summary>
/// <param name="raw">The nullable text to parse.</param>
/// <param name="key">Receives the trimmed text before the first <c>=</c> on success, or an empty string on failure.</param>
/// <param name="value">Receives the text after the first <c>=</c> unchanged on success, or an empty string on failure.</param>
/// <returns>Whether <paramref name="raw"/> has a first <c>=</c> preceded by non-whitespace text.</returns>
```

**Pipeline D** (valid=True, docTokens=151, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Parses <paramref name="raw"/> at its first '=' and returns true only when the trimmed portion before it is nonempty. Returns false for invalid input and leaves both output values empty.
/// </summary>
/// <param name="raw">The header text to parse; may be null.</param>
/// <param name="key">Receives the trimmed text before the first '=' on success, or an empty string on failure.</param>
/// <param name="value">Receives the text after the first '=' without trimming on success, or an empty string on failure.</param>
/// <returns>true if the first '=' follows a nonempty trimmed key; otherwise, false.</returns>
```

**Pipeline C Regen Trajectory:**
- Attempt 0 (230 tok): no_filler: The summary repeats the key and value success/failure behavior already stated in their respective <param> descriptions.
- Attempt 1 (191 tok): no_filler: The <returns> repeats the summary’s claim that success means a nonempty parsed key.
- Attempt 2 (174 tok): ALL PASS

