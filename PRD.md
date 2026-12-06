# ReScribe V1 — Product Requirements Document (PRD)

**Version:** 1.0  
**Date:** 2026-12-05  
**Status:** Ready for Implementation Planning  
**License:** MIT ([LICENSE](LICENSE))  
**Target Platform:** `.NET 11.0` (`net11.0`, C# 15, Roslyn `5.12.0`)

## Authoritative Reference Documents

This PRD synthesizes the product intent, external interface contract, and empirically validated architecture into buildable V1 requirements. Supporting details live in:

- **Product Brief:** [rescribe-product-brief.md](rescribe-product-brief.md)
- **CLI Specification:** [cli-specification.md](cli-specification.md)
- **V1 Quality Rubric:** [research/spike-14-quality-rubric.md](research/spike-14-quality-rubric.md)
- **Hard Problems & Design Log (Problems 1–17):** [research/hard_problems.md](research/hard_problems.md)
- **Empirical Spike & Spec Decision Memos:**
  - Canonicalization & hashing: [research/spike-13-decision-memo.md](research/spike-13-decision-memo.md)
  - Quality rubric & generation pipeline: [research/spike-14-decision-memo.md](research/spike-14-decision-memo.md)
  - Maintenance loop, safe edits, & verifier drop: [research/spike-16-decision-memo.md](research/spike-16-decision-memo.md)
  - `.NET 11` `MSBuildWorkspace` `.slnx` loading & latency: [research/spike-17-decision-memo.md](research/spike-17-decision-memo.md)
  - Final V1 specification decisions: [research/v1-spec-decisions-memo.md](research/v1-spec-decisions-memo.md)

---

## 1. Executive Summary & V1 Goal

ReScribe is an open-source `.NET` developer CLI that uses LLMs to generate and maintain concise, trustworthy C# XML documentation comments as code evolves. It targets two primary outcomes:

1. **Eliminate routine documentation effort** so developers rarely write, update, or manually police XML doc comments.
2. **Improve AI coding and black-box testing effectiveness** by giving coding agents accurate, implementation-independent behavioral contracts without forcing them to inspect method bodies.

**Core V1 Product Bet:** ReScribe separates **safe changes** (generating missing docs, adding non-conflicting material claims, deterministic structural/policy cleanup) — which `update` applies unattended — from **contract changes** (modifying, weakening, narrowing, or removing any existing behavioral claim) — which ReScribe never applies unattended unless `--allow-unsafe` is explicitly passed. Contract conflicts are surfaced with evidence, a recommendation, and a deterministic finding ID so a human resolves them quickly (typically through a coding agent using the `rescribe-review` skill).

**Target Audience:** First and foremost its creator (an AI-assisted .NET developer) and coding agents acting as first-class CLI users. Secondary users (other AI-assisted .NET developers) benefit from standard `.NET` conventions without expanding V1 scope for speculative enterprise or library-author features.

---

## 2. V1 Scope & Explicit Non-Goals

### In Scope (V1)
- Separate `check` (read-only verification) and `update` (safe automated edits + review reporting) commands, plus `accept`, `clean`, `stats`, `install-skill`, and `help`.
- Semantic generation and claim-based maintenance for 5 XML sections (`summary`, `param`, `returns`, `typeparam`, `value`) and deterministic `remove`/`ignore` support for 4 more (`exception`, `remarks`, `example`, `seealso`).
- Layered configuration (`defaults < rescribe.toml < .editorconfig < CLI`) with full provenance inspection (`--show-settings`) and `.gitignore`-style exclusion globs (`--show-files`).
- Out-of-process Roslyn `MSBuildWorkspace` loading (`.slnx`, `.sln`, `.csproj`) using Strategy B+ (owning-project closure for file-scoped runs).
- Deterministic Roslyn semantic context selection, canonical token-stream/XML hashing, exact-packet SQLite caching (`.rescribe/cache/`), committed affirmations (`.rescribe/affirmations.toml`), and local supervision metrics (`rescribe stats`).
- Single-pass LLM analysis via `Microsoft.Extensions.AI` (`IChatClient`) with portable strict JSON structured outputs, deterministic Layer-1 XML validation (max 1 targeted retry), and a hard deterministic Roslyn edit guard + byte/token preservation gate.
- Agent Skills-standard `rescribe-review` skill installed explicitly via `rescribe install-skill`.
- NuGet `.NET` global/local tool packaging (`ReScribe` / `rescribe`).
- In-repo Problem 2 claim-based evaluation suite (`evals/ReScribe.Eval/`, delivered before prompt tuning).

### Explicitly Out of Scope / Rejected for V1
| Capability | Disposition | Basis |
|---|---|---|
| Runtime LLM judge + bounded regen loop (Pipeline C) | Rejected | Spike 14: cheap judge degraded quality (18.5% precision); same-tier judge had 0% omission recall at 3.3× tokens |
| Second-stage contradiction verifier | Rejected | Spike 16: 0 FP removed, −6.6pp recall on `M06`, +1s latency |
| `Microsoft.Build.Locator` in CLI host | Rejected | Spike 17: triggers `MSBL001`; Roslyn `5.12` `BuildHost-netcore` bundles its own |
| Persistent Roslyn dependency graph / background daemon | Deferred (V2) | Spike 17: Strategy B+ warm floor is ~1.9–2.5s flat regardless of solution size |
| Git staging, `--staged`, `--stage`, or Git history diffs | Out of scope | Delegated to hook managers (`lefthook`, `pre-commit`); analysis is current-state only |
| `check --fix`, interactive review TUI, `update --diff` | Replaced | Replaced by `update`, `rescribe-review` skill, and VCS diffs |
| Finding severity tiers / per-rule suppression system | Deferred | Flat findings (`1`) vs. operational failures (`2`); stable `RSxxxx` codes reserved |
| Semantic analysis of `exception`, `remarks`, `example`, `seealso` | Deferred | Deterministic `remove`/`ignore` only in V1 |
| User-level global config (`~/.config/rescribe`) & `RESCRIBE_*` env overrides | Out of scope | Prevents local-vs-CI drift; env vars are for credentials only |
| IDE extensions, Roslyn analyzers, MCP servers, non-C# languages, test generation | Out of scope | Standard CLI + MSBuild/JSON diagnostics + `rescribe-review` skill |

---

## 3. System Architecture & Repository Layout

### End-to-End Execution Pipeline

```mermaid
flowchart TD
    A["CLI & Layered Config<br/>(defaults &lt; rescribe.toml &lt; .editorconfig &lt; CLI)"] --> B["File Discovery & Exclusions<br/>(.gitignore + exclude globs)"]
    B --> C["Roslyn Workspace Loader (Strategy B+)<br/>(pre-check project.assets.json, single BuildHost)"]
    C --> D["Target Discovery & Deterministic Checks<br/>(visibility, applicability, inheritdoc, partials, malformed XML)"]
    D --> E["Dependency Ordering<br/>(bottom-up SCC topo-sort on update; parallel on check)"]
    E --> F["Context Packet Builder & Canonical Hash<br/>(Problem 3 BFS depth 3 / 4K-6K; Problem 13 SHA-256)"]
    F --> G{"SQLite Cache &<br/>Affirmations Lookup"}
    G -- "Cache Hit" --> I["Deterministic Edit Guard &<br/>Post-Edit Verification Gate"]
    G -- "Cache Miss" --> H["Single-Pass LLM via IChatClient<br/>(1 member/call, flat JSON schema, max 1 XML retry)"]
    H --> I
    I --> J["Span-Splicing Roslyn Editor & Atomic File Write<br/>(update only; byte-identical outside owned spans)"]
    J --> K["Output & Exit Code<br/>(concise/full/json stdout, logs stderr, 2 &gt; 1 &gt; 0)"]
```

### Target Repository & Project Layout

Building on the existing [ReScribe.slnx](ReScribe.slnx) and [Directory.Build.props](Directory.Build.props) (`net11.0`, `LangVersion 15.0`, nullable enabled):

- `src/ReScribe.Core/` — Core library: configuration & EditorConfig resolution, workspace loading, Roslyn applicability/inheritance/partials, Problem 3 packet builder, Problem 13 canonicalizer, SQLite cache & affirmations store, `IChatClient` adapter & structured-output validator, Roslyn span-splicing editor, and reporting models.
- `src/ReScribe.Cli/` — `.NET` tool executable (`PackAsTool=true`, `PackageId=ReScribe`, `ToolCommandName=rescribe`), command parsing, terminal/JSON rendering, progress/stderr logging, and bundled `rescribe-review` `SKILL.md` asset.
- `tests/ReScribe.Core.Test/` — xUnit unit, invariant, and differential test suite covering `ReScribe.Core` (including deterministic fake `IChatClient` tests).
- `tests/ReScribe.Cli.Test/` — xUnit CLI integration tests covering commands, exit codes, JSON schema validity, `--show-settings`, `--show-files`, `accept`, `clean`, `stats`, and `install-skill`.
- `evals/ReScribe.Eval/` — Claim-based LLM evaluation runner (excluded from `dotnet test`, invoked via `dotnet run --project evals/ReScribe.Eval`), seeded from Spike 16's 20 verified cases in `evals/cases/<id>/` with `--extra-cases-dir PATH` support.

---

## 4. Functional Requirements

### FR-1: CLI Surface, Commands, and Exit-Code Precedence
*Reference: [cli-specification.md](cli-specification.md) §2, §10, §11, §14*

- **Commands:**
  - `rescribe check [PATHS...] [OPTIONS]` — Read-only verification; never modifies source files (may update SQLite cache unless `--no-cache`). Reports contradicted claims (`RS1xxx`) and structural/policy violations (`RS2xxx`); omissions are not `check` findings.
  - `rescribe update [PATHS...] [OPTIONS]` — Applies safe changes unattended (generating missing docs, adding supported non-conflicting material claims, deterministic policy/structural cleanup, applying `<inheritdoc/>` where unambiguous). Withholds contract changes and reports them for review unless `--allow-unsafe` is passed (in which case every applied contract change is explicitly listed).
  - `rescribe accept <FINDING-ID>... [--reason TEXT]` — Resolves each `f-<8hex>` finding ID from recent SQLite findings and writes/updates `.rescribe/affirmations.toml`. Exits `2` if an ID is unknown or stale.
  - `rescribe clean [--all] [--cache-dir PATH]` — Clears cached analysis entries in SQLite while preserving local usage statistics (`--all` also wipes usage statistics).
  - `rescribe stats [--output-format json] [--cache-dir PATH]` — Displays local supervision and cache usage statistics from SQLite.
  - `rescribe install-skill [--project] [--path DIR]` — Installs or updates the bundled `rescribe-review` `SKILL.md`.
  - `rescribe help` / `-h` / `--help`, `--version`.
- **Exit-code precedence (strict):**
  - **`2`** (operational, configuration, workspace/restore, provider, or post-edit verification failure) **always wins over `1`** and is **never** suppressed by `--exit-zero`.
  - **`1`** when `complete == true` and any findings (`check`) or unresolved review items (`update`) remain (suppressed to `0` by `--exit-zero`).
  - **`0`** when `complete == true` and no blocking issues remain (applying safe edits on `update` exits `0`).

### FR-2: Layered Configuration, Exclusions, and Inspection
*Reference: [cli-specification.md](cli-specification.md) §3, §5.5, §6*

- **Four-layer ascending precedence (per-setting, per-file):** Built-in defaults < closest single `rescribe.toml` (no parent TOML cascade; overridable via `--config PATH`) < cascading `.editorconfig` (standard upward walk to `root = true`, parent→child, top→bottom, supporting `unset` and `rescribe_section_all` reset at block application point) < CLI flags. `--isolated` ignores discovered config files.
- **`rescribe.toml` schema:**
  - Top-level: `min_visibility` (default `"internal"`), `exclude` (array of globs), `output_format` (`"concise" | "full" | "json"`, default `"concise"`), `cache_dir` (default `".rescribe/cache"`).
  - `[llm]`: `provider` (`openai | anthropic | gemini | azure-openai | openai-compatible`), `model`, optional `endpoint`, optional `api_key_env`, optional `concurrency` (default `6`), `max_retries` (default `3`), `timeout_seconds` (default `60`).
  - `[sections]`: `all` plus any of the 9 named V1 selectors.
  - Unknown keys, conflicting explicit CLI section assignments (`--require summary --ignore summary`), or unsupported effective section/policy combinations fail fast with `RS9001` and exit `2`.
- **Environment variables:** Credentials only (provider standard env var or `api_key_env`). No `~/.config/rescribe/` and no general `RESCRIBE_*` overrides in V1. CLI allows `--provider` and `--model` overrides.
- **Exclusion globs:** Default discovery respects `.gitignore` and excludes `bin/`, `obj/`, and auto-generated files (`*.g.cs`, `*.Designer.cs`, `<auto-generated>` headers, and `[GeneratedCode]` declared on the file's own syntax tree). `exclude` and `--exclude GLOB` use `.gitignore`-style glob syntax (unanchored without `/`, root-anchored with `/`, `/` normalized cross-platform, purely subtractive with no `!` re-inclusion); CLI `--exclude` appends to TOML `exclude`. `--force-exclude` applies exclusions to explicitly passed paths.
- **Inspection:** `--show-files` prints selected files without analysis; `--show-settings` prints effective per-file settings with exact provenance (`[default]`, `[rescribe.toml:line]`, `[.editorconfig:line]`, `[cli]`) without exposing secrets.

### FR-3: Workspace Discovery & Roslyn Loading (Strategy B+)
*Reference: [cli-specification.md](cli-specification.md) §3; [research/spike-17-decision-memo.md](research/spike-17-decision-memo.md)*

- Support `.slnx`, `.sln`, and `.csproj` as first-class inputs using `Microsoft.CodeAnalysis.Workspaces.MSBuild` (`5.12.0+`) **without** referencing `Microsoft.Build.Locator`.
- **Discovery:** Explicit `--project` or workspace file path loads directly. For `.cs` files, directories, or no paths, walk upward to the nearest `.slnx`/`.sln` (or `.csproj` if none); multiple candidates at the same level fail with `RS9002` and exit `2`.
- **Strategy B+ (file-scoped runs):** Cheaply scan the nearest `.slnx`/`.sln` + member `.csproj` XML (~6 ms, no MSBuild) to resolve owning project(s) and detect linked-file multi-project ambiguity early (exit `2` listing candidates, requiring `--project`). Open 1 owning project via `OpenProjectAsync`, or 2+ owning projects via a temporary subset `.slnx` passed to `OpenSolutionAsync` (single `BuildHost`). Fall back to full solution only if dynamic MSBuild `<Compile>` rules leave a file unmatched. Solution/directory/no-path runs load the solution directly.
- **Mandatory Roslyn 5.12 / `.NET 11` guards:**
  1. Never auto-run `dotnet restore`. Perform a `<1 ms` deterministic pre-check for `obj/project.assets.json` across the target transitive `<ProjectReference>` closure before invoking MSBuild; abort with actionable `RS9002` + exit `2` if missing.
  2. Never pass a global `TargetFramework` property to a multi-project solution. Deduplicate multi-targeted `Project` entries by `Project.FilePath` selecting the highest TFM deterministically (logged at `-v`).
  3. Restrict `[GeneratedCode]` exclusion strictly to `attr.ApplicationSyntaxReference?.SyntaxTree == tree` so hand-written `partial` types using source generators remain editable.
  4. Pair `WorkspaceFailed` with actual target-project health verification (restore assets, documents, metadata references) so benign `.NET 11` SDK warnings mapped to `WorkspaceDiagnosticKind.Failure` do not abort valid runs. Unrelated broken projects in a solution are ignored on file-scoped runs and warned on stderr during full-solution runs.

### FR-4: Member Visibility, Section Policies, Applicability, `<inheritdoc/>`, & Partials
*Reference: [cli-specification.md](cli-specification.md) §4, §5*

- **Effective visibility (`--min-visibility <public|internal|private>`, default `internal`):** Walk full containing-type chain. Explicit interface implementations inherit the effective visibility of the implemented interface rather than `private`.
- **Closed 9-tag V1 section matrix:**
  - Semantic (`required | optional | remove | ignore`): `summary` (`required`), `param` (`required`), `returns` (`required`), `typeparam` (`required`), `value` (`optional`).
  - Deterministic only (`remove | ignore`): `exception`, `remarks`, `example`, `seealso` (all default `ignore`).
  - Unknown/custom top-level XML tags (e.g., `<response>`, `<permission>`, `<note>`) are always preserved untouched and never matched by `all`.
  - Structural directives (`<inheritdoc>`, `<include>`) are never configurable/removable via section policies or `all`. `<include>` is preserved untouched as externally supplied documentation (never triggers missing-`<summary>` findings).
- **Deterministic Roslyn applicability:**
  - `summary`: all in-scope types/members.
  - `param`: methods, constructors, delegates, indexers, primary-constructor/record types with parameters.
  - `typeparam`: types, methods, delegates declaring type parameters.
  - `value`: properties and indexers (never `returns`).
  - `returns`: non-`void` methods and delegates, **excluding bare `Task` and `ValueTask`** (`Task<T>` and `ValueTask<T>` require `returns` describing `T`).
- **Conservative `<inheritdoc/>`:** Emit `<inheritdoc/>` on `update` when an override/interface implementation has exactly one resolvable target and does not materially alter its contract. Report `RS2005` on multiple plausible interface targets; report `RS2006` on broken `cref`, cycles, or undocumented in-solution targets (valid external metadata symbols without local XML files pass). Map inherited `param`/`typeparam` by ordinal; local tags override corresponding inherited tags.
- **Single canonical partial owner:** Partial members follow C# compiler precedence (implementing half wins if both documented; when adding missing docs, write to defining half if writable, else implementing half if defining half is source-generated). Partial types allow one canonical documented part; duplicate `<summary>` blocks emit `RS2007`.

### FR-5: Deterministic Semantic Context Packet Builder
*Reference: [cli-specification.md](cli-specification.md) §7.1; [research/hard_problems.md](research/hard_problems.md) Problem 3*

For each target member, construct a deterministic context packet purely from Roslyn symbol relationships (no text search, embeddings, callers, tests, or model-requested expansion):

- **Always included:**
  - Target member declaration, full body (never truncated), existing documentation with Roslyn-assigned element IDs (`E0`, `E1`, ...) for managed sections (`ignore` sections excluded from editable IDs), and Roslyn's deterministic structural findings for that member (missing/orphaned `<param>`, missing/forbidden `<returns>`, etc. — mandatory per Spike 16).
  - Containing type signature header (modifiers, attributes, base types, generic constraints) + only the fields and properties referenced by the target member.
  - Inherited base/interface documentation (with ordinal parameter remapping).
  - If an expired affirmation exists for this member, its recorded `reason` as context.
- **Callee & reference expansion (BFS, max depth = 3, deterministic tie-break by DocId, exact Roslyn-resolved overload only):**
  - Documented callee: declaration + documentation (not body).
  - Undocumented in-solution callee (including custom-logic computed property accessors and method-group targets): body, recursively up to depth 3.
  - Auto-properties: declaration + initializer only.
  - Source-generated callees (`*.g.cs` / `[GeneratedCode]`): declaration + attributes + any doc comment only (never `.g.cs` body).
  - External metadata, injected interfaces, virtual dispatch, or invoked delegate parameters/fields/events: declaration + any available doc only (inline lambdas remain part of member body).
- **Token budget:** 4,000-token soft target / 6,000-token hard cap (excluding system prompt; no user-facing knobs in V1). Optional callee expansions dropped for budget emit `[omitted for context budget]` so dependent claims evaluate as `Unverifiable`.

### FR-6: Canonicalization, Exact-Packet Caching, Affirmations, & Usage Signals
*Reference: [cli-specification.md](cli-specification.md) §7.4, §8; [research/spike-13-decision-memo.md](research/spike-13-decision-memo.md)*

- **Code canonicalizer:** Stream length-prefixed `(SyntaxKind, byteLength, utf8Payload)` directly from `MemberDeclarationSyntax.DescendantTokens(descendIntoTrivia: false)` into SHA-256 (`IncrementalHash`), prefixed by `LanguageVersion`, sorted `PreprocessorSymbolNames`, and active enclosing `#nullable`/`#if`/`#pragma` directives; include inline non-`#region` directives; skip leading XML doc trivia. Normalize multi-line raw strings and `InterpolatedStringTextToken` via `token.ValueText` (`\r\n` → `\n`), raw interpolated delimiters via `token.Text.Trim()`, and verbatim strings via `\r\n` → `\n` only. Exclude ordinary `//`/`/* */` comments from affirmation hashes (match packet inclusion for LLM cache keys).
- **XML canonicalizer:** Strip exterior indentation and `///` or `/** * */` prefixes (plus at most one space), wrap in `<doc>...</doc>`, parse via `XmlReader` (`DtdProcessing.Prohibit`) into `XDocument` (`LoadOptions.PreserveWhitespace`), sort attributes lexicographically, normalize empty tags/entities, collapse prose whitespace outside `<code>`/`<c>`/`xml:space="preserve"` while preserving inline adjacency spaces and verbatim code indentation. On `XmlException`, emit a `MALFORMED:`-prefixed line-trimmed fallback.
- **Two distinct SHA-256 hashes:**
  - **LLM cache key** (SQLite): canonical target code + XML doc + sorted dependency context + parse options + effective per-target policy + prompt/schema/extractor version + model identity (provider, model, generation params).
  - **Affirmation code hash** (`.rescribe/affirmations.toml`): canonical target code + sorted dependency context + parse options only (unaffected by model/prompt/config upgrades).
- **Local SQLite cache (`.rescribe/cache/cache.db`):** Created automatically on demand alongside a self-ignoring `.rescribe/cache/.gitignore` containing `*`. Persists member analysis results incrementally as each member completes (enabling automatic restart recovery without `--resume`), recent findings for `rescribe accept`, and local usage signals (runs, cache hits, review items, accepted affirmations, subsequent manual edits to ReScribe-generated docs on unchanged code) surfaced via `rescribe stats`.
- **Committed affirmations (`.rescribe/affirmations.toml`):** Anchored beside `rescribe.toml` (or workspace/solution root), created on first `accept`, TOML `schema_version = 1`, `[[affirmation]]` sorted by `(member, claim)` with `member`, `claim`, `code_hash`, and optional `reason` (no volatile fields). Valid affirmations suppress matching findings; expiry triggers fresh evaluation with `reason` as context; `update` prunes deleted members.
- **Analysis ordering:** `update` processes in-scope targets bottom-up by topological sort of call-graph SCCs (breaking cycles deterministically by DocId) so callee doc updates are immediately visible to callers in the same pass; `check` runs targets in parallel.

### FR-7: LLM Provider Layer & Structured-Output Contract
*Reference: [cli-specification.md](cli-specification.md) §6.7, §9, §10; [research/hard_problems.md](research/hard_problems.md) Problems 9 & 12*

- Use `Microsoft.Extensions.AI` (`IChatClient`) supporting OpenAI, Azure OpenAI, Anthropic, Google Gemini, and local OpenAI-compatible/Ollama endpoints.
- **Explicit provider opt-in:** Never transmit source code without an explicitly configured provider; fail immediately with `RS9001` and exit `2` if unconfigured.
- **One member per request** with bounded concurrency (default `6`, configurable in `[llm].concurrency`, honoring bottom-up SCC ordering on `update`). Structure prompts with static instructions/rubric/examples first and variable member context last for opportunistic provider KV prefix caching.
- **Portable flat JSON schema:** Basic types, enums, arrays, explicit nullable fields, `additionalProperties: false`, shallow nesting, no recursion or `oneOf`/`not`. Prefer native `json_schema` structured outputs; fall back to fence-stripped JSON parsing with 1–2 schema validation retries for non-strict local providers.
- **Hard failure handling:** Transient provider errors (`429`, `5xx`, timeouts) use bounded exponential backoff with jitter honoring `Retry-After` (default max 3 attempts). Refusals, `max_tokens` truncations, invalid element/parameter IDs, or exhausted retries fail with `RS9003` and exit `2` — never silent success.

### FR-8: Single-Pass Analysis, Quality Rubric, & Hard Deterministic Edit Guard
*Reference: [research/spike-14-quality-rubric.md](research/spike-14-quality-rubric.md); [research/spike-14-decision-memo.md](research/spike-14-decision-memo.md); [research/spike-16-decision-memo.md](research/spike-16-decision-memo.md)*

- **No runtime LLM judge/regen loop (Spike 14) and no second-stage contradiction verifier (Spike 16).**
- **Missing-doc generation (Pipeline A + Deterministic Gate):** Single-pass structured prompt embedding the 5 binary quality rubric dimensions (`no_impl_leakage`, `no_filler`, `evidence_grounded`, `testable_contract`, `csharp_xml_conventions`) plus contrasting good/bad C# examples. When behavior is opaque/partially visible, emit a minimal high-level description supported by visible evidence and omit unverifiable claims. If a member's name/signature disagrees with its body on a detail, omit that detail.
- **Existing-doc maintenance (Spike 16 V0):** Single-pass structured prompt receives the member's context packet, managed element IDs (`E0`, `E1`, ...), and Roslyn's deterministic structural findings. It decomposes existing managed documentation (plus inherited claims) into atomic claims judged `Supported`, `Contradicted`, or `Unverifiable`, and proposes typed element-ID edits (`add_section`, `update_section`, `remove_section`) classified as `safe_additive`, `safe_structural`, or `contract_change`.
  - When an orphaned `<param>` exists alongside an undocumented parameter (possible rename), include the orphaned comment as context so behavioral constraints carry forward if supported or report `RS1001` if contradicted.
- **Mandatory Deterministic Layer-1 Validator (max 1 targeted retry on failure):**
  - `XDocument` parse + Roslyn `DocumentationMode.Diagnose` (zero new `CS1570`–`CS1573` or syntax diagnostics).
  - Exact `<param>`/`<typeparam>` name matching (no missing/extra/duplicate/empty tags).
  - Problem 8 `<returns>` applicability rules (forbidden on `void`, bare `Task`/`ValueTask`, properties, indexers, constructors).
  - Valid C# `<see langword="..."/>` keyword allowlist and zero markdown backticks.
  - Optional zero-false-positive hygiene check rejecting literal `private` field/helper names in generated text.
- **Mandatory Hard Deterministic Edit Guard (Spike 16):** Regardless of how the LLM tags a proposed edit, **deterministically block** any edit during standard `update` (without `--allow-unsafe`) that modifies or removes an element ID holding a `Contradicted` claim, or targets an `ignore`-policy or unknown element ID. All blocked contract edits become `RS1001` review findings with `finding_id`, `claim`, `observed_behavior`, `evidence`, and `recommendation` (`likely_intentional_change | likely_defect | uncertain`).
- **Idempotence invariant:** Running `update` or `check` again on unchanged code and docs produces 0 edits and 0 new findings.

### FR-9: Safe Minimal Roslyn XML Editor & Write-Time Normalization
*Reference: [cli-specification.md](cli-specification.md) §5.4, §7.2; [research/hard_problems.md](research/hard_problems.md) Problems 7 & 15*

- Deterministic Roslyn editor owns all file bytes; LLM never emits raw diffs or `///` prefixes.
- **Minimal span splicing:** Splice only approved managed XML spans matching host declaration indentation (spaces/tabs), `///` prefix style, and line endings (`\r\n`/`\n`). Never run whole-document `Formatter` or CSharpier passes, and never reformat untouched/ignored sections.
- **Write-time normalization (emitted/edited spans only):** Strip accidentally leaked `///` prefixes or markdown fences, trim trailing spaces, emit bare `///` for blank lines, preserve whitespace verbatim inside `<code>`/`<c>`, emit self-closing `<see .../>`/`<paramref .../>`/`<inheritdoc/>`. Order brand-new doc blocks canonically (`<summary>` → `<typeparam>` → `<param>` → `<returns>`/`<value>` → `<exception>` → `<remarks>`); when splicing into an existing block, insert new `<param>`/`<typeparam>`/`<returns>` sections in their natural canonical position without moving untouched siblings (per Spike 16 §4.4 note).
- **Malformed existing XML (`RS2004`):** Never edit or auto-repair; leave untouched and report finding (exit `1`).
- **Hard post-edit verification gate (per file, before atomic temp+replace write):** Abort the file write with `RS9004` and exit `2` unless:
  1. Every byte outside approved owned XML spans is byte-identical.
  2. Reparsing with identical parse options produces identical non-documentation C# tokens and compilation-affecting trivia (`#if`, `#pragma`, `#region`, etc.).
  3. Reparsing with `DocumentationMode.Diagnose` introduces zero new XML or syntax diagnostics.
- **File-level atomicity:** If analysis fails for any member in a file, apply zero edits to that file, emit `RS9xxx`, and exit `2`.

### FR-10: Diagnostics, Finding IDs, Output Formats, & Stream Separation
*Reference: [cli-specification.md](cli-specification.md) §9*

- **Diagnostic families:** `RS1xxx` (semantic), `RS2xxx` (deterministic structural/policy/inheritance), `RS9xxx` (operational/tool failures).
- **Finding IDs:** `f-` + first 8 lowercase hex chars of `SHA256(memberDocId + "\0" + normalizedClaimText)` for acceptable semantic findings (`null` for structural/policy).
- **Output formats (`--output-format <concise|full|json>`, default `concise`):**
  - `concise`: MSBuild-compatible single-line diagnostics (`path(line,col): RS1001 [f-9a3c1e4b]: ...`) + summary line.
  - `full`: Multi-line diagnostics with claim, observed behavior, evidence, recommendation, and source context.
  - `json`: Shared `schema_version: 1` envelope (`command`, `complete`, `summary`, `findings`, `applied`, `errors`), guaranteed valid JSON on stdout even on zero findings or mid-run failure (`"complete": false`, exit `2`).
- **Stream discipline:** Primary output strictly to stdout; progress (auto-disabled on non-TTY or `--no-progress`), retry notices, verbose logs, and operational errors strictly to stderr.

### FR-11: Coding-Agent Review Skill
*Reference: [cli-specification.md](cli-specification.md) §7.3*

- Bundle a single Agent Skills-standard `rescribe-review` `SKILL.md` inside `ReScribe.Cli`.
- The skill instructs the coding agent to: run `rescribe update --output-format json`, present each remaining review item with its claim, observed behavior, evidence, and recommendation, **wait for the developer's explicit decision on each item**, and only then edit code, edit docs (or run `--allow-unsafe`), or run `rescribe accept <FINDING-ID> [--reason ...]`. The skill explicitly forbids auto-resolving conflicts without human approval.
- Installed/updated strictly via `rescribe install-skill [--project | --path DIR]`; never written silently by `check` or `update`. Interactive `update` prints a one-line stderr hint if review items remain and no installed skill is detected.

### FR-12: Distribution & Packaging
*Reference: [cli-specification.md](cli-specification.md) §13*

- Package `src/ReScribe.Cli` as a NuGet `.NET` tool (`PackageId`: `ReScribe`, fallback `ReScribe.Tool` only if taken on nuget.org; `ToolCommandName`: `rescribe`; no extra aliases).
- Support both global (`dotnet tool install -g ReScribe` → `rescribe`) and local manifest-pinned (`dotnet tool install --local ReScribe` → `dotnet rescribe`) installation on Linux, macOS, and Windows.

---

## 5. Non-Functional Requirements & Quality Targets

### Performance & Resource Efficiency
- **Pre-commit warm floor (cache hit):** ≤ 2.5 s median on file-scoped invocations (`1–5` files) regardless of total solution size via Strategy B+ (Spike 17 measured `1.87–2.49 s` across 20 projects, scaling flat past 100 projects).
- **Canonicalization & hashing:** < 100 µs median per member (Spike 13 measured `54.4 µs` combined).
- **Deterministic operations:** Prohibited section removal, structural checks, and cache hits incur **0 LLM calls**.

### Reliability & Recoverability
- Incremental per-member SQLite commits + atomic per-file writes ensure mid-run interruption (`Ctrl+C`, provider outage) preserves completed work and resumes automatically on re-run.
- `check` never modifies any `.cs` file under any error or interrupt path.

### Security & Privacy
- External code transmission requires explicit `[llm].provider` configuration.
- API keys are read strictly from environment variables and redacted from `--show-settings`, logs, cache keys, and JSON reports.
- XML parsing always sets `DtdProcessing.Prohibit` (no XXE).
- Local usage statistics (`rescribe stats`) never leave the machine.

### Engineering Quality Targets (Brief §10 — Measured via Problem 2 Suite)
These targets guide prompt and pipeline tuning (not hard CI gates):
- **Bug-copy rate on `F`:** ≤ 5% *(Spike 16 baseline: 0.0%)*
- **Behavioral-finding precision:** ≥ 90% *(Spike 16 baseline: 100.0%)*
- **Refactor silence on `P`:** ≥ 95% *(Spike 16 baseline: 100.0%)*
- **Structurally invalid XML emitted:** 0% *(enforced deterministically)*

---

## 6. Verification Strategy

### A. Automated Unit & Integration Tests (`dotnet test` — xUnit)
Deterministic behavior is verified continuously in `tests/ReScribe.Core.Test/` and `tests/ReScribe.Cli.Test/` with zero live LLM calls:

1. **Canonicalization matrix (Problem 13):** Port Spike 13's 15 false-miss + 15 false-hit cases (raw strings, verbatim strings, enclosing `#nullable`/`#if`, `///` vs `/** */`, `<code>` blocks, malformed XML).
2. **Workspace loading edge cases (Problems 10 & 17):** Port Spike 17's E1–E6 fixtures (`.slnx`/`.sln`/`.csproj`, multi-targeting without sibling corruption, source generators with partial `[GeneratedCode]`, linked-file ambiguity, missing `project.assets.json`, broken sibling isolation, Strategy A vs. B+ packet equivalence).
3. **Layered configuration & globs (Problem 11):** All 4 precedence layers, EditorConfig nested files + `unset` + `rescribe_section_all` resets, CLI conflict detection, unknown keys/selectors exiting `2`, `.gitignore`-style glob matching, `--show-settings` provenance accuracy.
4. **Applicability, inheritance, & partials (Problem 8):** All member kinds, bare `Task`/`ValueTask` vs `Task<T>`, explicit interface visibility, unambiguous/ambiguous/unresolved/external `<inheritdoc/>`, ordinal parameter remapping, `<include>`, partial member/type ownership.
5. **Differential cache oracle (Problem 6):** Using a deterministic fake `IChatClient` (pure function of canonical packet bytes), assert incremental runs match clean runs byte-for-byte across internal refactors (early cutoff), callee doc edits, `#if` toggles, per-file policy changes, and overload rebinding.
6. **Safe editor & post-edit gate (Problems 7, 15, 16):** Byte-identical outside owned spans, preserved `ignore` sections & custom tags, canonical `<param>` insertion order, malformed XML (`RS2004`) left untouched, deterministic guard blocking `Contradicted` element edits, atomic rollback on gate failure, single-pass idempotence.
7. **CLI contract tests:** Exit-code precedence (`2 > 1 > 0`, `--exit-zero`), JSON `schema_version: 1` validation including `"complete": false` mid-run failure, `accept` + `.rescribe/affirmations.toml` sorting/expiry/pruning, `.rescribe/cache/.gitignore` creation, `clean`/`clean --all`, `stats`, and `install-skill`.

### B. Problem 2 Claim-Based LLM Evaluation Suite (`evals/ReScribe.Eval/`)
- Excluded from `dotnet test`; run via `dotnet run --project evals/ReScribe.Eval [--extra-cases-dir PATH]`.
- Seeded immediately from Spike 16's 20 Roslyn-verified `R`/`P`/`F` + `Doc_R` + edge cases (`U01`–`U02`, `S01`–`S03`) in per-case folders (`evals/cases/<id>/` with `R.cs`, `F.cs`, `P.cs`, `case.toml`), expanded with thin-wrapper/explicit-interface context cases and real-use failures.
- Reports bug-copy rate, finding precision/recall, refactor silence, claim coverage / 100 doc tokens, deterministic XML validity, optional downstream Roslyn black-box test defect catch rate, token usage, and latency.

---

## 7. Delivery Milestones

| Milestone | Scope & Key Deliverables | Exit Criteria |
|---|---|---|
| **M0: Eval Suite Seed & Project Setup** | Add `src/ReScribe.Cli`, `tests/ReScribe.Cli.Test`, and `evals/ReScribe.Eval` (promoting Spike 16's 20 cases into `evals/cases/`). Configure `PackAsTool` metadata. | `dotnet build` & `dotnet test` pass; `evals/ReScribe.Eval` runs cleanly and establishes baseline metrics before prompt tuning. |
| **M1: Foundation — CLI, Config, Workspace, & Roslyn Analysis** | CLI parser, 4-layer config + EditorConfig + `.gitignore`-style globs, `--show-files`, `--show-settings`, Strategy B+ workspace loader (all Spike 17 guards), visibility/applicability/`<inheritdoc>`/partials, deterministic `RS2xxx` checks, and `IChatClient` multi-provider smoke check (OpenAI + Anthropic/Gemini/Ollama). | All unit tests for FR-2, FR-3, FR-4 pass; `rescribe check` detects all deterministic `RS2xxx` findings accurately without LLM calls; `IChatClient` strict-schema behavior verified across target providers. |
| **M2: Core Engine — Context, Cache, LLM Analysis, & Safe Editor** | Problem 3 packet builder, Problem 13 canonicalizer, `.rescribe/cache/` SQLite store + auto-`.gitignore`, bottom-up SCC ordering, single-pass `IChatClient` analysis + Layer-1 XML validator (max 1 retry) + hard deterministic edit guard, Problem 7/15 span-splicing editor + post-edit gate + atomic writes. | Differential cache oracle and editor invariant tests pass 100%; `evals/ReScribe.Eval` meets all Brief §10 targets on `check` and `update` (including `--allow-unsafe` and idempotence). |
| **M3: Review Workflow, Telemetry, & Reporting** | `RSxxxx` / `f-<8hex>` IDs, `concise`/`full`/`json` (`schema_version: 1`) output, `rescribe accept` + `.rescribe/affirmations.toml` lifecycle, `rescribe clean [--all]`, `rescribe stats`, bundled `rescribe-review` `SKILL.md` + `rescribe install-skill` + interactive hint. | Full CLI integration tests pass; end-to-end review loop works through a coding agent using `rescribe-review`. |
| **M4: Dogfooding, Packaging, & V1 Release** | Dogfood ReScribe on ReScribe itself (pre-commit hook + CI `check`), validate `dotnet tool pack` and local/global install, add any real-use regressions to `evals/cases/`, write concise user `README.md`. | Clean dogfood run in hook & CI; packed `.nupkg` installs and runs `rescribe` / `dotnet rescribe` cleanly. |

---

## 8. Key Risks & Mitigations

| Risk | Likelihood | Impact | Mitigation |
|---|---|---|---|
| LLM misclassifies a contract edit as `safe_structural` (observed on `M06` in Spike 16) | Medium | High (bug-copy) | Mandatory hard deterministic Roslyn edit guard blocks any edit modifying/removing an element holding a `Contradicted` claim. |
| Provider differences in strict `json_schema` enforcement across OpenAI, Anthropic, Gemini, and Ollama | Medium | Medium | Lowest-common-denominator flat JSON schema (Problem 9) + fence-stripped fallback with bounded validation retries + early M1 multi-provider smoke test. |
| Dynamic MSBuild `<Compile>` rules missed by Strategy B+ lightweight XML scan | Low | Medium | Automatic fallback to full `.slnx`/`.sln` load when a target `.cs` file resolves to 0 owners. |
| Unrestored NuGet packages silently dropped by `DesignTimeBuild=true` (Spike 17 E5) | High | High | Mandatory `<1 ms` `obj/project.assets.json` pre-check across target transitive `<ProjectReference>` closure before invoking MSBuild. |
| Over-conservative LLM skipping safe additive edits (observed in Spike 16 Run 1) | Medium | Medium | Always inject Roslyn's deterministic structural findings (`missing <param>`, `orphaned <param>`, etc.) directly into the primary analysis packet. |
| Prompt regressions during tuning | Medium | High | M0 delivers `evals/ReScribe.Eval` before any prompt tuning; every prompt change is measured against Brief §10 targets. |
