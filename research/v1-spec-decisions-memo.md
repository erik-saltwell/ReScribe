# ReScribe V1 Product & CLI Specification Decisions Memo

**Date:** 2026-12-05  
**Status:** Agreed (V1)  
**Plan of record:** [cli-specification.md](../cli-specification.md), [rescribe-product-brief.md](../rescribe-product-brief.md), [hard_problems.md](hard_problems.md)

## Purpose

This memo preserves the 13 final product and CLI specification decisions agreed before V1 PRD authoring, along with the consequential reasoning and trade-offs behind each choice. Every item from the former "Remaining decisions and assumptions" lists in [cli-specification.md](../cli-specification.md) §17, [rescribe-product-brief.md](../rescribe-product-brief.md) §11, and [hard_problems.md](hard_problems.md) (Problems 1–3) is resolved here.

---

## Settled Decisions

### 1. Built-in defaults for `<typeparam>` and `<value>`
- **Decision:** `typeparam = required`; `value = optional` (changed from the earlier working draft's `ignore`).
- **Rationale:**
  - Once `<summary>` exists on a generic member, omitting `<typeparam>` triggers C# compiler warning **`CS1712`** whenever `<GenerateDocumentationFile>` is enabled. Keeping `typeparam = required` preserves build hygiene (Rubric **D5**), while prompt rules prevent hollow filler (**D2**).
  - Requiring `<value>` on properties would duplicate `<summary>` on nearly every property (**D2**). Setting `value = optional` adds zero generated boilerplate and zero LLM cost on properties without `<value>`, while upholding **Trust** (§6/§10) by catching contradictions in any existing `<value>` tag.

### 2. Closed V1 section selector set, unknown/custom tags, and structural directives
- **Decision:**
  - Only the 9 named V1 sections (`summary`, `param`, `returns`, `typeparam`, `value`, `exception`, `remarks`, `example`, `seealso`) are valid configurable selectors, and `all` expands **only** to those 9. Unrecognized tag names in CLI/TOML/EditorConfig fail fast with exit code `2`.
  - Unknown/custom top-level XML tags (e.g., OpenAPI `<response code="200">`, `<permission>`, `<note>`) are always preserved untouched in V1.
  - Structural directives (`<inheritdoc>`, `<include>`) are not configurable section policies and are never removable via section policies or `all`. `<inheritdoc>` follows Problem 8's inheritance rules ([cli-specification.md](../cli-specification.md) §5.4); `<include>` is preserved untouched as externally supplied documentation (no false "missing `<summary>`" findings).
- **Rationale:** Prevents typos (such as `--remove exceptions`) from silently passing, protects third-party tooling metadata and inheritance links (**Minimal modification**, **Trust**), and avoids building a general XML tag engine in V1.

### 3. Review skill installation, supported agents, and updates
- **Decision:** Replace silent auto-installation on `check`/`update` with an explicit `rescribe install-skill [--project] [--path DIR]` command shipping one standard Agent Skills `SKILL.md` (`rescribe-review`).
  - Default destination: `~/.agents/skills/rescribe-review/SKILL.md` (`--project` writes `.agents/skills/rescribe-review/SKILL.md`; `--path DIR` targets custom agent directories such as `~/.claude/skills/`).
  - Re-running `rescribe install-skill` cleanly updates/overwrites the skill (the skill embeds its CLI version to detect staleness).
  - `check` and `update` never silently write skill files; if `update` exits with review items on an interactive terminal and no installed skill is detected, it prints a one-line stderr hint suggesting `rescribe install-skill`.
- **Rationale:** Eliminates surprise filesystem writes outside the workspace during CI runs, Git hooks, and read-only `check` invocations — removing any need for opt-out flags — while supporting coding agents via one open standard rather than vendor-specific forks.

### 4. Diagnostic IDs and Finding IDs
- **Decision:**
  - **Diagnostic IDs:** 4-digit .NET-style codes grouped by family — `RS1xxx` (semantic behavioral contract findings, e.g., `RS1001` contradicted claim), `RS2xxx` (deterministic structural/policy/inheritance findings, e.g., `RS2001`–`RS2007`), and `RS9xxx` (operational/tool failures always exiting `2`, e.g., `RS9001`–`RS9004`). Findings remain flat with no severity tiers.
  - **Finding IDs:** Deterministic Git-style short hash `f-` + first 8 lowercase hex characters of `SHA256(memberDocId + "\0" + normalizedClaimText)` (e.g., `f-9a3c1e4b`). `rescribe accept <FINDING-ID>` resolves the ID against recent findings stored in the local SQLite cache and exits `2` (prompting a fresh `check`/`update`) if unknown or stale.
- **Rationale:** Avoids positional numbering mix-ups across edits, remains concise for humans and deterministic for coding agents, and cleanly separates documentation findings (`RS1xxx`/`RS2xxx`) from operational failures (`RS9xxx`).

### 5. Affirmations file location and format
- **Decision:** `.rescribe/affirmations.toml` anchored at the workspace root (beside `rescribe.toml`, or the discovered solution/project root if absent), created only on the first `rescribe accept`. Uses TOML `schema_version = 1` with `[[affirmation]]` entries sorted deterministically by `(member, claim)`, containing `member`, `claim`, `code_hash` (Problem 6's model/prompt-independent hash), and optional `reason`. No volatile fields (no timestamps, usernames, or line numbers).
- **Rationale:** Reuses TOML (same format as `rescribe.toml`), keeps the repo root clean, produces minimal merge-friendly Git diffs, and preserves human rationale to inform re-analysis if an affirmation later expires.

### 6. JSON report schema and exit-code precedence
- **Decision:**
  - **Exit-code precedence:** `2` (operational/config/provider failure) **always wins over** `1` (documentation findings) and is **never** suppressed by `--exit-zero`. Safe edits applied by `update` exit `0`.
  - **Shared JSON envelope:** Both `check` and `update` emit one versioned JSON shape (`schema_version: 1`, `command`, `complete`, `summary`, `findings`, `applied`, `errors`) to stdout, always valid JSON even on zero findings or mid-run failure (`"complete": false`, exit `2`); progress and operational logs go strictly to stderr.
- **Rationale:** Gives coding agents and CI one parser contract, guarantees failed verification can never masquerade as success (**No silent failures**), and maps cleanly to pre-commit hooks (safe updates pass with `0`, contract conflicts stop with `1`, operational errors stop with `2`).

### 7. `rescribe.toml` schema, environment variables, and CLI overrides
- **Decision:**
  - **TOML layout:** Flat top-level keys (`min_visibility`, `exclude`, `output_format`, `cache_dir`) + `[llm]` (`provider`, `model`, optional `endpoint`, `api_key_env`, `concurrency` default `6`, `max_retries` default `3`, `timeout_seconds` default `60`) + `[sections]`. Unknown keys fail fast with exit `2`.
  - **Environment variables:** Credentials only in V1 (standard provider env vars such as `OPENAI_API_KEY` or custom `api_key_env`). No general `RESCRIBE_*` setting overrides in V1.
  - **CLI alignment:** Support `--provider` and `--model` overrides on `check`/`update`; standardize flag names across all specs to `--config PATH` and `--show-settings`.
- **Rationale:** Keeps project configuration concise and readable, avoids a 5th precedence layer that causes local-vs-CI drift, and allows quick one-off model comparisons from the CLI without editing `rescribe.toml`.

### 8. Glob exclusion syntax
- **Decision:** Use `.gitignore`-style glob syntax (`*`, `?`, `**`, trailing `/` for directories, `/` normalized cross-platform): patterns without `/` match at any depth (`*.AutoGen.cs`, `Migrations/`), patterns with `/` anchor to the `rescribe.toml`/workspace root (`src/Legacy/**`). CLI `--exclude` extends (adds to) TOML `exclude`, and exclusion lists are purely subtractive (no `!` re-inclusion).
- **Rationale:** Reuses the same semantics and matcher ReScribe already needs for `.gitignore` discovery, avoiding surprises when users write familiar Git-style patterns.

### 9. Analysis context boundaries and C# edge cases
- **Decision:**
  - **Depth & budget:** Lock V1 defaults at **depth = 3**, **4,000-token soft target / 6,000-token hard cap** (excluding system prompt), expanded breadth-first sorted by DocId, with no user-facing budget knobs in V1. The target member's own body is never truncated; omitted callee expansions emit `[omitted for context budget]` so dependent claims evaluate as `Unverifiable`.
  - **Overloads:** Include only the exact Roslyn-resolved called overload.
  - **Properties:** Auto-properties include declaration + initializer; undocumented computed properties with custom accessor bodies expand like undocumented helper calls.
  - **Delegates & lambdas:** Inline lambdas are already in the body; method-group targets expand like calls; delegate parameters/fields/events are opaque (declaration only).
  - **Source-generated callees (`*.g.cs` / `[GeneratedCode]`):** Include declaration, attributes, and doc comment only — never expand generated bodies.
  - **Large containing types:** Send only the type signature header (modifiers, attributes, base types, constraints) + only fields/properties referenced by the target member.
- **Rationale:** Keeps packets compact, deterministic, and conservative under truncation while preventing generated state machines or huge classes from blowing the context budget.

### 10. Surfacing local usage signals
- **Decision:** Add a read-only `rescribe stats` subcommand (supporting `--output-format json` and `--cache-dir`) reporting total runs, cache hit rate, average review items per run, accepted affirmations, and hand-edit rate on ReScribe-generated comments. `rescribe clean` clears cached analysis entries while preserving local usage stats unless `--all` is specified.
- **Rationale:** Makes Brief §10's real-use supervision metrics genuinely inspectable by both the developer and coding agents without writing raw SQL, and prevents routine cache clearing from wiping longitudinal supervision data.

### 11. Default cache location, cache controls, and auxiliary CLI options
- **Decision:**
  - **Default cache location:** In-repo **`.rescribe/cache/`** (holding `cache.db`), overridable via `--cache-dir` or `cache_dir` in `rescribe.toml`. When creating `.rescribe/cache/`, ReScribe automatically writes a self-ignoring **`.rescribe/cache/.gitignore`** containing `*` (the Ruff/pytest pattern).
  - **Confirmed V1 CLI commitments:** Cache controls (`--no-cache`, `--force`, `--cache-dir`, `clean [--all]`) and auxiliary options (`--show-files`, `--show-settings`, `--isolated`, `--exit-zero`, `-q/--quiet`, `-v/--verbose`, `--no-progress`, `--color`, `--version`, `-h/--help`).
- **Rationale:** Keeping the cache in-repo (chosen over an OS user cache directory) makes it easy to inspect, delete, or cache in CI, while the auto-generated `.rescribe/cache/.gitignore` prevents accidental commits of binary SQLite files without modifying the repo's root `.gitignore` or requiring an interactive prompt, and keeps `.rescribe/affirmations.toml` tracked cleanly.

### 12. .NET tool packaging, command name, and license
- **Decision:** NuGet PackageId `ReScribe` (falling back to `ReScribe.Tool` only if unavailable on nuget.org at initial publish), `ToolCommandName` = `rescribe` (`rescribe check` globally, `dotnet rescribe check` locally), no extra short aliases (`rs`). License confirmed as **MIT** matching [LICENSE](../LICENSE).
- **Rationale:** Matches established .NET tool conventions (e.g., CSharpier) and avoids command collisions.

### 13. Problem 2 evaluation suite location, format, and runner
- **Decision:** Live in-repo under `evals/ReScribe.Eval/`, excluded from `dotnet test` (run explicitly via `dotnet run --project evals/ReScribe.Eval` due to live LLM token cost). Cases live in per-case folders (`evals/cases/<id>/` with `R.cs`, `F.cs`, `P.cs`, `case.toml`), plus `--extra-cases-dir PATH` to include private local/real-world regression cases outside the public repo.
- **Rationale:** Eliminates multi-repo friction during prompt and model iteration while preserving privacy for proprietary real-world failure regressions.
