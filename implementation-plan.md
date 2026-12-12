# ReScribe V1 — Phased Implementation Plan

**Version:** 1.0  
**Date:** 2026-12-05  
**Status:** In Progress (Phase 9 Complete — Ready for Phase 10)  
**Target Platform:** `.NET 11.0` (`net11.0`, C# 15, Roslyn `5.12.0`)

## Authoritative Reference Documents

- **Product Brief:** [rescribe-product-brief.md](rescribe-product-brief.md)
- **V1 PRD:** [PRD.md](PRD.md)
- **CLI Specification:** [cli-specification.md](cli-specification.md)
- **Functional Specification:** [functional-specification.md](functional-specification.md)
- **Architecture & Technical Design:** [architecture.md](architecture.md)
- **Hard Problems & Spike Decision Memos:** [research/hard_problems.md](research/hard_problems.md)

---

## Phase Dependency Overview

```mermaid
flowchart LR
    P0["Phase 0<br/>Scaffolding"] --> P1["Phase 1<br/>Config & Globs"]
    P1 --> P2["Phase 2<br/>Workspace B+ & RS2xxx"]
    P2 --> P3["Phase 3<br/>Context, Hash & Cache"]
    P3 --> P4["Phase 4<br/>Roslyn Editor & Gate"]
    P4 --> P5["Phase 5<br/>LLM Layer & Guard"]
    P5 --> P6["Phase 6<br/>Eval Suite & Prompt Tuning"]
    P6 --> P7["Phase 7<br/>Review, JSON, Stats & Skill"]
    P7 --> P8["Phase 8<br/>Dogfooding"]
    P8 --> P9["Phase 9<br/>Docs & README"]
    P9 --> P10["Phase 10<br/>Packaging & NuGet V1"]
```

| Phase | Focus | Primary Verification Gate |
|---|---|---|
| **Phase 0** | Solution scaffolding, tool metadata, core models | Clean `dotnet build` & `dotnet test` |
| **Phase 1** | Layered config, `.editorconfig`, `.gitignore` globs, `--show-files`/`--show-settings` | 4-layer config & glob xUnit matrix |
| **Phase 2** | Strategy B+ workspace loader & deterministic Roslyn checks (`RS2xxx`) | Spike 17 E1–E6 fixtures + Problem 8 xUnit suite |
| **Phase 3** | Tarjan SCC ordering, Problem 3 context packets, Problem 13 hashes, SQLite cache | Spike 13 30-case matrix + Problem 6 differential cache oracle |
| **Phase 4** | Minimal Roslyn XML editor, write hygiene, 3-part post-edit gate, wave snapshots | Byte-identical / token-identical / idempotence xUnit suite |
| **Phase 5** | `IChatClient` layer, flat schemas, retries, Layer-1 validator, Spike 16 guard | Offline `FakeChatClient` tests + live multi-provider smoke test |
| **Phase 6** | Problem 2 evaluation suite (`evals/ReScribe.Eval`) & prompt/model tuning | Brief §10 quality targets + model-tier capability bar |
| **Phase 7** | `RSxxxx`/`f-<8hex>`, JSON `schema_version: 1`, `accept`, `clean`, `stats`, `install-skill` | Full `tests/ReScribe.Cli.Test` integration suite |
| **Phase 8** | Dogfooding ReScribe on itself (cold onboarding, hooks, CI, review loop, regressions) | Clean dogfooding + warm ~2s pre-commit latency + regression fixes |
| **Phase 9** | Documentation, polished `README.md`, and first-time user onboarding audit | End-to-end fresh-user walkthrough following `README.md` only |
| **Phase 10** | `.NET` tool packaging, local/global `.nupkg` verification, NuGet publish, V1 release | Clean `dotnet pack`, local/global install, final eval & live NuGet V1 |

---

## Phase 0: Solution Scaffolding & Core Contracts

**Goal:** Establish the full V1 solution layout, verified NuGet dependencies, `.NET` tool packaging metadata, and immutable core domain records so every downstream phase builds cleanly.

### Deliverables
- [x] Add projects to [ReScribe.slnx](ReScribe.slnx):
  - `src/ReScribe.Cli/ReScribe.Cli.csproj` (`OutputType=Exe`, `PackAsTool=true`, `PackageId=ReScribe`, `ToolCommandName=rescribe`, MIT license metadata)
  - `tests/ReScribe.Cli.Test/ReScribe.Cli.Test.csproj` (`xunit 2.9.3`, referencing `ReScribe.Cli` and `ReScribe.Core`)
  - `evals/ReScribe.Eval/ReScribe.Eval.csproj` (`OutputType=Exe`, `IsTestProject=false` so excluded from `dotnet test`, referencing `ReScribe.Core`)
- [x] Remove placeholder files (`src/ReScribe.Core/Class1.cs`, `tests/ReScribe.Core.Test/UnitTest1.cs`).
- [x] Wire verified package references per [architecture.md](architecture.md) §2.2:
  - `ReScribe.Core`: `Microsoft.CodeAnalysis.CSharp.Workspaces 5.12.0`, `Microsoft.CodeAnalysis.Workspaces.MSBuild 5.12.0`, `Microsoft.Extensions.AI`, `Microsoft.Data.Sqlite`, `Tomlyn` (**explicitly omit** `Microsoft.Build.Locator`, `CSharpier.Core`, `System.Security.Cryptography.Xml`, EF Core).
  - `ReScribe.Cli`: `System.CommandLine`.
- [x] Define core immutable domain records and diagnostic constants in `src/ReScribe.Core/Models/`:
  - `ConfigOrigin`, `ResolvedValue<T>`, `ResolvedFileConfig`, `VisibilityLevel`, `DocSection`, `SectionPolicy`
  - `DiagnosticCatalog` (`RS1001`, `RS2001`–`RS2007`, `RS9001`–`RS9004`)
  - `ManagedDocElement`, `StructuralFinding`, `TargetMember`, `ContextPacket`, `MemberHashes`
  - `FindingItem`, `AppliedEdit`, `OperationalError`, `RunSummary`, `RunReport`

### Validation & Exit Criteria
- [x] `dotnet build` succeeds with zero warnings/errors on `.NET 11.0` (`MSBL001` absent).
- [x] `dotnet test` discovers and executes both `ReScribe.Core.Test` and `ReScribe.Cli.Test`, and does **not** run `evals/ReScribe.Eval`.
- [x] `dotnet run --project src/ReScribe.Cli -- --help` and `--version` execute cleanly.

---

## Phase 1: Configuration, Exclusions, & Inspection CLI

**Goal:** Deliver deterministic 4-layer configuration resolution with exact provenance, `.gitignore`-style file discovery, and working `--show-files` / `--show-settings` commands.

### Deliverables
- [x] Implement `ReScribe.Core.Config.TomlConfigLoader`:
  - Closest-single `rescribe.toml` upward walk (no parent TOML cascade), `--config PATH`, `--isolated`.
  - Parse via `Tomlyn` preserving exact line numbers for provenance.
  - Validate full V1 schema ([functional-specification.md](functional-specification.md) §3.2): top-level `min_visibility`, `exclude`, `output_format`, `cache_dir`; `[llm]` table; `[sections]` table. Unknown tables/keys/values fail with `RS9001` (exit `2`).
- [x] Implement `ReScribe.Core.Config.EditorConfigResolver`:
  - Upward walk to `root = true` or filesystem root; parent→child, top→bottom block application.
  - Exact line-number provenance (`[.editorconfig:line]`), block-ordered `rescribe_section_all` reset, and `unset` fallback to post-TOML baseline.
- [x] Implement `ReScribe.Core.Config.ConfigResolver`:
  - Full 4-layer per-file merge (`defaults < rescribe.toml < .editorconfig < CLI`), closed 9-selector validation, CLI conflicting-flag detection, and V1 policy/section support validation (`RS9001`, exit `2`).
  - Defaults confirmed: `typeparam = required`, `value = optional`, `min_visibility = internal`, `cache_dir = .rescribe/cache`.
  - Credentials-only env var resolution (`api_key_env` / provider defaults), redacted in `--show-settings`.
- [x] Implement `ReScribe.Core.Config.GitIgnoreMatcher` & `FileDiscoveryService`:
  - `.gitignore`-style glob matching (`*`, `?`, `**`, trailing `/`, `/` cross-platform, unanchored vs. root-anchored, additive CLI `--exclude`, reject `!` in `exclude`).
  - Default exclusion of `bin/`, `obj/`, `.gitignore` matches; `--force-exclude` on explicit paths.
- [x] Bind `check` / `update` CLI options in `ReScribe.Cli` (`--config`, `--isolated`, `--show-settings`, `--show-files`, `--min-visibility`, `--require`/`--optional`/`--remove`/`--ignore`, `--exclude`, `--force-exclude`, `--provider`, `--model`).

### Validation & Exit Criteria
- [x] xUnit suite in `tests/ReScribe.Core.Test/Config/` passes 100% covering:
  - All 4 precedence layers + nested `.editorconfig` blocks + `rescribe_section_all` reset + `unset` fallback.
  - CLI conflict (`--require summary --ignore summary`) → `RS9001` / exit `2`.
  - Unsupported effective policy (`--require all`, `exception = "required"`, unknown tag `--remove exceptions`) → `RS9001` / exit `2`.
  - Unknown TOML keys and `!` negation in `exclude` → `RS9001` / exit `2`.
  - Glob matching (unanchored `Migrations/`, root-anchored `src/Legacy/**`, additive `--exclude`, `--force-exclude`).
  - `--show-settings` exact file/line provenance and secret redaction.

---

## Phase 2: Workspace Loading (Strategy B+) & Deterministic Roslyn Checks (`RS2xxx`)

**Goal:** Load real `.NET 11` solutions/projects reliably with Strategy B+ pre-commit latency and detect all deterministic structural, policy, inheritance, and partial-declaration findings with zero LLM calls.

### Deliverables
- [x] Implement `ReScribe.Core.Workspace`:
  - `WorkspaceDiscovery`: `.slnx`/`.sln`/`.csproj` upward walk, ambiguity fail-fast (`RS9002`), pre-MSBuild XML ownership scan (~6 ms), early E4 linked-file ambiguity detection requiring `--project`.
  - `RestoreAssetsChecker`: `<1 ms` transitive `obj/project.assets.json` pre-check (honoring `BaseIntermediateOutputPath`) aborting with actionable `RS9002` before MSBuild.
  - `MsBuildWorkspaceLoader`: Strategy B+ (`OpenProjectAsync` for 1 owner, temp subset `.slnx` via `OpenSolutionAsync` for 2+ owners on one `BuildHost`, fallback to full solution on 0 owners; direct `OpenSolutionAsync` for solution/directory/no-path runs).
  - `MultiTargetSelector`: group by `Project.FilePath`, select highest TFM deterministically (logged at `-v`), never pass global `TargetFramework` to multi-project loads.
  - `ProjectHealthVerifier`: pair `WorkspaceFailed` with actual target-project health (isolating benign `.NET 11` SDK warnings and unrelated broken sibling projects).
  - `GeneratedCodeDetector`: `*.g.cs`, `*.g.i.cs`, `*.Designer.cs`, `<auto-generated>` headers, and `[GeneratedCode]`/`[CompilerGenerated]` strictly on `ApplicationSyntaxReference?.SyntaxTree == tree`.
- [x] Implement `ReScribe.Core.Roslyn`:
  - `MemberCollector` & `VisibilityCalculator` (full containing-type chain + explicit interface implementations inheriting interface visibility).
  - `ApplicabilityAnalyzer` (Roslyn `ISymbol` shapes, bare `Task`/`ValueTask` excluded from required `<returns>`, `Task<T>`/`ValueTask<T>` required).
  - `InheritDocResolver` (conservative source-level resolution, explicit `cref`, cycle detection, `RS2005` ambiguous, `RS2006` unresolved, external metadata without local XML valid, ordinal param/typeparam remap, local tag overrides).
  - `PartialOwnerResolver` (partial member compiler precedence & source-generated defining-half fallback; partial type `RS2007` duplicate `<summary>`).
  - `XmlDocInspector` (`DocumentationMode.Diagnose`, `RS2004` malformed XML, `<include>` opaque exemption, `E0..En` IDs for managed sections only, `RS2001` missing required, `RS2002` prohibited `remove`, `RS2003` obsolete tag).

### Validation & Exit Criteria
- [x] Port all 6 Spike 17 torture-test fixtures (E1–E6) into `tests/ReScribe.Core.Test/Workspace/` and verify 6/6 pass + Strategy A vs. B+ semantic equivalence.
- [x] xUnit suite in `tests/ReScribe.Core.Test/Roslyn/` passes covering all visibility combinations, member kinds (including primary constructors, records, indexers, bare `Task`/`ValueTask`, partial properties), `<inheritdoc/>` edge cases, `<include>`, unknown/custom tags, and `RS2001`–`RS2007`.
- [x] Running `rescribe check` on a multi-project `.slnx` reports all deterministic `RS2xxx` findings accurately with **0 LLM calls**.

---

## Phase 3: Context Packet Builder, Canonicalization, & SQLite Cache

**Goal:** Build deterministic Problem 3 semantic context packets, Problem 13 code/XML canonical hashes, bottom-up call-graph waves, and the WAL-mode SQLite cache with exact invalidation.

### Deliverables
- [x] Implement `ReScribe.Core.Context`:
  - `DependencyGraphBuilder`: Tarjan SCC bottom-up wave partitioning (callees before callers, deterministic DocId cycle breaking).
  - `ContextPacketBuilder` & `TokenBudgetEstimator`: BFS depth 3, DocId tie-break, 4K soft / 6K hard cap, target body never truncated, Roslyn `StructuralFindings` injected into packet, containing type header + referenced fields/properties, exact called overload only, auto-property vs. computed-property rules, inline lambda / method-group / opaque delegate rules, source-generated declaration-only rule, `[omitted for context budget]` markers.
- [x] Implement `ReScribe.Core.Canonicalization`:
  - Port Spike 13 Candidate B `CodeCanonicalizer` (`IncrementalHash` SHA-256 token stream, enclosing/inline directives, raw/interpolated/verbatim string handling, ordinary-comment toggle).
  - Port Spike 13 `XmlDocCanonicalizer` (`XDocument`/`XmlWriter`, `DtdProcessing.Prohibit`, attribute sorting, prose collapse, verbatim `<code>`/`<c>`, `MALFORMED:` fallback).
  - `HashBuilder`: length-prefixed `affirmation_code_hash` (model/prompt/policy-independent) and `llm_cache_key`.
- [x] Implement `ReScribe.Core.Caching.SqliteCacheStore`:
  - Auto-create `.rescribe/cache/` + self-ignoring `.rescribe/cache/.gitignore` (`*`).
  - WAL mode (`busy_timeout=5000`), serialized async write lock, `user_version` bootstrap for `analysis_cache`, `pending_findings`, `usage_runs`, `generated_doc_tracking`, and `usage_counters`.
  - Support `--no-cache`, `--force`, and `--cache-dir PATH`.

### Validation & Exit Criteria
- [x] Port Spike 13's full 30-case adversarial matrix (15 false-miss + 15 false-hit cases) into `tests/ReScribe.Core.Test/Canonicalization/` → **0/15 false misses, 0/15 false hits**.
- [x] Unit tests for `ContextPacketBuilder` covering depth 3 cutoff, budget truncation markers, exact overload resolution, computed properties, method groups, opaque delegates, `[GeneratedRegex]` `.g.cs` exclusion, and large classes.
- [x] **Problem 6 Differential Cache Oracle test** (using deterministic `FakeChatClient` as a pure function of packet bytes): incremental runs match clean runs byte-for-byte across internal refactors (early cutoff cache hit), callee doc changes (caller cache miss), `#if` symbol toggles, per-file `.editorconfig` policy edits, and overload rebinding without caller text edits.

---

## Phase 4: Safe Minimal Roslyn XML Editor & Post-Edit Gate

**Goal:** Guarantee that every automated edit applied by `update` is minimal, idiomatic, host-style-matched, verified by hard byte/token/XML invariants, and written atomically per file.

### Deliverables
- [x] Implement `ReScribe.Core.Editing`:
  - `WriteTimeNormalizer`: sanitize emitted/edited spans only (strip leaked `///`/fences, normalize EOL, trim trailing spaces, bare `///` blank lines, verbatim `<code>`/`<c>`, self-closing `<see/>`/`<paramref/>`/`<inheritdoc/>`).
  - `XmlSpanSplicer`: compute non-overlapping `TextChange` splices on original `SourceText`, match declaration indentation & `///` prefix style, canonical order for new doc blocks, natural canonical slot insertion for added siblings without moving untouched tags.
  - `PostEditVerificationGate`: 3-part hard check (byte-identical outside owned spans, identical non-doc C# tokens & compilation-affecting directives, zero new `DocumentationMode.Diagnose` diagnostics); abort with `RS9004` + exit `2` on failure.
  - `AtomicFileWriter`: preserve original encoding/BOM, write temp sibling file + `File.Move(..., overwrite: true)`.
- [x] Implement working in-memory `Solution` wave refresh inside `UpdateRunner` so callers in Wave `k+1` immediately observe callee docs written in Wave `k` while disk writes stay strictly per-file atomic after all waves finish.
- [x] Wire deterministic-only `update` operations (prohibited `remove` section deletion, unambiguous `<inheritdoc/>`, non-ambiguous obsolete structural cleanup) requiring 0 LLM calls.

### Validation & Exit Criteria
- [x] xUnit invariant suite in `tests/ReScribe.Core.Test/Editing/` passes 100%:
  - `ignore` sections (e.g., custom-indented `<remarks>`), unknown/custom tags (`<response>`), and `<include>` remain **100% byte-identical**.
  - CRLF vs. LF and tabs vs. spaces preserved verbatim.
  - Canonical slot insertion puts newly added `<param>` before `<returns>`/`<exception>`/`<remarks>` without moving untouched siblings.
  - Malformed existing XML (`RS2004`) left completely untouched.
  - Simulated broken edit triggers `RS9004` and leaves target file unchanged on disk.
  - End-to-end `FakeChatClient` test proves bottom-up callee→caller visibility in one pass + **100% single-pass idempotence** (`update(update(x)) == update(x)`).

---

## Phase 5: LLM Provider Layer, Structured Outputs, & Hard Deterministic Guard

**Goal:** Connect `Microsoft.Extensions.AI` (`IChatClient`) with portable flat structured outputs, transient retry handling, deterministic Layer-1 XML validation, and Spike 16's load-bearing deterministic edit guard.

### Deliverables
- [x] Implement `ReScribe.Core.Llm`:
  - `ChatClientFactory`: provider routing (`openai`, `anthropic`, `gemini`, `azure-openai`, `openai-compatible`), explicit opt-in guard (`RS9001` if unconfigured), credentials strictly from env vars.
  - `ResponseSchemas`: portable flat DTOs (`GenerateDocResponse`, `AnalyzeDocResponse`) with `additionalProperties: false`, shallow nesting, no recursion/`oneOf`/`not`.
  - `StructuredOutputInvoker`: native `ChatResponseFormat.ForJsonSchema` + fence-stripped fallback for non-strict local models (up to 2 schema retries), bounded exponential backoff with jitter honoring `Retry-After` on `429`/`5xx`/timeouts (`max_retries = 3`), hard `RS9003` on refusals/truncations/exhaustion.
  - `PromptCatalog`: versioned static system prompts (5-dimension rubric + contrasting C# examples + claim-judgment rules as leading prefix for KV caching), seeded directly from Spike 14 and Spike 16.
- [x] Implement `ReScribe.Core.Analysis`:
  - `Layer1XmlValidator`: `<1 ms` check (`XDocument.Parse`, Roslyn `DocumentationMode.Diagnose`, exact `<param>`/`<typeparam>`, Problem 8 `<returns>`/`<value>`, C# `<see langword="..."/>` allowlist, zero markdown backticks, valid managed element IDs) + **max 1 targeted retry** feeding back exact errors.
  - `DeterministicEditGuard`: reject unknown/unmanaged element IDs; in default `update`, deterministically block any `update_section` / `remove_section` targeting an element ID holding a `Contradicted` claim regardless of LLM classification; allow contract edits only under `--allow-unsafe`.
  - `MemberAnalyzer`: orchestrate single-pass missing-doc generation vs. existing-doc maintenance, cache read/write, and incremental SQLite persistence.

### Validation & Exit Criteria
- [x] Offline xUnit suite with `FakeChatClient` passes covering:
  - Explicit-provider-missing `RS9001`, transient `429`/`503` backoff + `Retry-After`, refusal/truncation `RS9003`, fence-stripped local JSON fallback.
  - Layer-1 XML validator catches malformed tags, invalid `langword` (`0.0`), markdown backticks, bare `Task` `<returns>`, and succeeds on targeted retry #1 (or exits `2` on retry exhaustion).
  - Spike 16 `M06` regression test: LLM misclassifies removing a contradicted `<exception>` as `safe_structural` → `DeterministicEditGuard` blocks edit and emits `RS1001`.
- [x] **Live multi-provider `IChatClient` smoke test** (manual/env-gated check): verified live `GenerateDocResponse` + `AnalyzeDocResponse` end-to-end against local Ollama (`openai-compatible` / `qwen2.5:14b-instruct`), plus HTTP wire-protocol verification for OpenAI, Azure OpenAI, Anthropic, and Gemini (cloud API keys not set in this shell; ready to run live in Phase 6 once keys are exported).

---

## Phase 6: Problem 2 Evaluation Suite & Prompt Tuning

**Goal:** Stand up the permanent Problem 2 claim-based evaluation suite wired directly to production `ReScribe.Core`, establish an untuned baseline, and tune prompts + validate model tiers until all Product Brief §10 quality targets are met.

### Deliverables
- [x] Build `evals/ReScribe.Eval/` invoking production `ReScribe.Core` directly (`ContextPacketBuilder`, `PromptCatalog`, `MemberAnalyzer`, `Layer1XmlValidator`, `DeterministicEditGuard`, `XmlSpanSplicer`, `PostEditVerificationGate`).
- [x] Promote Spike 16's 20 Roslyn-verified cases (`M01`–`M15` `R`/`P`/`F` + `Doc_R`, `U01`–`U02`, `S01`–`S03`) into `evals/cases/<id>/` (`R.cs`, `F.cs`, `P.cs`, `case.toml`).
- [x] Expand corpus to **26 Roslyn-verified cases** (within target 24–30) adding 6 Problem 3 multi-member context scenarios (`C01`–`C06`):
  - Thin wrappers delegating to undocumented private helpers depth 1–3 (`C01_ThinWrapperDepth3`)
  - Explicit interface implementations backed by helpers (`C02_ExplicitInterfaceWithHelper`)
  - Documented-callee contract consumption vs. opaque injected interfaces (`C03_DocumentedCalleeContract`, `C04_OpaqueInjectedCalleePreservation`)
  - Multi-parameter rename + constraint carryover (`C05_MultiParamRenameAndConstraintCarryover`) and `<inheritdoc/>` override specialization (`C06_InheritDocOverrideSpecialization`)
- [x] Add `--extra-cases-dir PATH` support for private/real-world regression cases outside the public repo.
- [x] Report per-run metrics in JSON + Markdown: bug-copy rate (`F`), finding precision & recall, refactor silence (`P`), baseline silence (`R`), unverifiable preservation (`U`), safe-edit & idempotence pass rate (`S`), claim coverage & claims per 100 doc tokens, deterministic XML validity, optional downstream Roslyn black-box test defect catch rate, token usage, and latency.

### Prompt Tuning & Validation Protocol (Brief §10)
1. [x] **Run untuned baseline first** (mandatory per Brief §10 before editing any prompt) and saved baseline report (`evals/results/baseline-untuned-gpt-5.4-mini-report.{md,json}`).
2. [x] **Iterative prompt tuning** (`prompt-v1` → `prompt-v2` → `prompt-v3`) plus non-overfitting context/guard fixes (`ContextPacketBuilder` initializing-constructor & `<inheritdoc/>` visibility, `ResponseSchemas` evidence-before-judgment ordering, `DeterministicEditGuard` canonical no-op filter), meeting every Brief §10 target on `gpt-5.4-mini` (0.0% bug-copy, 94.7–100% precision, 94.7% recall, 100% refactor silence, 0% invalid XML, 100% safe-edit/idempotence) and achieving 83/83 (100%) on `gpt-5.4` (87.2% claim coverage, 84.2% black-box defect catch):
   - **Bug-copy rate on `F`:** ≤ 5% → **0.0% (0/19)**
   - **Behavioral-finding precision:** ≥ 90% → **94.7–100.0%**
   - **Refactor silence on `P`:** ≥ 95% → **100.0% (19/19)**
   - **Structurally invalid XML emitted:** 0% → **0.0% (0/23)**
   - **Safe additive/rename edits & idempotence (`S`):** 100% → **100.0% (4/4 pass, 4/4 idem)**
   - **Generated doc quality:** 74.6–87.2% claim coverage, 0 filler, up to 84.2% (16/19) downstream Roslyn black-box defect catch rate.
3. [x] **Model-tier capability benchmark:** Benchmarked across cloud (`gpt-5.4`, `gpt-5.4-mini`, `gpt-5.4-nano`) and local Ollama (`qwen2.5:14b-instruct` on RTX 4090) and documented the empirical V1 minimum capable model bar in [evals/results/phase6-benchmark-summary.md](evals/results/phase6-benchmark-summary.md).

---

## Phase 7: Review Workflow, Reporting, Telemetry, & Review Skill

**Goal:** Deliver the complete developer and coding-agent user experience — stable IDs, committed affirmations, structured JSON reporting, local supervision stats, clean interruption handling, and the `rescribe-review` agent skill.

### Deliverables
- [x] Implement `ReScribe.Core.Analysis.FindingIdGenerator`: `f-` + first 8 lowercase hex chars of `SHA256(memberDocId + "\0" + normalizedClaimText)` (12-char extension on in-run collision).
- [x] Implement `ReScribe.Core.Affirmations.AffirmationsStore`:
  - `.rescribe/affirmations.toml` anchored beside `rescribe.toml` (or workspace/solution root), created only on first `accept`.
  - TOML `schema_version = 1`, `[[affirmation]]` sorted ordinally by `(member, claim)`, no volatile fields, exact `(member, normalizedClaim, code_hash)` matching, expired `reason` injection into context packets, and dead-member pruning on `update`.
- [x] Implement `AcceptRunner`, `CleanRunner` (`clean` preserves stats; `clean --all` wipes all), and `StatsRunner` (`rescribe stats` including hand-edit-without-code-change tracking).
- [x] Implement `ReScribe.Cli.Rendering`:
  - `ConciseRenderer` (MSBuild single-line `path(line,col): RS1001 [f-9a3c1e4b]: ...`), `FullRenderer`, and source-generated `JsonRenderer` (`schema_version: 1` envelope).
  - Strict stdout/stderr isolation + TTY-aware `StderrProgressReporter` (`--no-progress`, `--color`, `-q`, `-v`).
  - Strict exit-code precedence (`2 > 1 > 0`; `--exit-zero` never suppresses `2`).
  - Graceful `SIGINT`/`SIGTERM` cancellation flushing valid JSON (`"complete": false`, `RS9003`, exit `2`) without partial file writes.
- [x] Bundle `rescribe-review` `SKILL.md` (with `rescribe_version` frontmatter and strict "never auto-resolve without developer decision" guardrail) + implement `rescribe install-skill [--project | --path DIR]` + one-line interactive stderr hint when `update` exits `1` and no skill is installed.

### Validation & Exit Criteria
- [x] Full `tests/ReScribe.Cli.Test/` integration suite passes covering:
  - `check` vs. `update` vs. `update --allow-unsafe` exit codes and `--exit-zero` precedence (including mixed findings + operational error → exit `2`).
  - Valid `schema_version: 1` JSON on zero findings, findings present, and mid-run provider failure / cancellation (`"complete": false`, exit `2`), with zero log contamination on stdout.
  - Full `update` → `RS1001 [f-...]` → `accept --reason ...` → suppressed `check` → code edit expiry (with `reason` passed to `FakeChatClient`) → member deletion pruning lifecycle.
  - `clean` vs. `clean --all`, `stats` hand-edit detection accuracy, and `install-skill` (default, `--project`, `--path`, conflict error when both passed, version-overwrite update).

---

## Phase 8: Dogfooding ReScribe on ReScribe

**Goal:** Prove ReScribe in real daily workflows on its own codebase and capture any real-world edge cases back into tests and the evaluation suite.

### Deliverables
- [x] Add a repo [rescribe.toml](rescribe.toml) (configured for `anthropic` / `claude-haiku-5-5` for both dogfooding and day-to-day maintenance, excluding `spikes/`, `evals/`, and `tests/`) and run initial cold onboarding across `src/ReScribe.Core` and `src/ReScribe.Cli` (73 files, 1,753 edits applied, 0 errors).
- [x] Exercise the full human review loop end-to-end via `rescribe install-skill` + `rescribe-review`, resolving all surfaced `RS1001` findings via code edit, doc edit, `simplify_comment`, or `rescribe accept`.
- [x] Wire a Git pre-commit hook ([.githooks/pre-commit](.githooks/pre-commit) running `rescribe update --force-exclude` on staged `.cs` files) and a CI verification workflow ([.github/workflows/ci.yml](.github/workflows/ci.yml) running `dotnet test` + `rescribe check --output-format json`).
- [x] **Real-world regression loop:** Fixed and added xUnit regression tests for live dogfooding catches (`rescribe auth` isolated credentials store, Anthropic deprecated `temperature` removal, Anthropic `anyOf` JSON schema + null-field validation, stray trailing closing-tag stripping in `WriteTimeNormalizer`/`Layer1XmlValidator`, `install-skill` auto-detection for `.claude`/`.cursor`/`.codex`, Anthropic `max_tokens = 16384` with `4096` legacy fallback, `prompt-v5` contract-worthiness calibration, post-edit analysis cache seeding, `rescribe verify`, `--staged` scoping, and `rescribe-review` `simplify_comment` + progress headers) plus a 3× local pipeline performance pass.

### Validation & Exit Criteria
- [x] `rescribe check` exits `0` across `src/ReScribe.Core` and `src/ReScribe.Cli` after resolving/affirming all `RS1001` review items.
- [x] Warm file-scoped pre-commit hook run on ReScribe completes comfortably within Strategy B+'s latency budget (`2.05s` on a 52-member file) with zero manual intervention on safe edits.
- [x] `dotnet test` passes 100% (`180/180`) across `ReScribe.Core.Test` and `ReScribe.Cli.Test` with zero build warnings.

---

## Phase 9: Documentation, README, & Onboarding Experience

**Goal:** Make ReScribe immediately understandable, trustworthy, and effortless to adopt for other `.NET` developers and coding agents.

### Deliverables
- [x] Author a concise, practical root [README.md](README.md) covering:
  - What ReScribe does (and does not do) — concise value proposition and safety model.
  - Installation (`dotnet tool install -g ReScribe` and local manifest `dotnet tool install --local ReScribe`).
  - 3-minute quickstart (`rescribe.toml`, `ANTHROPIC_API_KEY` env var setup, onboarding and daily maintenance with `claude-haiku-5-5`, plus `gpt-5.4-mini` / `gpt-5.4` alternatives).
  - Empirical model-tier guidance from Phase 6 (cloud mid-tier floor, frontier onboarding, local Ollama tradeoffs).
  - Configuration reference (`rescribe.toml`, `.editorconfig`, CLI precedence, `--show-settings`, `--show-files`).
  - Review & automation workflows (`rescribe install-skill`, `rescribe accept` + `.rescribe/affirmations.toml`, `rescribe stats`, `rescribe clean`, pre-commit hooks, and GitHub Actions CI example).
- [x] Audit CLI `--help` descriptions, operational error messages (`RS9001`–`RS9004`), and bundled `rescribe-review` `SKILL.md` for clarity and actionable next steps.
- [x] Walk through a clean fresh-repo onboarding following only [README.md](README.md) to catch any missing prerequisite or rough edge.

### Validation & Exit Criteria
- [x] Every command, flag, config key, and example in [README.md](README.md) is verified against the live CLI.
- [x] Fresh-user walkthrough succeeds from scratch without consulting internal design docs.

---

## Phase 10: Packaging, NuGet Publishing, & V1 Release

**Goal:** Package ReScribe as a clean `.NET` tool, verify local and global installation end-to-end, and publish the V1 release to NuGet.

### Deliverables
- [ ] Finalize [src/ReScribe.Cli/ReScribe.Cli.csproj](src/ReScribe.Cli/ReScribe.Cli.csproj) NuGet packaging metadata (V1 release version, MIT license, `README.md`, repository URL, tags, release notes, bundled `SKILL.md`, zero unwanted dependencies).
- [ ] Run `dotnet pack src/ReScribe.Cli -c Release` and inspect the resulting `ReScribe.<version>.nupkg` contents.
- [ ] Smoke-test both local manifest install (`dotnet tool install --local --add-source ... ReScribe` → `dotnet rescribe check`) and global install (`dotnet tool install -g --add-source ... ReScribe` → `rescribe check`) in a clean temporary `.NET` repository.
- [ ] Run final pre-release verification across `dotnet test` and `evals/ReScribe.Eval` on the release commit.
- [ ] Publish `ReScribe.<version>.nupkg` to NuGet (`nuget.org`), tag the V1 Git release, and verify live installation from `nuget.org`.

### Validation & Exit Criteria
- [ ] `dotnet test` passes 100% across `ReScribe.Core.Test` and `ReScribe.Cli.Test`.
- [ ] Final `evals/ReScribe.Eval` run passes all Brief §10 targets on the V1 release commit.
- [ ] Packed `.nupkg` installs and executes cleanly via both `rescribe` and `dotnet rescribe` (local & global).
- [ ] V1 package is live on NuGet and installs cleanly in a fresh environment.
