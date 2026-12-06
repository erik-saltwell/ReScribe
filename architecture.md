# ReScribe V1 — Software Architecture & Technical Design

**Version:** 1.0  
**Date:** 2026-12-05  
**Status:** Agreed (V1)  
**Target Platform:** `.NET 11.0` (`net11.0`, C# 15, Roslyn `5.12.0`)

## Related Documents

- [rescribe-product-brief.md](rescribe-product-brief.md) — Product vision, audience, and quality criteria
- [PRD.md](PRD.md) — V1 scope, functional requirements, milestones, and risks
- [cli-specification.md](cli-specification.md) — CLI surface, options, and conventions
- [functional-specification.md](functional-specification.md) — Exact behavioral rules, decision tables, and schemas
- [research/hard_problems.md](research/hard_problems.md) — Design rationale and spike memos (Spikes 13, 14, 16, 17)

---

## 1. Architectural Principles

1. **Deterministic core, constrained LLM edge.** Roslyn owns workspace loading, visibility, applicability, `<inheritdoc/>`, context selection, canonical hashing, structural findings, edit-safety enforcement, XML span splicing, and post-edit verification. The LLM owns *only* semantic claim judgment and typed section-edit proposals.
2. **Strict core/host separation.** All analysis, caching, config resolution, workspace loading, and editing live in `ReScribe.Core` with zero terminal/console coupling. `ReScribe.Cli` is a thin presentation and command-routing shell; `evals/ReScribe.Eval` invokes the exact same `ReScribe.Core` pipeline so offline evaluations test production prompts, validators, guards, and editors directly.
3. **Ephemeral, low-overhead CLI process.** No background daemon, no EF Core, no heavy DI container startup tax. Every dependency is chosen for fast cold start under Git pre-commit hooks (~1.9–2.5 s floor proven in Spike 17).
4. **Immutable snapshots + pure seams for testability.** Roslyn compilations, resolved configs, context packets, and edit plans are immutable records. External boundaries (`IChatClient`, workspace loading, environment variables, clock) sit behind narrow interfaces so xUnit tests run deterministically with zero network calls.
5. **Fail closed on operational uncertainty.** Any operational, workspace, provider, or verification failure aborts writes for affected files, emits `RS9xxx`, outputs valid JSON with `"complete": false`, and exits `2`.

---

## 2. Solution, Assembly, & Dependency Architecture

### 2.1 Assembly Graph

```mermaid
flowchart LR
    CLI["src/ReScribe.Cli<br/>(.NET Tool: rescribe)"] --> CORE["src/ReScribe.Core<br/>(Domain & Engine Library)"]
    EVAL["evals/ReScribe.Eval<br/>(Problem 2 Eval Runner)"] --> CORE
    CTEST["tests/ReScribe.Core.Test<br/>(xUnit Unit & Invariant Tests)"] --> CORE
    CLITEST["tests/ReScribe.Cli.Test<br/>(xUnit CLI Integration Tests)"] --> CLI
    CLITEST --> CORE
```

### 2.2 Package Dependencies & Deliberate Non-Dependencies

| Project | Package | Role |
|---|---|---|
| `ReScribe.Core` | `Microsoft.CodeAnalysis.CSharp.Workspaces` (`5.12.0`) | Syntax trees, `SemanticModel`, `DocumentationMode.Diagnose`, symbols |
| `ReScribe.Core` | `Microsoft.CodeAnalysis.Workspaces.MSBuild` (`5.12.0`) | Out-of-process `BuildHost-netcore` workspace loading (`.slnx`/`.sln`/`.csproj`) |
| `ReScribe.Core` | `Microsoft.Extensions.AI` (+ `Abstractions`) | Unified `IChatClient` provider contract and structured output pipeline |
| `ReScribe.Core` | Provider adapters (`OpenAI` / `Microsoft.Extensions.AI.OpenAI`, `Azure.AI.OpenAI`, Anthropic & Gemini `IChatClient` adapters) | Concrete cloud + local OpenAI-compatible/Ollama clients |
| `ReScribe.Core` | `Microsoft.Data.Sqlite` | Lightweight WAL-mode SQLite cache, pending findings, and local usage telemetry |
| `ReScribe.Core` | `Tomlyn` | TOML 1.0 parsing with line/column source spans (for `--show-settings`) and writing `.rescribe/affirmations.toml` |
| `ReScribe.Cli` | `System.CommandLine` | Command tree, POSIX option parsing, `--`, help rendering, testable invocation |
| `tests/*` | `xunit` (`2.9.3`), `Microsoft.NET.Test.Sdk`, `coverlet.collector` | Unit, invariant, differential, and CLI integration tests |

**Explicitly excluded dependencies (validated by spikes):**
- **No `Microsoft.Build.Locator`** — Roslyn `5.12.0`'s `BuildHost-netcore` bundles its own locator; adding it triggers `MSBL001` and wastes ~12 ms (Spike 17).
- **No `CSharpier.Core`** — Unsuitable for bare-member hashing and XML canonicalization (Spike 13); whole-file formatting is forbidden (Problem 7).
- **No `System.Security.Cryptography.Xml`** — Redundant over `XDocument`/`XmlWriter`, 2× slower, high CVE surface (Spike 13).
- **No Entity Framework Core** — Unnecessary startup and migration weight for 5 tiny SQLite tables.

### 2.3 Namespace & Folder Map

```text
src/ReScribe.Core/
├── Config/           # TomlConfigLoader, EditorConfigResolver, ConfigResolver, GitIgnoreMatcher, FileDiscoveryService
├── Workspace/        # WorkspaceDiscovery, RestoreAssetsChecker, MsBuildWorkspaceLoader, MultiTargetSelector, ProjectHealthVerifier, GeneratedCodeDetector
├── Roslyn/           # MemberCollector, VisibilityCalculator, ApplicabilityAnalyzer, InheritDocResolver, PartialOwnerResolver, XmlDocInspector
├── Context/          # DependencyGraphBuilder (Tarjan SCC), ContextPacketBuilder, TokenBudgetEstimator
├── Canonicalization/ # CodeCanonicalizer, XmlDocCanonicalizer, HashBuilder
├── Caching/          # SqliteCacheStore, UsageTracker
├── Affirmations/     # AffirmationsStore, AffirmationMatcher
├── Llm/              # ChatClientFactory, PromptCatalog, StructuredOutputInvoker, RetryPolicy, ResponseSchemas
├── Analysis/         # MemberAnalyzer, Layer1XmlValidator, DeterministicEditGuard, FindingIdGenerator
├── Editing/          # XmlSpanSplicer, WriteTimeNormalizer, PostEditVerificationGate, AtomicFileWriter
├── Pipeline/         # CheckRunner, UpdateRunner, AcceptRunner, CleanRunner, StatsRunner
└── Models/           # Immutable records: Config, Findings, AppliedEdits, RunReport, DiagnosticCatalog

src/ReScribe.Cli/
├── Commands/         # System.CommandLine bindings for check, update, accept, clean, stats, install-skill
├── Rendering/        # ConciseRenderer, FullRenderer, JsonRenderer (source-gen System.Text.Json), StderrProgressReporter
├── Skills/           # SkillInstaller + embedded rescribe-review/SKILL.md resource
└── Program.cs        # Composition root, exit-code mapping, SIGINT/SIGTERM CancellationToken wiring
```

---

## 3. Core Domain Model & Data Flow

All data passing between stages is modeled as immutable `sealed record` types in `ReScribe.Core.Models`:

```csharp
// Configuration provenance
public sealed record ConfigOrigin(ConfigLayer Layer, string? FilePath, int? LineNumber);
public sealed record ResolvedValue<T>(T Value, ConfigOrigin Origin);
public sealed record ResolvedFileConfig(
    string FilePath,
    ResolvedValue<VisibilityLevel> MinVisibility,
    IReadOnlyDictionary<DocSection, ResolvedValue<SectionPolicy>> Sections);

// Roslyn member inspection
public sealed record ManagedDocElement(
    string ElementId,        // "E0", "E1", ... (managed sections only)
    DocSection Section,
    string? TargetName,      // param/typeparam name if applicable
    TextSpan Span,           // exact XML element span in SourceText
    string RawXml,
    string ContentHash);     // optimistic guard against drift

public sealed record TargetMember(
    string DocId,            // Roslyn DocumentationCommentId
    string FilePath,
    DocumentId DocumentId,
    SyntaxNode DeclarationNode,
    ISymbol Symbol,
    LinePositionSpan Location,
    ResolvedFileConfig EffectiveConfig,
    IReadOnlyList<ManagedDocElement> ManagedElements,
    IReadOnlyList<StructuralFinding> StructuralFindings,
    bool HasMalformedXml,
    bool HasIncludeDirective);

// Context & hashing
public sealed record ContextPacket(
    string MemberDocId,
    string CanonicalTargetCode,
    string CanonicalExistingXml,
    string PromptPayload,
    IReadOnlyList<string> SortedDependencyEntries,
    bool WasTruncatedForBudget);

public sealed record MemberHashes(
    string AffirmationCodeHash, // SHA-256 of code + deps + parse options only
    string LlmCacheKey);        // SHA-256 of affirmation hash + xml + policy + prompt/model

// Analysis outcome & report
public sealed record MemberAnalysisOutcome(
    string MemberDocId,
    IReadOnlyList<FindingItem> Findings,
    IReadOnlyList<ApprovedSpanEdit> ApprovedEdits,
    bool FromCache);
```

---

## 4. Component Design

### 4.1 Configuration & Exclusion Pipeline (`ReScribe.Core.Config`)

- **`TomlConfigLoader`:** Parses `rescribe.toml` via `Tomlyn.Toml.Parse` (retaining syntax-tree `SourceSpan` line numbers for every key). Rejects unknown tables/keys or out-of-range values with `RS9001`. Walks upward from workspace/target directory to find the single closest `rescribe.toml` unless `--config` or `--isolated` is set.
- **`EditorConfigResolver`:** Lightweight, self-contained `.editorconfig` parser and glob evaluator rather than Roslyn's flattened `AnalyzerConfigOptionsProvider`, because ReScribe requires:
  1. exact `[.editorconfig:line]` provenance for `--show-settings`,
  2. block-ordered `rescribe_section_all` reset semantics (wiping inherited overrides from lower layers and earlier blocks), and
  3. exact `unset` restoration back to the post-TOML baseline.
  Caches parsed `.editorconfig` files per directory for the duration of the run.
- **`ConfigResolver`:** Executes the exact 4-layer merge algorithm ([functional-specification.md](functional-specification.md) §3.3) per file, validates CLI duplicate-section conflicts and final V1 section-policy support, and produces `ResolvedFileConfig`.
- **`GitIgnoreMatcher` & `FileDiscoveryService`:** Single `.gitignore`-compatible matcher shared between repo `.gitignore` traversal and TOML/CLI `exclude` globs (normalizing `\` → `/`, handling unanchored vs. root-anchored patterns, rejecting `!` in `exclude` lists, honoring `--force-exclude`).

### 4.2 Workspace Loading Engine (`ReScribe.Core.Workspace`)

Implements Spike 17's empirically validated **Strategy B+**:

1. **`WorkspaceDiscovery`:**
   - Classifies positional inputs (`.slnx`/`.sln`/`.csproj`, directories, `.cs` files, or empty) and walks upward when needed, failing fast (`RS9002`) on ambiguous sibling solutions/projects.
   - For file-scoped runs (`.cs` inputs without `--project`), parses the nearest `.slnx` (XML) or `.sln` (`Microsoft.VisualStudio.SolutionPersistence` or lightweight line parser) and scans each referenced `.csproj` XML (`<Compile Include/Remove>`, `<EnableDefaultCompileItems>`, default `**/*.cs` globs) in ~6 ms with zero MSBuild invocations.
   - Detects E4 linked files (1 `.cs` file matched by ≥2 distinct `.csproj` paths) immediately and fails with `RS9002` listing candidate projects.
2. **`RestoreAssetsChecker`:**
   - Recursively follows `<ProjectReference>` XML edges across target project(s) and checks `obj/project.assets.json` (honoring `<BaseIntermediateOutputPath>` if present) in `<1 ms`. Missing restore assets abort immediately with `RS9002`.
3. **`MsBuildWorkspaceLoader`:**
   - Opens via `MSBuildWorkspace.Create()` (no global `TargetFramework` property!).
   - **1 owning project:** `OpenProjectAsync(ownerCsproj)`.
   - **2+ owning projects (subset of solution):** writes a minimal temporary `.slnx` containing the owning projects + their transitive `<ProjectReference>` closure to a temp file (cleaned up in `finally`) and calls `OpenSolutionAsync(tempSlnx)` once — sharing a single `BuildHost-netcore` boot (~443 ms savings per extra project).
   - **0 owners matched** (complex dynamic MSBuild `<Compile>` condition) or solution/directory/no-path run: calls `OpenSolutionAsync(fullSolution)`.
4. **`MultiTargetSelector`:** Groups `Solution.Projects` by canonical `Project.FilePath`, parses TFM suffixes/metadata, and selects the single highest TFM per project deterministically (logged at `-v`).
5. **`ProjectHealthVerifier`:** Captures `WorkspaceFailed` diagnostics and verifies actual target-project health (non-empty metadata references, non-stub document count, absence of blocking syntax/reference errors on selected files) so benign `.NET 11` SDK package-pruning warnings do not abort valid runs.
6. **`GeneratedCodeDetector`:** Excludes `*.g.cs`, `*.g.i.cs`, `*.Designer.cs`, `<auto-generated>` headers, and `[GeneratedCode]`/`[CompilerGenerated]` attributes strictly where `attr.ApplicationSyntaxReference?.SyntaxTree == tree`.

### 4.3 Roslyn Symbol Analysis & Deterministic Checks (`ReScribe.Core.Roslyn`)

- **`MemberCollector`:** Walks declarations in selected non-generated `Document`s, computing effective visibility via `VisibilityCalculator` (walking containing types; substituting interface visibility for explicit interface implementations).
- **`ApplicabilityAnalyzer`:** Inspects `ISymbol` shapes (so C# 13–15 partial properties, constructors, and primary-constructor records work automatically) and determines required/applicable sections, explicitly excluding bare `System.Threading.Tasks.Task` and `System.Threading.Tasks.ValueTask` from required `<returns>`.
- **`InheritDocResolver`:** Resolves explicit `cref` or implicit override/interface targets conservatively at the source level, detects cycles and multi-interface ambiguity (`RS2005`/`RS2006`), treats valid external metadata targets without local XML as valid, and builds ordinal-remapped inherited `<param>`/`<typeparam>` maps.
- **`PartialOwnerResolver`:** Determines canonical owner for partial members (C# compiler precedence; write missing docs to defining half unless source-generated) and flags duplicate `<summary>` on partial types (`RS2007`).
- **`XmlDocInspector`:** Parses leading `DocumentationCommentTriviaSyntax` with `DocumentationMode.Diagnose`:
  - Flags malformed XML (`RS2004`) so the block is left untouched.
  - Detects `<include>` directives (exempting member from `RS2001`).
  - Enumerates top-level XML elements, assigns sequential IDs (`E0`, `E1`, ...) **only** to managed sections (`required`/`optional`), excludes `ignore`/custom/structural elements from edit authority, and records deterministic findings (`RS2001` missing required, `RS2002` prohibited `remove`, `RS2003` obsolete `<param>`/`<returns>`).

### 4.4 Call-Graph Ordering & Context Packet Builder (`ReScribe.Core.Context`)

- **`DependencyGraphBuilder`:** Extracts direct symbol references among in-scope target members, runs Tarjan's SCC algorithm, and partitions targets into **bottom-up topological waves** (Wave 0 = leaves with no in-scope callees; Wave `k` = members whose in-scope callees are all in waves `< k`). Cycles within an SCC are broken deterministically by ascending Roslyn DocId.
- **`ContextPacketBuilder`:** Builds each member's deterministic `ContextPacket` via BFS (`maxDepth = 3`, deterministic DocId sort):
  - Always attaches full target member code + managed `E0..En` doc elements + Roslyn `StructuralFindings` + containing type signature header + referenced fields/properties + inherited docs + expired affirmation `reason` (if any).
  - Applies exact overload resolution, auto-property vs. computed-property rules, inline lambda / method-group / opaque delegate rules, and source-generated declaration-only rules ([functional-specification.md](functional-specification.md) §6).
  - Enforces the 4,000-token soft / 6,000-token hard cap via a fast deterministic token estimator (`TokenBudgetEstimator`, ~`chars / 3.5` calibrated conservatively, zero external tokenizer model files), never truncating the target member body and emitting `[omitted for context budget: <DocId>]` for dropped callees.

### 4.5 Canonicalization, SQLite Cache, & Affirmations (`ReScribe.Core.Canonicalization`, `Caching`, `Affirmations`)

- **`CodeCanonicalizer` & `XmlDocCanonicalizer`:** Direct production ports of Spike 13's Candidate B (`54 µs` combined median, `0/15` false misses, `0/15` false hits, zero extra dependencies).
- **`HashBuilder`:** Produces the two distinct SHA-256 digests (`affirmation_code_hash` and `llm_cache_key`) using length-prefixed field framing so field boundaries can never collide.
- **`SqliteCacheStore`:**
  - Opens `.rescribe/cache/cache.db` (creating directory + self-ignoring `.rescribe/cache/.gitignore` with `*` automatically when absent).
  - Enables `PRAGMA journal_mode=WAL; PRAGMA busy_timeout=5000;` and runs a lightweight `user_version` schema bootstrap (`analysis_cache`, `pending_findings`, `usage_runs`, `generated_doc_tracking`, `usage_counters`).
  - Writes each completed member's cached response and pending findings immediately via short serialized transactions so crash/interrupt recovery is automatic.
- **`AffirmationsStore`:** Reads and writes `.rescribe/affirmations.toml` via `Tomlyn`, enforcing `schema_version = 1`, deterministic `(member, claim)` ordinal sorting, no volatile fields, exact `(member, normalizedClaim, code_hash)` validation, expired-reason extraction, and atomic temp+replace writes on `accept` and `update` pruning.

### 4.6 LLM Orchestration, Validation, & Hard Guard (`ReScribe.Core.Llm`, `Analysis`)

- **`ChatClientFactory`:** Instantiates `IChatClient` from `[llm]` config + CLI overrides (`--provider`, `--model`), resolving API keys strictly from environment variables (never logging keys). Fails fast (`RS9001`) if provider/model is missing or required env var is unset.
- **`PromptCatalog`:** Holds versioned static system prompts (embedding the 5-dimension rubric + contrasting C# examples from [research/spike-14-quality-rubric.md](research/spike-14-quality-rubric.md) + claim-judgment rules from Spike 16) as the leading message prefix, placing variable `ContextPacket.PromptPayload` strictly in the user message to maximize provider KV prefix caching.
- **`StructuredOutputInvoker`:**
  - Uses one flat, portable JSON schema (`GenerateDocResponse` for missing-doc members; `AnalyzeDocResponse` for existing-doc members).
  - Prefers native `ChatResponseFormat.ForJsonSchema(...)` via `Microsoft.Extensions.AI`; falls back to markdown-fence-stripped JSON parsing + up to 2 schema-validation retries for non-strict local endpoints.
  - Wraps calls with bounded exponential backoff + jitter honoring `Retry-After` on `429`/`5xx`/timeouts (`max_retries = 3`). Refusals (`ContentFilter`) and truncations (`Length`) fail with `RS9003`.
- **`Layer1XmlValidator`:** Deterministic `<1 ms` gate checking `XDocument.Parse` (`DtdProcessing.Prohibit`), Roslyn `DocumentationMode.Diagnose`, exact `<param>`/`<typeparam>` names, Problem 8 `<returns>`/`<value>` rules, C# `<see langword="..."/>` allowlist, zero markdown backticks, and valid managed element IDs. Triggers **at most 1 targeted retry** with exact error messages on failure; second failure emits `RS9003`.
- **`DeterministicEditGuard`:** Enforces Spike 16's load-bearing safety boundary: unconditionally rejects edits targeting unknown or unmanaged (`ignore`/custom/structural) element IDs, and in default `update` mode deterministically blocks any `update_section` or `remove_section` whose `target_element_id` holds a `Contradicted` claim — regardless of LLM classification — emitting an `RS1001` finding with `FindingIdGenerator` (`f-<8hex>`).

### 4.7 Safe Minimal Roslyn Editor & Post-Edit Gate (`ReScribe.Core.Editing`)

- **`WriteTimeNormalizer`:** Sanitizes only newly generated or edited XML fragments (stripping leaked `///`/fences, normalizing EOL, trimming trailing spaces, preserving `<code>`/`<c>` whitespace verbatim, formatting self-closing inline tags).
- **`XmlSpanSplicer`:** Converts approved edits into non-overlapping `TextChange` operations on original `SourceText`:
  - Matches host declaration indentation, `/// ` prefix style, and line endings.
  - Emits canonical section order for new doc blocks (`<summary>` → `<typeparam>` → `<param>` → `<returns>`/`<value>` → `<exception>` → `<remarks>`).
  - Inserts newly added siblings into their natural canonical slot inside existing blocks without moving or reformatting untouched siblings.
- **`PostEditVerificationGate`:** Runs all 3 deterministic checks before any disk write:
  1. Byte-identical outside approved owned spans.
  2. Identical non-documentation C# tokens and compilation-affecting directives (`#if`/`#elif`/`#else`/`#endif`/`#pragma`/`#nullable`/`#region`/`#endregion`) when reparsed with identical `CSharpParseOptions`.
  3. Zero new syntax or XML doc diagnostics under `DocumentationMode.Diagnose`.
  Failure aborts the file write, emits `RS9004`, and sets exit code `2`.
- **`AtomicFileWriter`:** Writes verified modified text (preserving original UTF-8 BOM/encoding) to a sibling temporary file in the same directory and commits via `File.Move(tempPath, targetPath, overwrite: true)`.

### 4.8 Pipeline Orchestration & Wave-Based Compilation Refresh (`ReScribe.Core.Pipeline`)

A critical design subtlety on `update`: **callers in Wave `k+1` must see updated documentation from callees in Wave `k` within the same pass**, while **disk writes must remain strictly atomic per file** (if a second member in `FileA.cs` fails with `RS9003`, `FileA.cs` must stay untouched on disk).

**Solution — Working In-Memory Roslyn `Solution` Snapshot:**
1. Maintain a mutable in-memory `workingSolution` initialized from the loaded Roslyn `Solution`, plus a per-file `PendingFileEditBuffer` and `failedFiles` set.
2. Execute topological waves sequentially (`Wave 0`, `Wave 1`, ...); within each wave, process independent members concurrently via `Parallel.ForEachAsync` bounded by `[llm].concurrency`.
3. When a member in Wave `k` produces approved edits, record them in `PendingFileEditBuffer[file]` and immediately apply its updated `SourceText` to `workingSolution` (via `Solution.WithDocumentText`).
4. Wave `k+1` builds context packets against `workingSolution`, so callers automatically read Wave `k`'s newly generated callee docs in the same pass — achieving single-pass idempotence without touching disk prematurely!
5. After all waves complete (or if cancellation triggers):
   - For each file with pending edits **and not in `failedFiles`**: assemble final `SourceText` from original disk text + approved span edits, run `PostEditVerificationGate`, write via `AtomicFileWriter`, and record written doc hashes in SQLite's `generated_doc_tracking`.
   - Any file in `failedFiles` gets **zero** disk writes while all completed members' LLM answers remain cached in SQLite for automatic resume on the next run.

### 4.9 CLI Host, Rendering, & Review Skill (`ReScribe.Cli`)

- **`System.CommandLine`:** Defines `check`, `update`, `accept`, `clean`, `stats`, `install-skill`, and shared options cleanly.
- **Stream isolation:** All primary output (`concise`, `full`, `json`, `--show-files`, `--show-settings`, `stats`) writes exclusively to `Console.Out`. All progress indicators (auto-disabled when `Console.IsErrorRedirected` or `--no-progress`), retry notices, verbose logs, and interactive `install-skill` hints write exclusively to `Console.Error`.
- **`JsonRenderer`:** Uses `System.Text.Json` with a compile-time `[JsonSerializable]` `JsonSerializerContext` (zero reflection startup cost, guaranteed strict `schema_version: 1` serialization even under partial failure / `SIGINT`).
- **`SkillInstaller`:** Reads embedded resource `ReScribe.Cli.Skills.rescribe-review.SKILL.md`, stamps the assembly version into frontmatter, and writes to the resolved target path.

---

## 5. Key Sequence Flows

### 5.1 File-Scoped `rescribe update` (Pre-Commit Happy Path & Bottom-Up Pass)

```mermaid
sequenceDiagram
    actor Dev as Developer / Hook
    participant CLI as ReScribe.Cli
    participant Wk as WorkspaceLoader (B+)
    participant DB as SQLite Cache
    participant LLM as IChatClient
    participant Ed as Roslyn Editor & Gate

    Dev->>CLI: rescribe update Foo.cs
    CLI->>Wk: Resolve owning .csproj + check project.assets.json
    Wk-->>CLI: Single-BuildHost Compilation
    CLI->>CLI: Collect members, RS2xxx checks, Tarjan SCC waves
    loop Each Wave (callees before callers)
        CLI->>CLI: Build ContextPacket + SHA-256 hashes
        CLI->>DB: Lookup llm_cache_key
        alt Cache Hit
            DB-->>CLI: Cached response
        else Cache Miss
            CLI->>LLM: Single-pass structured prompt (1 member)
            LLM-->>CLI: Typed claims + proposed edits
            CLI->>CLI: Layer-1 XML validator (max 1 retry)
            CLI->>DB: Persist member result + pending findings
        end
        CLI->>CLI: Apply DeterministicEditGuard & Affirmations filter
        CLI->>CLI: Update in-memory workingSolution for next wave
    end
    CLI->>Ed: Splice approved spans + 3-part verification gate
    Ed-->>CLI: Verified + atomic temp-move write
    CLI-->>Dev: Concise/JSON stdout + exit 0 (or 1 if review needed)
```

### 5.2 Mid-Run Failure & Automatic Resume

```mermaid
sequenceDiagram
    actor Dev as Developer / CI
    participant CLI as ReScribe.Cli
    participant DB as SQLite Cache
    participant LLM as IChatClient

    Dev->>CLI: rescribe update src/ --output-format json
    Note over CLI,DB: Files 1..8 succeed -> persisted to SQLite & written atomically
    CLI->>LLM: Analyze File 9 Member M
    LLM-->>CLI: HTTP 503 (retries exhausted)
    CLI->>CLI: Mark File 9 failed (0 edits written to File 9)
    CLI-->>Dev: Valid JSON ("complete": false, errors: [RS9003]) -> exit 2
    Dev->>CLI: Re-run exact same command after outage clears
    CLI->>DB: Files 1..8 -> 100% cache hits (0 LLM calls)
    CLI->>LLM: Resumes directly at File 9 Member M
    CLI-->>Dev: Valid JSON ("complete": true) -> exit 0
```

---

## 6. Concurrency, Atomicity, & Cancellation Details

- **Bounded parallelism:** `check` runs all cache-miss members through one `Parallel.ForEachAsync` bounded by `MaxDegreeOfParallelism = config.Llm.Concurrency`. `update` runs `Parallel.ForEachAsync` per topological wave so callee updates finish before caller packets are built.
- **SQLite thread safety:** `SqliteCacheStore` guards write transactions with an internal async lock (`SemaphoreSlim(1, 1)`) over WAL mode so parallel worker completions never contend on `SQLITE_BUSY` while keeping writes sub-millisecond.
- **Graceful cancellation (`Ctrl+C` / `SIGTERM`):** `Program.cs` wires `Console.CancelKeyPress` and `PosixSignalRegistration` to a root `CancellationTokenSource`. On cancellation, in-flight LLM calls abort cleanly, already-completed files are finalized atomically (no partial writes), already-completed member cache entries stay in SQLite, valid JSON (`"complete": false`, `RS9003`) is flushed to stdout, and the process exits `2`.

---

## 7. Testing & Evaluation Architecture

- **Unit & Invariant Tests (`tests/ReScribe.Core.Test`):**
  - Inject a deterministic `FakeChatClient` (`IChatClient`) whose output is a pure function of the incoming prompt bytes to drive the **Problem 6 differential cache oracle** (asserting incremental runs match clean runs byte-for-byte across refactors, callee doc edits, `#if` toggles, per-file policy changes, and overload rebinding).
  - Direct xUnit suites for Spike 13's 30 canonicalization cases, Spike 17's E1–E6 workspace edge cases, Problem 11's 4-layer config/EditorConfig matrix, Problem 8's applicability/`<inheritdoc>`/partial rules, Problem 7/15's byte-identical & token-identical post-edit gate, and Spike 16's deterministic edit guard.
- **CLI Integration Tests (`tests/ReScribe.Cli.Test`):**
  - Invoke `ReScribe.Cli` commands directly against temp workspaces with `FakeChatClient`, asserting stdout/stderr separation, exit-code precedence (`2 > 1 > 0`, `--exit-zero`), `schema_version: 1` JSON validity (including mid-run failure), `accept` + `.rescribe/affirmations.toml`, `clean [--all]`, `stats`, and `install-skill`.
- **Problem 2 LLM Evaluation Suite (`evals/ReScribe.Eval`):**
  - Directly references `ReScribe.Core` (testing the real `PromptCatalog`, `ContextPacketBuilder`, `Layer1XmlValidator`, `DeterministicEditGuard`, and `XmlSpanSplicer` against live models).
  - Loads `evals/cases/<id>/` (`R.cs`, `F.cs`, `P.cs`, `case.toml`) plus optional `--extra-cases-dir PATH`, compiles every variant via Roslyn, and outputs structured quality/cost/latency reports against Brief §10 targets.

---

## 8. Implementation-Phase Technical Check (Milestone 1)

One small provider-integration check is intentionally deferred to Milestone 1 rather than blocking design:
- **Multi-provider `IChatClient` strict-schema smoke test:** Verify `ChatResponseFormat.ForJsonSchema(...)` + `additionalProperties: false` behavior across `OpenAI`, `Anthropic`, `Gemini`, and local `Ollama` (`openai-compatible`) adapters using our flat `GenerateDocResponse` and `AnalyzeDocResponse` DTOs, confirming the fence-stripped JSON fallback triggers cleanly on any provider without native strict-schema enforcement.
