# ReScribe V1 Documentation Quality Rubric (Spike 14 — Part 1)

**Grounded in:** [rescribe-product-brief.md](../rescribe-product-brief.md) (§5 Documentation quality principles, §10 Success criteria), [hard_problems.md](hard_problems.md) (Problems 1, 2, 5, 8, 14)  
**Status:** Agreed (V1) — 2026-12-05 (recorded under Problem 14 in [hard_problems.md](hard_problems.md) and backed by [spike-14-decision-memo.md](spike-14-decision-memo.md))

## Design Principles

1. **Five orthogonal, binary (`PASS` / `FAIL`) dimensions.** Draft dimensions from [spike-14-comment-quality-and-judge.md](spike-14-comment-quality-and-judge.md) were consolidated from 7 to 5 to eliminate overlap and judge double-counting:
   - Draft #1 (*Observable effects over implementation details*) + Draft #6 (*Refactor stability*) → **D1: Observable Behavior Only** (implementation leakage is the primary cause of refactor churn).
   - Draft #2 (*Highest useful level of abstraction*) + Draft #5 (*Black-box testability*) → **D4: Black-Box Contract & Testability** (requires concrete, right-level contract statements rather than vague hand-waving or missing edge cases).
   - Draft #3 (*Minimum sufficient detail*), Draft #4 (*Evidence-grounded accuracy*), and Draft #7 (*Member-kind & XML conventions*) remain standalone dimensions **D2**, **D3**, and **D5**.
2. **Binary over Likert.** Empirical LLM-as-a-judge research shows binary pass/fail rubrics with explicit fail triggers outperform 1–5 scales on inter-rater stability and give actionable, targeted regeneration critiques.
3. **Dual-audience target.** Every dimension serves both human developers scanning IntelliSense and coding agents writing callers or black-box unit tests without reading method bodies.

---

## Rubric Dimensions

### D1: Observable Behavior Only (`no_impl_leakage`)
- **What it checks:** Describes *what* the member accomplishes, returns, mutates, throws, or triggers externally — never *how* it is implemented — so a clean behavior-preserving refactor leaves the comment completely accurate.
- **PASS:** Every statement refers to externally observable behavior, inputs, outputs, domain rules, or documented side effects. Swapping a `Dictionary` for a `HashSet`, a `foreach` loop for LINQ, or inlining/extracting a private helper would not falsify any sentence.
- **FAIL triggers:** Mentions internal data structures (`List`, `Dictionary`, `StringBuilder`), control-flow mechanics ("iterates over", "loops through", "uses LINQ", "checks a dictionary"), private helper method names, internal caching/memoization/locking mechanics that have no external contract effect, or step-by-step line narration.

**Concrete C# Example**
```csharp
public IReadOnlyList<string> NormalizeTags(IEnumerable<string> rawTags)
{
    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var result = new List<string>();
    foreach (var tag in rawTags)
    {
        var trimmed = tag?.Trim();
        if (!string.IsNullOrEmpty(trimmed) && seen.Add(trimmed))
            result.Add(trimmed.ToLowerInvariant());
    }
    return result;
}
```
- **FAIL:**
  ```csharp
  /// <summary>
  /// Iterates over <paramref name="rawTags"/>, uses a case-insensitive <see cref="HashSet{T}"/>
  /// to deduplicate trimmed non-empty strings, and adds lowercased values to a list.
  /// </summary>
  ```
  *(Leaks `HashSet`, iteration mechanics, and internal `List`; fails refactor stability.)*
- **PASS:**
  ```csharp
  /// <summary>
  /// Returns trimmed, lowercase, case-insensitively deduplicated tags in first-seen order,
  /// ignoring null or whitespace-only entries.
  /// </summary>
  ```

---

### D2: Non-Redundant Concision (`no_filler`)
- **What it checks:** High information density with zero signature restatements or boilerplate filler. Every tag and clause adds contract information not already obvious from the member name, parameter names, and types.
- **PASS:** Direct, economical phrasing. Brief `<summary>` (typically 1–2 crisp sentences for most members). `<param>` and `<returns>` add constraints, semantics, or edge-case meaning rather than mechanically paraphrasing identifiers.
- **FAIL triggers:** Hollow signature restatements (`"Gets the user."`, `"The id."`, `"The items to process."`), boilerplate padding (`"Initializes a new instance of the Foo class."` with no contract info, `"A task representing the asynchronous operation."`), verbose restatement of the same fact in both `<summary>` and `<returns>`/`<param>`, or conversational/meta filler (`"This method is responsible for..."`).

**Concrete C# Example**
```csharp
public bool TryReserve(string sku, int quantity)
```
- **FAIL:**
  ```csharp
  /// <summary>
  /// This method is responsible for trying to reserve a SKU with a given quantity.
  /// </summary>
  /// <param name="sku">The sku.</param>
  /// <param name="quantity">The quantity.</param>
  /// <returns>A boolean value indicating whether it succeeded.</returns>
  ```
- **PASS:**
  ```csharp
  /// <summary>
  /// Atomically decrements available stock for <paramref name="sku"/> if sufficient inventory exists;
  /// leaves stock unchanged otherwise.
  /// </summary>
  /// <param name="sku">Case-sensitive product identifier.</param>
  /// <param name="quantity">Positive unit count to reserve; values less than or equal to zero return <see langword="false"/>.</param>
  /// <returns><see langword="true"/> if stock was reserved; otherwise, <see langword="false"/>.</returns>
  ```

---

### D3: Evidence-Grounded Accuracy (`evidence_grounded`)
- **What it checks:** Strict factual fidelity to visible code and callee documentation. Zero false claims and zero invented/speculative guarantees.
- **PASS:** Every assertion (bounds, null behavior, exceptions, mutability, ordering, side effects, thread safety) is directly supported by visible code or visible callee docs. When behavior depends on an injected interface or opaque callee, the comment stays at a high level supported by what is visible and does not guess what the dependency does internally.
- **FAIL triggers:** Any factual error (e.g., claiming exclusive bound when code uses `<=`, claiming `ArgumentNullException` when no null check exists), or any invented guarantee not evidenced in visible code (claiming "thread-safe", "idempotent", "persisted to database", "sorted alphabetically", or "never returns null" when not proven by visible code).

**Concrete C# Example**
```csharp
public Task DispatchAsync(Order order, CancellationToken ct)
    => _sender.SendAsync(order.Id, order.Total, ct);
```
- **FAIL:**
  ```csharp
  /// <summary>
  /// Validates the order and reliably dispatches a confirmation email with automatic retries.
  /// </summary>
  ```
  *(Invents validation, email transport, and retries not present in visible code.)*
- **PASS:**
  ```csharp
  /// <summary>
  /// Forwards <paramref name="order"/>'s identifier and total to the configured sender asynchronously.
  /// </summary>
  ```

---

### D4: Black-Box Contract & Testability (`testable_contract`)
- **What it checks:** Captures the material externally observable behavioral contract at the right abstraction level (neither vague hand-waving nor implementation narration) so a coding agent can call and write meaningful black-box unit tests without reading the method body.
- **PASS:** States the member's concrete domain effect plus all material contract boundaries visible in the code:
  - Preconditions, input normalization, and inclusive vs. exclusive bounds
  - Empty, zero, null, not-found, or fallback return semantics
  - Observable state mutations, return-value invariants (e.g., ordering, deduplication, immutability), and external calls
  - Directly thrown or explicitly triggered failure modes (e.g., `ArgumentOutOfRangeException` on negative count, `InvalidOperationException` after disposal)
- **FAIL triggers:** Vague hand-waving (`"Processes the request."`, `"Handles pagination."`, `"Computes the score."`), omitting a material visible boundary/edge case (e.g., inclusive vs. exclusive range, silent clamping vs. throwing, returning `null` vs. empty collection on miss), or omitting an explicit visible guard exception or state transition that a black-box test would immediately hit.

**Concrete C# Example**
```csharp
public IReadOnlyList<T> SliceInclusive<T>(IReadOnlyList<T> items, int start, int end)
{
    ArgumentNullException.ThrowIfNull(items);
    if (start < 0 || end < start || end >= items.Count)
        throw new ArgumentOutOfRangeException();
    var count = end - start + 1;
    var slice = new T[count];
    for (int i = 0; i < count; i++) slice[i] = items[start + i];
    return slice;
}
```
- **FAIL:**
  ```csharp
  /// <summary>
  /// Extracts a slice of elements from <paramref name="items"/>.
  /// </summary>
  ```
  *(Vague; hides whether `end` is inclusive or exclusive, hides null behavior, and hides out-of-range throwing vs. clamping.)*
- **PASS:**
  ```csharp
  /// <summary>
  /// Returns a new list containing elements from <paramref name="start"/> through <paramref name="end"/>, inclusive.
  /// Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, and
  /// <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is
  /// less than <paramref name="start"/>, or <paramref name="end"/> is not less than <paramref name="items"/> count.
  /// </summary>
  ```

---

### D5: C# Member-Kind & XML Conventions (`csharp_xml_conventions`)
- **What it checks:** Valid C# XML documentation structure and member-kind conventions aligned with ReScribe Problem 8 ([hard_problems.md](hard_problems.md#L408-L445)).
- **PASS:**
  - Well-formed XML with valid `<param name="..."/>` / `<typeparam name="..."/>` names matching the exact signature.
  - Applicable required sections present (`<summary>`, `<param>`, `<typeparam>`, `<returns>` for non-`void` non-bare-`Task`/`ValueTask` methods).
  - Bare `Task` / `ValueTask` methods omit boilerplate `<returns>` tags; `Task<T>` / `ValueTask<T>` `<returns>` describes the resulting `T` (not "a task containing...").
  - Properties and indexers do **not** use `<returns>` (use `<summary>`, plus `<param>` on indexers; `<value>` only if configured).
  - Clean inline XML references (`<paramref name="..."/>`, `<typeparamref name="..."/>`, `<see cref="..."/>`, `<see langword="null"/>` / `true` / `false`, `<c>...</c>`).
  - Natural C# doc voice: third-person singular indicative for methods ("Returns...", "Removes..."), noun phrase or "Gets [or sets]..." with actual semantics for properties, clear construction contract for constructors/records.
- **FAIL triggers:** Malformed XML, wrong/missing/extra `<param>` or `<typeparam>` names, `<returns>` on `void`/property/indexer/constructor/bare `Task`/`ValueTask`, `<value>` on a method, broken `<paramref>`/`<see>` tags, or markdown backticks instead of `<c>`/`<paramref>`/`<see>`.

**Concrete C# Example**
```csharp
public async Task PurgeExpiredAsync(DateTimeOffset cutoff, CancellationToken cancellationToken)
```
- **FAIL:**
  ```csharp
  /// <summary>
  /// Purge expired entries before `cutoff`.
  /// </summary>
  /// <param name="cutoff">The cutoff timestamp.</param>
  /// <returns>A <see cref="Task"/> representing the asynchronous purge operation.</returns>
  ```
  *(Uses markdown backticks, drops `<param name="cancellationToken">`, and emits boilerplate `<returns>` on bare `Task`.)*
- **PASS:**
  ```csharp
  /// <summary>
  /// Deletes all entries whose expiration timestamp is strictly earlier than <paramref name="cutoff"/>.
  /// </summary>
  /// <param name="cutoff">Exclusive UTC threshold; entries expiring at or after this instant are retained.</param>
  /// <param name="cancellationToken">Token used to cancel the deletion operation.</param>
  ```

---

## Summary Table (Quick Reference for Prompts & Judges)

| ID | Dimension | Core Pass Question | Primary Failure Mode |
|---|---|---|---|
| **D1** | `no_impl_leakage` | Describes observable effects only, surviving refactors? | Narrates loops, LINQ, collections, private helpers, internal caching |
| **D2** | `no_filler` | Every sentence/tag adds non-obvious contract value? | Signature restatements, boilerplate, repetitive padding |
| **D3** | `evidence_grounded` | Every claim strictly supported by visible code/context? | Factual errors or invented guarantees (thread-safety, retries, etc.) |
| **D4** | `testable_contract` | Concrete enough for a caller/agent to use & unit-test black-box? | Vague hand-waving or missing material bounds/null/exception/state rules |
| **D5** | `csharp_xml_conventions` | Valid XML & proper C# member-kind tags/phrasing? | Wrong tags (`<returns>` on bare `Task`/property), markdown backticks, missing params |

---

## Validation Strategy (Runtime vs. Offline Evaluation Suite)

Per Spike 14 ([spike-14-decision-memo.md](spike-14-decision-memo.md)), ReScribe does **not** run a runtime LLM critic/regen loop to police subjective prose quality. Instead, each dimension is validated where it is reliable and economical:

| ID | Dimension | At Runtime (`check` / `update`) | Offline (Problem 2 Evaluation Suite) |
|---|---|---|---|
| **D1** | `no_impl_leakage` | Steered by generation prompt + contrasting examples *(optional `<1ms` Roslyn hygiene check flagging literal `private` field/helper names in generated docs)* | **Automatic:** refactor silence on `P` (target ≥95%) + frontier oracle leak count |
| **D2** | `no_filler` | Steered by generation prompt; structural filler blocked deterministically (empty tags, bare `Task`/`ValueTask` `<returns>`) | **Automatic:** claims covered per 100 doc tokens + frontier oracle filler count |
| **D3** | `evidence_grounded` | **Existing docs:** Problem 1 claim check (`Supported` / `Unverifiable` / `Contradicted`, with Problem 5 optional contradiction verifier). **New docs:** prompt-enforced grounding on visible context. | **Automatic:** bug-copy rate on `F` (≤5%), finding precision (≥90%), black-box tests passing `R`, + oracle error/invention count |
| **D4** | `testable_contract` | Steered by generation prompt *(omissions are not `check` failures per Problem 4)* | **Automatic:** Roslyn-compiled downstream black-box tests catching `F` + oracle atomic claim coverage |
| **D5** | `csharp_xml_conventions` | **100% deterministic (`<1ms`)**: `XDocument` parse + Roslyn `DocumentationMode.Diagnose`, exact `<param>`/`<typeparam>` names, Problem 8 `<returns>` rules, C# `<see langword="..."/>` allowlist, no markdown backticks, Problem 7/15 post-edit invariants. **Max 1 targeted retry** on failure. | **100% deterministic:** target 0 structurally invalid XML comments emitted |
