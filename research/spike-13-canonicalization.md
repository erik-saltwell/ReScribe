# Spike 13: Canonicalizing C# Member Code and XML Documentation for Stable Hashing

**Related hard problem:** Problem 13 in [hard_problems.md](hard_problems.md)  
**Prior survey:** [13 Canonicalizing member code and XML documentation comments for stable hashing.md](13%20Canonicalizing%20member%20code%20and%20XML%20documentation%20comments%20for%20stable%20hashing.md)  
**Status:** Completed — Agreed (V1) (see [spike-13-decision-memo.md](spike-13-decision-memo.md))

## Goal

Determine the simplest, fastest, zero-false-hit canonicalization pipeline for hashing:
1. a C# member's code (for Problem 6's LLM cache key and Problem 1's committed affirmation code hash), and
2. a C# member's XML documentation comment (for Problem 6's LLM cache key),

so that formatting noise never causes unnecessary cache misses or affirmation expiry, while every semantically meaningful edit always changes the hash.

## Part 1: Targeted Research (Known Solutions & Competitive Tools)

Investigate and document concrete findings on:

1. **Roslyn token-stream hashing vs. `SyntaxNode.NormalizeWhitespace()`**
   - How Roslyn incremental generators, Roslyn's own internal checksums, and static analyzers (e.g., SonarSource, StyleCop) fingerprint syntax nodes without invoking a Workspace `Formatter`.
   - Exact behavior of `SyntaxNode.NormalizeWhitespace()` on:
     - C# verbatim strings (`@"..."`) and raw string literals (`"""..."""`)
     - interpolated strings (`$"..."`, `$$"""..."""`)
     - `#if` / `#pragma` / `#nullable` preprocessor directives
     - ordinary `//` and `/* */` comments (and whether they should be excluded if the LLM doesn't see them)
2. **Standard XML Canonicalization (W3C C14N) vs. custom `XDocument`/`XmlWriter`**
   - Evaluate .NET's `System.Security.Cryptography.Xml.XmlDsigC14NTransform` (or `XDocument` canonical serialization) on XML doc comment fragments.
   - Verify handling of self-closing tags (`<see cref="T"/>` vs. `<see cref="T"></see>`), attribute ordering, whitespace-collapsed prose, whitespace-preserving `<code>` blocks, entities (`&lt;`, `&amp;`), and malformed XML fallback.
3. **CSharpier in-process library API (`CSharpier.Core`)**
   - Confirm whether `CSharpFormatter.Format` can run cleanly in-process on a single member snippet (or requires a dummy class wrapper), measure dependency weight/latency, and check how `XmlFormatter` behaves on XML doc fragments.

## Part 2: Hands-On Torture-Test Benchmark

Build a small, self-contained .NET test/benchmark harness (can live under `tests/` or a temporary spike project) comparing three candidates head-to-head:

| Candidate | Code Canonicalizer | XML Doc Canonicalizer |
|---|---|---|
| **A** | Roslyn `SyntaxNode.NormalizeWhitespace()` | Custom `XDocument` / `XmlWriter` normalizer |
| **B** | Roslyn token-stream canonicalizer (emit `(SyntaxKind, Text)` + active preprocessor directives; zero pretty-printing) | `XDocument` or W3C C14N normalizer |
| **C** | `CSharpier.Core` (`CSharpFormatter.Format`) | `CSharpier.Core` `XmlFormatter` (or custom XML normalizer) |

### Adversarial Test Matrix

Every candidate is tested against two required suites:

#### 1. Must produce the **SAME** hash (target: 0 false cache misses)
- Indentation shift (4 spaces → 8 spaces; spaces → tabs)
- Line endings (`CRLF` ↔ `LF`)
- Added/removed blank lines and trailing spaces
- Rewrapped method signature, parameter list, or multi-line LINQ chain
- Brace style change (Allman ↔ K&R)
- `///<summary>` vs. `///   <summary>` vs. `/** <summary> */` (or confirm `/**` handling)
- Single-line `<summary>Does X.</summary>` vs. multi-line `<summary>\n/// Does X.\n/// </summary>`
- Rewrapped prose lines inside `<summary>` / `<param>` / `<returns>`
- Extra blank `///` lines and trailing spaces in doc comments
- Self-closing `<see cref="Foo"/>` vs. `<see cref="Foo"></see>` (verify expected behavior)

#### 2. Must produce a **DIFFERENT** hash (target: 0 false cache hits)
- Whitespace change *inside* a verbatim string (`@"a  b"` vs. `@"a b"`)
- Whitespace/indentation change *inside* a raw string literal (`"""..."""`)
- Whitespace/indentation change *inside* an XML `<code>` block
- Single-character semantic edits (`T` → `T?`, `<` → `<=`, `true` → `false`, `&&` → `||`)
- Renamed parameter or local variable
- Added/changed `#if DEBUG` or `#nullable enable` directive inside or around the member
- Changed word or `cref` target inside `<summary>`, `<param>`, `<returns>`, or `<exception>`
- Malformed XML doc comment (e.g., unclosed `<summary>`) — must not crash and must change hash if text changes

## Measurements & Decision Criteria

Record for each candidate:
1. **False cache misses** (count out of suite 1 — must be `0`)
2. **False cache hits** (count out of suite 2 — must be `0`)
3. **Median and p95 latency per member** (μs/ms across ~100 realistic C# members)
4. **Dependency footprint & implementation complexity**

### Exit Outcome

Produce a short decision memo recommending the V1 canonicalization pipeline for both **code** and **XML doc comments**, ready to record as **Agreed (V1)** under Problem 13 in [hard_problems.md](hard_problems.md).
