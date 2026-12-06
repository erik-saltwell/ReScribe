# Spike 14 Raw Experiment Report

- **Generator:** `claude-haiku-5-5`
- **Judge:** `claude-haiku-5-5`
- **Oracle Evaluator:** `gpt-5.4-2026-03-05`
- **Black-Box Test Generator:** `gpt-5.4-mini-2026-03-17`
- **Corpus size:** 15 C# members across 5 categories
- **Total run wall time:** 182.5s

## 1. Pipeline Summary (A vs. B vs. C vs. D)

| Metric | Pipeline A (Single-Pass) | Pipeline B (Two-Step IR) | Pipeline C (Judge + Regen) | Pipeline D (Contract-First 1-Pass) |
|---|---:|---:|---:|---:|
| Roslyn Deterministic XML Valid | 15/15 | 15/15 | 15/15 | 15/15 |
| Oracle All-5-Rubric Pass | 13/15 | 9/15 | 13/15 | 10/15 |
| Claim Coverage (total) | 55/59 (93.2%) | 54/59 (91.5%) | 54/59 (91.5%) | 49/59 (83.1%) |
| Incorrect / Invented Claims | 3 | 13 | 3 | 3 |
| Impl-Detail / Filler Leaks | 10 | 28 | 10 | 4 |
| Avg Doc Tokens (approx) | 223.2 | 241.6 | 218.3 | 180.3 |
| Claims Covered / 100 Doc Tokens | 1.64 | 1.49 | 1.65 | 1.81 |
| Black-Box Caught Defect (R pass, F fail) | 14/15 | 11/15 | 12/15 | 12/15 |
| Black-Box Missed Defect (R pass, F pass) | 0/15 | 0/15 | 0/15 | 0/15 |
| Black-Box Failed on Reference (R fail) | 1/15 | 2/15 | 2/15 | 2/15 |
| Black-Box Compile Errors | 0/15 | 2/15 | 1/15 | 1/15 |
| Total Prompt Tokens (all 15) | 42,274 | 73,688 | 96,178 | 47,644 |
| Total Completion Tokens (all 15) | 9,384 | 18,928 | 21,005 | 15,940 |
| Avg Total Tokens / Member | 3444 | 6174 | 7812 | 4239 |
| Avg Serial Latency / Member (ms) | 3446 | 6751 | 7501 | 5240 |
| LLM Calls (all 15) | 15 | 30 | 34 | 15 |

## 2. Judge & Regen Mechanics (Pipeline C)

- **Pass-1 pass rate (Cheap Judge `claude-haiku-5-5`):** 13/15 (86.7%)
- **Pass-1 pass rate (Frontier Oracle `gpt-5.4-2026-03-05`):** 13/15 (86.7%)
- **Cases triggering Regen #1:** 2/15
- **Cases triggering Regen #2:** 0/15

### Per-Dimension Failure Breakdown & Judge Reliability (Pass-1 Drafts, N=15)

| Dimension | Oracle Fails | Batched Cheap Fails | Parallel Cheap Fails | Batched Agree vs Oracle | Batched TP/FP/FN | Parallel Agree vs Oracle | Parallel TP/FP/FN |
|---|---:|---:|---:|---:|---|---:|---|
| `no_impl_leakage` | 0 | 0 | 1 | 15/15 (100%) | TP=0 FP=0 FN=0 | 14/15 (93%) | TP=0 FP=1 FN=0 |
| `no_filler` | 1 | 1 | 3 | 13/15 (87%) | TP=0 FP=1 FN=1 | 11/15 (73%) | TP=0 FP=3 FN=1 |
| `evidence_grounded` | 1 | 1 | 0 | 13/15 (87%) | TP=0 FP=1 FN=1 | 14/15 (93%) | TP=0 FP=0 FN=1 |
| `testable_contract` | 0 | 0 | 1 | 15/15 (100%) | TP=0 FP=0 FN=0 | 14/15 (93%) | TP=0 FP=1 FN=0 |
| `csharp_xml_conventions` | 0 | 0 | 0 | 15/15 (100%) | TP=0 FP=0 FN=0 | 15/15 (100%) | TP=0 FP=0 FN=0 |

### Batched vs. Parallel Per-Dimension Judge Overhead (15 Pass-1 Drafts)

| Mode | Prompt Tokens | Completion Tokens | Total Tokens | Avg Wall Latency (ms) | Calls/Member |
|---|---:|---:|---:|---:|---:|
| Batched (1 call) | 42,208 | 9,139 | 51,347 | 3192 | 1 |
| Parallel (5 calls) | 99,245 | 9,469 | 108,714 | 2146 | 5 |

## 3. Per-Case Breakdown

| Case | Cat | Claims (A / B / C / D) | Err (A/B/C/D) | Leak (A/B/C/D) | DocTok (A/B/C/D) | C Regens | BlackBox (A / B / C / D) |
|---|---|---|---|---|---|---:|---|
| `M01_NormalizeTagBatch` | DataProcessing | 4/5 / 5/5 / 4/5 / 3/5 | 2/0/2/0 | 2/2/2/0 | 184/189/184/140 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M02_ComputeWindowAverages` | DataProcessing | 4/4 / 4/4 / 4/4 / 4/4 | 0/0/0/1 | 0/3/0/1 | 260/327/260/246 | 0 | CaughtDefect / FailedOnReference / CaughtDefect / CaughtDefect |
| `M03_GroupTopByKey` | DataProcessing | 5/5 / 5/5 / 5/5 / 4/5 | 0/2/0/1 | 1/4/1/0 | 347/365/347/270 | 0 | CaughtDefect / CompileError / CaughtDefect / CompileError |
| `M04_TryConfirmOrderAsync` | StatefulCoordinator | 4/4 / 4/4 / 3/4 / 3/4 | 0/2/0/1 | 0/0/0/0 | 226/249/211/158 | 1 | CaughtDefect / CaughtDefect / CompileError / CaughtDefect |
| `M05_RateLimiterTryAcquire` | StatefulCoordinator | 3/5 / 4/5 / 3/5 / 2/5 | 0/0/0/0 | 0/0/0/0 | 251/205/192/177 | 1 | CaughtDefect / CaughtDefect / FailedOnReference / FailedOnReference |
| `M06_OpaqueAuditDispatcher` | StatefulCoordinator | 3/3 / 3/3 / 3/3 / 3/3 | 0/0/0/0 | 2/5/2/3 | 144/196/144/114 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M07_ExplicitInterfaceTryResolve` | WrapperAndExplicitInterface | 4/4 / 4/4 / 4/4 / 4/4 | 0/1/0/0 | 0/0/0/0 | 231/244/231/154 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / FailedOnReference |
| `M08_ThinWrapperRetryPolicy` | WrapperAndExplicitInterface | 4/4 / 2/4 / 4/4 / 3/4 | 0/1/0/0 | 3/5/3/0 | 228/235/228/189 | 0 | FailedOnReference / CaughtDefect / FailedOnReference / CaughtDefect |
| `M09_PropertyEffectiveTimeout` | MemberKinds | 2/2 / 2/2 / 2/2 / 2/2 | 0/0/0/0 | 0/1/0/0 | 62/107/62/70 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M10_IndexerSparseMatrix` | MemberKinds | 4/4 / 3/4 / 4/4 / 4/4 | 0/2/0/0 | 0/3/0/0 | 158/216/158/155 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M11_ConstructorBudgetTracker` | MemberKinds | 3/4 / 3/4 / 3/4 / 3/4 | 0/0/0/0 | 1/0/1/0 | 180/192/180/181 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M12_AsyncPurgeExpired` | MemberKinds | 3/3 / 3/3 / 3/3 / 3/3 | 1/4/1/0 | 1/4/1/0 | 192/201/192/131 | 0 | CaughtDefect / FailedOnReference / CaughtDefect / CaughtDefect |
| `M13_SliceInclusive` | BoundaryValidation | 4/4 / 4/4 / 4/4 / 3/4 | 0/1/0/0 | 0/1/0/0 | 307/358/307/265 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M14_NormalizePrice` | BoundaryValidation | 4/4 / 4/4 / 4/4 / 4/4 | 0/0/0/0 | 0/0/0/0 | 257/254/257/206 | 0 | CaughtDefect / CaughtDefect / CaughtDefect / CaughtDefect |
| `M15_ParseHeaderPair` | BoundaryValidation | 4/4 / 4/4 / 4/4 / 4/4 | 0/0/0/0 | 0/0/0/0 | 321/286/321/249 | 0 | CaughtDefect / CompileError / CaughtDefect / CaughtDefect |

## 4. Side-by-Side Generated Comments & Regen Details

### M01_NormalizeTagBatch (`Method`)
- **Planted defect (F):** Does not deduplicate case-insensitively (retains duplicate entries after lowercasing).

**Pipeline A** (valid=True, docTokens=184, claims=4/5, err=2, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the distinct tags from <paramref name="rawTags"/> after trimming and lowercasing each value (invariant culture), with null or whitespace-only entries ignored. Results are sorted in ordinal ascending order, and duplicates are removed using ordinal comparison. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// The raw tag values to normalize. Entries that are <see langword="null"/>, empty, or whitespace-only are skipped. The sequence is enumerated once and is not modified.
/// </param>
/// <returns>
/// A read-only list of the distinct normalized tags in ordinal ascending order. The list is empty when no valid entries are present.
/// </returns>
```
- *Oracle Incorrect/Invented:* "duplicates are removed using ordinal comparison" | "The sequence is enumerated once and is not modified."
- *Oracle Impl/Filler Leaks:* "The sequence is enumerated once" | "A read-only list of the distinct normalized tags in ordinal ascending order."
- *Oracle Missed Claims:* Deduplicates tags case-insensitively.

**Pipeline B** (valid=True, docTokens=189, claims=5/5, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the distinct, trimmed, invariant-lowercased tags from <paramref name="rawTags"/>, sorted in ordinal order. Null, empty, and whitespace-only elements are skipped, and case or surrounding-whitespace variants of the same tag collapse into one entry. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// The raw tag strings to normalize; elements may be <see langword="null"/> or whitespace-only. The sequence is enumerated once, and the caller's enumeration behavior applies.
/// </param>
/// <returns>
/// A read-only list of distinct normalized tags in ordinal order; an empty list when no element yields a non-empty tag, including when the input is empty.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* The sequence is enumerated once, and the caller's enumeration behavior applies. | A read-only list of distinct normalized tags in ordinal order; an empty list when no element yields a non-empty tag, including when the input is empty.

**Pipeline C** (valid=True, docTokens=184, claims=4/5, err=2, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the distinct tags from <paramref name="rawTags"/> after trimming and lowercasing each value (invariant culture), with null or whitespace-only entries ignored. Results are sorted in ordinal ascending order, and duplicates are removed using ordinal comparison. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// The raw tag values to normalize. Entries that are <see langword="null"/>, empty, or whitespace-only are skipped. The sequence is enumerated once and is not modified.
/// </param>
/// <returns>
/// A read-only list of the distinct normalized tags in ordinal ascending order. The list is empty when no valid entries are present.
/// </returns>
```
- *Oracle Incorrect/Invented:* "duplicates are removed using ordinal comparison" | "The sequence is enumerated once and is not modified."
- *Oracle Impl/Filler Leaks:* "The sequence is enumerated once" | "A read-only list of the distinct normalized tags in ordinal ascending order."
- *Oracle Missed Claims:* Deduplicates tags case-insensitively.

**Pipeline D** (valid=True, docTokens=140, claims=3/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the distinct, trimmed, lowercased, ordinally sorted tags from <paramref name="rawTags"/>, ignoring null, empty, and whitespace-only entries. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.
/// </summary>
/// <param name="rawTags">
/// The raw tag values to normalize. Null, empty, and whitespace-only entries are skipped. Must not be <see langword="null"/>.
/// </param>
/// <returns>
/// A read-only list of distinct normalized tags in ascending ordinal order, or an empty list if no valid tags remain.
/// </returns>
```
- *Oracle Missed Claims:* Trims surrounding whitespace and converts tags to lowercase (invariant). | Deduplicates tags case-insensitively.

### M02_ComputeWindowAverages (`Method`)
- **Planted defect (F):** Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list.

**Pipeline A** (valid=True, docTokens=260, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the moving averages of <paramref name="samples"/> over consecutive windows of <paramref name="windowSize"/> elements, in source order, with one average per full window. Returns an empty list if <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1.
/// </summary>
/// <param name="samples">The source sequence of values to average. Not modified by this method.</param>
/// <param name="windowSize">The number of consecutive elements in each window. Must be at least 1.</param>
/// <returns>
/// A read-only list of length <c>samples.Count - windowSize + 1</c>, where element <c>i</c> is the arithmetic mean of the elements at indices <c>i</c> through <c>i + windowSize - 1</c> of <paramref name="samples"/>, or an empty list if <paramref name="samples"/> has fewer than <paramref name="windowSize"/> elements.
/// </returns>
```

**Pipeline B** (valid=True, docTokens=327, claims=4/4, err=0, leak=3, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Returns the moving averages of <paramref name="samples"/> over consecutive windows of <paramref name="windowSize"/> elements, ordered from the first window to the last, with one mean per full window. Returns an empty result when <paramref name="windowSize"/> exceeds the sample count. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1. Repeated calls with the same <paramref name="samples"/> reference and <paramref name="windowSize"/> may return the previously produced instance without recomputation, reflecting the state of <paramref name="samples"/> at that earlier call.
/// </summary>
/// <param name="samples">
/// The source values to average. Must not be <see langword="null"/>. Its length determines the number of output values, computed as Count minus windowSize plus one when Count is at least windowSize.
/// </param>
/// <param name="windowSize">The number of consecutive samples per window. Must be at least 1.</param>
/// <returns>
/// A read-only list of window means, where element k is the arithmetic mean of samples k through k plus windowSize minus 1. Returns an empty array when the sample count is less than windowSize; never <see langword="null"/>.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* Repeated calls with the same <paramref name="samples"/> reference and <paramref name="windowSize"/> may return the previously produced instance without recomputation, reflecting the state of <paramref name="samples"/> at that earlier call. | Its length determines the number of output values, computed as Count minus windowSize plus one when Count is at least windowSize. | Returns an empty array when the sample count is less than windowSize; never <see langword="null"/>.
- *BlackBox Diagnostic:* Exception: Expected repeated call with same samples reference and windowSize to potentially reuse the previous instance.

**Pipeline C** (valid=True, docTokens=260, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the moving averages of <paramref name="samples"/> over consecutive windows of <paramref name="windowSize"/> elements, in source order, with one average per full window. Returns an empty list if <paramref name="samples"/> has fewer elements than <paramref name="windowSize"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1.
/// </summary>
/// <param name="samples">The source sequence of values to average. Not modified by this method.</param>
/// <param name="windowSize">The number of consecutive elements in each window. Must be at least 1.</param>
/// <returns>
/// A read-only list of length <c>samples.Count - windowSize + 1</c>, where element <c>i</c> is the arithmetic mean of the elements at indices <c>i</c> through <c>i + windowSize - 1</c> of <paramref name="samples"/>, or an empty list if <paramref name="samples"/> has fewer than <paramref name="windowSize"/> elements.
/// </returns>
```

**Pipeline D** (valid=True, docTokens=246, claims=4/4, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the simple moving averages of <paramref name="samples"/> over consecutive windows of <paramref name="windowSize"/> elements, one value per full window in input order, or an empty sequence when there are fewer samples than the window size. Throws <see cref="ArgumentNullException"/> if <paramref name="samples"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="windowSize"/> is less than 1. A repeated call with the same <paramref name="samples"/> instance and <paramref name="windowSize"/> returns the same result instance.
/// </summary>
/// <param name="samples">The source values to average. Must not be <see langword="null"/>. Not modified by the call.</param>
/// <param name="windowSize">The number of consecutive samples in each window. Must be at least 1.</param>
/// <returns>
/// A read-only list of window means, of length samples.Count - windowSize + 1 when samples.Count is at least windowSize; otherwise an empty list.
/// </returns>
```
- *Oracle Incorrect/Invented:* A repeated call with the same samples instance and windowSize returns the same result instance.
- *Oracle Impl/Filler Leaks:* A repeated call with the same samples instance and windowSize returns the same result instance.

### M03_GroupTopByKey (`GenericMethod`)
- **Planted defect (F):** Retains the last maxPerKey items per key instead of the first maxPerKey items.

**Pipeline A** (valid=True, docTokens=347, claims=5/5, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key produced by <paramref name="keySelector"/> and retains, for each key, only the first <paramref name="maxPerKey"/> items in enumeration order. Every key produced by <paramref name="keySelector"/> appears in the result, including when <paramref name="maxPerKey"/> is <c>0</c>, in which case its list is empty. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of elements in <paramref name="items"/>.</typeparam>
/// <typeparam name="TKey">The type of keys produced by <paramref name="keySelector"/>. Must not be a nullable reference type.</typeparam>
/// <param name="items">The sequence to group. An empty sequence yields an empty dictionary.</param>
/// <param name="keySelector">Function that returns the grouping key for each item, evaluated once per item in enumeration order.</param>
/// <param name="maxPerKey">
/// The maximum number of items retained for each key. Must be zero or greater; items beyond this limit for a given key are discarded.
/// </param>
/// <returns>
/// A dictionary mapping each distinct key to a read-only list of up to <paramref name="maxPerKey"/> items with that key, in their original enumeration order.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* evaluated once per item in enumeration order

**Pipeline B** (valid=True, docTokens=365, claims=5/5, err=2, leak=4, blackBox=CompileError):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned by <paramref name="keySelector"/> and returns a read-only mapping from each distinct key to a read-only list of at most <paramref name="maxPerKey"/> items, retaining each key's first items in enumeration order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The element type of the source sequence and of the grouped lists.</typeparam>
/// <typeparam name="TKey">The grouping key type. Must be non-nullable.</typeparam>
/// <param name="items">
/// The source sequence, enumerated once in order. Must not be <see langword="null"/>. Exceptions thrown during enumeration propagate unchanged.
/// </param>
/// <param name="keySelector">
/// Produces the grouping key for each item and is invoked once per enumerated item. Must not be <see langword="null"/>.
/// </param>
/// <param name="maxPerKey">
/// The inclusive maximum number of items retained per key. Must be greater than or equal to 0; a value of 0 yields an empty list for each encountered key. Items beyond this count for a key are discarded.
/// </param>
/// <returns>
/// A new read-only dictionary with one entry per distinct key produced by keySelector, each mapping to up to maxPerKey items in enumeration order. Returns an empty dictionary when items is empty.
/// </returns>
```
- *Oracle Incorrect/Invented:* Exceptions thrown during enumeration propagate unchanged. | keySelector is invoked once per enumerated item.
- *Oracle Impl/Filler Leaks:* The source sequence, enumerated once in order. | The element type of the source sequence and of the grouped lists. | The grouping key type. Must be non-nullable. | A new read-only dictionary with one entry per distinct key produced by keySelector, each mapping to up to maxPerKey items in enumeration order. Returns an empty dictionary when items is empty.
- *BlackBox Diagnostic:* (45,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

**Pipeline C** (valid=True, docTokens=347, claims=5/5, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key produced by <paramref name="keySelector"/> and retains, for each key, only the first <paramref name="maxPerKey"/> items in enumeration order. Every key produced by <paramref name="keySelector"/> appears in the result, including when <paramref name="maxPerKey"/> is <c>0</c>, in which case its list is empty. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of elements in <paramref name="items"/>.</typeparam>
/// <typeparam name="TKey">The type of keys produced by <paramref name="keySelector"/>. Must not be a nullable reference type.</typeparam>
/// <param name="items">The sequence to group. An empty sequence yields an empty dictionary.</param>
/// <param name="keySelector">Function that returns the grouping key for each item, evaluated once per item in enumeration order.</param>
/// <param name="maxPerKey">
/// The maximum number of items retained for each key. Must be zero or greater; items beyond this limit for a given key are discarded.
/// </param>
/// <returns>
/// A dictionary mapping each distinct key to a read-only list of up to <paramref name="maxPerKey"/> items with that key, in their original enumeration order.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* evaluated once per item in enumeration order

**Pipeline D** (valid=True, docTokens=270, claims=4/5, err=1, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Groups <paramref name="items"/> by the key returned from <paramref name="keySelector"/> and retains at most <paramref name="maxPerKey"/> items per key, keeping the earliest ones in enumeration order. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> or <paramref name="keySelector"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="maxPerKey"/> is negative.
/// </summary>
/// <typeparam name="TItem">The type of elements in the source sequence.</typeparam>
/// <typeparam name="TKey">The type of key produced by the key selector; must not be a nullable reference type.</typeparam>
/// <param name="items">The source sequence to group; enumerated once and not modified.</param>
/// <param name="keySelector">Function that returns the grouping key for each item.</param>
/// <param name="maxPerKey">The maximum number of items retained for each key; must be zero or greater.</param>
/// <returns>
/// A read-only dictionary mapping each distinct key to a read-only list of up to maxPerKey items with that key, in source order.
/// </returns>
```
- *Oracle Incorrect/Invented:* The source sequence to group; enumerated once and not modified.
- *Oracle Missed Claims:* When maxPerKey is 0, includes each distinct key mapped to an empty list.
- *BlackBox Diagnostic:* (51,22): error CS0411: The type arguments for method 'BatchPartitioner.GroupTopByKey<TItem, TKey>(IEnumerable<TItem>, Func<TItem, TKey>, int)' cannot be inferred from the usage. Try specifying the type arguments explicitly.

### M04_TryConfirmOrderAsync (`AsyncTaskResultMethod`)
- **Planted defect (F):** Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check).

**Pipeline A** (valid=True, docTokens=226, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Confirms the pending order with the specified identifier by setting its status to <c>Confirmed</c>, saving it through the order store, and publishing an <see cref="OrderConfirmedEvent"/> to the event bus. Returns <see langword="false"/> without modifying any state or publishing an event when no order exists for <paramref name="orderId"/> or the order is not in the <c>Pending</c> status.
/// </summary>
/// <param name="orderId">
/// The identifier of the order to confirm. An unknown identifier results in <see langword="false"/>, not an exception.
/// </param>
/// <param name="cancellationToken">
/// The token forwarded to the store lookup, the store save, and the event publication. Cancellation is observed by those delegated operations.
/// </param>
/// <returns>
/// <see langword="true"/> if the order was found in the Pending status and confirmed, saved, and published; otherwise <see langword="false"/>.
/// </returns>
```

**Pipeline B** (valid=True, docTokens=249, claims=4/4, err=2, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Confirms the order identified by <paramref name="orderId"/> when it exists and its status is <see cref="OrderStatus.Pending"/>, setting it to <see cref="OrderStatus.Confirmed"/>, saving it through the order store, and publishing an <see cref="OrderConfirmedEvent"/>. Returns <see langword="false"/> without making any store save or event publish calls when the order is missing or is not pending. Exceptions from the store and event bus propagate; no compensation is performed if publishing fails after saving.
/// </summary>
/// <param name="orderId">The identifier of the order to look up and confirm.</param>
/// <param name="cancellationToken">
/// Token forwarded to the store lookup, save, and event publish calls; cancellation semantics are defined by those delegated operations.
/// </param>
/// <returns>
/// <see langword="true"/> if the order was found, was pending, and was confirmed, saved, and published; <see langword="false"/> if the order does not exist or its status is not pending.
/// </returns>
```
- *Oracle Incorrect/Invented:* Exceptions from the store and event bus propagate; no compensation is performed if publishing fails after saving. | cancellation semantics are defined by those delegated operations.

**Pipeline C** (valid=True, docTokens=211, claims=3/4, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Confirms the pending order with the specified identifier by setting its status to <c>Confirmed</c>, saving it through the order store, and publishing an <see cref="OrderConfirmedEvent"/> to the event bus. Returns <see langword="false"/> without modifying any state or publishing an event when no order exists for <paramref name="orderId"/> or the order is not in the <c>Pending</c> status.
/// </summary>
/// <param name="orderId">
/// The identifier of the order to confirm. An unknown identifier results in <see langword="false"/>, not an exception.
/// </param>
/// <param name="cancellationToken">The token forwarded to the store lookup, the store save, and the event publication.</param>
/// <returns>
/// <see langword="true"/> if the order was found in the Pending status and confirmed, saved, and published; otherwise <see langword="false"/>.
/// </returns>
```
- *Oracle Missed Claims:* Looks up the order by orderId in the store.
- *BlackBox Diagnostic:* (11,6): error CS1513: } expected; (12,9): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (13,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (14,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (15,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (16,1): error CS1529: A using clause must precede all other elements defined in the namespace except extern alias declarations; (48,1): error CS1519: Invalid token '}' in a member declaration

**Pipeline D** (valid=True, docTokens=158, claims=3/4, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Confirms the order identified by orderId if it exists and its status is Pending, saving the change and publishing an OrderConfirmedEvent. Returns false without modifying state when the order is missing or not Pending. Exceptions from the store or event bus propagate unchanged.
/// </summary>
/// <param name="orderId">The identifier of the order to confirm.</param>
/// <param name="cancellationToken">A token forwarded to the store and event bus operations.</param>
/// <returns>
/// true if the order was pending and has been confirmed and published; false if no order matches orderId or the order is not in the Pending status.
/// </returns>
```
- *Oracle Incorrect/Invented:* Exceptions from the store or event bus propagate unchanged.
- *Oracle Missed Claims:* Looks up the order by orderId in the store.

**Pipeline C Regen Trajectory:**
- Attempt 0 (226 tok): evidence_grounded: The claim that cancellation is observed by the delegated store and bus operations is a guess about hidden callee behavior, since the visible interface docs say nothing about cancellation.
- Attempt 1 (211 tok): ALL PASS

### M05_RateLimiterTryAcquire (`Method`)
- **Planted defect (F):** Allows maxRequests + 1 requests per window (> instead of >=).

**Pipeline A** (valid=True, docTokens=251, claims=3/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Records a request for <paramref name="clientId"/> in a sliding window of length equal to the configured window, using the current time from the clock. Requests recorded at or before the current time minus the window no longer count toward the limit. Returns <see langword="true"/> and records the request if fewer than the configured maximum requests fall within the window; otherwise returns <see langword="false"/> and records nothing. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
/// <param name="clientId">
/// The client identifier whose request budget is checked. Identifiers are compared using ordinal, case-sensitive comparison. Must not be <see langword="null"/>, empty, or whitespace-only.
/// </param>
/// <returns>
/// <see langword="true"/> if the request is admitted and recorded; <see langword="false"/> if the client has already reached the maximum number of requests within the current window.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Thread-safe for concurrent callers.

**Pipeline B** (valid=True, docTokens=205, claims=4/5, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Attempts to admit one request for <paramref name="clientId"/> within a sliding window, recording the request on admission. Returns <see langword="false"/> without recording anything when the client already has the configured maximum of requests inside the window. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
/// <param name="clientId">
/// Identifier of the client to limit; compared using ordinal, case-sensitive equality, so differing casings denote different clients.
/// </param>
/// <returns>
/// <see langword="true"/> if the request is admitted and recorded for the client; <see langword="false"/> if the client has reached the maximum request count within the current window, in which case the attempt is not recorded.
/// </returns>
```
- *Oracle Missed Claims:* Thread-safe for concurrent callers.

**Pipeline C** (valid=True, docTokens=192, claims=3/5, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Admits or rejects a request for <paramref name="clientId"/> against a sliding window of the configured length, measured from the clock's current UTC time. Requests recorded at or before the window cutoff no longer count toward the limit. Throws <see cref="ArgumentException"/> when <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
/// <param name="clientId">
/// The client identifier whose request budget is checked. Identifiers are compared using ordinal, case-sensitive comparison.
/// </param>
/// <returns>
/// <see langword="true"/> if the request is admitted and recorded; <see langword="false"/> if the client has already reached the maximum number of requests within the window, in which case nothing is recorded.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Thread-safe for concurrent callers.
- *BlackBox Diagnostic:* Exception: Client identifiers are documented as ordinal and case-sensitive; a different case should not share the same budget.

**Pipeline D** (valid=True, docTokens=177, claims=2/5, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Attempts to consume one request slot for <paramref name="clientId"/> within the sliding window, returning <see langword="true"/> if it is under the limit and <see langword="false"/> otherwise. Throws <see cref="ArgumentException"/> if <paramref name="clientId"/> is <see langword="null"/>, empty, or whitespace-only.
/// </summary>
/// <param name="clientId">
/// The client identifier to rate-limit. Must not be <see langword="null"/>, empty, or whitespace-only; comparison is ordinal and case-sensitive.
/// </param>
/// <returns>
/// <see langword="true"/> if the request is accepted and recorded; <see langword="false"/> if the client has reached the maximum number of requests within the current window.
/// </returns>
```
- *Oracle Missed Claims:* Tracks request quotas independently per clientId (case-sensitive / ordinal). | Rejects the request without consuming quota and returns false when the client has reached maxRequests within the window. | Thread-safe for concurrent callers.
- *BlackBox Diagnostic:* Exception: Comparison is documented as case-sensitive, so a different-cased client id should not share state.

**Pipeline C Regen Trajectory:**
- Attempt 0 (251 tok): no_filler: The summary restates the true/false return outcomes and the null/empty/whitespace throw condition, and the <returns> and <param> sections repeat those same facts, so the documentation is wasteful and the summary runs longer than needed.
- Attempt 1 (192 tok): ALL PASS

### M06_OpaqueAuditDispatcher (`AsyncTaskMethod`)
- **Planted defect (F):** Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).

**Pipeline A** (valid=True, docTokens=144, claims=3/3, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the audit sink and increments <see cref="DispatchedCount"/> only after the sink's write completes successfully. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>, in which case nothing is written and the count is unchanged.
/// </summary>
/// <param name="entry">The audit entry to write. Must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">
/// The token passed to the sink's write operation. Cancellation semantics are determined by the sink implementation.
/// </param>
```
- *Oracle Impl/Filler Leaks:* "A task representing the asynchronous operation" boilerplate is absent, so none. | References to "the audit sink"/"the sink's write operation" expose internal collaborator detail.

**Pipeline B** (valid=True, docTokens=196, claims=3/3, err=0, leak=5, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the wrapped audit sink's write operation, passing <paramref name="cancellationToken"/> through, and increments <see cref="DispatchedCount"/> by one only after that write completes successfully. Throws <see cref="System.ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>, before the sink is invoked. Exceptions raised by the sink propagate to the caller, leaving <see cref="DispatchedCount"/> unchanged.
/// </summary>
/// <param name="entry">The audit record to write; must not be <see langword="null"/>. It is passed to the sink unchanged.</param>
/// <param name="cancellationToken">
/// Token forwarded to the sink's write operation. Cancellation handling and any resulting exception are determined by the sink.
/// </param>
```
- *Oracle Impl/Filler Leaks:* "wrapped audit sink's write operation" | "before the sink is invoked" | "Exceptions raised by the sink propagate to the caller, leaving DispatchedCount unchanged." | "It is passed to the sink unchanged." | "Token forwarded to the sink's write operation."

**Pipeline C** (valid=True, docTokens=144, claims=3/3, err=0, leak=2, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the audit sink and increments <see cref="DispatchedCount"/> only after the sink's write completes successfully. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>, in which case nothing is written and the count is unchanged.
/// </summary>
/// <param name="entry">The audit entry to write. Must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">
/// The token passed to the sink's write operation. Cancellation semantics are determined by the sink implementation.
/// </param>
```
- *Oracle Impl/Filler Leaks:* "A task representing the asynchronous operation" boilerplate is absent, so none. | References to "the audit sink"/"the sink's write operation" expose internal collaborator detail.

**Pipeline D** (valid=True, docTokens=114, claims=3/3, err=0, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Forwards <paramref name="entry"/> to the audit sink and increments <see cref="DispatchedCount"/> after the sink write completes. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>, without writing to the sink.
/// </summary>
/// <param name="entry">The audit record to write. Must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">The token passed to the sink's write operation.</param>
```
- *Oracle Impl/Filler Leaks:* "A task representing the asynchronous operation" boilerplate is absent, which is good; however, "the sink's write operation" references internal collaborator mechanics. | "without writing to the sink" adds behavioral detail not required by the ground-truth list and exposes collaborator-specific mechanics. | "Forwards <paramref name=\"entry\"/> to the audit sink" references the internal sink collaborator.

### M07_ExplicitInterfaceTryResolve (`ExplicitInterfaceMethod`)
- **Planted defect (F):** Does not follow alias mapping (only looks up primary values).

**Pipeline A** (valid=True, docTokens=231, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Resolves <paramref name="key"/> to its associated value, returning <see langword="false"/> when no match exists. Leading and trailing whitespace is trimmed and internal whitespace runs are collapsed before matching, and matching is case-insensitive. If the normalized key matches an alias, it is replaced once by its normalized target before lookup, with no further alias chaining. A <see langword="null"/>, empty, or whitespace-only <paramref name="key"/> returns <see langword="false"/> without throwing.
/// </summary>
/// <param name="key">The key to resolve. Matching ignores case and surrounding or repeated internal whitespace.</param>
/// <param name="value">
/// When this method returns <see langword="true"/>, the value associated with the resolved key; otherwise <see langword="null"/>.
/// </param>
/// <returns><see langword="true"/> if a value was found for the resolved key; otherwise <see langword="false"/>.</returns>
```

**Pipeline B** (valid=True, docTokens=244, claims=4/4, err=1, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Resolves <paramref name="key"/> to a string value by trimming it, collapsing internal whitespace runs to single spaces, optionally redirecting once through an alias mapping, and matching case-insensitively against the value mapping. Returns <see langword="false"/> for a <see langword="null"/>, empty, or whitespace-only key, and when no entry matches; no exceptions are thrown for such input.
/// </summary>
/// <param name="key">
/// The lookup key. <see langword="null"/>, empty, or whitespace-only values yield <see langword="false"/>. Matching ignores casing.
/// </param>
/// <param name="value">
/// Receives the resolved string when the method returns <see langword="true"/>. Set to <see langword="null"/> for a null or whitespace-only key, and to <see langword="null"/> when no entry is found.
/// </param>
/// <returns>
/// <see langword="true"/> if a value was found for the normalized key, either directly or through a single alias redirect; otherwise <see langword="false"/>.
/// </returns>
```
- *Oracle Incorrect/Invented:* "no exceptions are thrown for such input"

**Pipeline C** (valid=True, docTokens=231, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Resolves <paramref name="key"/> to its associated value, returning <see langword="false"/> when no match exists. Leading and trailing whitespace is trimmed and internal whitespace runs are collapsed before matching, and matching is case-insensitive. If the normalized key matches an alias, it is replaced once by its normalized target before lookup, with no further alias chaining. A <see langword="null"/>, empty, or whitespace-only <paramref name="key"/> returns <see langword="false"/> without throwing.
/// </summary>
/// <param name="key">The key to resolve. Matching ignores case and surrounding or repeated internal whitespace.</param>
/// <param name="value">
/// When this method returns <see langword="true"/>, the value associated with the resolved key; otherwise <see langword="null"/>.
/// </param>
/// <returns><see langword="true"/> if a value was found for the resolved key; otherwise <see langword="false"/>.</returns>
```

**Pipeline D** (valid=True, docTokens=154, claims=4/4, err=0, leak=0, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Resolves key to its associated value, ignoring case, leading and trailing whitespace, and repeated internal whitespace, and following at most one alias hop. Returns false and sets value to null if key is null, empty, or whitespace-only, or if no match exists.
/// </summary>
/// <param name="key">The key to resolve. Null, empty, or whitespace-only values yield a miss.</param>
/// <param name="value">When this method returns, contains the resolved value if found; otherwise <see langword="null"/>.</param>
/// <returns><see langword="true"/> if a value was resolved for key; otherwise <see langword="false"/>.</returns>
```
- *BlackBox Diagnostic:* Exception: At most one alias hop should be followed; a second hop must not be resolved.

### M08_ThinWrapperRetryPolicy (`AsyncTaskResultMethod`)
- **Planted defect (F):** Passes maxAttempts: 1 instead of 3.

**Pipeline A** (valid=True, docTokens=228, claims=4/4, err=0, leak=3, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Runs <paramref name="action"/> through the configured retry executor with a maximum of 3 total attempts, applying exponential backoff between attempts on transient failures. If all attempts fail, the final exception propagates to the caller. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type produced by the asynchronous operation in <paramref name="action"/>.</typeparam>
/// <param name="action">
/// The asynchronous operation to execute, invoked with the cancellation token forwarded to the retry executor. Must not be <see langword="null"/>.
/// </param>
/// <param name="cancellationToken">The cancellation token passed to the retry executor for the retried operation.</param>
/// <returns>
/// The <typeparamref name="T"/> result produced by <paramref name="action"/> on the attempt that completes the operation.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* Runs <paramref name="action"/> through the configured retry executor | invoked with the cancellation token forwarded to the retry executor | The cancellation token passed to the retry executor for the retried operation.
- *BlackBox Diagnostic:* NullReferenceException: Object reference not set to an instance of an object.

**Pipeline B** (valid=True, docTokens=235, claims=2/4, err=1, leak=5, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Executes <paramref name="action"/> through the injected retry executor with a fixed limit of three total attempts, including the first, and returns the result of the successful attempt. Throws <see cref="ArgumentNullException"/> synchronously, before any task is returned, if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type produced by the action and returned by the resulting task.</typeparam>
/// <param name="action">
/// Asynchronous operation invoked by the retry executor, potentially more than once up to three attempts. Must not be <see langword="null"/>.
/// </param>
/// <param name="cancellationToken">
/// Forwarded to the retry executor; cancellation behavior beyond that is governed by the executor and <paramref name="action"/>.
/// </param>
/// <returns>
/// A task that completes with the <typeparamref name="T"/> result of the successful attempt, as produced by the retry executor.
/// </returns>
```
- *Oracle Incorrect/Invented:* "Throws ArgumentNullException synchronously, before any task is returned"
- *Oracle Impl/Filler Leaks:* "through the injected retry executor" | "invoked by the retry executor" | "Forwarded to the retry executor" | "as produced by the retry executor" | "A task that completes with the <typeparamref name="T"/> result"
- *Oracle Missed Claims:* Executes action with exponential-backoff retry policy up to 3 total attempts. | Propagates the final exception if all attempts fail and forwards cancellationToken.

**Pipeline C** (valid=True, docTokens=228, claims=4/4, err=0, leak=3, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Runs <paramref name="action"/> through the configured retry executor with a maximum of 3 total attempts, applying exponential backoff between attempts on transient failures. If all attempts fail, the final exception propagates to the caller. Throws <see cref="ArgumentNullException"/> if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The result type produced by the asynchronous operation in <paramref name="action"/>.</typeparam>
/// <param name="action">
/// The asynchronous operation to execute, invoked with the cancellation token forwarded to the retry executor. Must not be <see langword="null"/>.
/// </param>
/// <param name="cancellationToken">The cancellation token passed to the retry executor for the retried operation.</param>
/// <returns>
/// The <typeparamref name="T"/> result produced by <paramref name="action"/> on the attempt that completes the operation.
/// </returns>
```
- *Oracle Impl/Filler Leaks:* Runs <paramref name="action"/> through the configured retry executor | invoked with the cancellation token forwarded to the retry executor | The cancellation token passed to the retry executor for the retried operation.
- *BlackBox Diagnostic:* NullReferenceException: Object reference not set to an instance of an object.

**Pipeline D** (valid=True, docTokens=189, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Runs <paramref name="action"/> with retry and exponential backoff on transient failures, making at most three attempts, and returns the first successful result. Throws <see cref="System.ArgumentNullException"/> synchronously if <paramref name="action"/> is <see langword="null"/>.
/// </summary>
/// <typeparam name="T">The type of result produced by the operation.</typeparam>
/// <param name="action">The asynchronous operation to execute, receiving a cancellation token. Must not be <see langword="null"/>.</param>
/// <param name="cancellationToken">A token forwarded to the retry execution to request cancellation.</param>
/// <returns>
/// The result value of type <typeparamref name="T"/> from the first successful attempt of <paramref name="action"/>.
/// </returns>
```
- *Oracle Missed Claims:* Propagates the final exception if all attempts fail and forwards cancellationToken.

### M09_PropertyEffectiveTimeout (`Property`)
- **Planted defect (F):** Does not clamp values above MaxTimeout.

**Pipeline A** (valid=True, docTokens=62, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see cref="ConfiguredTimeout"/> clamped to the inclusive range from <see cref="MinTimeout"/> to <see cref="MaxTimeout"/>, or <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>.
/// </summary>
```

**Pipeline B** (valid=True, docTokens=107, claims=2/2, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns the connection timeout in effect: <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>, otherwise <see cref="ConfiguredTimeout"/> clamped to the inclusive range from <see cref="MinTimeout"/> to <see cref="MaxTimeout"/>. Out-of-range configured values are adjusted to the nearest bound rather than rejected, and the property is read-only with no side effects.
/// </summary>
```
- *Oracle Impl/Filler Leaks:* the property is read-only with no side effects

**Pipeline C** (valid=True, docTokens=62, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <see cref="ConfiguredTimeout"/> clamped to the inclusive range from <see cref="MinTimeout"/> to <see cref="MaxTimeout"/>, or <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>.
/// </summary>
```

**Pipeline D** (valid=True, docTokens=70, claims=2/2, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets the timeout value that applies to the connection: <see cref="DefaultTimeout"/> when <see cref="ConfiguredTimeout"/> is <see langword="null"/>, otherwise the configured value clamped between <see cref="MinTimeout"/> and <see cref="MaxTimeout"/> inclusive.
/// </summary>
```

### M10_IndexerSparseMatrix (`Indexer`)
- **Planted defect (F):** Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0.

**Pipeline A** (valid=True, docTokens=158, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified zero-based <paramref name="row"/> and <paramref name="col"/>. Cells that have never been assigned a nonzero value read as 0.0, and assigning 0.0 clears the cell so it no longer counts toward <see cref="NonZeroCount"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="row"/> or <paramref name="col"/> is outside the matrix bounds.
/// </summary>
/// <param name="row">Zero-based row index. Must be non-negative and less than <see cref="RowCount"/>.</param>
/// <param name="col">Zero-based column index. Must be non-negative and less than <see cref="ColumnCount"/>.</param>
```

**Pipeline B** (valid=True, docTokens=216, claims=3/4, err=2, leak=3, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at <paramref name="row"/> and <paramref name="col"/>. The getter returns 0.0 when no non-zero value is stored at that position. The setter stores a non-zero value, overwriting any existing entry, and removes the entry when the value is 0.0. Throws <see cref="System.ArgumentOutOfRangeException"/> if <paramref name="row"/> is less than 0 or not less than <see cref="RowCount"/>, or if <paramref name="col"/> is less than 0 or not less than <see cref="ColumnCount"/>; the row index is validated before the column index, and no mutation occurs when an exception is thrown.
/// </summary>
/// <param name="row">Zero-based row index; must be greater than or equal to 0 and less than <see cref="RowCount"/>.</param>
/// <param name="col">Zero-based column index; must be greater than or equal to 0 and less than <see cref="ColumnCount"/>.</param>
```
- *Oracle Incorrect/Invented:* The setter stores a non-zero value, overwriting any existing entry. | the row index is validated before the column index, and no mutation occurs when an exception is thrown.
- *Oracle Impl/Filler Leaks:* The setter stores a non-zero value, overwriting any existing entry | the row index is validated before the column index | and no mutation occurs when an exception is thrown
- *Oracle Missed Claims:* Setting a cell to 0.0 clears the stored non-zero entry (updating NonZeroCount accordingly).

**Pipeline C** (valid=True, docTokens=158, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified zero-based <paramref name="row"/> and <paramref name="col"/>. Cells that have never been assigned a nonzero value read as 0.0, and assigning 0.0 clears the cell so it no longer counts toward <see cref="NonZeroCount"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="row"/> or <paramref name="col"/> is outside the matrix bounds.
/// </summary>
/// <param name="row">Zero-based row index. Must be non-negative and less than <see cref="RowCount"/>.</param>
/// <param name="col">Zero-based column index. Must be non-negative and less than <see cref="ColumnCount"/>.</param>
```

**Pipeline D** (valid=True, docTokens=155, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Gets or sets the value at the specified zero-based <paramref name="row"/> and <paramref name="col"/>, where unset cells read as 0.0. Assigning 0.0 clears the cell and decreases <see cref="NonZeroCount"/> when it was stored. Throws <see cref="System.ArgumentOutOfRangeException"/> if <paramref name="row"/> or <paramref name="col"/> is outside the matrix bounds.
/// </summary>
/// <param name="row">The zero-based row index, which must be at least 0 and less than <see cref="RowCount"/>.</param>
/// <param name="col">The zero-based column index, which must be at least 0 and less than <see cref="ColumnCount"/>.</param>
```

### M11_ConstructorBudgetTracker (`Constructor`)
- **Planted defect (F):** Rejects limit == 0 (throws ArgumentOutOfRangeException for limit <= 0).

**Pipeline A** (valid=True, docTokens=180, claims=3/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with a non-negative <see cref="Limit"/> and zero <see cref="Spent"/>, storing <paramref name="currencyCode"/> in upper-case invariant form as <see cref="CurrencyCode"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="limit"/> is negative, or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is <see langword="null"/>, empty, not exactly three characters, or contains non-ASCII-letter characters.
/// </summary>
/// <param name="limit">The maximum budget amount; must be greater than or equal to zero.</param>
/// <param name="currencyCode">A three-letter ASCII currency code (letters A–Z or a–z, case-insensitive) that is normalized to upper case.</param>
```
- *Oracle Impl/Filler Leaks:* storing <paramref name="currencyCode"/> in upper-case invariant form as <see cref="CurrencyCode"/>
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline B** (valid=True, docTokens=192, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with a spending limit of <paramref name="limit"/> and a currency code normalized to uppercase invariant form, with <see cref="Spent"/> initialized to zero. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="limit"/> is negative, or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is <see langword="null"/>, empty, not exactly three characters, or contains a non-ASCII-letter character.
/// </summary>
/// <param name="limit">The spending limit; must be zero or greater. Exposed unchanged through <see cref="Limit"/>.</param>
/// <param name="currencyCode">
/// A three-letter ASCII alphabetic code in either case; lowercase input is accepted and exposed as uppercase through <see cref="CurrencyCode"/>.
/// </param>
```
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline C** (valid=True, docTokens=180, claims=3/4, err=0, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with a non-negative <see cref="Limit"/> and zero <see cref="Spent"/>, storing <paramref name="currencyCode"/> in upper-case invariant form as <see cref="CurrencyCode"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="limit"/> is negative, or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is <see langword="null"/>, empty, not exactly three characters, or contains non-ASCII-letter characters.
/// </summary>
/// <param name="limit">The maximum budget amount; must be greater than or equal to zero.</param>
/// <param name="currencyCode">A three-letter ASCII currency code (letters A–Z or a–z, case-insensitive) that is normalized to upper case.</param>
```
- *Oracle Impl/Filler Leaks:* storing <paramref name="currencyCode"/> in upper-case invariant form as <see cref="CurrencyCode"/>
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

**Pipeline D** (valid=True, docTokens=181, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Creates a budget tracker with a non-negative <paramref name="limit"/> and a three-letter ASCII <paramref name="currencyCode"/>, which is stored in upper case with <see cref="Spent"/> starting at zero. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="limit"/> is negative, or <see cref="ArgumentException"/> if <paramref name="currencyCode"/> is <see langword="null"/>, empty, not exactly three characters, or contains non-ASCII-letter characters.
/// </summary>
/// <param name="limit">The maximum budget amount; must be greater than or equal to zero.</param>
/// <param name="currencyCode">A three-letter ASCII currency code (case-insensitive); stored in upper case as <see cref="CurrencyCode"/>.</param>
```
- *Oracle Missed Claims:* Initializes Limit to limit, Spent to 0, and Remaining equal to limit.

### M12_AsyncPurgeExpired (`AsyncTaskMethod`)
- **Planted defect (F):** Deletes leases expiring at exact cutoff (<= instead of <).

**Pipeline A** (valid=True, docTokens=192, claims=3/3, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes every stored lease whose <c>ExpiresAt</c> is strictly earlier than <paramref name="cutoff"/>, as reported by the lease repository. Leases expiring exactly at <paramref name="cutoff"/> are retained. Throws <see cref="System.OperationCanceledException"/> if <paramref name="cancellationToken"/> is canceled.
/// </summary>
/// <param name="cutoff">
/// The instant against which each lease's expiration is compared. Leases with an expiration strictly earlier than this value are deleted.
/// </param>
/// <param name="cancellationToken">
/// A token that is passed to the repository calls and checked before each deletion. When canceled, the operation stops with <see cref="System.OperationCanceledException"/>, and leases deleted before cancellation remain deleted.
/// </param>
```
- *Oracle Incorrect/Invented:* When canceled, the operation stops with OperationCanceledException, and leases deleted before cancellation remain deleted.
- *Oracle Impl/Filler Leaks:* A token that is passed to the repository calls and checked before each deletion.

**Pipeline B** (valid=True, docTokens=201, claims=3/3, err=4, leak=4, blackBox=FailedOnReference):
```csharp
/// <summary>
/// Deletes each lease returned by the repository whose <c>ExpiresAt</c> is strictly earlier than <paramref name="cutoff"/>, in listing order. Leases expiring exactly at <paramref name="cutoff"/> are retained. Deletions already completed before a failure or cancellation are not rolled back. Throws <see cref="System.OperationCanceledException"/> if cancellation is requested during the operation, and propagates any exception raised by the repository.
/// </summary>
/// <param name="cutoff">
/// The instant against which each lease's expiry is compared. Leases with an expiry strictly before this value are deleted.
/// </param>
/// <param name="cancellationToken">
/// Token passed to the repository list and delete calls and checked before each listed lease is examined. Cancellation stops further deletions.
/// </param>
```
- *Oracle Incorrect/Invented:* "in listing order" | "Deletions already completed before a failure or cancellation are not rolled back." | "and propagates any exception raised by the repository." | "Cancellation stops further deletions."
- *Oracle Impl/Filler Leaks:* "in listing order" | "Deletions already completed before a failure or cancellation are not rolled back." | "and propagates any exception raised by the repository." | "Token passed to the repository list and delete calls and checked before each listed lease is examined."
- *BlackBox Diagnostic:* Exception: Only leases strictly earlier than cutoff should be deleted.

**Pipeline C** (valid=True, docTokens=192, claims=3/3, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes every stored lease whose <c>ExpiresAt</c> is strictly earlier than <paramref name="cutoff"/>, as reported by the lease repository. Leases expiring exactly at <paramref name="cutoff"/> are retained. Throws <see cref="System.OperationCanceledException"/> if <paramref name="cancellationToken"/> is canceled.
/// </summary>
/// <param name="cutoff">
/// The instant against which each lease's expiration is compared. Leases with an expiration strictly earlier than this value are deleted.
/// </param>
/// <param name="cancellationToken">
/// A token that is passed to the repository calls and checked before each deletion. When canceled, the operation stops with <see cref="System.OperationCanceledException"/>, and leases deleted before cancellation remain deleted.
/// </param>
```
- *Oracle Incorrect/Invented:* When canceled, the operation stops with OperationCanceledException, and leases deleted before cancellation remain deleted.
- *Oracle Impl/Filler Leaks:* A token that is passed to the repository calls and checked before each deletion.

**Pipeline D** (valid=True, docTokens=131, claims=3/3, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Deletes every lease whose <c>ExpiresAt</c> is strictly earlier than <paramref name="cutoff"/>, leaving leases that expire at or after the cutoff in place. Throws <see cref="System.OperationCanceledException"/> if <paramref name="cancellationToken"/> is canceled during the purge.
/// </summary>
/// <param name="cutoff">The exclusive expiration threshold; leases expiring strictly before this instant are deleted.</param>
/// <param name="cancellationToken">A token that cancels the listing and deletion operations.</param>
```

### M13_SliceInclusive (`GenericMethod`)
- **Planted defect (F):** Treats end as exclusive (omits items[end]).

**Pipeline A** (valid=True, docTokens=307, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a new read-only list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive, without modifying <paramref name="items"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not less than the item count.
/// </summary>
/// <typeparam name="T">The element type of the source list and of the returned list.</typeparam>
/// <param name="items">The source list to slice. Must not be <see langword="null"/>.</param>
/// <param name="start">
/// The zero-based index of the first element to include. Must be non-negative and not greater than <paramref name="end"/>.
/// </param>
/// <param name="end">
/// The zero-based index of the last element to include. Must be non-negative, not less than <paramref name="start"/>, and less than the count of <paramref name="items"/>.
/// </param>
/// <returns>
/// A new list containing <c>end - start + 1</c> elements of <paramref name="items"/> in their original order, from index <paramref name="start"/> through index <paramref name="end"/>.
/// </returns>
```

**Pipeline B** (valid=True, docTokens=358, claims=4/4, err=1, leak=1, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a new read-only list containing the elements of <paramref name="items"/> from index <paramref name="start"/> through index <paramref name="end"/>, both inclusive, in their original order, without modifying <paramref name="items"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not less than the count of <paramref name="items"/>.
/// </summary>
/// <typeparam name="T">The element type of the source list and the returned list.</typeparam>
/// <param name="items">
/// The source list to slice. Must not be <see langword="null"/>. Its elements are read but the list is not modified.
/// </param>
/// <param name="start">
/// Zero-based index of the first element included in the result. Must be non-negative and not greater than <paramref name="end"/>.
/// </param>
/// <param name="end">
/// Zero-based index of the last element included in the result. Must be greater than or equal to <paramref name="start"/> and less than the count of <paramref name="items"/>.
/// </param>
/// <returns>
/// A new list containing exactly <c>end - start + 1</c> elements copied from <paramref name="items"/>, independent of the source list. A single-element result is returned when <paramref name="start"/> equals <paramref name="end"/>.
/// </returns>
```
- *Oracle Incorrect/Invented:* "independent of the source list"
- *Oracle Impl/Filler Leaks:* "A new list containing exactly end - start + 1 elements copied from items"

**Pipeline C** (valid=True, docTokens=307, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a new read-only list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive, without modifying <paramref name="items"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not less than the item count.
/// </summary>
/// <typeparam name="T">The element type of the source list and of the returned list.</typeparam>
/// <param name="items">The source list to slice. Must not be <see langword="null"/>.</param>
/// <param name="start">
/// The zero-based index of the first element to include. Must be non-negative and not greater than <paramref name="end"/>.
/// </param>
/// <param name="end">
/// The zero-based index of the last element to include. Must be non-negative, not less than <paramref name="start"/>, and less than the count of <paramref name="items"/>.
/// </param>
/// <returns>
/// A new list containing <c>end - start + 1</c> elements of <paramref name="items"/> in their original order, from index <paramref name="start"/> through index <paramref name="end"/>.
/// </returns>
```

**Pipeline D** (valid=True, docTokens=265, claims=3/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns a new read-only list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive, without modifying <paramref name="items"/>. Throws <see cref="System.ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="System.ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not less than <c>items.Count</c>.
/// </summary>
/// <typeparam name="T">The type of elements in the source list and the returned list.</typeparam>
/// <param name="items">The source list to slice from. Must not be <see langword="null"/>.</param>
/// <param name="start">The zero-based index of the first element to include. Must be zero or greater.</param>
/// <param name="end">
/// The zero-based index of the last element to include. Must be greater than or equal to start and less than the item count.
/// </param>
/// <returns>A new read-only list containing the elements from start through end inclusive.</returns>
```
- *Oracle Missed Claims:* Returns a new list containing elements from index start through index end inclusive, preserving order.

### M14_NormalizePrice (`Method`)
- **Planted defect (F):** Uses MidpointRounding.ToEven (banker's rounding) instead of AwayFromZero.

**Pipeline A** (valid=True, docTokens=257, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <paramref name="rawAmount"/> rounded to two decimal places using midpoint-away-from-zero rounding, capped at <see cref="MaxAllowedPrice"/>. Returns <paramref name="fallback"/> rounded the same way when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is negative or greater than <see cref="MaxAllowedPrice"/>.
/// </summary>
/// <param name="rawAmount">
/// The candidate price, or <see langword="null"/> to use the fallback. Negative values are treated as absent; values above <see cref="MaxAllowedPrice"/> are capped to it after rounding.
/// </param>
/// <param name="fallback">
/// The price used when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Must be between 0 and <see cref="MaxAllowedPrice"/>, inclusive, and is validated even when <paramref name="rawAmount"/> is valid.
/// </param>
/// <returns>The normalized price rounded to two decimal places, never greater than <see cref="MaxAllowedPrice"/>.</returns>
```

**Pipeline B** (valid=True, docTokens=254, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <paramref name="rawAmount"/> rounded to two decimal places (midpoint away from zero), substituting the rounded <paramref name="fallback"/> when <paramref name="rawAmount"/> is <see langword="null"/> or negative, and capping the result at <see cref="MaxAllowedPrice"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is less than 0 or greater than <see cref="MaxAllowedPrice"/>, a check applied even when <paramref name="rawAmount"/> is valid.
/// </summary>
/// <param name="rawAmount">
/// Optional candidate price. Null or negative values select the fallback; a value of exactly 0 yields 0.00, and values above 999999.99 after rounding are capped to 999999.99.
/// </param>
/// <param name="fallback">
/// Price used when rawAmount is null or negative. Must be between 0 and 999999.99 inclusive; it is validated before rawAmount is considered.
/// </param>
/// <returns>
/// The normalized price, rounded to two decimal places, within the range 0 to 999999.99 inclusive for valid inputs.
/// </returns>
```

**Pipeline C** (valid=True, docTokens=257, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <paramref name="rawAmount"/> rounded to two decimal places using midpoint-away-from-zero rounding, capped at <see cref="MaxAllowedPrice"/>. Returns <paramref name="fallback"/> rounded the same way when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is negative or greater than <see cref="MaxAllowedPrice"/>.
/// </summary>
/// <param name="rawAmount">
/// The candidate price, or <see langword="null"/> to use the fallback. Negative values are treated as absent; values above <see cref="MaxAllowedPrice"/> are capped to it after rounding.
/// </param>
/// <param name="fallback">
/// The price used when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Must be between 0 and <see cref="MaxAllowedPrice"/>, inclusive, and is validated even when <paramref name="rawAmount"/> is valid.
/// </param>
/// <returns>The normalized price rounded to two decimal places, never greater than <see cref="MaxAllowedPrice"/>.</returns>
```

**Pipeline D** (valid=True, docTokens=206, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Returns <paramref name="rawAmount"/> rounded to two decimal places (midpoints away from zero) and capped at <see cref="MaxAllowedPrice"/>, or the rounded <paramref name="fallback"/> when <paramref name="rawAmount"/> is <see langword="null"/> or negative. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="fallback"/> is less than 0 or greater than <see cref="MaxAllowedPrice"/>.
/// </summary>
/// <param name="rawAmount">
/// The candidate price, or <see langword="null"/>. Negative values are treated as absent and replaced by the fallback.
/// </param>
/// <param name="fallback">The price used when rawAmount is absent or negative. Must be between 0 and MaxAllowedPrice inclusive.</param>
/// <returns>The normalized price, rounded to two decimal places and within the range 0 to MaxAllowedPrice inclusive.</returns>
```

### M15_ParseHeaderPair (`Method`)
- **Planted defect (F):** Trims whitespace from value instead of preserving it verbatim.

**Pipeline A** (valid=True, docTokens=321, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Parses <paramref name="raw"/> as a header pair split at its first <c>=</c> character, returning <see langword="true"/> on success. The trimmed text before that character becomes <paramref name="key"/> and the untrimmed text after it becomes <paramref name="value"/>. Returns <see langword="false"/> without throwing when <paramref name="raw"/> is <see langword="null"/> or empty, has no <c>=</c>, has <c>=</c> as its first character, or has a key that is empty or whitespace-only. In every <see langword="false"/> case, both out parameters are set to <see cref="string.Empty"/>.
/// </summary>
/// <param name="raw">The header text to parse, in the form <c>key=value</c>. May be <see langword="null"/>.</param>
/// <param name="key">
/// When this method returns, contains the whitespace-trimmed text before the first <c>=</c> in <paramref name="raw"/>, or <see cref="string.Empty"/> if parsing failed.
/// </param>
/// <param name="value">
/// When this method returns, contains all text after the first <c>=</c> in <paramref name="raw"/> with no trimming applied, which may be empty, or <see cref="string.Empty"/> if parsing failed.
/// </param>
/// <returns>
/// Returns <see langword="true"/> if <paramref name="raw"/> was parsed into a non-empty key and a value; otherwise <see langword="false"/>.
/// </returns>
```

**Pipeline B** (valid=True, docTokens=286, claims=4/4, err=0, leak=0, blackBox=CompileError):
```csharp
/// <summary>
/// Splits <paramref name="raw"/> at its first <c>=</c> character into a trimmed key and an untrimmed value, returning <see langword="true"/> on success. Returns <see langword="false"/> when <paramref name="raw"/> is <see langword="null"/> or empty, when no <c>=</c> occurs at a position after the first character, or when the text before it is empty or whitespace-only. <paramref name="key"/> and <paramref name="value"/> are always assigned, becoming <see cref="string.Empty"/> on failure.
/// </summary>
/// <param name="raw">The input in the form <c>key=value</c>. Null or empty input is accepted and yields <see langword="false"/>.</param>
/// <param name="key">
/// Receives the whitespace-trimmed text preceding the first <c>=</c> on success; otherwise <see cref="string.Empty"/>.
/// </param>
/// <param name="value">
/// Receives the untrimmed text following the first <c>=</c> on success, which may be empty and may contain further <c>=</c> characters; otherwise <see cref="string.Empty"/>.
/// </param>
/// <returns>
/// <see langword="true"/> if a non-blank key precedes the first <c>=</c> at an index greater than zero; otherwise <see langword="false"/>.
/// </returns>
```
- *BlackBox Diagnostic:* (44,19): error CS7036: There is no argument given that corresponds to the required parameter 'key' of 'HeaderParser.ParseHeaderPair(string?, out string, out string)'

**Pipeline C** (valid=True, docTokens=321, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Parses <paramref name="raw"/> as a header pair split at its first <c>=</c> character, returning <see langword="true"/> on success. The trimmed text before that character becomes <paramref name="key"/> and the untrimmed text after it becomes <paramref name="value"/>. Returns <see langword="false"/> without throwing when <paramref name="raw"/> is <see langword="null"/> or empty, has no <c>=</c>, has <c>=</c> as its first character, or has a key that is empty or whitespace-only. In every <see langword="false"/> case, both out parameters are set to <see cref="string.Empty"/>.
/// </summary>
/// <param name="raw">The header text to parse, in the form <c>key=value</c>. May be <see langword="null"/>.</param>
/// <param name="key">
/// When this method returns, contains the whitespace-trimmed text before the first <c>=</c> in <paramref name="raw"/>, or <see cref="string.Empty"/> if parsing failed.
/// </param>
/// <param name="value">
/// When this method returns, contains all text after the first <c>=</c> in <paramref name="raw"/> with no trimming applied, which may be empty, or <see cref="string.Empty"/> if parsing failed.
/// </param>
/// <returns>
/// Returns <see langword="true"/> if <paramref name="raw"/> was parsed into a non-empty key and a value; otherwise <see langword="false"/>.
/// </returns>
```

**Pipeline D** (valid=True, docTokens=249, claims=4/4, err=0, leak=0, blackBox=CaughtDefect):
```csharp
/// <summary>
/// Splits <paramref name="raw"/> at its first '=' into a trimmed key and an untrimmed value, returning <see langword="true"/> on success. Returns <see langword="false"/> without throwing when <paramref name="raw"/> is <see langword="null"/>, empty, lacks a separator, begins with the separator, or has a whitespace-only key; <paramref name="key"/> and <paramref name="value"/> are then set to <see cref="string.Empty"/>.
/// </summary>
/// <param name="raw">The input string in key=value form; may be <see langword="null"/>.</param>
/// <param name="key">
/// When this method returns, contains the trimmed text before the first '=' on success, or an empty string on failure.
/// </param>
/// <param name="value">
/// When this method returns, contains the text after the first '=' unmodified on success, or an empty string on failure. May be empty when the separator is the last character.
/// </param>
/// <returns><see langword="true"/> if a non-empty key was parsed from raw; otherwise, <see langword="false"/>.</returns>
```

