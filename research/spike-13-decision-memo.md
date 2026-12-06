# Spike 13 Decision Memo: V1 Canonicalization Pipeline for Member Code and XML Documentation

**Date:** 2026-12-05  
**Related hard problem:** Problem 13 in [hard_problems.md](hard_problems.md)  
**Spike definition:** [spike-13-canonicalization.md](spike-13-canonicalization.md)  
**Runnable harness:** [ReScribe.Spike13.Canonicalization](../tests/ReScribe.Spike13.Canonicalization/ReScribe.Spike13.Canonicalization.csproj) (`dotnet run -c Release --project tests/ReScribe.Spike13.Canonicalization` and `dotnet test -c Release tests/ReScribe.Spike13.Canonicalization`)

---

## Executive Recommendation (V1)

Choose **Candidate B** for both code and XML documentation:

- **Member code canonicalizer:** **Roslyn Token-Stream Canonicalizer** — stream length-prefixed `(SyntaxKind, payload)` tokens directly from Roslyn's `MemberDeclarationSyntax.DescendantTokens(descendIntoTrivia: false)` into `SHA256` (`IncrementalHash`), preceded by compilation/enclosing directive context (`LanguageVersion`, sorted preprocessor symbols, active enclosing `#nullable`/`#if`/`#pragma` directives) and inline directives inside the member (excluding `#region`/`#endregion` and leading XML doc trivia).
- **XML documentation canonicalizer:** **Custom `XDocument` / `XmlWriter` Canonicalizer** — extract raw XML from Roslyn's leading `///` or `/** ... */` doc trivia (stripping exterior indentation + prefix + at most one leading space), parse into `XDocument` (`LoadOptions.PreserveWhitespace`, `DtdProcessing.Prohibit`), sort attributes lexicographically, unify empty elements (`<see cref="T"/>` == `<see cref="T"></see>`), collapse prose whitespace outside `<code>`/`<c>`/`xml:space="preserve"` while preserving inline spacing and verbatim `<code>` indentation, and fall back gracefully on malformed XML.

**Why this wins decisively:** Candidate B is the **only** candidate with **0/15 false cache misses and 0/15 false cache hits** out of the box, **zero external NuGet dependencies** beyond Roslyn and the .NET BCL, **3.6×–5.5× faster code hashing** than `NormalizeWhitespace` and `CSharpier.Core` (`37.9 µs` median, `55.2 µs` p95), and **8×–10× lower memory allocation** (`3.57 KB/member` for code; `36.85 KB/member` combined).

---

## Part 1 Findings: Targeted Research & Empirical Verification

### 1. Roslyn Token-Stream Hashing vs. `SyntaxNode.NormalizeWhitespace()`
- **How Roslyn and analyzers fingerprint syntax:** Roslyn's incremental infrastructure uses `SourceText.GetContentHash()` (`XxHash128`) for raw text, `SyntaxEquivalence` (`SyntaxNode.IsEquivalentTo`, ignoring trivia) for structural comparisons, and value-equatable models (`IEquatable<T>`) in `IIncrementalGenerator` pipelines—never calling a Workspace `Formatter` to compute fingerprints. Similarly, clone/duplication analyzers (e.g., SonarSource CPD) hash normalized lexical token streams rather than pretty-printed source.
- **Empirical quirks of `SyntaxNode.NormalizeWhitespace()` (Roslyn `Microsoft.CodeAnalysis.CSharp` 5.12.0):**
  - **Multi-line raw string literals (`"""..."""`) and interpolated raw strings (`$$"""..."""`):** `NormalizeWhitespace()` does **not** re-indent raw string tokens when re-indenting a member. Shifting a method from 4 spaces to 8 spaces leaves the raw string token's original leading spaces intact, causing a **false cache miss** (confirmed in Probes 2 & 3 and Suite 1 cases `S1-01c`, `S1-01d`).
  - **How Token-Stream solves raw strings cleanly:** Roslyn's `SyntaxToken.ValueText` already strips the closing delimiter's common indentation for `MultiLineRawStringLiteralToken`, `Utf8MultiLineRawStringLiteralToken`, and `InterpolatedStringTextToken` (verified empirically in Probe 3). Using `token.ValueText` (with `\r\n` → `\n`) for those tokens and `token.Text.Trim()` for `InterpolatedMultiLineRawStringStartToken`/`InterpolatedRawStringEndToken` yields 0 false misses on indentation shifts while still detecting every internal whitespace or indentation edit (`S2-02a`, `S2-02b`).
  - **Verbatim strings (`@"..."`):** Both `NormalizeWhitespace()` and Token-Stream preserve internal spaces/tabs (`S2-01`). Token-Stream normalizes only `\r\n` → `\n` so cross-OS line-ending conversions (`CRLF` ↔ `LF`) remain stable.
  - **Preprocessor directives (`#if`, `#nullable`, `#pragma`):** `NormalizeWhitespace()` only operates on the member `SyntaxNode` and misses file-level `#nullable enable`, enclosing `#if DEBUG`, and `ParseOptions.PreprocessorSymbolNames` unless enclosing context is explicitly hashed alongside it (`S2-06b`, `S2-06c`). Token-Stream hashes enclosing directives, parse options, and inline non-`#region` directives directly.
  - **Ordinary `//` and `/* */` comments:** Both `NormalizeWhitespace()` and `CSharpier` preserve ordinary comments by default, meaning any typo fix in an internal `// TODO` invalidates the hash (Probe 4). Token-Stream makes comment inclusion an explicit boolean toggle:
    - **Affirmation code hash (Problem 1/6):** exclude ordinary comments (`includeOrdinaryComments: false`), so editing an internal `//` comment never expires a human affirmation.
    - **LLM cache key (Problem 6):** match whatever the Problem 3 packet builder sends to the LLM—if ordinary comments are stripped from the LLM prompt, keep `includeOrdinaryComments: false`; if ordinary comments are sent to the LLM as evidence, set `includeOrdinaryComments: true` for the LLM cache key only.

### 2. W3C C14N (`XmlDsigC14NTransform`) vs. Custom `XDocument` / `XmlWriter`
- **Raw `XmlDsigC14NTransform` (`System.Security.Cryptography.Xml` 11.0.0) is insufficient on its own:** Per W3C C14N, it unifies `<see cref="Foo"/>` with `<see cref="Foo"></see>`, sorts attributes lexicographically, and normalizes line endings and entities—but **preserves all text whitespace verbatim**. Consequently, raw C14N produced **5/15 false cache misses** on XML doc comments (`///<summary>` vs `///   <summary>`, `/** */`, single-line vs multi-line `<summary>`, rewrapped prose, and extra blank `///` lines).
- **Pre-normalized C14N (`B2`) is redundant:** Adding prose whitespace normalization before `XmlDsigC14NTransform` reaches 0/15 misses and 0/15 hits, but duplicates work that `XDocument` + `XmlWriter` already does directly—nearly **doubling XML latency** (`31.59 µs` vs `17.75 µs`) and **doubling allocations** (`65.72 KB` vs `32.99 KB`), while pulling in external packages (`System.Security.Cryptography.Xml` + `System.Security.Cryptography.Pkcs`, which also carry a historically high XML-DSig CVE surface).
- **Custom `XDocument`/`XmlWriter` handles every edge case:**
  - Unifies `<see cref="Foo"/>` and `<see cref="Foo"></see>`, sorts attributes, normalizes quotes/entities (`&lt;` == `&#60;`).
  - Handles both `///` and `/** ... */` doc comments identically.
  - Collapses prose whitespace outside `<code>`/`<c>`/`xml:space="preserve"` while preserving single spaces between inline elements (`<see/> <see/>`) and preserving exact whitespace/indentation inside `<code>` and `<c>`.
  - Catches `XmlException` on malformed XML and emits a `MALFORMED:`-prefixed line-trimmed fallback—never crashing and still invalidating when malformed text changes (`S2-08`).

### 3. `CSharpier.Core` In-Process Library API (v1.4.1)
- **Requires dummy class wrapper:** Calling `CSharpFormatter.Format` on a bare member snippet (`public int Add(int a, int b) { ... }`) fails with `CS0106: The modifier 'public' is not valid for this item` and returns the unformatted input unchanged (Probe 1). Members must be wrapped in a synthetic class declaration.
- **Preserves intentional blank lines (false cache miss):** Because CSharpier is a Prettier-style human formatter, it intentionally preserves single blank lines between statements, causing a **false cache miss on `S1-03`** (`Added/removed blank lines and trailing spaces`).
- **`XmlFormatter` is unsuitable for XML doc comments:** `CSharpier.Core.Xml.XmlFormatter` is tailored for MSBuild/project XML; it failed **5/15 XML cases** (`S1-07` through `S1-11`), failing to collapse single-line vs multi-line `<summary>`, rewrapped prose, blank lines, `<see/>` vs `<see></see>`, and attribute order/entities (Probe 5).
- **Dependency weight:** Pulls in `CSharpier.Core`, `LovettSoftware.XmlDiff`, and `System.IO.Abstractions`.

---

## Part 2 Results: Adversarial Matrix & Latency Benchmark

Environment: `.NET 11.0.100`, Linux x64, `Release` build, `Microsoft.CodeAnalysis.CSharp` 5.12.0, `CSharpier.Core` 1.4.1, `System.Security.Cryptography.Xml` 11.0.0.

### Adversarial Accuracy Matrix (Suite 1: 15 cases; Suite 2: 15 cases)

| Pipeline | Suite 1 False Misses | Suite 2 False Hits | Key Failure Modes |
|---|---:|---:|---|
| **A (Roslyn NW stock + Custom XDoc)** | 2 / 15 | 2 / 15 | False misses on raw & interpolated raw string indent shifts (`S1-01c`, `S1-01d`); false hits on enclosing `#nullable` / `#if` (`S2-06b`, `S2-06c`) |
| **A+ (Roslyn NW +ctx + Custom XDoc)** | 2 / 15 | 0 / 15 | Still fails raw & interpolated raw string indent shifts (`S1-01c`, `S1-01d`) |
| **B (Token-Stream + Custom XDoc)** *(Recommended)* | **0 / 15** | **0 / 15** | None |
| **B1 (Token-Stream + Raw W3C C14N)** | 5 / 15 | 0 / 15 | Preserves all prose whitespace (`S1-06a`, `S1-06b`, `S1-07`, `S1-08`, `S1-09`) |
| **B2 (Token-Stream + Norm W3C C14N)** | 0 / 15 | 0 / 15 | None, but redundant over Custom XDoc with extra package & 2× XML cost |
| **C (CSharpier stock + CSharpier XML)** | 6 / 15 | 2 / 15 | Preserves blank lines in code (`S1-03`); fails 5 XML cases (`S1-07`–`S1-11`); misses enclosing directives (`S2-06b`, `S2-06c`) |
| **C+ (CSharpier +ctx + Custom XDoc)** | 1 / 15 | 0 / 15 | Still fails blank lines in code (`S1-03`) |

### Per-Member Latency & Allocations (100 Realistic C# Members, 30 Timed Rounds After Warmup)

| Component / Pipeline | Median (µs) | p95 (µs) | Mean (µs) | Alloc / Member (KB) | Extra NuGet Dependencies |
|---|---:|---:|---:|---:|---|
| **Code — A: Roslyn NormalizeWhitespace (+ctx)** | 136.68 | 435.37 | 171.18 | 29.05 | None (Roslyn) |
| **Code — B: Roslyn Token-Stream** | **37.91** | **55.22** | **29.31** | **3.57** | **None (Roslyn)** |
| **Code — C: CSharpier.Core (+ctx)** | 206.77 | 359.76 | 197.68 | 35.15 | `CSharpier.Core`, `LovettSoftware.XmlDiff`, `System.IO.Abstractions` |
| **XML — Custom XDocument/XmlWriter** | **17.75** | **34.96** | **17.82** | **32.99** | **None (BCL)** |
| **XML — W3C C14N (raw)** | 23.40 | 46.30 | 22.64 | 35.53 | `System.Security.Cryptography.Xml`, `.Pkcs` |
| **XML — W3C C14N (+prose norm)** | 31.59 | 63.22 | 31.68 | 65.72 | `System.Security.Cryptography.Xml`, `.Pkcs` |
| **XML — CSharpier.Core XmlFormatter** | 35.63 | 66.00 | 34.23 | 82.94 | `CSharpier.Core` (+ transitive) |
| **Combined — A: Roslyn NW + Custom XDoc** | 91.57 | 136.87 | 89.16 | 62.25 | None |
| **Combined — B: Token-Stream + Custom XDoc** | **54.41** | **88.59** | **48.37** | **36.85** | **None** |
| **Combined — B2: Token-Stream + Norm W3C C14N** | 67.07 | 120.71 | 65.03 | 69.62 | `System.Security.Cryptography.Xml`, `.Pkcs` |
| **Combined — C: CSharpier Code + CSharpier XML** | 98.56 | 145.92 | 91.87 | 117.94 | `CSharpier.Core` (+ transitive) |

*Note: Hashing 1,000 realistic members with Pipeline B takes ~48 ms total—negligible compared to Roslyn workspace loading or a single LLM call. Reusing a single `IncrementalHash` instance per thread can reduce code-hashing latency even further if desired.*

---

## Ready-to-Record Entry for `research/hard_problems.md` (Problem 13)

```markdown
   ### Agreed approach (V1)

   **Status:** agreed YYYY-MM-DD. Supported by Spike 13 ([spike-13-decision-memo.md](spike-13-decision-memo.md)).

   **Core idea (OLC):** *Hash a length-prefixed Roslyn token stream with compilation context for code, and a custom whitespace-aware `XDocument`/`XmlWriter` canonical form for XML docs — zero pretty-printing and zero extra dependencies.*

   **Member code canonicalization (affirmation code hash & LLM cache key):**
   - Stream `(SyntaxKind, byteLength, utf8Payload)` directly from `MemberDeclarationSyntax.DescendantTokens(descendIntoTrivia: false)` into SHA-256 (`IncrementalHash`), with zero AST rewriting or formatting passes.
   - Prefix the stream with compilation and enclosing directive context: `LanguageVersion`, sorted `PreprocessorSymbolNames`, and active enclosing `#nullable`, `#if`/`#elif`/`#else`, and `#pragma` directives preceding the member.
   - Include non-`#region` preprocessor directives inside the member's trivia (canonicalized by directive tokens); skip the member's leading XML documentation trivia so doc edits never invalidate Problem 1's affirmation code hash.
   - Handle string literals without false misses or false hits:
     - Multi-line raw string literals and `InterpolatedStringTextToken` use Roslyn's `token.ValueText` (with `\r\n` → `\n`), which already strips the closing delimiter's common indentation while preserving all internal whitespace/indentation edits; raw interpolated start/end delimiter tokens use `token.Text.Trim()`.
     - Verbatim strings normalize only `\r\n` → `\n`, preserving all spaces and tabs.
   - Ordinary `//` and `/* */` comments are excluded from the affirmation code hash; for the LLM cache key, inclusion matches whether Problem 3's packet builder sends ordinary comments to the LLM.

   **XML documentation canonicalization (LLM cache key):**
   - Extract raw XML from Roslyn's leading `///` and `/** ... */` doc comment trivia by stripping exterior indentation, `///` (or `/**` / leading `*` / `*/`), and at most one space after the prefix.
   - Wrap in `<doc>...</doc>` and parse via `XmlReader` (`DtdProcessing.Prohibit`) into `XDocument` (`LoadOptions.PreserveWhitespace`).
   - Sort attributes lexicographically, normalize entities and empty tags (`<see cref="T"/>` == `<see cref="T"></see>`), and collapse prose whitespace (`[ \t\r\n]+` → single space, trimming block boundaries and blank lines between block elements while keeping spaces adjacent to inline tags).
   - Preserve whitespace and indentation verbatim inside `<code>`, `<c>`, and `xml:space="preserve"` regions (normalizing `\r\n` → `\n` only).
   - On `XmlException` (malformed XML), never crash: fall back to a `MALFORMED:`-prefixed, line-trimmed canonical text representation.

   **Rejected alternatives:**
   - *Roslyn `SyntaxNode.NormalizeWhitespace()`.* Rewrites the syntax tree (~3.6× slower, ~8× more allocations), does not re-indent multi-line raw string literals on indentation shifts (false cache misses), and ignores enclosing directives unless separately hashed.
   - *`CSharpier.Core` (`CSharpFormatter` + `XmlFormatter`).* Requires a synthetic class wrapper for bare members (`CS0106`), intentionally preserves blank lines between statements (false cache misses), fails prose/tag canonicalization in `XmlFormatter`, and adds external NuGet dependencies.
   - *W3C C14N (`System.Security.Cryptography.Xml.XmlDsigC14NTransform`).* Preserves all prose whitespace raw (5/15 false misses); adding prose normalization beforehand makes C14N redundant while doubling XML cost and pulling in `System.Security.Cryptography.Xml`/`.Pkcs`.
```
