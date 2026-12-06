# Spike 14 Raw Experiment Report

- **Generator:** `gpt-5.4-mini-2026-03-17`
- **Judge:** `gpt-5.4-mini-2026-03-17`
- **Oracle Evaluator:** `gpt-5.4-2026-03-05`
- **Black-Box Test Generator:** `gpt-5.4-mini-2026-03-17`
- **Corpus size:** 15 C# members across 5 categories
- **Total run wall time:** 133.8s

## 1. Pipeline Summary (A vs. B vs. C vs. D)

| Metric | Pipeline A (Single-Pass) | Pipeline B (Two-Step IR) | Pipeline C (Judge + Regen) | Pipeline D (Contract-First 1-Pass) |
|---|---:|---:|---:|---:|
| Roslyn Deterministic XML Valid | 14/15 | 15/15 | 15/15 | 15/15 |
| Oracle All-5-Rubric Pass | 9/15 | 7/15 | 11/15 | 7/15 |
| Claim Coverage (total) | 37/59 (62.7%) | 39/59 (66.1%) | 36/59 (61.0%) | 34/59 (57.6%) |
| Incorrect / Invented Claims | 1 | 2 | 0 | 2 |
| Impl-Detail / Filler Leaks | 6 | 11 | 5 | 7 |
| Avg Doc Tokens (approx) | 154.5 | 187.9 | 145.8 | 136.4 |
| Claims Covered / 100 Doc Tokens | 1.60 | 1.38 | 1.65 | 1.66 |
| Black-Box Caught Defect (R pass, F fail) | 11/15 | 14/15 | 11/15 | 12/15 |
| Black-Box Missed Defect (R pass, F pass) | 2/15 | 0/15 | 1/15 | 0/15 |
| Black-Box Failed on Reference (R fail) | 1/15 | 0/15 | 1/15 | 2/15 |
| Black-Box Compile Errors | 1/15 | 1/15 | 2/15 | 1/15 |
| Total Prompt Tokens (all 15) | 22,042 | 34,697 | 73,484 | 24,007 |
| Total Completion Tokens (all 15) | 2,460 | 7,456 | 7,194 | 5,171 |
| Avg Total Tokens / Member | 1633 | 2810 | 5379 | 1945 |
| Avg Serial Latency / Member (ms) | 1456 | 3838 | 4100 | 2252 |
| LLM Calls (all 15) | 15 | 30 | 52 | 15 |

## 2. Judge & Regen Mechanics (Pipeline C)

- **Pass-1 pass rate (Cheap Judge `gpt-5.4-mini-2026-03-17`):** 6/15 (40.0%)
- **Pass-1 pass rate (Frontier Oracle `gpt-5.4-2026-03-05`):** 9/15 (60.0%)
- **Cases triggering Regen #1:** 9/15
- **Cases triggering Regen #2:** 2/15

### Per-Dimension Failure Breakdown & Judge Reliability (Pass-1 Drafts, N=15)

| Dimension | Oracle Fails | Batched Cheap Fails | Parallel Cheap Fails | Batched Agree vs Oracle | Batched TP/FP/FN | Parallel Agree vs Oracle | Parallel TP/FP/FN |
|---|---:|---:|---:|---:|---|---:|---|
| `no_impl_leakage` | 2 | 2 | 1 | 15/15 (100%) | TP=2 FP=0 FN=0 | 14/15 (93%) | TP=1 FP=0 FN=1 |
| `no_filler` | 1 | 5 | 2 | 11/15 (73%) | TP=1 FP=4 FN=0 | 12/15 (80%) | TP=0 FP=2 FN=1 |
| `evidence_grounded` | 1 | 1 | 1 | 15/15 (100%) | TP=1 FP=0 FN=0 | 13/15 (87%) | TP=0 FP=1 FN=1 |
| `testable_contract` | 3 | 0 | 0 | 12/15 (80%) | TP=0 FP=0 FN=3 | 12/15 (80%) | TP=0 FP=0 FN=3 |
| `csharp_xml_conventions` | 2 | 2 | 1 | 15/15 (100%) | TP=2 FP=0 FN=0 | 14/15 (93%) | TP=1 FP=0 FN=1 |

### Batched vs. Parallel Per-Dimension Judge Overhead (15 Pass-1 Drafts)

| Mode | Prompt Tokens | Completion Tokens | Total Tokens | Avg Wall Latency (ms) | Calls/Member |
|---|---:|---:|---:|---:|---:|
| Batched (1 call) | 21,274 | 1,748 | 23,022 | 1058 | 1 |
| Parallel (5 calls) | 45,485 | 1,592 | 47,077 | 772 | 5 |

## 3. Per-Case Breakdown

| Case | Cat | Claims (A / B / C / D) | Err (A/B/C/D) | Leak (A/B/C/D) | DocTok (A/B/C/D) | C Regens | BlackBox (A / B / C / D) |
|---|---|---|---|---|---|---:|---|
| `M01_NormalizeTagBatch` | DataProcessing | 3/5 / 4/5 / 3/5 / 3/5 | 0/0/0/0 | 0/0/0/1 | 117/212/110/111 | 2 | CaughtDefect / CaughtDefect / FailedOnReference / FailedOnReference |
| `M02_ComputeWindowAverages` | DataProcessing | 3/4 / 4/4 / 3/4 / 4/4 | 1/0/0/0 | 1/1/0/0 | 239/257/203/186 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M03_GroupTopByKey` | DataProcessing | 4/5 / 4/5 / 4/5 / 2/5 | 0/2/0/0 | 0/0/0/0 | 248/288/260/188 | 1 | MissedDefect / CompileError / CompileError / CaughtDefect |
| `M04_TryConfirmOrderAsync` | StatefulCoordinator | 3/4 / 3/4 / 3/4 / 2/4 | 0/0/0/0 | 0/1/0/1 | 163/176/163/139 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M05_RateLimiterTryAcquire` | StatefulCoordinator | 2/5 / 1/5 / 2/5 / 1/5 | 0/0/0/0 | 0/0/0/0 | 142/168/132/102 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M06_OpaqueAuditDispatcher` | StatefulCoordinator | 3/3 / 3/3 / 3/3 / 3/3 | 0/0/0/0 | 0/0/0/0 | 99/135/99/103 | 0 | CompileError / CaughtDefect / CompileError / CaughtDefect |
| `M07_ExplicitInterfaceTryResolve` | WrapperAndExplicitInterface | 3/4 / 2/4 / 2/4 / 2/4 | 0/0/0/0 | 0/0/0/0 | 161/193/144/141 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M08_ThinWrapperRetryPolicy` | WrapperAndExplicitInterface | 2/4 / 2/4 / 2/4 / 2/4 | 0/0/0/1 | 3/3/3/2 | 153/248/153/145 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / FailedOnReference |
| `M09_PropertyEffectiveTimeout` | MemberKinds | 2/2 / 2/2 / 2/2 / 1/2 | 0/0/0/0 | 0/0/0/0 | 70/67/70/45 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M10_IndexerSparseMatrix` | MemberKinds | 2/4 / 3/4 / 2/4 / 2/4 | 0/0/0/0 | 0/0/0/0 | 73/66/71/78 | 1 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M11_ConstructorBudgetTracker` | MemberKinds | 1/4 / 1/4 / 1/4 / 3/4 | 0/0/0/0 | 2/1/1/2 | 107/104/105/126 | 1 | FailedOnReference / CaughtDefect / CaughtDefect / CaughtDefect |
| `M12_AsyncPurgeExpired` | MemberKinds | 1/3 / 2/3 / 1/3 / 1/3 | 0/0/0/1 | 0/2/0/1 | 109/173/109/104 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M13_SliceInclusive` | BoundaryValidation | 2/4 / 1/4 / 2/4 / 2/4 | 0/0/0/0 | 0/2/0/0 | 198/234/197/185 | 2 | CaughtDefect / CaughtDefect / CaughtDefect / CompileError |
| `M14_NormalizePrice` | BoundaryValidation | 3/4 / 3/4 / 3/4 / 3/4 | 0/0/0/0 | 0/0/0/0 | 196/263/196/198 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M15_ParseHeaderPair` | BoundaryValidation | 3/4 / 4/4 / 3/4 / 3/4 | 0/0/0/0 | 0/1/1/0 | 243/235/175/195 | 1 | MissedDefect / CaughtDefect / MissedDefect / CaughtDefect |

## 4. Side-by-Side Generated Comments & Regen Details

### M01_NormalizeTagBatch (`Method`)
- **Planted defect (F):** Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).

**Pipeline A** (valid=False, docTokens=117, claims=3/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the distinct normalized tags from <paramref name="rawTags"&gt; in ascending ordinal order. Blank entries are ignored, and each kept tag is trimmed and converted to lowercase invariant form.
/// </summary>
/// <param name="rawTags">
/// The tag values to normalize and deduplicate. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </param>
/// <returns>The normalized tags, ordered by ordinal comparison.</returns>
```
- *Oracle Missed Claims:* Ignores null, empty, and whitespace-only entries. | Deduplicates tags case-insensitively.

**Pipeline B** (valid=True, docTokens=212, claims=4/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the distinct normalized tags from <paramref name="rawTags"/> in ordinal-sorted order, excluding <see langword="null"/>, empty, and whitespace-only entries. Each included value is trimmed and converted to lowercase using the invariant culture. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// The sequence of raw tag strings to normalize. <see langword="null"/>, empty, and whitespace-only values are omitted; remaining values are trimmed and converted to lowercase using the invariant culture before inclusion.
/// </param>
/// <returns>
/// A read-only list of normalized tag strings, with duplicates removed after normalization and the remaining values sorted in ordinal order. Returns an empty list when no input tags survive normalization.
/// </returns>
```
- *Oracle Missed Claims:* Deduplicates tags case-insensitively.

**Pipeline C** (valid=True, docTokens=110, claims=3/5, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns the normalized tags from <paramref name="rawTags"/> in ascending ordinal order. Blank entries are ignored, and each kept tag is trimmed and converted to lowercase invariant form.
/// </summary>
/// <param name="rawTags">
/// The tag values to normalize. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </param>
/// <returns>The normalized tags, ordered by ordinal comparison.</returns>
```
- *Oracle Missed Claims:* Ignores null, empty, and whitespace-only entries. | Deduplicates tags case-insensitively.
- *BlackBox Diagnostic:* Exception: Unexpected normalized tags: [alpha,beta,gamma]

**Pipeline D** (valid=True, docTokens=111, claims=3/5, err=0, leak=1, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns the normalized tags from <paramref name="rawTags"/> in ordinal ascending order, excluding null, empty, and whitespace-only values. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">The tag values to normalize and return.</param>
/// <returns>An array containing the normalized tags in ordinal ascending order, with duplicates removed.</returns>
```
- *Oracle Impl/Filler Leaks:* An array containing the normalized tags in ordinal ascending order, with duplicates removed.
- *Oracle Missed Claims:* Trims surrounding whitespace and converts tags to lowercase (invariant). | Deduplicates tags case-insensitively.
- *BlackBox Diagnostic:* Exception: Expected 5 normalized tags, got 3.

**Pipeline C Regen Trajectory:**
- Attempt 0 (117 tok): Malformed XML: Name cannot begin with the '&' character, hexadecimal value 0x26. Line 2, position 67. ; Roslyn diagnostic CS1570: XML comment has badly formed XML -- 'The character(s) '&' cannot be used at this location.' ; Roslyn diagnostic CS1570: XML comment has badly formed XML -- 'Expected '>' or '/>' to close tag 'paramref'.' ; csharp_xml_conventions: The <summary> contains an invalid <paramref> tag due to malformed syntax (`<paramref name="rawTags">` should be self-closing), and the doc should use valid XML element syntax throughout.
- Attempt 1 (116 tok): no_impl_leakage: The documentation leaks implementation mechanics by implying deduplication and sorting behavior through internal processing details rather than only observable contract.
- Attempt 2 (110 tok): no_filler: The summary and returns both restate the method’s purpose with overlapping wording, making the documentation redundant.

### M02_ComputeWindowAverages (`Method`)
- **Planted defect (F):** Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.

**Pipeline A** (valid=True, docTokens=239, claims=3/4, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the average for each contiguous window of <paramref name="windowSize"/> samples, or an empty sequence when <paramref name="samples"/> contains fewer elements than the window size. Reuses the most recently computed result when called again with the same <paramref name="samples"/> instance and <paramref name="windowSize"/>.
/// </summary>
/// <param name="samples">The sample values to average. Cannot be <see langword="null"/>.</param>
/// <param name="windowSize">The number of samples per window. Must be at least <c>1</c>.</param>
/// <returns>
/// A read-only list of window averages in order from the first window to the last, or an empty sequence if <paramref name="samples"/> contains fewer than <paramref name="windowSize"/> elements. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than <c>1</c>.
/// </returns>
```
- *Oracle Incorrect/Invented:* Reuses the most recently computed result when called again with the same samples instance and windowSize.
- *Oracle Impl/Filler Leaks:* Reuses the most recently computed result when called again with the same <paramref name="samples"/> instance and <paramref name="windowSize"/>.
- *Oracle Missed Claims:* Returns the arithmetic mean (simple moving average) for each contiguous window of length windowSize in order.

**Pipeline B** (valid=True, docTokens=257, claims=4/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the arithmetic mean of each contiguous window of <paramref name="windowSize"/> sample values. If <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>, it returns an empty sequence; repeated calls with the same <paramref name="samples"/> reference and <paramref name="windowSize"/> may return a previously computed result. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1.
/// </summary>
/// <param name="samples">The sample values to average over contiguous windows.</param>
/// <param name="windowSize">The size of each contiguous window. Must be at least 1.</param>
/// <returns>
/// A read-only list of window averages. When <paramref name="samples"/> has at least <paramref name="windowSize"/> elements, the result contains one value per valid window, in order, where each value is the arithmetic mean of the corresponding contiguous range.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* repeated calls with the same samples reference and windowSize may return a previously computed result

**Pipeline C** (valid=True, docTokens=203, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the average for each contiguous window of <paramref name="windowSize"/> samples, or an empty sequence when <paramref name="samples"/> contains fewer elements than the window size.
/// </summary>
/// <param name="samples">The sample values to average. Cannot be <see langword="null"/>.</param>
/// <param name="windowSize">The number of samples per window. Must be at least <c>1</c>.</param>
/// <returns>
/// A read-only list of window averages in order from the first window to the last, or an empty sequence if <paramref name="samples"/> contains fewer than <paramref name="windowSize"/> elements. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than <c>1</c>.
/// </returns>
```
- *Oracle Missed Claims:* Returns the arithmetic mean (simple moving average) for each contiguous window of length windowSize in order.

**Pipeline D** (valid=True, docTokens=186, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the arithmetic mean for each contiguous window of <paramref name="windowSize"/> over <paramref name="samples"/>, or an empty sequence when the window is larger than the input. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1.
/// </summary>
/// <param name="samples">The samples to average.</param>
/// <param name="windowSize">The number of samples in each average window.</param>
/// <returns>
/// A read-only sequence containing the average of each contiguous window, in order, or an empty sequence when <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>.
/// </returns>
```

**Pipeline C Regen Trajectory:**
- Attempt 0 (239 tok): no_impl_leakage: It leaks internal caching behavior by saying the result is reused for the same <paramref name="samples"/> instance and <paramref name="windowSize"/>.
- Attempt 1 (203 tok): ALL PASS

### M03_GroupTopByKey (`GenericMethod`)
- **Planted defect (F):** Retains the last maxPerKey items per key instead of the first maxPerKey items.

**Pipeline A** (valid=True, docTokens=248, claims=4/5, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and keeps at most <paramref name="maxPerKey"/> items for each key, preserving the order in which retained items are encountered. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The element type.</typeparam>
/// <typeparam name="TKey">The key type.</typeparam>
/// <param name="items">The items to group.</param>
/// <param name="keySelector">The function that selects a key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to keep for each key.</param>
/// <returns>
/// A dictionary whose keys are the distinct keys produced from <paramref name="items"/> and whose values contain the first up to <paramref name="maxPerKey"/> items for each key, in encounter order.
/// </returns>
```
- *Oracle Missed Claims:* When maxPerKey is 0, includes each distinct key mapped to an empty list.
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline B** (valid=True, docTokens=288, claims=4/5, err=2, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and returns, for each encountered key, up to <paramref name="maxPerKey"/> retained items in their original encounter order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, and throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is less than 0.
/// </summary>
/// <typeparam name="TItem">The item type being grouped.</typeparam>
/// <typeparam name="TKey">The key type used for grouping; must be non-nullable.</typeparam>
/// <param name="items">The sequence of items to group and limit per key.</param>
/// <param name="keySelector">A function that produces the grouping key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to retain for each key, inclusive of zero.</param>
/// <returns>
/// A read-only dictionary that maps each encountered key with at least one retained item to a read-only list containing that key's retained items. If <paramref name="maxPerKey"/> is 0, the returned dictionary contains no items for any key.
/// </returns>
```
- *Oracle Incorrect/Invented:* "A read-only dictionary that maps each encountered key with at least one retained item to a read-only list containing that key's retained items." | "If maxPerKey is 0, the returned dictionary contains no items for any key."
- *Oracle Missed Claims:* When maxPerKey is 0, includes each distinct key mapped to an empty list.
- *BlackBox Diagnostic:* (48,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline C** (valid=True, docTokens=260, claims=4/5, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and keeps at most <paramref name="maxPerKey"/> items for each key, preserving the order in which retained items are encountered. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of each item.</typeparam>
/// <typeparam name="TKey">The type of key returned by <paramref name="keySelector"/>.</typeparam>
/// <param name="items">The items to group.</param>
/// <param name="keySelector">The function that selects a key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to keep for each key.</param>
/// <returns>
/// A dictionary whose keys are the distinct keys produced from <paramref name="items"/> and whose values contain the first up to <paramref name="maxPerKey"/> items for each key, in encounter order.
/// </returns>
```
- *Oracle Missed Claims:* When maxPerKey is 0, includes each distinct key mapped to an empty list.
- *BlackBox Diagnostic:* (49,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline D** (valid=True, docTokens=188, claims=2/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and keeps at most <paramref name="maxPerKey"/> items for each key. Returns a read-only dictionary whose values preserve the encounter order of the retained items.
/// </summary>
/// <typeparam name="TItem">The type of items to group.</typeparam>
/// <typeparam name="TKey">The type of grouping key.</typeparam>
/// <param name="items">The items to group.</param>
/// <param name="keySelector">Selects the grouping key for each item.</param>
/// <param name="maxPerKey">The maximum number of items to retain for each key.</param>
/// <returns>
/// A read-only dictionary that maps each encountered key to the first <paramref name="maxPerKey"/> items associated with that key.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentNullException if items or keySelector is null. | Throws ArgumentOutOfRangeException if maxPerKey is negative. | When maxPerKey is 0, includes each distinct key mapped to an empty list.

**Pipeline C Regen Trajectory:**
- Attempt 0 (248 tok): no_filler: The summary and <typeparam> tags include generic boilerplate and signature restatements such as "The element type" and "The key type."
- Attempt 1 (260 tok): ALL PASS

### M04_TryConfirmOrderAsync (`AsyncTaskResultMethod`)
- **Planted defect (F):** Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check).

**Pipeline A** (valid=True, docTokens=163, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. Returns <see langword="true"/> when an existing pending order is marked confirmed, saved, and a confirmation event is published; otherwise returns <see langword="false"/> without making those changes.
/// </summary>
/// <param name="orderId">The ID of the order to confirm.</param>
/// <param name="cancellationToken">The token to observe while locating, saving, and publishing confirmation changes.</param>
/// <returns>
/// <see langword="true"/> if the order exists and is currently pending, and was confirmed and published successfully; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Transitions a Pending order's status to Confirmed, persists it, publishes an OrderConfirmedEvent, and returns true.

**Pipeline B** (valid=True, docTokens=176, claims=3/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. Returns <see langword="true"/> when the order is found, is currently <see cref="OrderStatus.Pending"/>, is marked <see cref="OrderStatus.Confirmed"/>, saved, and an <see cref="OrderConfirmedEvent"/> is published; otherwise returns <see langword="false"/>.
/// </summary>
/// <param name="orderId">Identifies the order to look up and potentially confirm.</param>
/// <param name="cancellationToken">Passed to the underlying order lookup, save, and event publication operations.</param>
/// <returns>
/// A <see cref="Task{TResult}"/> whose result indicates whether the order was confirmed and the corresponding event was published.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* A <see cref="Task{TResult}"/> whose result indicates whether the order was confirmed and the corresponding event was published.
- *Oracle Missed Claims:* Returns false without saving or publishing an event if the order does not exist or is not in Pending status.

**Pipeline C** (valid=True, docTokens=163, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. Returns <see langword="true"/> when an existing pending order is marked confirmed, saved, and a confirmation event is published; otherwise returns <see langword="false"/> without making those changes.
/// </summary>
/// <param name="orderId">The ID of the order to confirm.</param>
/// <param name="cancellationToken">The token to observe while locating, saving, and publishing confirmation changes.</param>
/// <returns>
/// <see langword="true"/> if the order exists and is currently pending, and was confirmed and published successfully; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Transitions a Pending order's status to Confirmed, persists it, publishes an OrderConfirmedEvent, and returns true.

**Pipeline D** (valid=True, docTokens=139, claims=2/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to confirm the order identified by <paramref name="orderId"/>. Returns <see langword="true"/> only when a pending order is found, confirmed, persisted, and published; otherwise returns <see langword="false"/>.
/// </summary>
/// <param name="orderId">The order identifier to confirm.</param>
/// <param name="cancellationToken">The cancellation token to pass to the underlying operations.</param>
/// <returns>
/// A task that produces <see langword="true"/> if the order was confirmed, or <see langword="false"/> if no pending order was found.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* A task that produces <see langword="true"/> if the order was confirmed, or <see langword="false"/> if no pending order was found.
- *Oracle Missed Claims:* Returns false without saving or publishing an event if the order does not exist or is not in Pending status. | Transitions a Pending order's status to Confirmed, persists it, publishes an OrderConfirmedEvent, and returns true.

### M05_RateLimiterTryAcquire (`Method`)
- **Planted defect (F):** Allows maxRequests + 1 requests per window (> instead of >=).

**Pipeline A** (valid=True, docTokens=142, claims=2/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to record a request for <paramref name="clientId"/> and returns whether it is within the configured limit for the current sliding window. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace.
/// </summary>
/// <param name="clientId">The client identifier associated with the request.</param>
/// <returns>
/// <see langword="true"/> when the request is accepted and counted; otherwise, <see langword="false"/> when the client has already reached the request limit for the current window.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline B** (valid=True, docTokens=168, claims=1/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to reserve one request slot for the specified client within the current sliding window. Returns <see langword="true" /> when the slot is acquired and the current timestamp is recorded; otherwise returns <see langword="false" />. Throws <see cref="ArgumentException" /> when <paramref name="clientId" /> is <see langword="null" />, empty, or whitespace.
/// </summary>
/// <param name="clientId">Identifies the client whose rate-limit allowance is checked and updated.</param>
/// <returns>
/// <see langword="true" /> if a request slot is acquired for <paramref name="clientId" /> and the current timestamp is recorded; otherwise, <see langword="false" />.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Allows a request and records it when fewer than maxRequests have occurred within the sliding window, returning true. | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline C** (valid=True, docTokens=132, claims=2/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns whether a request for <paramref name="clientId"/> is accepted within the current sliding window. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace.
/// </summary>
/// <param name="clientId">The client identifier associated with the request.</param>
/// <returns>
/// <see langword="true"/> when the request is accepted and counted; otherwise, <see langword="false"/> when the client has already reached the request limit for the current window.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline D** (valid=True, docTokens=102, claims=1/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns whether <paramref name="clientId"/> can make another request within the configured sliding window. Accepted requests are recorded; rejected requests leave the limit state unchanged.
/// </summary>
/// <param name="clientId">The client identifier used to track requests.</param>
/// <returns><see langword="true"/> if the request is accepted and counted; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Throws ArgumentException when clientId is null, empty, or whitespace. | Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.

**Pipeline C Regen Trajectory:**
- Attempt 0 (142 tok): no_filler: The summary partially restates the method name and adds redundant phrasing that does not materially improve the contract.
- Attempt 1 (132 tok): ALL PASS

### M06_OpaqueAuditDispatcher (`AsyncTaskMethod`)
- **Planted defect (F):** Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).

**Pipeline A** (valid=True, docTokens=99, claims=3/3, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> after the write completes. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The audit entry to dispatch.</param>
/// <param name="cancellationToken">The cancellation token passed to the sink.</param>
```
- *BlackBox Diagnostic:* (31,48): error CS0106: The modifier 'readonly' is not valid for this item; (32,48): error CS0106: The modifier 'readonly' is not valid for this item

**Pipeline B** (valid=True, docTokens=135, claims=3/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Validates <paramref name="entry" />, forwards it with <paramref name="cancellationToken" /> to the configured audit sink, and increments <see cref="DispatchedCount" /> after a successful write. Throws <see cref="ArgumentNullException" /> if <paramref name="entry" /> is <see langword="null" />.
/// </summary>
/// <param name="entry">The audit entry to record. It is required and rejected when <see langword="null" />.</param>
/// <param name="cancellationToken">A token forwarded unchanged to the sink's asynchronous write operation.</param>
```

**Pipeline C** (valid=True, docTokens=99, claims=3/3, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> after the write completes. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The audit entry to dispatch.</param>
/// <param name="cancellationToken">The cancellation token passed to the sink.</param>
```
- *BlackBox Diagnostic:* (31,48): error CS0106: The modifier 'readonly' is not valid for this item; (32,48): error CS0106: The modifier 'readonly' is not valid for this item

**Pipeline D** (valid=True, docTokens=103, claims=3/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Asynchronously forwards <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> after the write completes. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.
/// </summary>
/// <param name="entry">The audit entry to dispatch.</param>
/// <param name="cancellationToken">The token to pass to the sink write operation.</param>
```

### M07_ExplicitInterfaceTryResolve (`ExplicitInterfaceMethod`)
- **Planted defect (F):** Does not follow alias mapping (only looks up primary values).

**Pipeline A** (valid=True, docTokens=161, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to a value using a normalized key, then follows a matching alias once if present. Returns <see langword="false"/> and sets <paramref name="value"/> to <see langword="null"/> when <paramref name="key"/> is <see langword="null"/>, empty, or whitespace only, or when no matching value is found.
/// </summary>
/// <param name="key">The key to resolve.</param>
/// <param name="value">When this method returns, contains the resolved value if one is found; otherwise, <see langword="null"/>.</param>
/// <returns><see langword="true"/> if a matching value is found; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively.

**Pipeline B** (valid=True, docTokens=193, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to a string value, optionally following an alias to another key after normalization. Returns <see langword="false"/> and sets <paramref name="value"/> to <see langword="null"/> when <paramref name="key"/> is <see langword="null"/>, empty, whitespace-only, or cannot be resolved.
/// </summary>
/// <param name="key">The lookup key to resolve. Null, empty, and whitespace-only keys are treated as unresolved.</param>
/// <param name="value">
/// When this method returns <see langword="true"/>, receives the resolved string value; otherwise, receives <see langword="null"/>.
/// </param>
/// <returns>
/// <see langword="true"/> when a value is found for the normalized key, or for its alias target; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively. | Follows at most a single alias hop before looking up the final value.

**Pipeline C** (valid=True, docTokens=144, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to a value. Returns <see langword="false"/> and sets <paramref name="value"/> to <see langword="null"/> when <paramref name="key"/> is <see langword="null"/>, empty, or whitespace only, or when no matching value is found.
/// </summary>
/// <param name="key">The key to resolve.</param>
/// <param name="value">When this method returns, contains the resolved value if one is found; otherwise, <see langword="null"/>.</param>
/// <returns><see langword="true"/> if a matching value is found; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively. | Follows at most a single alias hop before looking up the final value.

**Pipeline D** (valid=True, docTokens=141, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to resolve <paramref name="key"/> to a string value, following an alias if one is configured for the normalized key. Returns <see langword="false"/> for null, empty, or whitespace-only keys and leaves <paramref name="value"/> as <see langword="null"/>.
/// </summary>
/// <param name="key">The key to resolve.</param>
/// <param name="value">When this method returns, receives the resolved string if found; otherwise <see langword="null"/>.</param>
/// <returns><see langword="true"/> if a matching value is found; otherwise, <see langword="false"/>.</returns>
```
- *Oracle Missed Claims:* Normalizes key by trimming and collapsing internal whitespace, matching case-insensitively. | Follows at most a single alias hop before looking up the final value.

**Pipeline C Regen Trajectory:**
- Attempt 0 (161 tok): no_impl_leakage: It leaks implementation behavior by mentioning a normalized key and following an alias once, which are internal mechanics rather than pure external contract.
- Attempt 1 (144 tok): ALL PASS

### M08_ThinWrapperRetryPolicy (`AsyncTaskResultMethod`)
- **Planted defect (F):** Passes maxAttempts: 1 instead of 3.

**Pipeline A** (valid=True, docTokens=153, claims=2/4, err=0, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Runs <paramref name="action"/> through the configured retry executor with a maximum of 3 attempts and returns its result. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type returned by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">A token that is passed to <paramref name="action"/> and to the retry executor.</param>
/// <returns>A task that completes with the value returned by <paramref name="action"/>.</returns>
```
- *Oracle Impl/Filler Leaks:* "through the configured retry executor" | "and to the retry executor" | "A task that completes with the value returned by action."
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.

**Pipeline B** (valid=True, docTokens=248, claims=2/4, err=0, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the configured retry executor with up to 3 total attempts, forwarding <paramref name="cancellationToken"/> to the delegated operation. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type produced by the asynchronous operation and returned by the task.</typeparam>
/// <param name="action">
/// Async operation to execute. It receives <paramref name="cancellationToken"/> and returns the result of type <typeparamref name="T"/>. Must not be <see langword="null"/>.
/// </param>
/// <param name="cancellationToken">Cancellation token forwarded to the underlying executor and to <paramref name="action"/>.</param>
/// <returns>
/// The task returned by the underlying retry executor. When awaited, it yields the result produced by <paramref name="action"/> if execution succeeds, or propagates the exception from the delegated retry operation if it does not.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* "through the configured retry executor" | "Cancellation token forwarded to the underlying executor" | "The task returned by the underlying retry executor."
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.

**Pipeline C** (valid=True, docTokens=153, claims=2/4, err=0, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Runs <paramref name="action"/> through the configured retry executor with a maximum of 3 attempts and returns its result. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type returned by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">A token that is passed to <paramref name="action"/> and to the retry executor.</param>
/// <returns>A task that completes with the value returned by <paramref name="action"/>.</returns>
```
- *Oracle Impl/Filler Leaks:* "through the configured retry executor" | "and to the retry executor" | "A task that completes with the value returned by action."
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.

**Pipeline D** (valid=True, docTokens=145, claims=2/4, err=1, leak=2, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the configured retry executor with up to 3 total attempts and returns the resulting value. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type returned by <paramref name="action"/>.</typeparam>
/// <param name="action">The asynchronous operation to execute.</param>
/// <param name="cancellationToken">The token used to observe cancellation.</param>
/// <returns>A task whose result is the value returned by <paramref name="action"/>.</returns>
```
- *Oracle Incorrect/Invented:* Executes <paramref name="action"/> through the configured retry executor
- *Oracle Impl/Filler Leaks:* through the configured retry executor | A task whose result is the value returned by <paramref name="action"/>.
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.
- *BlackBox Diagnostic:* Exception: The constructor/executor interaction is not guaranteed by the contract; this test only validates direct action behavior.

### M09_PropertyEffectiveTimeout (`Property`)
- **Planted defect (F):** Does not clamp values above MaxTimeout.

**Pipeline A** (valid=True, docTokens=70, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see cref="ConfiguredTimeout"/> when it is within the allowed range, otherwise returns <see cref="MinTimeout"/> or <see cref="MaxTimeout"/> as needed. Returns <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>.
/// </summary>
```

**Pipeline B** (valid=True, docTokens=67, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the configured timeout when present, otherwise <see cref="ConnectionSettings.DefaultTimeout"/>, with the result clamped to the inclusive range from <see cref="ConnectionSettings.MinTimeout"/> to <see cref="ConnectionSettings.MaxTimeout"/>.
/// </summary>
```

**Pipeline C** (valid=True, docTokens=70, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see cref="ConfiguredTimeout"/> when it is within the allowed range, otherwise returns <see cref="MinTimeout"/> or <see cref="MaxTimeout"/> as needed. Returns <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>.
/// </summary>
```

**Pipeline D** (valid=True, docTokens=45, claims=1/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the effective connection timeout, using <see cref="DefaultTimeout"/> when no timeout is configured and clamping configured values to the supported range.
/// </summary>
```
- *Oracle Missed Claims:* Clamps ConfiguredTimeout to the inclusive range [MinTimeout, MaxTimeout] (1 second to 5 minutes).

### M10_IndexerSparseMatrix (`Indexer`)
- **Planted defect (F):** Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.

**Pipeline A** (valid=True, docTokens=73, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified matrix position. Returns <see langword="0.0"/> when no value has been assigned at <paramref name="row"/> and <paramref name="col"/>.
/// </summary>
/// <param name="row">Zero-based row index.</param>
/// <param name="col">Zero-based column index.</param>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount). | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline B** (valid=True, docTokens=66, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified matrix position. Missing entries read as <c>0.0</c>, and assigning <c>0.0</c> removes the stored value.
/// </summary>
/// <param name="row">Zero-based row index.</param>
/// <param name="col">Zero-based column index.</param>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount).

**Pipeline C** (valid=True, docTokens=71, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified matrix position. Returns <c>0.0</c> when no value has been assigned at <paramref name="row"/> and <paramref name="col"/>.
/// </summary>
/// <param name="row">Zero-based row index.</param>
/// <param name="col">Zero-based column index.</param>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount). | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline D** (valid=True, docTokens=78, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified row and column. Missing cells read as 0.0; assigning 0.0 clears the cell, and out-of-range coordinates throw <see cref="ArgumentOutOfRangeException"/>.
/// </summary>
/// <param name="row">Zero-based row index.</param>
/// <param name="col">Zero-based column index.</param>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if row is outside [0, RowCount) or col is outside [0, ColumnCount). | Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline C Regen Trajectory:**
- Attempt 0 (73 tok): evidence_grounded: The documentation incorrectly says it returns <see langword="0.0"/>; <see langword="0.0"/> is not a valid langword and the visible code only supports a numeric default of 0.0, not that exact XML form. ; csharp_xml_conventions: It uses <see langword="0.0"/>, but <see langword> only supports language keywords like <see langword="null"/> or <see langword="true"/>.
- Attempt 1 (71 tok): ALL PASS

### M11_ConstructorBudgetTracker (`Constructor`)
- **Planted defect (F):** Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).

**Pipeline A** (valid=True, docTokens=107, claims=1/4, err=0, leak=2, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Initializes a new <see cref="BudgetTracker"/> with the specified spending limit and three-letter currency code. The stored currency code is normalized to uppercase invariant culture, and <see cref="Spent"/> starts at <c>0</c>.
/// </summary>
/// <param name="limit">The maximum allowed spending amount. Must be greater than or equal to <c>0</c>.</param>
/// <param name="currencyCode">A three-letter ASCII currency code.</param>
```
- *Oracle Impl/Filler Leaks:* Initializes a new <see cref="BudgetTracker"/> | normalized to uppercase invariant culture
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if limit is negative (0 is allowed). | Throws ArgumentException if currencyCode is not exactly 3 ASCII letters. | Initializes Limit to limit, Spent to 0, and Remaining equal to limit.
- *BlackBox Diagnostic:* Exception: Expected ArgumentNullException for null currencyCode, but got ArgumentException.

**Pipeline B** (valid=True, docTokens=104, claims=1/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with the specified spending limit and currency code, and initializes the spent amount to zero. The stored currency code is normalized to uppercase invariant form.
/// </summary>
/// <param name="limit">The maximum budget amount to track. Must be non-negative.</param>
/// <param name="currencyCode">The currency identifier to associate with the budget. Must be exactly 3 ASCII letters.</param>
```
- *Oracle Impl/Filler Leaks:* The stored currency code is normalized to uppercase invariant form.
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if limit is negative (0 is allowed). | Throws ArgumentException if currencyCode is not exactly 3 ASCII letters. | Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C** (valid=True, docTokens=105, claims=1/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a <see cref="BudgetTracker"/> whose <see cref="Limit"/> is set to <paramref name="limit"/> and whose <see cref="CurrencyCode"/> is stored in uppercase invariant culture. <see cref="Spent"/> starts at <c>0</c>.
/// </summary>
/// <param name="limit">The maximum allowed spending amount. Must be greater than or equal to <c>0</c>.</param>
/// <param name="currencyCode">A three-letter ASCII currency code.</param>
```
- *Oracle Impl/Filler Leaks:* stored in uppercase invariant culture
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if limit is negative (0 is allowed). | Throws ArgumentException if currencyCode is not exactly 3 ASCII letters. | Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline D** (valid=True, docTokens=126, claims=3/4, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Initializes a budget tracker with the specified limit and 3-letter currency code. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="limit"/> is negative, or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is not a valid 3-letter ASCII code.
/// </summary>
/// <param name="limit">The spending limit to store in <see cref="Limit"/>.</param>
/// <param name="currencyCode">The 3-letter ASCII currency code to store in uppercase form in <see cref="CurrencyCode"/>.</param>
```
- *Oracle Impl/Filler Leaks:* Initializes a budget tracker with the specified limit and 3-letter currency code. | The spending limit to store in Limit.
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C Regen Trajectory:**
- Attempt 0 (107 tok): no_filler: The summary redundantly restates the constructor’s purpose and repeats facts already implied by the parameters, adding little contract value.
- Attempt 1 (105 tok): ALL PASS

### M12_AsyncPurgeExpired (`AsyncTaskMethod`)
- **Planted defect (F):** Deletes leases expiring at exact cutoff (<= instead of <).

**Pipeline A** (valid=True, docTokens=109, claims=1/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes each stored lease whose <see cref="LeaseItem.ExpiresAt"/> is earlier than <paramref name="cutoff"/>. Stops if <paramref name="cancellationToken"/> is canceled before or during the operation.
/// </summary>
/// <param name="cutoff">Only leases with an expiration time earlier than this value are deleted.</param>
/// <param name="cancellationToken">The token used to observe cancellation while listing and deleting leases.</param>
```
- *Oracle Missed Claims:* Retains leases expiring at or after cutoff (exclusive upper bound). | Honors cancellationToken (throws OperationCanceledException when canceled).

**Pipeline B** (valid=True, docTokens=173, claims=2/3, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Lists the current leases from the repository and deletes each lease whose <see cref="LeaseItem.ExpiresAt"/> is earlier than <paramref name="cutoff"/>. Honors <paramref name="cancellationToken"/> and may stop with cancellation if cancellation is requested before or during execution.
/// </summary>
/// <param name="cutoff">
/// Reference expiration time used to determine which leases are eligible for deletion. Only leases with <see cref="LeaseItem.ExpiresAt"/> earlier than this value are deleted.
/// </param>
/// <param name="cancellationToken">
/// Cancellation token passed to repository operations and observed during processing. If cancellation is requested, cancellation is propagated.
/// </param>
```
- *Oracle Impl/Filler Leaks:* Lists the current leases from the repository | Cancellation token passed to repository operations and observed during processing.
- *Oracle Missed Claims:* Honors cancellationToken (throws OperationCanceledException when canceled).

**Pipeline C** (valid=True, docTokens=109, claims=1/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes each stored lease whose <see cref="LeaseItem.ExpiresAt"/> is earlier than <paramref name="cutoff"/>. Stops if <paramref name="cancellationToken"/> is canceled before or during the operation.
/// </summary>
/// <param name="cutoff">Only leases with an expiration time earlier than this value are deleted.</param>
/// <param name="cancellationToken">The token used to observe cancellation while listing and deleting leases.</param>
```
- *Oracle Missed Claims:* Retains leases expiring at or after cutoff (exclusive upper bound). | Honors cancellationToken (throws OperationCanceledException when canceled).

**Pipeline D** (valid=True, docTokens=104, claims=1/3, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes stored leases whose expiration time is earlier than <paramref name="cutoff"/>. Honors <paramref name="cancellationToken"/> and propagates repository failures.
/// </summary>
/// <param name="cutoff">Only leases with an expiration time earlier than this value are deleted.</param>
/// <param name="cancellationToken">The cancellation token passed to repository operations and checked during processing.</param>
```
- *Oracle Incorrect/Invented:* propagates repository failures
- *Oracle Impl/Filler Leaks:* The cancellation token passed to repository operations and checked during processing.
- *Oracle Missed Claims:* Retains leases expiring at or after cutoff (exclusive upper bound). | Honors cancellationToken (throws OperationCanceledException when canceled).

### M13_SliceInclusive (`GenericMethod`)
- **Planted defect (F):** Treats end as exclusive (omits items[end]).

**Pipeline A** (valid=True, docTokens=198, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a read-only list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not a valid index in <paramref name="items"/>.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source sequence.</param>
/// <param name="start">The inclusive starting index.</param>
/// <param name="end">The inclusive ending index.</param>
/// <returns>A read-only list containing the selected elements in the same order as <paramref name="items"/>.</returns>
```
- *Oracle Missed Claims:* Returns a new list containing elements from index start through index end inclusive, preserving order. | Does not mutate the input list.

**Pipeline B** (valid=True, docTokens=234, claims=1/4, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a read-only slice of <paramref name="items"/> from <paramref name="start"/> through <paramref name="end"/> inclusive, preserving source order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/> and <see cref="ArgumentOutOfRangeException"/> if the range is invalid.
/// </summary>
/// <typeparam name="T">Element type of the source sequence and returned read-only list.</typeparam>
/// <param name="items">Source sequence whose elements are copied from the inclusive index range <c>[start, end]</c>.</param>
/// <param name="start">Zero-based inclusive starting index of the slice.</param>
/// <param name="end">Zero-based inclusive ending index of the slice.</param>
/// <returns>
/// A read-only list containing the values from <paramref name="items"/> at indices <paramref name="start"/> through <paramref name="end"/> in order. The returned list has a length of <c>end - start + 1</c>.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* Source sequence whose elements are copied from the inclusive index range <c>[start, end]</c>. | The returned list has a length of <c>end - start + 1</c>.
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if start < 0, end < start, or end >= items.Count. | Returns a new list containing elements from index start through index end inclusive, preserving order. | Does not mutate the input list.

**Pipeline C** (valid=True, docTokens=197, claims=2/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the inclusive slice from <paramref name="items"/> between <paramref name="start"/> and <paramref name="end"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not a valid index in <paramref name="items"/>.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source sequence.</param>
/// <param name="start">The inclusive starting index.</param>
/// <param name="end">The inclusive ending index.</param>
/// <returns>A read-only list containing the selected elements in the same order as <paramref name="items"/>.</returns>
```
- *Oracle Missed Claims:* Returns a new list containing elements from index start through index end inclusive, preserving order. | Does not mutate the input list.

**Pipeline D** (valid=True, docTokens=185, claims=2/4, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Returns a new read-only list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if the requested inclusive range is outside the source bounds.
/// </summary>
/// <typeparam name="T">The element type.</typeparam>
/// <param name="items">The source list to slice.</param>
/// <param name="start">The zero-based inclusive start index.</param>
/// <param name="end">The zero-based inclusive end index.</param>
/// <returns>
/// A new <see cref="IReadOnlyList{T}"/> containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if start < 0, end < start, or end >= items.Count. | Does not mutate the input list.
- *BlackBox Diagnostic:* (29,53): error CS0019: Operator '-' cannot be applied to operands of type 'method group' and 'int'; (30,5): error CS0019: Operator '!=' cannot be applied to operands of type 'int' and 'method group'; (30,82): error CS1503: Argument 1: cannot convert from 'method group' to 'scoped System.ReadOnlySpan<char>'; (31,17): error CS0019: Operator '<' cannot be applied to operands of type 'int' and 'method group'; (64,46): error CS1503: Argument 3: cannot convert from 'method group' to 'int'

**Pipeline C Regen Trajectory:**
- Attempt 0 (198 tok): no_filler: The summary and return text repeat the same result in a verbose way, and the exception sentence is also redundant with the param descriptions.
- Attempt 1 (191 tok): no_filler: The summary and <returns> partially restate the signature and repeat the same selection idea, adding little contract value beyond the parameter names.
- Attempt 2 (197 tok): no_filler: The summary and <returns> restate the member name and obvious type-level facts without adding much contract value.

### M14_NormalizePrice (`Method`)
- **Planted defect (F):** Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.

**Pipeline A** (valid=True, docTokens=196, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a normalized price rounded to two decimal places using <see cref="MidpointRounding.AwayFromZero"/>. If <paramref name="rawAmount"/> is <see langword="null"/> or negative, it returns <paramref name="fallback"/> rounded the same way; values above <see cref="PricingRules.MaxAllowedPrice"/> are capped to that maximum.
/// </summary>
/// <param name="rawAmount">The source amount to normalize, or <see langword="null"/>.</param>
/// <param name="fallback">
/// The value returned when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Must be between <c>0</c> and <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </param>
/// <returns>
/// The normalized price, rounded to two decimal places and never greater than <see cref="PricingRules.MaxAllowedPrice"/>.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if fallback is negative or greater than MaxAllowedPrice (999,999.99).

**Pipeline B** (valid=True, docTokens=263, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a price normalized to two decimal places using midpoint-away-from-zero rounding. If <paramref name="rawAmount"/> is <see langword="null"/> or negative, it uses <paramref name="fallback"/> instead; if the normalized result exceeds <see cref="PricingRules.MaxAllowedPrice"/>, it is capped to that maximum.
/// </summary>
/// <param name="rawAmount">
/// Optional source amount. If <see langword="null"/> or negative, the method normalizes <paramref name="fallback"/> instead.
/// </param>
/// <param name="fallback">
/// Replacement amount used when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Must be between 0 and <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </param>
/// <returns>
/// A normalized price rounded to two decimal places using <see cref="MidpointRounding.AwayFromZero"/>. When <paramref name="rawAmount"/> is present and non-negative, the returned value is based on it and capped at <see cref="PricingRules.MaxAllowedPrice"/> if needed; otherwise, the returned value is based on <paramref name="fallback"/>.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if fallback is negative or greater than MaxAllowedPrice (999,999.99).

**Pipeline C** (valid=True, docTokens=196, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a normalized price rounded to two decimal places using <see cref="MidpointRounding.AwayFromZero"/>. If <paramref name="rawAmount"/> is <see langword="null"/> or negative, it returns <paramref name="fallback"/> rounded the same way; values above <see cref="PricingRules.MaxAllowedPrice"/> are capped to that maximum.
/// </summary>
/// <param name="rawAmount">The source amount to normalize, or <see langword="null"/>.</param>
/// <param name="fallback">
/// The value returned when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Must be between <c>0</c> and <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </param>
/// <returns>
/// The normalized price, rounded to two decimal places and never greater than <see cref="PricingRules.MaxAllowedPrice"/>.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if fallback is negative or greater than MaxAllowedPrice (999,999.99).

**Pipeline D** (valid=True, docTokens=198, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a normalized price derived from <paramref name="rawAmount"/> when it is present and non-negative, otherwise from <paramref name="fallback"/>. The result is rounded to 2 decimal places away from zero and capped at <see cref="PricingRules.MaxAllowedPrice"/>; <paramref name="fallback"/> must already be within the allowed range.
/// </summary>
/// <param name="rawAmount">The amount to normalize when it is provided and non-negative.</param>
/// <param name="fallback">
/// The value to use when <paramref name="rawAmount"/> is <see langword="null"/> or negative; must be between 0 and <see cref="PricingRules.MaxAllowedPrice"/> inclusive.
/// </param>
/// <returns>
/// The normalized price, rounded to 2 decimal places away from zero and capped at <see cref="PricingRules.MaxAllowedPrice"/>.
/// </returns>
```
- *Oracle Missed Claims:* Throws ArgumentOutOfRangeException if fallback is negative or greater than MaxAllowedPrice (999,999.99).

### M15_ParseHeaderPair (`Method`)
- **Planted defect (F):** Trims whitespace from value instead of preserving it verbatim.

**Pipeline A** (valid=True, docTokens=243, claims=3/4, err=0, leak=0, blackBox=MissedDefect):
```csharp
/// <summary>
/// Parses a <c>key=value</c> pair from <paramref name="raw"/>. Returns <see langword="true"/> and assigns <paramref name="key"/> and <paramref name="value"/> when <paramref name="raw"/> contains a non-empty key before the first <c>=</c>; otherwise returns <see langword="false"/> and sets both outputs to <see cref="string.Empty"/>.
/// </summary>
/// <param name="raw">The source text to parse.</param>
/// <param name="key">
/// When the method returns <see langword="true"/>, receives the trimmed key portion before the first <c>=</c>; otherwise receives <see cref="string.Empty"/>.
/// </param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the text after the first <c>=</c>; otherwise receives <see cref="string.Empty"/>.
/// </param>
/// <returns>
/// <see langword="true"/> when <paramref name="raw"/> is non-empty, contains <c>=</c> at an index greater than <c>0</c>, and the trimmed key portion is not empty; otherwise <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Preserves value verbatim without trimming whitespace (including empty value after '=').
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline B** (valid=True, docTokens=235, claims=4/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to parse <paramref name="raw"/> as a key/value pair separated by the first <c>=</c> character. Returns <see langword="true"/> and assigns <paramref name="key"/> and <paramref name="value"/> when the text contains a non-empty trimmed key before the separator; otherwise returns <see langword="false"/> and sets both outputs to <see cref="string.Empty"/>.
/// </summary>
/// <param name="raw">Input text to parse in the form <c>key=value</c>.</param>
/// <param name="key">Receives the trimmed text before the first <c>=</c> on success; otherwise receives <see cref="string.Empty"/>.</param>
/// <param name="value">
/// Receives the text after the first <c>=</c> on success without trimming; otherwise receives <see cref="string.Empty"/>.
/// </param>
/// <returns>
/// <see langword="true"/> when <paramref name="raw"/> contains a non-empty trimmed key before the first <c>=</c> at an index greater than 0; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* at an index greater than 0

**Pipeline C** (valid=True, docTokens=175, claims=3/4, err=0, leak=1, blackBox=MissedDefect):
```csharp
/// <summary>Parses a <c>key=value</c> pair from <paramref name="raw"/>.</summary>
/// <param name="raw">The source text to parse.</param>
/// <param name="key">
/// When the method returns <see langword="true"/>, receives the trimmed key portion before the first <c>=</c>; otherwise receives <see cref="string.Empty"/>.
/// </param>
/// <param name="value">
/// When the method returns <see langword="true"/>, receives the text after the first <c>=</c>; otherwise receives <see cref="string.Empty"/>.
/// </param>
/// <returns>
/// <see langword="true"/> when <paramref name="raw"/> is non-empty, contains <c>=</c> at an index greater than <c>0</c>, and the trimmed key portion is not empty; otherwise <see langword="false"/>.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* contains '=' at an index greater than 0
- *Oracle Missed Claims:* Preserves value verbatim without trimming whitespace (including empty value after '=').
- *BlackBox Diagnostic:* Passed both R and F (defect missed).

**Pipeline D** (valid=True, docTokens=195, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Parses a header pair from <paramref name="raw"/> using the first <c>=</c> as the separator. Returns <see langword="true"/> only when a nonempty trimmed key precedes the separator; otherwise returns <see langword="false"/> and outputs empty strings.
/// </summary>
/// <param name="raw">The raw header text to parse.</param>
/// <param name="key">When the method returns, receives the parsed key on success or <see langword="string.Empty"/> on failure.</param>
/// <param name="value">
/// When the method returns, receives the text after the first <c>=</c> on success or <see langword="string.Empty"/> on failure.
/// </param>
/// <returns>
/// <see langword="true"/> if <paramref name="raw"/> contains a nonempty trimmed key before the first <c>=</c>; otherwise, <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Preserves value verbatim without trimming whitespace (including empty value after '=').

**Pipeline C Regen Trajectory:**
- Attempt 0 (243 tok): no_filler: The summary redundantly restates the signature and repeats the same success/failure facts already covered by the params/returns.
- Attempt 1 (175 tok): ALL PASS

