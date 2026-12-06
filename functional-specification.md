# ReScribe V1 — Functional Specification

**Version:** 1.0  
**Date:** 2026-12-05  
**Status:** Agreed (V1)  
**Target Platform:** `.NET 11.0` (`net11.0`, C# 15, Roslyn `5.12.0`)

## 1. Document Purpose & Relationship to Other Specs

This specification defines the **exact observable behavior, decision tables, data schemas, invariants, and failure semantics** of every ReScribe V1 subsystem.

- [rescribe-product-brief.md](rescribe-product-brief.md) defines *why* ReScribe exists, target users, and quality/success criteria.
- [PRD.md](PRD.md) defines V1 scope, milestones, verification strategy, and architecture overview.
- [cli-specification.md](cli-specification.md) defines the CLI surface (commands, flags, help layout, and conventions).
- **This document** defines the exact functional rules an engineer or coding agent needs to implement and test each subsystem without ambiguity.

---

## 2. Command Execution Flows

### 2.1 `rescribe check [PATHS...] [OPTIONS]`
Read-only verification command. **Invariant:** `check` must never create, modify, or delete any C# source file or `.rescribe/affirmations.toml`.

1. Parse CLI arguments and validate CLI-level conflicts (e.g., `--require summary --ignore summary` → `RS9001`, exit `2`).
2. Discover and resolve layered configuration (`defaults < rescribe.toml < .editorconfig < CLI`).
   - If `--show-settings`: emit effective settings and provenance to stdout; exit `0`.
3. Discover target files applying default exclusions, `.gitignore`, TOML `exclude`, CLI `--exclude`, and `--force-exclude`.
   - If `--show-files`: emit sorted selected file paths to stdout; exit `0`.
4. Load Roslyn workspace using Strategy B+ (§4) and verify target project health.
5. For every selected file, resolve in-scope members (§5), run deterministic structural/policy checks (`RS2xxx`), and check for malformed existing XML (`RS2004`).
6. If any member requires semantic claim analysis:
   - Verify `[llm].provider` and `[llm].model` are configured and API-key env var is resolvable (unless local endpoint requires no key); fail fast with `RS9001` / exit `2` if unconfigured.
   - Build Problem 3 context packets (§6) and compute Problem 13 hashes (§7).
   - Consult SQLite cache (`.rescribe/cache/cache.db`) unless `--no-cache` or `--force`.
   - Filter suppressed findings against valid entries in `.rescribe/affirmations.toml`.
   - Execute cache-miss LLM calls in parallel up to `[llm].concurrency` (default `6`).
   - Persist each completed member result and pending finding IDs incrementally to SQLite (unless `--no-cache`).
7. Record run-level usage telemetry locally in SQLite (unless `--no-cache`).
8. Emit formatted report (`concise`, `full`, or `json`) to stdout; operational logs/progress to stderr.
9. Exit with strict precedence: `2` if any `RS9xxx` error occurred; else `1` if any `RS1xxx` or `RS2xxx` finding remains (or `0` if `--exit-zero`); else `0`.

**Key `check` rule:** Omitted behavior on an already-documented member is **not** a `check` finding. `check` fails only on contradicted claims (`RS1001`) and deterministic policy/structural violations (`RS2xxx`).

### 2.2 `rescribe update [PATHS...] [OPTIONS]`
Source-modifying maintenance command.

1. Steps 1–5 identical to `check`.
2. Build in-scope call graph across selected members and compute strongly connected components (SCCs) in **bottom-up topological order** (callees before callers; cycles broken deterministically by ascending Roslyn DocId).
3. For each member in bottom-up order (parallelizing independent members within the same topological wave up to `[llm].concurrency`):
   - **Deterministic-only fast path (0 LLM calls):**
     - Prohibited sections (`remove` policy) are scheduled for deterministic removal.
     - Unambiguous `<inheritdoc/>` insertion on undocumented overrides/interface implementations with 1 resolvable target and no material contract change is scheduled deterministically (if body delegates/matches without extra contract logic).
     - Obsolete structural tags (e.g., `<returns>` on `void`) with no rename ambiguity are scheduled deterministically.
   - **Malformed existing XML (`RS2004`):** Leave block untouched, emit `RS2004` finding, skip LLM edit for that member.
   - **Semantic analysis path:**
     - Reconstruct fresh Roslyn context packet (incorporating any callee documentation already updated in earlier waves of this same run!).
     - Compute cache key and check SQLite cache (unless `--no-cache` or `--force`).
     - Run single-pass LLM analysis (§8), validate Layer-1 XML rules (max 1 targeted retry on failure), and apply the **Hard Deterministic Edit Guard** (§8.5).
     - Filter any remaining contradicted claims against valid `.rescribe/affirmations.toml` entries.
     - Classify proposed edits:
       - **Safe changes** (missing-doc generation, non-conflicting material additive claims, safe structural cleanup) → queued for application.
       - **Contract changes** (any edit modifying/weakening/narrowing/removing an existing behavioral claim or touching an element holding a `Contradicted` claim):
         - Default mode: **withheld** and emitted as `RS1001` review finding with `finding_id`.
         - `--allow-unsafe` mode: queued for application and recorded as `category: "unsafe"` in output.
   - Persist member analysis result and pending findings to SQLite immediately upon completion.
4. **Per-file atomic edit & verification (§9):**
   - If any member in a file experienced an operational/analysis error (`RS9xxx`), apply **zero** edits to that file (file-level atomicity).
   - Otherwise, apply all queued edits for the file via the Roslyn span-splicing editor, run the 3-part hard post-edit verification gate (§9.4), and atomically replace the file (write temp file in same directory + `File.Move(..., overwrite: true)`).
   - Record post-edit hashes of ReScribe-written docs in SQLite (used later by `stats` to detect manual edits on unchanged code).
5. Prune entries in `.rescribe/affirmations.toml` whose `member` DocId no longer exists in the loaded workspace (only when running against a full solution/project or when the owning file was loaded cleanly and the symbol is confirmed absent).
6. Emit report (`concise`, `full`, or `json`) to stdout. If exiting `1` on an interactive TTY and no `rescribe-review` skill is detected in `~/.agents/skills/` or `.agents/skills/`, print a one-line hint to stderr suggesting `rescribe install-skill`.
7. Exit `2` if any `RS9xxx` error occurred; else `1` if any unresolved review items (`RS1001`) or unfixable structural blockers (`RS2004`–`RS2007`) remain (or `0` if `--exit-zero`); else `0`. Applying safe edits alone exits `0`.

### 2.3 `rescribe accept <FINDING-ID>... [--reason TEXT]`
1. Validate at least one `<FINDING-ID>` is supplied (else `RS9001`, exit `2`).
2. Locate workspace root (directory of discovered `rescribe.toml`, or nearest `.slnx`/`.sln`/`.csproj` root) and open `.rescribe/cache/cache.db`.
3. For each `<FINDING-ID>`:
   - Look up the ID in SQLite's `pending_findings` table (supporting exact match or unique prefix match).
   - If not found, expired, or non-acceptable (e.g., structural `RS2xxx`): emit actionable `RS9001` error (*"Finding `<id>` not found in recent cache; run `rescribe check` or `rescribe update` first."*) and exit `2` without partial writes.
4. Load `.rescribe/affirmations.toml` if present (or initialize `schema_version = 1`), upsert each affirmation keyed by `(member, claim)` with `code_hash` and optional `reason`, sort deterministically by `(member, claim)` ascending (ordinal), and write atomically.
5. Increment accepted-affirmation counter in SQLite usage stats and exit `0`.

### 2.4 `rescribe clean [--all] [--cache-dir PATH]`
1. Resolve cache directory (default `.rescribe/cache/`). If absent, succeed silently (exit `0`).
2. Delete all rows from `analysis_cache` and `pending_findings` tables (and `VACUUM`).
3. If `--all` is passed, also clear `usage_runs` and `generated_doc_tracking` tables.
4. Preserve `.rescribe/cache/.gitignore` and never touch `.rescribe/affirmations.toml`. Exit `0`.

### 2.5 `rescribe stats [--output-format json] [--cache-dir PATH]`
Read-only local telemetry summary (zero network calls, zero source reads):
- Reports from SQLite:
  - `total_runs` (`check` + `update` runs recorded)
  - `members_evaluated` and `cache_hit_rate` (`cache_hits / (cache_hits + cache_misses)`)
  - `avg_review_items_per_run` (`total_review_items / total_runs`)
  - `affirmations_accepted` (total `rescribe accept` invocations)
  - `generated_docs_tracked` and `manual_edit_rate` (`manually_edited_without_code_change / generated_docs_tracked`)
- **Hand-edit detection rule:** When `update` writes a new/edited XML doc for a member, SQLite stores `(member_doc_id, code_hash, written_doc_hash)`. On a subsequent run, if the member's `code_hash` is **unchanged** but its current canonical `doc_hash` differs from `written_doc_hash` (and wasn't written by ReScribe), increment `manually_edited_without_code_change` once for that written version and update the stored `written_doc_hash` so it is not double-counted.

### 2.6 `rescribe install-skill [--project] [--path DIR]`
1. Resolve target path:
   - `--path DIR` → `<DIR>/rescribe-review/SKILL.md`
   - `--project` → `<workspace-root>/.agents/skills/rescribe-review/SKILL.md`
   - Default (neither flag) → `<home>/.agents/skills/rescribe-review/SKILL.md`
   - Passing both `--project` and `--path` is a configuration error (`RS9001`, exit `2`).
2. Create parent directories if absent and write the bundled `SKILL.md` (overwriting cleanly on re-run to update to the current CLI version; frontmatter includes `rescribe_version: <semver>`).
3. Print installed path and version to stdout; exit `0`.

---

## 3. Configuration Resolution & Precedence Engine

### 3.1 Discovery Rules
| Source | Discovery Behavior |
|---|---|
| `rescribe.toml` | If `--isolated`: skipped. Else if `--config PATH`: load exact file (missing file → `RS9001`, exit `2`). Else walk upward from target/workspace root and load the **single closest** `rescribe.toml` (stop at filesystem root; never merge parent `rescribe.toml` files). |
| `.editorconfig` | If `--isolated`: skipped. Else for each target `.cs` file, walk upward from file's directory until a file contains `root = true` (in global section) or filesystem root. Apply files from outermost → innermost, and matching `[glob]` sections from top → bottom. |
| CLI flags | Always highest precedence. |

### 3.2 `rescribe.toml` Complete Schema

| Key | Type | Default | Validation / Notes |
|---|---|---|---|
| `min_visibility` | `string` | `"internal"` | `"public" \| "internal" \| "private"` |
| `exclude` | `string[]` | `[]` | `.gitignore`-style globs; `!` negation rejected (`RS9001`) |
| `output_format` | `string` | `"concise"` | `"concise" \| "full" \| "json"` |
| `cache_dir` | `string` | `".rescribe/cache"` | Relative paths resolve from `rescribe.toml` dir (or workspace root) |
| `[llm].provider` | `string` | *(none)* | `"openai" \| "anthropic" \| "gemini" \| "azure-openai" \| "openai-compatible"` |
| `[llm].model` | `string` | *(none)* | Non-empty model identifier |
| `[llm].endpoint` | `string?` | `null` | Valid HTTP(S) URI; required for `azure-openai` and `openai-compatible` |
| `[llm].api_key_env` | `string?` | provider default | Env var name only (never raw key). Defaults: `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, `AZURE_OPENAI_API_KEY` |
| `[llm].concurrency` | `int` | `6` | `1..32` |
| `[llm].max_retries` | `int` | `3` | `0..10` |
| `[llm].timeout_seconds` | `int` | `60` | `5..600` |
| `[sections].all` | `string?` | *(none)* | `"required" \| "optional" \| "remove" \| "ignore"` |
| `[sections].<name>` | `string` | see §5.2 | `<name>` must be one of the 9 V1 selectors |

Any unknown table or key in `rescribe.toml` fails immediately with `RS9001` and exit `2`.

### 3.3 Exact Per-File Section Policy Resolution Algorithm
For a given `.cs` file, initialize a map `policy[s]` and `origin[s]` for the 9 V1 sections from built-in defaults (`origin = [default]`):

1. **Apply `rescribe.toml` (`[sections]`):**
   - If `all` is set: overwrite all 9 sections with `all` (`origin = [rescribe.toml:<line>]`).
   - For each explicit section key `s` in `[sections]`: set `policy[s]`, `origin[s] = [rescribe.toml:<line>]`.
2. **Apply `.editorconfig` (outermost → innermost file, top → bottom matching block):**
   - Maintain an overlay state tracking EditorConfig assignments so `unset` falls back cleanly to the post-TOML baseline (`baseline[s]`, `baselineOrigin[s]`):
     - If block sets `rescribe_section_all = <val>` (where `<val> != unset`): set all 9 sections in the active map to `<val>` with `[.editorconfig:<line>]` (clearing any earlier EditorConfig section overrides).
     - If block sets `rescribe_section_all = unset`: clear any active EditorConfig `all` reset for subsequent fallback resolution.
     - For each explicit `rescribe_section_<s> = <val>` in the block:
       - If `<val> == unset`: restore `policy[s] = baseline[s]`, `origin[s] = baselineOrigin[s]`.
       - Else: set `policy[s] = <val>`, `origin[s] = [.editorconfig:<line>]`.
   - Likewise for `rescribe_min_visibility` (`unset` restores post-TOML `min_visibility`).
3. **Apply CLI section flags:**
   - First validate no specific section `s` was given two different policies in the same CLI invocation (else `RS9001`, exit `2`).
   - If CLI specifies `all`: overwrite all 9 sections with that policy (`origin = [cli]`).
   - For each explicit CLI section `s`: set `policy[s]`, `origin[s] = [cli]`.
4. **Final V1 matrix validation:**
   - For every section `s` of the 9 selectors, verify `(s, policy[s])` is supported in V1 (§5.2). For example, `exception = required` or bare `--require all` (which leaves `exception/remarks/example/seealso` as `required`) fails fast with `RS9001` naming the unsupported section(s) and exits `2`.

### 3.4 File Exclusion Matching Rules
1. Always exclude `bin/`, `obj/`, and auto-generated C# files (§4.4) unless `--force-exclude` is irrelevant (auto-generated files are never edited).
2. During directory/solution discovery, honor `.gitignore` files from repository root downward.
3. Combine `rescribe.toml` `exclude` + CLI `--exclude` (additive union). Pattern semantics:
   - Normalize `\` → `/`.
   - Patterns without `/` (other than a trailing `/`, e.g., `Migrations/`, `*.AutoGen.cs`) match against any path segment/suffix at any depth.
   - Patterns containing `/` (e.g., `src/Legacy/**`, `tests/**/*.cs`) anchor to the `rescribe.toml` directory (or workspace root).
   - Wildcards: `*` (non-slash chars), `?` (single non-slash char), `**` (zero or more path segments), `[abc]` character classes.
   - Negation (`!`) is not supported in `exclude` lists (`RS9001`).
4. Explicitly supplied `.cs` paths bypass `.gitignore` and `exclude` **unless** `--force-exclude` is specified (matching Ruff/CSharpier).

---

## 4. Workspace Discovery, Strategy B+ Loading, & Health Verification

### 4.1 Workspace Resolution Decision Table

| Positional `[PATHS...]` | `--project` supplied? | Loading Strategy |
|---|---|---|
| Any `.cs` file(s) | Yes | Load explicit `--project` via `OpenProjectAsync`. Verify every selected `.cs` belongs to it. |
| Explicit `.slnx` / `.sln` | No | Load directly via `OpenSolutionAsync`. |
| Explicit `.csproj` | No | Load directly via `OpenProjectAsync`. |
| Empty or directory path(s) | No | Walk upward to nearest `.slnx`/`.sln` (or `.csproj` if no solution). Multiple candidates at same level → `RS9002`, exit `2`. Load via `OpenSolutionAsync` / `OpenProjectAsync`. |
| `.cs` file(s) only | No | **Strategy B+:** Walk upward to nearest `.slnx`/`.sln` (or `.csproj`). Scan `.slnx`/`.sln` + member `.csproj` XML (~6 ms) to resolve owning project(s) per file: <br/>• **>1 distinct `.csproj` owns a file (linked file):** fail immediately with `RS9002` + exit `2` listing candidate projects, requiring `--project`.<br/>• **1 total owning project:** `OpenProjectAsync(owner)`.<br/>• **2+ owning projects (subset of solution):** write temp subset `.slnx` listing owning projects + transitive `<ProjectReference>` closure; call `OpenSolutionAsync(tempSlnx)` once (single `BuildHost`).<br/>• **0 owners matched (dynamic MSBuild `<Compile>`):** fall back to `OpenSolutionAsync(fullSolution)`. |

### 4.2 Mandatory Roslyn `5.12` / `.NET 11` Guards
1. **No `Microsoft.Build.Locator` dependency:** `ReScribe.Cli` and `ReScribe.Core` must not reference `Microsoft.Build.Locator` (`BuildHost-netcore` handles discovery out-of-process).
2. **Mandatory restore pre-check (`<1 ms`):** Before opening MSBuild, walk `<ProjectReference>` transitively for target project(s) and verify `obj/project.assets.json` (respecting `BaseIntermediateOutputPath` if declared) exists for every SDK-style project. If missing, emit `RS9002` (*"Missing restore assets (`obj/project.assets.json`) for `<Project>`. Run `dotnet restore` first."*) and exit `2`.
3. **Multi-targeting deduplication:** Never pass a global `TargetFramework` property when opening a solution. After workspace open, group Roslyn `Project` entries by canonical `Project.FilePath`. If multiple TFMs exist for a project, select the **highest TFM** deterministically (by `.NET` version precedence, e.g., `net11.0 > net10.0 > net9.0 > net8.0 > netstandard2.1 > netstandard2.0 > net48`, logging selected TFM at `-v`).
4. **Target-project health check:** Subscribe to `WorkspaceFailed`. Because `.NET 11` SDK emits benign package-pruning notices as `WorkspaceDiagnosticKind.Failure`, determine project load failure by combining `WorkspaceFailed` with actual target-project health:
   - Missing restore assets, 0 metadata references, 0 documents for a non-empty project, or compilation failure with unresolved reference/syntax errors blocking semantic binding on a selected file → `RS9002`, zero edits to affected file/project, exit `2`.
   - Unrelated broken sibling projects in the same solution: never loaded under Strategy B+; emit a stderr warning without blocking under full-solution runs.

### 4.3 Auto-Generated File Exclusion
A `.cs` syntax tree is treated as auto-generated (excluded from findings and edits, though still compiled for semantic context) if **any** of the following holds:
- Filename matches `*.g.cs`, `*.g.i.cs`, or `*.Designer.cs` (case-insensitive).
- Leading file trivia contains `<auto-generated` or `<autogenerated` (case-insensitive).
- A type/member in the file carries `[GeneratedCode]` or `[CompilerGenerated]` **whose `ApplicationSyntaxReference?.SyntaxTree == tree`** (never inherited/merged from a source-generated `partial` half).

---

## 5. Member Selection, Applicability, Inheritance, & Partials

### 5.1 Effective Visibility Rules
Walk the full containing-symbol chain from the member up to the outermost type and take the most restrictive accessibility:
- **Explicit interface implementations** take the effective visibility of the **implemented interface** (not `private`).
- Visibility groups (`--min-visibility`):
  - `public`: `public`, `protected`, `protected internal`
  - `internal` *(default)*: all `public` group + `internal`, `private protected`
  - `private`: all levels including `private` and `file`

### 5.2 V1 Section Matrix & Closed Selector Rules

| Section | `required` | `optional` | `remove` | `ignore` | Default |
|---|:---:|:---:|:---:|:---:|---|
| `summary` | Yes | Yes | Yes | Yes | `required` |
| `param` | Yes | Yes | Yes | Yes | `required` |
| `returns` | Yes | Yes | Yes | Yes | `required` |
| `typeparam` | Yes | Yes | Yes | Yes | `required` |
| `value` | Yes | Yes | Yes | Yes | `optional` |
| `exception` | No | No | Yes | Yes | `ignore` |
| `remarks` | No | No | Yes | Yes | `ignore` |
| `example` | No | No | Yes | Yes | `ignore` |
| `seealso` | No | No | Yes | Yes | `ignore` |

- Only these 9 names + `all` are valid selectors; anything else fails with `RS9001` (exit `2`).
- Unknown/custom top-level XML tags (`<response>`, `<permission>`, `<note>`, etc.) are always preserved untouched.
- `<inheritdoc>` and `<include>` are structural directives, never configurable/removable by section policies or `all`.
- If a member's doc comment contains `<include>`, ReScribe preserves it untouched and treats the member's documentation as externally supplied (no missing-section `RS2001` findings).

### 5.3 Deterministic Applicability Matrix (Roslyn Symbol Shape)

| Member Kind | `summary` | `param` | `typeparam` | `returns` | `value` |
|---|:---:|:---:|:---:|:---:|:---:|
| Type (class/struct/interface/enum) | Yes | Primary ctor / record params only | If generic | No | No |
| Delegate | Yes | If has params | If generic | Non-`void`, non-bare `Task`/`ValueTask` | No |
| Method / Operator | Yes | If has params | If generic | Non-`void`, non-bare `Task`/`ValueTask` | No |
| Constructor | Yes | If has params | No | No | No |
| Property | Yes | No | No | No | Yes |
| Indexer | Yes | Yes | No | No | Yes |
| Field / Event / Enum member | Yes | No | No | No | No |

- **Bare `Task` / `ValueTask` rule:** Methods returning `System.Threading.Tasks.Task` or `System.Threading.Tasks.ValueTask` (non-generic) do **not** require `<returns>` (existing `<returns>` is still checked if present; generated docs must not emit boilerplate `<returns>`). `Task<T>` and `ValueTask<T>` require `<returns>` describing `T`.
- `<returns>` present on `void`, constructors, properties, or indexers is an obsolete/invalid structural tag (`RS2003`).

### 5.4 `<inheritdoc/>` Resolution Rules
1. **Explicit `cref`:** Resolve via Roslyn `DocumentationCommentId` / `SemanticModel`. Broken `cref` or cycle → `RS2006`.
2. **Implicit `<inheritdoc/>` (no `cref`):**
   - If override (`OverriddenMethod`/`OverriddenProperty`/`OverriddenEvent` != null): target is the overridden base member.
   - Else resolve implemented interface member(s) via `ContainingType.FindImplementationForInterfaceMember`.
     - Exactly 1 target → valid target.
     - 0 targets → `RS2006` (unresolved).
     - ≥2 targets → `RS2005` (ambiguous; never pick "first matching interface").
3. **Target documentation check:**
   - Target in solution without documentation (or unresolved transitively) → `RS2006`.
   - Target in external metadata (BCL/NuGet): if side-by-side XML doc is available, use it as inherited claims; if side-by-side XML is absent, treat `<inheritdoc/>` as **valid** (no false CI failure).
4. **Ordinal remapping & local specialization:** Map inherited `<param>` and `<typeparam>` by 0-based parameter ordinal so renamed parameters in overrides do not trigger false findings. Local tags alongside `<inheritdoc/>` override the corresponding inherited tags.
5. **When `update` emits `<inheritdoc/>`:** When an undocumented override or interface implementation has **exactly one** resolvable target and does not materially alter the inherited contract, `update` emits `<inheritdoc/>` instead of duplicating prose.

### 5.5 Partial Declarations
- **Partial members** (methods, properties, events, constructors): follow C# compiler precedence — if both defining and implementing declarations are documented, the implementing declaration is canonical; otherwise whichever half is documented is canonical. When adding missing docs, `update` writes to the **defining** declaration if writable (non-generated), or to the **implementing** declaration if the defining declaration is source-generated.
- **Partial types:** Exactly one partial declaration may carry `<summary>`. Duplicate `<summary>` blocks across multiple writable parts emit `RS2007`.

---

## 6. Semantic Context Packet Specification (Problem 3)

Each target member's analysis packet is a pure deterministic function of the live Roslyn compilation:

1. **Target member block (never truncated):**
   - Full declaration signature, attributes, and body.
   - Existing XML documentation split into managed top-level elements labeled with stable sequential IDs (`E0`, `E1`, ...) matching document order; `ignore`-policy and custom top-level elements are **omitted from editable IDs** (shown read-only only if needed for context or excluded completely from edit authority).
   - Roslyn deterministic structural findings for this member (e.g., `missing_param: minLength`, `orphaned_param: maxRetries (E1)` with its existing text preserved as rename context, `forbidden_returns`, `missing_summary`).
2. **Containing type header:** Type declaration, modifiers, attributes, base types/interfaces, generic constraints, plus **only** the fields and properties referenced within the target member's syntax tree.
3. **Inherited contract block:** Resolved documentation from overridden base or implemented interface member(s), with parameter names remapped by ordinal.
4. **Expired affirmation hint (if applicable):** Stored `reason` from an expired `.rescribe/affirmations.toml` entry for this member.
5. **Callee expansion (BFS, max depth = 3, tie-break by ascending Roslyn DocId):**
   - Resolve every invoked/referenced symbol to its **exact Roslyn-bound overload** (unrelated sibling overloads are excluded).
   - Classification rules:
     - **Documented in-solution or metadata symbol:** Signature + XML documentation only (never body).
     - **Undocumented in-solution method / local-style helper / method-group target:** Full body; enqueue its own calls at `depth + 1`.
     - **Property accessed by member:** Auto-property → declaration + initializer only; undocumented computed property (custom getter/setter body) → expand accessor body at `depth + 1`.
     - **Inline lambda / local function:** Already present inside the member body; expand symbols called inside it normally.
     - **Delegate parameter/field/event invocation (`Func<>`, `Action<>`, `event`):** Opaque — declaration only.
     - **Source-generated callee (`*.g.cs` / `[GeneratedCode]`):** Declaration + attributes (e.g., `[GeneratedRegex("...")]`) + any doc comment only — **never** expand generated body.
     - **External metadata / injected interface / virtual dispatch:** Declaration + any available XML doc only.
6. **Token budget:** 4,000-token soft target / 6,000-token hard cap (excluding static system prompt). Fill BFS order; never truncate the target member body; if any callee is omitted due to budget, append `[omitted for context budget: <DocId>]` so claims depending on it evaluate as `Unverifiable`.

---

## 7. Canonicalization, Hashing, SQLite Cache, & Affirmations

### 7.1 Member Code Canonicalizer (Spike 13)
Streams UTF-8 length-prefixed records directly into `IncrementalHash(HashAlgorithmName.SHA256)` with zero AST rewriting:
1. Header: canonicalizer version, `LanguageVersion`, sorted `PreprocessorSymbolNames`, active enclosing `#nullable`, `#if`/`#elif`/`#else`, and `#pragma` directives preceding the member.
2. Member tokens (`MemberDeclarationSyntax.DescendantTokens(descendIntoTrivia: false)`):
   - Skip leading XML documentation trivia.
   - Include non-`#region`/`#endregion` directive trivia inside the member (canonicalized by directive tokens).
   - For each token, emit `(SyntaxKind, byteLength, payload)`:
     - `MultiLineRawStringLiteralToken`, `Utf8MultiLineRawStringLiteralToken`, `InterpolatedStringTextToken`: `token.ValueText` with `\r\n` → `\n`.
     - `InterpolatedMultiLineRawStringStartToken`, `InterpolatedRawStringEndToken`: `token.Text.Trim()`.
     - Verbatim string literal tokens (`@"..."`): `token.Text` with `\r\n` → `\n`.
     - All other tokens: `token.Text`.
   - Ordinary `//` and `/* */` comments: **excluded** for `affirmation_code_hash`; for `llm_cache_key`, match whether the packet builder includes ordinary comments.

### 7.2 XML Documentation Canonicalizer (Spike 13)
1. Extract raw XML from leading `///` or `/** ... */` trivia by stripping exterior indentation, prefix (`///` or `/**`/`*`/`*/`), and at most one space after the prefix.
2. Wrap in `<doc>...</doc>` and parse via `XmlReader` (`DtdProcessing.Prohibit`) into `XDocument` (`LoadOptions.PreserveWhitespace`).
3. Sort attributes lexicographically on every element; normalize entities and empty tags (`<see cref="T"/>` == `<see cref="T"></see>`).
4. Outside `<code>`, `<c>`, and `xml:space="preserve"` subtrees: collapse `[ \t\r\n]+` to a single space, trim leading/trailing whitespace at block element boundaries, drop blank text nodes between block elements, and preserve single spaces adjacent to inline elements (`<see/> <see/>`).
5. Inside `<code>`, `<c>`, and `xml:space="preserve"`: preserve whitespace verbatim (normalizing `\r\n` → `\n` only).
6. On `XmlException` (malformed XML): never throw; emit `MALFORMED:\n` followed by line-trimmed raw text (`\r\n` → `\n`).

### 7.3 Two Distinct SHA-256 Keys
- **`affirmation_code_hash`:** `SHA256(canonicalTargetCode + sortedCanonicalDependencyPackets + parseOptions)` — **excludes** current XML doc, model identity, prompt/schema version, and section policy.
- **`llm_cache_key`:** `SHA256(affirmation_code_hash + canonicalCurrentXmlDoc + effectivePerTargetPolicy + promptVersion + schemaVersion + extractorVersion + modelIdentity)`.

### 7.4 SQLite Cache Schema (`.rescribe/cache/cache.db`)
When creating `.rescribe/cache/`, automatically create `.rescribe/cache/.gitignore` with:
```gitignore
# Automatically created by ReScribe.
*
```
SQLite tables (WAL mode enabled for safe concurrent writes):
- `analysis_cache (cache_key TEXT PRIMARY KEY, member_doc_id TEXT, response_json TEXT, created_utc TEXT)`
- `pending_findings (finding_id TEXT PRIMARY KEY, member_doc_id TEXT, claim_text TEXT, code_hash TEXT, file_path TEXT, updated_utc TEXT)`
- `usage_runs (run_id INTEGER PRIMARY KEY AUTOINCREMENT, command TEXT, files_checked INT, members_analyzed INT, cache_hits INT, review_items INT, completed INT, timestamp_utc TEXT)`
- `generated_doc_tracking (member_doc_id TEXT PRIMARY KEY, code_hash TEXT, written_doc_hash TEXT, manual_edit_count INT)`
- `usage_counters (key TEXT PRIMARY KEY, value INT)` (e.g., `affirmations_accepted`)

### 7.5 `.rescribe/affirmations.toml` Schema & Lifecycle
```toml
schema_version = 1

[[affirmation]]
member = "M:MyApp.Billing.DiscountEngine.Apply(System.Decimal,System.Int32)"
claim = "Returns zero when the discount code is expired."
code_hash = "sha256:4f8b9c..."
reason = "Expired codes are filtered upstream before Apply is called." # optional
```
- **Valid:** `affirmation.member == targetDocId`, `normalizeWhitespace(affirmation.claim) == normalizeWhitespace(finding.claim)`, and `affirmation.code_hash == currentAffirmationCodeHash`. Suppresses that single finding.
- **Expired:** `code_hash` changed or `claim` edited/removed. Does not suppress; if `code_hash` changed and `reason` is present, supply `reason` to the LLM as context during re-analysis.
- **Pruning:** `update` removes entries for deleted members and keeps remaining entries sorted deterministically by `(member, claim)`.

---

## 8. LLM Analysis, Structured Output Contract, & Hard Deterministic Guard

### 8.1 Provider Execution & Retries
- All providers talk through `Microsoft.Extensions.AI` (`IChatClient`).
- Static system prompt (5-dimension quality rubric + contrasting C# examples + claim rules) appears **first**; variable member packet appears **last** (maximizing provider KV prefix caching).
- Bounded retries (default `max_retries = 3`) with exponential backoff + jitter honoring `Retry-After` on transient HTTP `429`, `5xx`, and network timeouts.
- Non-strict local providers: strip markdown code fences if present, deserialize against schema, and allow up to 1–2 schema-error retries feeding the validation message back.
- Refusal (`ChatFinishReason.ContentFilter`), truncation (`ChatFinishReason.Length`), or exhausted retries → `RS9003`, exit `2`.

### 8.2 Portable Structured Output Schema (Flat, Lowest-Common-Denominator)
All providers use one flat schema (no recursion, no `oneOf`/`not`, `additionalProperties: false`):

**Missing-doc generation (`GenerateDocResponse`):**
- `sections`: array of `{ tag: "summary" | "typeparam" | "param" | "returns" | "value", name: string | null, content: string }`
- `use_inheritdoc`: `bool` (true only when member delegates unchanged to single resolvable base/interface target)

**Existing-doc maintenance (`AnalyzeDocResponse`):**
- `claims`: array of `{ element_id: string, claim_text: string, judgment: "Supported" | "Contradicted" | "Unverifiable", observed_behavior: string | null, evidence: string, recommendation: "likely_intentional_change" | "likely_defect" | "uncertain" | null }`
- `proposed_edits`: array of `{ action: "add_section" | "update_section" | "remove_section", target_element_id: string | null, tag: "summary" | "typeparam" | "param" | "returns" | "value", name: string | null, content: string | null, classification: "safe_additive" | "safe_structural" | "contract_change", reason: string }`

### 8.3 Claim Judgment Decision Table

| Judgment | Condition | `check` Result | `update` Result (default) | `update --allow-unsafe` |
|---|---|---|---|---|
| `Supported` | Visible code delivers the claim | Pass | Preserve verbatim | Preserve verbatim |
| `Unverifiable` | Deciding code not visible/decidable, opaque DI/virtual/external call, omitted for budget, or caller obligation | Pass | Preserve verbatim | Preserve verbatim |
| `Contradicted` | Deciding code is visible and does not deliver the claim (including unimplemented promised guard/exception) | Emit `RS1001` (exit `1`) | Preserve verbatim; emit `RS1001` with `finding_id` (exit `1`) | Apply proposed contract edit; record in `applied` with `category: "unsafe"` |

### 8.4 Deterministic Layer-1 XML Validator (Max 1 Targeted Retry)
Runs in `<1 ms` on every LLM-proposed section before accepting or writing:
1. Well-formed XML via `XDocument.Parse` (`DtdProcessing.Prohibit`) and zero new Roslyn `DocumentationMode.Diagnose` diagnostics (`CS1570`–`CS1573`, syntax errors).
2. Exact `<param name="..."/>` and `<typeparam name="..."/>` names matching Roslyn signature (no missing, extra, duplicate, or empty tags).
3. Problem 8 `<returns>` rules: reject `<returns>` on `void`, bare `Task`/`ValueTask`, properties, indexers, and constructors; reject `<value>` on non-property/non-indexer members.
4. Valid C# `<see langword="..."/>` allowlist (`null`, `true`, `false`, `void`, `async`, `await`, `static`, `abstract`, `virtual`, `override`, `sealed`, `readonly`, `ref`, `out`, `in`, `params`, `default`, `this`, `base`, primitive type keywords); reject literal values like `<see langword="0.0"/>`.
5. Reject markdown backticks (`` ` ``) in emitted XML prose.
6. Reject any reference to an unknown `target_element_id` or an `ignore`-policy element ID.

If validation fails on Attempt 1, issue **at most 1 targeted retry** feeding back the exact deterministic error list. If Attempt 2 fails, abort member with `RS9003` (exit `2`).

### 8.5 Hard Deterministic Edit Guard (Spike 16)
Before queueing any edit from `AnalyzeDocResponse.proposed_edits`:
1. Collect `contradictedElementIds = { c.element_id | c.judgment == "Contradicted" }`.
2. Any edit targeting an `ignore`-policy section, custom tag, structural directive, or unknown `target_element_id` is **unconditionally rejected**.
3. In standard `update` (without `--allow-unsafe`), any `update_section` or `remove_section` whose `target_element_id` is in `contradictedElementIds` — **even if the LLM labeled it `safe_structural` or `safe_additive`** — is **deterministically blocked** and converted/kept as a review-required `RS1001` finding.
4. Any edit labeled `contract_change` is blocked unless `--allow-unsafe` is active.

---

## 9. Safe Minimal Roslyn XML Editor & Post-Edit Gate

### 9.1 Span-Splicing & Host-Style Matching
- All source edits operate strictly on owned XML spans via `SourceText.WithChanges(...)`. Never invoke Roslyn `Formatter` or whole-file formatting.
- Match the target declaration's exact leading indentation (spaces vs. tabs), `/// ` prefix style, and host file EOL (`\r\n` vs. `\n`).

### 9.2 Write-Time Hygiene (Emitted / Edited Spans Only)
- Strip leaked `///` prefixes or markdown code fences from LLM text.
- Normalize internal newlines to host EOL; strip trailing spaces; emit bare `///` (no trailing space) for intentional blank lines.
- Preserve whitespace and indentation verbatim inside `<code>` and `<c>`.
- Emit self-closing `<see cref="..."/>`, `<paramref name="..."/>`, `<typeparamref name="..."/>`, and `<inheritdoc/>`.
- **Canonical ordering:**
  - Brand-new doc blocks: `<summary>` → `<typeparam>` (declaration order) → `<param>` (declaration order) → `<returns>`/`<value>` → `<exception>` → `<remarks>`.
  - Splicing into an existing block: insert new `<typeparam>`/`<param>`/`<returns>`/`<value>` tags into their natural canonical slot (e.g., new `<param>` after existing `<param>`/`<summary>`, before `<returns>`/`<exception>`/`<remarks>`) without moving or reformatting untouched siblings.

### 9.3 Malformed Existing XML (`RS2004`)
If an existing doc block has Roslyn XML parse errors (`CS1570` / unclosed tags), `update` leaves the block completely untouched and emits `RS2004` (exit `1`).

### 9.4 Hard Three-Part Post-Edit Verification Gate
Before writing any modified file to disk (atomically via temp file + replace), verify all three invariants:
1. **Byte-identical outside owned spans:** Every byte outside the approved managed XML spans is bit-for-bit identical to the original file.
2. **Identical executable code & directives:** Reparsing original and modified text with identical `CSharpParseOptions` yields identical non-documentation C# tokens and compilation-affecting trivia (`#if`, `#elif`, `#else`, `#endif`, `#pragma`, `#nullable`, `#region`, `#endregion`).
3. **Zero new XML or syntax diagnostics:** Reparsing with `DocumentationMode.Diagnose` introduces zero new syntax or XML doc diagnostics (`CS1570`–`CS1573`).

If any invariant fails, abort the write for that file, emit `RS9004`, and exit `2`.

---

## 10. Diagnostics Catalog, Finding IDs, & JSON Report Schema

### 10.1 V1 Diagnostic Identifiers

| Code | Family | Trigger Condition | `check` | `update` (default) | Exit |
|---|---|---|---|---|:---:|
| `RS1001` | Semantic | Existing behavioral claim contradicted by visible code | Report (`finding_id`) | Preserve & report for review (`finding_id`); applied only with `--allow-unsafe` | `1` |
| `RS2001` | Policy | Applicable `required` section missing | Report | Generate section (safe) | `1` on `check`, `0` if fixed on `update` |
| `RS2002` | Policy | Prohibited (`remove`) section present | Report | Remove section deterministically (0 LLM calls) | `1` on `check`, `0` if fixed on `update` |
| `RS2003` | Structural | Obsolete/invalid managed tag (orphaned `<param>`, `<returns>` on `void`/property) | Report | Remove deterministically (carrying rename constraint if applicable) | `1` on `check`, `0` if fixed on `update` |
| `RS2004` | Structural | Malformed existing XML doc block (`CS1570`) | Report | Leave untouched & report | `1` |
| `RS2005` | Inheritance | Ambiguous `<inheritdoc/>` (multiple interface targets) | Report | Leave untouched & report | `1` |
| `RS2006` | Inheritance | Unresolved `<inheritdoc/>` (broken `cref`, cycle, undocumented in-solution target) | Report | Leave untouched & report | `1` |
| `RS2007` | Structural | Duplicate `<summary>` across multiple parts of a `partial` type | Report | Leave untouched & report | `1` |
| `RS9001` | Operational | Invalid config, unknown key/selector, CLI conflict, missing provider, unknown `accept` ID | Error | Error | `2` |
| `RS9002` | Operational | Missing `project.assets.json`, ambiguous workspace/linked file, failed project load | Error | Error (no edits to affected files) | `2` |
| `RS9003` | Operational | Provider failure, refusal, truncation, schema/XML retry exhaustion | Error | Error (file-level atomic abort) | `2` |
| `RS9004` | Operational | Hard post-edit verification gate failure | N/A | Abort file write & error | `2` |

### 10.2 Finding ID Algorithm
For every `RS1001` semantic finding:
- `normalizedClaimText`: trim leading/trailing whitespace and collapse internal `[ \t\r\n]+` to a single space.
- `digest = SHA256_UTF8(memberDocId + "\0" + normalizedClaimText)` formatted as lowercase hex.
- `finding_id = "f-" + digest[0..8]` (extending to 12 hex chars only if a collision occurs within the same run).

### 10.3 Shared JSON Output Schema (`schema_version: 1`)
Emitted strictly to stdout on `--output-format json` for both `check` and `update` (always valid JSON, including on zero findings or mid-run failure):

```json
{
  "schema_version": 1,
  "command": "update",
  "complete": true,
  "summary": {
    "files_checked": 12,
    "members_analyzed": 34,
    "cache_hits": 29,
    "applied_safe": 4,
    "applied_unsafe": 0,
    "review_required": 1,
    "findings_total": 1,
    "errors_total": 0
  },
  "findings": [
    {
      "diagnostic_id": "RS1001",
      "finding_id": "f-9a3c1e4b",
      "kind": "contract_conflict",
      "file": "src/Billing/DiscountEngine.cs",
      "line": 24,
      "column": 9,
      "member": "M:MyApp.Billing.DiscountEngine.Apply(System.Decimal,System.Int32)",
      "section": "summary",
      "message": "Contradicted claim in summary",
      "claim": "The upper bound is inclusive.",
      "observed_behavior": "Loop condition uses `index < end`, excluding the upper bound.",
      "evidence": "Line 28 checks `for (int i = start; i < end; i++)`.",
      "recommendation": "likely_defect"
    }
  ],
  "applied": [
    {
      "file": "src/Billing/Invoice.cs",
      "member": "M:MyApp.Billing.Invoice.Recalculate",
      "section": "summary",
      "action": "added",
      "category": "safe"
    }
  ],
  "errors": []
}
```

- On mid-run failure (e.g., provider timeout after completing 8 of 12 files): `"complete": false`, `findings` and `applied` contain completed results, `errors` contains `{ "diagnostic_id": "RS9003", "file": "...", "member": "...", "message": "..." }`, and exit code is `2`.
- On `check`: `applied` is always `[]`, `applied_safe` and `applied_unsafe` are `0`.
- For `RS2xxx` findings: `finding_id`, `claim`, `observed_behavior`, `evidence`, and `recommendation` are `null`.

---

## 11. Coding-Agent Review Skill Contract (`rescribe-review`)

The bundled `SKILL.md` installed by `rescribe install-skill` defines the exact interactive review loop:

1. **Version check:** Compare embedded `rescribe_version` against `rescribe --version`; notify the developer if outdated and suggest re-running `rescribe install-skill`.
2. **Run analysis:** Invoke `rescribe update --output-format json [PATHS...]`.
   - If exit `0`: report any safe changes applied and stop.
   - If exit `2` (`complete: false`): surface operational `errors[]` and stop without editing source files.
3. **One-by-one human review:** For each item in `findings[]`:
   - Present file, member, existing `claim`, `observed_behavior`, `evidence`, and ReScribe's `recommendation`.
   - **Mandatory guardrail:** Wait for the developer's explicit decision before making any edit or running `accept`. The skill must **never** resolve a contract conflict autonomously to make checks pass.
   - Execute the chosen resolution:
     - *Code is wrong* → edit source implementation to match the contract.
     - *Doc is wrong* → edit the XML doc comment (or apply with `rescribe update --allow-unsafe <file>`).
     - *Finding is wrong* → run `rescribe accept <finding_id> --reason "<developer reason>"`.
4. **Verify:** Re-run `rescribe check [PATHS...]` to confirm exit `0`.
