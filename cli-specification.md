# ReScribe CLI Specification

**Version:** V1 product specification (agreed 2026-12-05)

## 1. Purpose and scope

ReScribe is a .NET developer tool that uses large language models (LLMs) to identify and update C# XML documentation comments. It supports interactive use, Git pre-commit and pre-push hooks, and CI pipelines. Its CLI should feel familiar to users of CSharpier, Ruff, ty, and other .NET developer tools.

This specification describes externally observable behavior, not implementation architecture. It incorporates all agreed V1 product and CLI decisions, ready for PRD authoring.

## 2. Commands

```text
rescribe <COMMAND> [PATHS...] [OPTIONS]
```

| Command | Behavior |
| --- | --- |
| `check` | Identify and report documentation that is inconsistent with the code or violates configured policies, without modifying source files. |
| `update` | Apply safe documentation corrections and report changes that require human review, modifying source files. |
| `accept` | Record that a reported finding is incorrect and the documentation is right as written. |
| `clean` | Clear cached analysis results (preserving local usage stats unless `--all` is specified). |
| `stats` | Display local supervision and cache usage statistics recorded in SQLite. |
| `install-skill` | Install or update the `rescribe-review` coding-agent skill. |
| `help` | Display command help. |

- `check` and `update` share the same analysis, member selection, section policies, file selection, configuration, caching, and reporting options.
- `check` must never modify source files. It may update the analysis cache unless caching is disabled.
- `check` reports inconsistency, not difference. A code change that leaves the documentation accurate is not a finding. Contradicted claims and policy violations are findings; behavior the documentation merely omits is not, although `update` may add it.
- `update` applies only safe changes unless `--allow-unsafe` is specified. Contract changes are reported for review (see section 7).
- There is no `--fix` option on `check`.

## 3. File and project selection

Both `check` and `update` accept zero or more positional paths. Supported paths include C# files, directories, .NET project files, and solution files.

```sh
rescribe check
rescribe check .
rescribe check src/
rescribe check Foo.cs Bar.cs
rescribe check MyApp.csproj
rescribe check MyApp.sln
rescribe update src/Foo.cs --project MyApp.csproj
```

When no paths are supplied, ReScribe automatically discovers the workspace. Directory selection is recursive.

| Option | Behavior |
| --- | --- |
| `[PATHS...]` | Files, directories, projects, or solutions to process. |
| `--project PATH` | Explicitly specify the project providing semantic analysis context. |
| `--exclude GLOB` | Exclude matching files. |
| `--force-exclude` | Apply exclusions even to explicitly supplied file paths. |
| `--show-files` | Display selected files without performing documentation analysis. |

File selection determines which source files are checked or updated, not the scope of semantic information available during analysis. A selected file is analyzed using its owning project's full transitive semantic context (including referenced projects and source-generated trees) via Roslyn's out-of-process `MSBuildWorkspace`, without modifying files outside the selection.

Workspace discovery and loading follow deterministic rules:

- Supported workspace files are `.slnx`, `.sln`, and `.csproj`. Explicit `--project` or a workspace file passed as a positional path is loaded directly.
- When given `.cs` files, directories, or no paths, ReScribe walks upward to locate the nearest `.slnx`/`.sln` (or `.csproj` if no solution exists). Multiple candidate solutions (or multiple projects with no solution) at that level fail with exit code `2` rather than guessing.
- For file-scoped invocations (such as Git pre-commit hooks passing specific `.cs` paths), ReScribe uses the nearest solution to detect multi-project linked-file ownership without invoking MSBuild, then loads only the owning `.csproj`(s) and their transitive `<ProjectReference>` closure in a single workspace open (falling back to the full solution only if dynamic MSBuild `<Compile>` rules leave a file unmatched). Solution-level, directory-level, and default no-path invocations load the discovered solution directly.
- ReScribe does not auto-run `dotnet restore`. Before invoking MSBuild, it deterministically checks required restore assets (`obj/project.assets.json`) across the target project closure and verifies project load health after workspace open. If restore assets are missing or design-time loading fails for a project owning or referenced by selected files, ReScribe emits an actionable diagnostic, makes no edits to affected files, and exits with code `2`. Unrelated broken projects in the same solution are ignored on file-scoped runs and emit a stderr warning without blocking on full-solution runs.
- For a multi-targeted project, ReScribe deterministically selects the highest TFM by default (logged in verbose output). When a linked file belongs to multiple distinct projects, ReScribe fails with exit code `2` listing the candidates and requires `--project`.

Default discovery respects `.gitignore` and excludes build artifacts (`bin/`, `obj/`) and auto-generated code (`*.g.cs`, `*.Designer.cs`, `<auto-generated>` headers, and `[GeneratedCode]` declared on the file's own syntax tree). Explicit-path exclusions follow the `--force-exclude` policy.

Exclusion patterns (`exclude` in `rescribe.toml` and `--exclude GLOB` on the CLI) use `.gitignore`-style glob syntax (`*`, `?`, `**`, trailing `/` for directories, with `/` normalized cross-platform): patterns without a `/` match at any depth (e.g., `*.AutoGen.cs`, `Migrations/`), while patterns containing a `/` are anchored to the `rescribe.toml` or workspace root (e.g., `src/Legacy/**`). CLI `--exclude` extends (adds to) `rescribe.toml` exclusions rather than replacing them, and exclusion lists are purely subtractive (no `!` re-inclusion).

## 4. Member visibility

```text
--min-visibility <public|internal|private>
```

Default: `internal`.

The option controls the minimum effective visibility of members whose documentation is checked or updated. The following table defines the proposed three visibility groups; it is not a literal ordering of C# accessibility modifiers.

| Effective accessibility | `public` | `internal` (default) | `private` |
| --- | :---: | :---: | :---: |
| `public` | Yes | Yes | Yes |
| `protected internal` | Yes | Yes | Yes |
| `protected` | Yes | Yes | Yes |
| `internal` | No | Yes | Yes |
| `private protected` | No | Yes | Yes |
| `private` | No | No | Yes |
| `file` | No | No | Yes |

Effective visibility accounts for containing types by walking the full containing-symbol chain. For example, a `public` method in an `internal` class is effectively `internal`. Explicit interface implementations take the effective visibility of the interface they implement rather than `private`, because callers invoke them through that interface contract. The `public` group includes externally accessible inheritance contracts. The `private` group includes all accessibility levels.

```sh
rescribe check --min-visibility public
rescribe update --min-visibility private
```

The visibility option applies to all section policies, including `remove`.

## 5. Documentation section policies

### 5.1 Policies

Every independently managed XML documentation section has one of four policies.

| Policy | Check existing accuracy | Generate missing applicable sections | Correct stale sections | Remove all occurrences |
| --- | :---: | :---: | :---: | :---: |
| `required` | Yes | Yes | Yes | No |
| `optional` | Yes | No | Yes | No |
| `remove` | No | No | No | Yes |
| `ignore` | No | No | No | No |

- `required`: applicable documentation must exist and accurately describe the code.
- `optional`: existing documentation must remain accurate, but absent documentation is not a violation.
- `remove`: the section is prohibited. Its presence is a violation regardless of its content.
- `ignore`: the section is unmanaged. ReScribe neither checks nor modifies it.

`remove` and `ignore` are deliberately distinct. Ignored documentation is preserved, even when stale. Removed documentation is prohibited and deleted by `update`.

### 5.2 Behavior by command

| Policy | Condition | `check` | `update` |
| --- | --- | --- | --- |
| `required` | Applicable section missing | Report violation | Generate section |
| `required` | Section stale | Report violation | Correct section if safe; otherwise report for review |
| `required` | Section accurate | Pass | Preserve |
| `optional` | Section missing | Pass | Do nothing |
| `optional` | Section stale | Report violation | Correct section if safe; otherwise report for review |
| `optional` | Section accurate | Pass | Preserve |
| `remove` | Section present | Report violation | Remove section |
| `remove` | Section absent | Pass | Do nothing |
| `ignore` | Any condition | Do not evaluate | Preserve |

For managed sections, obsolete documentation (such as a `param` entry for a deleted parameter) is a violation: `check` reports it and `update` removes it. The `remove` policy removes every occurrence of the selected section, not just obsolete occurrences.

The same policies govern both commands. An update should not rewrite correct documentation merely to change wording or style. Corrections that would rewrite or remove an existing behavioral claim are contract changes and follow section 7.

### 5.3 V1 section support and defaults

V1 supports semantic generation and maintenance for five documentation section types. It also supports deterministic removal and preservation of other recognized section types even when semantic analysis is not implemented.

| Section | Purpose | Required | Optional | Remove | Ignore | Built-in default |
| --- | --- | :---: | :---: | :---: | :---: | --- |
| `summary` | Member purpose and behavior | Yes | Yes | Yes | Yes | `required` |
| `param` | Parameters | Yes | Yes | Yes | Yes | `required` |
| `returns` | Return value | Yes | Yes | Yes | Yes | `required` |
| `typeparam` | Generic type parameters | Yes | Yes | Yes | Yes | `required` |
| `value` | Property value | Yes | Yes | Yes | Yes | `optional` |
| `exception` | Exceptions thrown | No | No | Yes | Yes | `ignore` |
| `remarks` | Additional information | No | No | Yes | Yes | `ignore` |
| `example` | Usage examples | No | No | Yes | Yes | `ignore` |
| `seealso` | Related APIs | No | No | Yes | Yes | `ignore` |
| Other / custom tags | Other top-level XML tags (e.g., `<response>`, `<permission>`, `<note>`) | Not supported in V1 | Not supported in V1 | Not supported in V1 | Always preserved | Preserved untouched |

The built-in defaults are intended to be useful without configuration and conservative about modifications. No section defaults to `remove`. Newly supported sections added after V1 must default to `ignore` to avoid unexpected behavior when upgrading ReScribe.

The project-specific policy `exception = "remove"` is a supported preference, not a global product default.

**Closed V1 selector set and structural directives:** Only the 9 named section types above (`summary`, `param`, `returns`, `typeparam`, `value`, `exception`, `remarks`, `example`, `seealso`) are valid section selectors in V1, and `all` expands only to those 9. Any unrecognized section name or unsupported policy/section combination produces an actionable configuration error (exit code `2`) rather than being silently ignored. Unknown/custom top-level XML tags are always preserved untouched in V1. Structural directives (`<inheritdoc>` and `<include>`) are not configurable section policies and are never removable via section policies or `all`: `<inheritdoc>` is governed by the inheritance rules in section 5.4, and `<include>` is preserved untouched as externally supplied documentation (so members documented via `<include>` do not produce false "missing `<summary>`" findings).

### 5.4 Applicability and preservation

- Required sections are required only where applicable, determined deterministically from Roslyn symbol shape before any LLM call:
  - `summary` applies to all in-scope types and members.
  - `param` applies to methods, constructors, delegates, indexers, and primary-constructor or record types with parameters.
  - `typeparam` applies to types, methods, and delegates that declare type parameters.
  - `value` applies to properties and indexers (never `returns`).
  - `returns` applies to non-`void` methods and delegates, **excluding bare `Task` and `ValueTask`** (no result value). Bare `Task`/`ValueTask` methods do not require `returns` (though an existing `returns` is checked if present); `Task<T>` and `ValueTask<T>` require `returns` describing the resulting `T`.
- Accurate documentation must be preserved rather than regenerated.
- Ignored and unsupported sections must be preserved unless a supported `remove` policy explicitly applies.
- Inline XML elements such as `see`, `paramref`, and `c` are documentation markup, not independently configurable sections. Preserve the XML structure and valid markup in retained documentation.
- Inherited documentation (`inheritdoc`) is resolved conservatively at the source level (never silently choosing a "first matching interface"):
  - When an override or interface implementation has exactly one resolvable target and does not materially alter its contract, `update` prefers `<inheritdoc/>` over duplicating prose.
  - Multiple plausible interface targets produce an ambiguity finding requiring an explicit `cref` or local documentation.
  - A broken `cref`, cycle, or an in-solution target that lacks documentation is reported as unresolved inheritance and does not satisfy `check`. If `<inheritdoc/>` resolves cleanly to a valid external metadata symbol (e.g., BCL or NuGet) whose XML file is not available locally, it is treated as valid.
  - Inherited `param` and `typeparam` entries are mapped by ordinal so renamed parameters in overrides do not produce false findings. Local tags alongside `<inheritdoc/>` override the corresponding inherited tags.
- Partial declarations have a single canonical documentation owner:
  - Partial members follow C# compiler precedence (the implementing declaration wins if both are documented; otherwise the documented defining declaration). When adding missing documentation, `update` writes to the defining declaration if writable, or to the implementing declaration if the defining declaration is source-generated.
  - Partial types have one canonical documented part; duplicate `summary` blocks on other parts are reported.
- Deterministic operations, including removing prohibited sections, should not require an LLM call.
- `update` is a documentation-only operation and must not change executable code. Edits are applied deterministically to owned XML spans (matching existing indentation, `///` prefixes, and line endings, without whole-document formatting), and any write is aborted unless bytes outside owned spans are identical, non-documentation C# tokens and preprocessor directives are identical, and reparsing introduces no new XML or syntax diagnostics.
- Malformed existing XML documentation blocks (e.g., CS1570 / unclosed tags) are not automatically edited or repaired; they are left untouched and reported as findings.

### 5.5 CLI section options

The following options are shared by `check` and `update`.

| Option | Behavior |
| --- | --- |
| `--require SECTION` | Set the section policy to `required`. |
| `--optional SECTION` | Set the section policy to `optional`. |
| `--remove SECTION` | Set the section policy to `remove`. |
| `--ignore SECTION` | Set the section policy to `ignore`. |

Each option accepts section names, comma-separated section lists, and repeated occurrences. The special selector `all` establishes a baseline policy for supported section selectors. Explicit section assignments take precedence over `all` within the same configuration layer, regardless of argument order.

```sh
rescribe check --remove exception
rescribe update --remove exception
rescribe update --optional typeparam
rescribe check --ignore param,returns,typeparam
rescribe update --ignore all --require summary --remove exception
```

An effective policy that is unsupported for a selected section (including via `all`, unless overridden by an explicit section assignment in the same layer) is a configuration error (exit code `2`). Assigning multiple different policies to the same specific section within one CLI invocation (for example, `--require summary --ignore summary`) is also a configuration error (exit code `2`).

### 5.6 Section policies and diagnostic rules

Section policies describe which documentation is maintained and how. Diagnostic rules describe what constitutes a violation and how it is reported.

V1 exposes configurable section policies, but not a general-purpose diagnostic rule selection or per-rule severity configuration system. Stable diagnostic identifiers should nevertheless be used so that such a system can be added later.

## 6. Configuration and defaults

### 6.1 Configuration sources

V1 supports command-line options, `rescribe.toml`, and `.editorconfig`. EditorConfig integration is a V1 requirement, not a deferred feature.

Section policies and member visibility can be configured in all three sources. The same policy names and defaults apply regardless of the configuration mechanism.

| Setting | TOML | EditorConfig | CLI |
| --- | :---: | :---: | :---: |
| Section policies | Yes | Yes | Yes |
| Minimum member visibility | Yes | Yes | Yes |
| LLM provider and model | Yes | No | Yes (`--provider`, `--model`) |
| Cache settings | Yes | No | Yes |
| File exclusions | Yes | No | Yes |
| Output format | Yes | No | Yes |
| Execution behavior | Yes | No | Yes |

EditorConfig primarily describes source-level documentation standards. TOML primarily describes project-wide defaults and ReScribe's operational behavior. Intentional overlap allows users to choose where they configure documentation standards.

### 6.2 Default resolution

ReScribe follows an inheritance-and-override configuration model, similar to ty's rule policies.

1. Every documentation section has a built-in default policy.
2. When no section policies are specified, use the built-in defaults.
3. When some policies are specified, override only those policies; unspecified sections retain their inherited values.
4. The explicit `all` selector replaces the inherited section-policy baseline at its configuration layer.
5. Individual section assignments override `all` within that same layer.
6. No section is removed by default, and newly supported sections default to `ignore`.

Specifying a single section must not implicitly disable other sections.

For example, this partial configuration adds a prohibition on exception documentation while preserving all other defaults:

```toml
[sections]
exception = "remove"
```

A user who wants to define their own documentation standards from scratch can reset the baseline explicitly:

```toml
[sections]
all = "ignore"
summary = "required"
param = "required"
returns = "required"
exception = "remove"
```

### 6.3 Configuration precedence

From highest to lowest priority:

1. Command-line arguments.
2. Effective `.editorconfig` settings for the file being processed.
3. Project-wide `rescribe.toml` settings.
4. Built-in defaults.

Resolve settings on a per-setting, per-file basis. Apply lower-priority settings first, then higher-priority overrides. A higher-priority `all` selector replaces the inherited section baseline, including section-specific assignments inherited from lower-priority layers. Individual assignments at that same layer then override the baseline.

For example:

```toml
# rescribe.toml
[sections]
exception = "remove"
```

```ini
# .editorconfig
[*.cs]
rescribe_section_typeparam = optional
```

```sh
rescribe update --ignore returns
```

Effective policies for a matching C# file:

| Section | Policy | Source |
| --- | --- | --- |
| `summary` | `required` | Built-in default |
| `param` | `required` | Built-in default |
| `returns` | `ignore` | CLI |
| `typeparam` | `optional` | EditorConfig |
| `exception` | `remove` | TOML |
| `value` | `optional` | Built-in default |

### 6.4 TOML configuration

ReScribe automatically discovers the closest `rescribe.toml` by walking upward from the workspace or target directory (unless `--config PATH` is explicitly supplied). Only this single closest project configuration file is loaded; parent `rescribe.toml` files are not cascade-merged.

Example:

```toml
min_visibility = "internal"
exclude = ["**/Migrations/**"]
output_format = "concise"
# cache_dir = ".rescribe/cache"

[llm]
provider = "anthropic"              # openai | anthropic | gemini | azure-openai | openai-compatible
model = "claude-haiku-5-5"
# endpoint = "http://localhost:11434/v1"
# api_key_env = "ANTHROPIC_API_KEY" # defaults to provider's standard env var
# concurrency = 6
# max_retries = 3
# timeout_seconds = 60

[sections]
summary = "required"
param = "required"
returns = "required"
typeparam = "required"
value = "optional"
exception = "remove"
```

Supported V1 TOML keys:
- Top-level: `min_visibility` (default `"internal"`), `exclude` (array of `.gitignore`-style globs), `output_format` (`"concise" | "full" | "json"`, default `"concise"`), `cache_dir` (default `".rescribe/cache"`).
- `[llm]`: `provider` (required before external calls), `model` (required), optional `endpoint` (custom/local base URL), optional `api_key_env` (defaults to the provider's standard API-key env var), optional `concurrency` (default `6`), optional `max_retries` (default `3`), optional `timeout_seconds` (default `60`).
- `[sections]`: `all` plus any of the 9 V1 section selectors.

Unknown keys in `rescribe.toml` fail fast with a configuration error (exit code `2`).

### 6.5 EditorConfig configuration

Use standard EditorConfig hierarchy and file matching: walk upward until `root = true` or the filesystem root, applying matching sections from parent to child and top to bottom (closer files win; later matching blocks win). Setting a key to `unset` removes its EditorConfig value so it falls back to `rescribe.toml` (or built-in defaults). Setting `rescribe_section_all` resets the section baseline at the point that matching block is applied, while explicit section keys in the same or later matching blocks override it. ReScribe-specific keys avoid conflicts with existing .NET and Roslyn settings.

```ini
root = true

[*.cs]
rescribe_min_visibility = internal
rescribe_section_summary = required
rescribe_section_param = required
rescribe_section_returns = required
rescribe_section_typeparam = required
rescribe_section_exception = remove
```

The `all` selector is available in EditorConfig as well:

```ini
[*.cs]
rescribe_section_all = ignore
rescribe_section_summary = required
rescribe_section_exception = remove
```

Different files can have different documentation standards:

```ini
[*.cs]
rescribe_section_exception = remove

[src/PublicApi/**.cs]
rescribe_section_value = required

[tests/**.cs]
rescribe_section_all = ignore
rescribe_section_summary = optional
```

### 6.6 Configuration inspection and options

| Option | Behavior |
| --- | --- |
| `--config PATH` | Use a specific TOML configuration file. |
| `--isolated` | Ignore automatically discovered configuration files. |
| `--show-settings` | Display effective configuration without performing documentation analysis. |

Because EditorConfig can vary by file, `--show-settings` must expose effective file-specific policies and their sources. It should also show the origins of other relevant settings, without exposing credentials or secrets.

```sh
rescribe check src/Metric.cs --show-settings
```

Illustrative output:

```text
File: src/Metric.cs

Minimum visibility: internal      [default]

Section policies:
  summary:    required            [default]
  param:      required            [default]
  returns:    required            [default]
  typeparam:  optional            [.editorconfig:8]
  exception:  remove              [rescribe.toml:3]
  value:      optional            [default]
```

### 6.7 Environment and credentials

An LLM provider must be explicitly configured before ReScribe sends source code to any external endpoint; running without a configured provider fails with exit code `2` rather than falling back to an external default. Credentials come from environment variables (the provider's standard variable such as `OPENAI_API_KEY`, `ANTHROPIC_API_KEY`, `GEMINI_API_KEY`, `AZURE_OPENAI_API_KEY`, or a custom variable named by `[llm].api_key_env`), never from committed configuration files. User-level global configuration (`~/.config/rescribe/...`) and general `RESCRIBE_*` environment-based setting overrides are not supported in V1 so local and CI runs remain consistent under the four-layer precedence model.

## 7. Update behavior, review, and accept

### 7.1 Claims

A **claim** is a single statement in a member's documentation that a caller could rely on or a test could check, such as "the upper bound is inclusive" or "throws `ArgumentOutOfRangeException` when `start` is negative". Wording, style, and restatements of the signature are not claims. A member's existing claims include documentation it inherits from interfaces or base members.

Analysis judges each existing claim against the code:

| Judgment | Meaning | Result |
| --- | --- | --- |
| Supported | The visible code delivers the claim. | Preserved. |
| Contradicted | The code deciding the claim is visible and does not deliver it, including a promised behavior that is not implemented. | Preserved and reported. |
| Unverifiable | The deciding code is not visible or not decidable, or the claim is a caller obligation. Examples: members without a body, injected implementations, code without source, external effects. | Preserved; not reported. |

A claim concerns the member's own behavior; guards performed by callers do not support it.

**Visible code** is the analysis context, which ReScribe selects deterministically from compiler-resolved symbol relationships:

- the member's declaration, body, and existing documentation (the target member's own body is never truncated)
- its containing type's signature header (declaration, attributes, base types, generic constraints) and only the fields and properties the member actually references
- the documentation of the interface or base members it implements or overrides
- for each member it calls or references (resolved to the exact Roslyn-bound overload — unrelated sibling overloads are excluded):
  - if that member is documented, its declaration and documentation (not its body)
  - if it is undocumented with source (including custom-logic computed properties and method-group targets, but excluding source-generated bodies), its body, expanded breadth-first up to **depth 3** (deterministic tie-break by Roslyn documentation ID)
  - for auto-properties, declaration and initializer only; for source-generated callees (`*.g.cs` / `[GeneratedCode]`), declaration, attributes, and any doc comment only (never generated bodies)
  - otherwise (external metadata, injected interfaces, virtual dispatch, or invoked delegate parameters/fields/events), its declaration and any available documentation; inline lambdas are already part of the member body

Context expansion targets a **4,000-token soft target / 6,000-token hard cap** (excluding the system prompt; no user-facing token-budget knobs in V1). Any optional callee expansion dropped for budget emits an explicit `[omitted for context budget]` marker and is treated as not visible, so claims depending on it evaluate as unverifiable rather than contradicted. Callers, tests, text search, and embedding retrieval are not used.

### 7.2 Safe changes and contract changes

`update` divides corrections into two kinds:

- **Safe changes** are applied without review:
  - Generating missing documentation for undocumented members. When behavior is partially visible or opaque (such as calls through injected interfaces or code excluded by the context budget), `update` writes a minimal, high-level description supported by visible evidence and omits unverifiable claims.
  - Adding new, material claims supported by visible code that no existing claim contradicts.
  - Additive clarifications that do not conflict with existing wording (a clarification is safe only if a caller relying on the existing wording could not be surprised or broken by the new wording).
  - Deterministic structural and policy cleanup: removing prohibited sections, removing structurally invalid tags (such as an orphaned `<param>` for a deleted parameter or `<returns>` on a `void` method), and applying `<inheritdoc/>` where appropriate. When an orphaned `<param>` exists alongside an undocumented parameter, the existing comment is preserved as context for analysis so behavioral constraints can be carried forward if still supported or reported if contradicted.
- **Contract changes** modify, weaken, narrow, or remove any existing behavioral claim, including resolving a contradiction between documentation and code. They are never applied without review unless `--allow-unsafe` is specified. Each is reported with a finding ID, and `update` exits with code `1` while any remain.

Because modifying or removing an existing behavioral claim is never safe unattended, `update` operates purely on the current state and does not require change provenance (whether code or documentation changed).

`update` edits documentation at the claim level. Text that is not affected by a change is preserved verbatim; documentation is never regenerated wholesale. Supported claims are never reworded.

`update` is idempotent. Running `update` or `check` again on unchanged code and documentation produces no edits and no findings.

Documentation generated where no claim exists is derived from available evidence, including the implementation. When a member's name or signature disagrees with its implementation about a detail, that detail is omitted.

| Option | Behavior |
| --- | --- |
| `--allow-unsafe` | Also apply contract changes ReScribe judges appropriate. Every applied contract change is listed in the output. |

```sh
rescribe update
rescribe update --allow-unsafe
```

### 7.3 Review

Each change requiring review is reported with the affected claim, what the code currently does, the supporting evidence, and a recommendation such as "likely intentional change" or "likely defect". Recommendations are based on the current code and documentation; ReScribe does not compare against previous versions.

Developers resolve review items directly or through a coding agent using the ReScribe review skill. The skill runs `update`, presents each remaining item with its recommendation, waits for the developer's decision, and then edits the code or documentation or runs `accept`. The skill must not resolve a conflict without the developer's decision. Resolutions take three forms:

| Decision | Resolution |
| --- | --- |
| The code is wrong | Fix the code. |
| The documentation is wrong | Edit the documentation, or apply the change with `--allow-unsafe`. |
| The finding is wrong | `rescribe accept <FINDING-ID>` |

ReScribe ships a single Agent Skills-standard `SKILL.md` (`rescribe-review`), installed explicitly via `rescribe install-skill`:

```text
rescribe install-skill [--project] [--path DIR]
```

- Default installation location: `~/.agents/skills/rescribe-review/SKILL.md`.
- `--project` installs into `.agents/skills/rescribe-review/SKILL.md` in the current workspace; `--path DIR` installs into a custom agent skills directory (such as `~/.claude/skills/`).
- Re-running `rescribe install-skill` overwrites/updates the skill cleanly with the version bundled in the CLI (the skill embeds its CLI version to detect staleness).
- `check` and `update` never silently write skill files. When `update` exits with review items on an interactive terminal and no installed skill is detected, it prints a one-line stderr hint suggesting `rescribe install-skill`.

### 7.4 Accept

```text
rescribe accept <FINDING-ID>... [--reason TEXT]
```

`accept` records an **affirmation** that the documentation is correct as written and the finding is not. Each `<FINDING-ID>` (format `f-<8hex>`, see section 9) is resolved against recent findings stored in the local SQLite cache; if an ID is unknown or stale, `accept` fails with exit code `2` and directs the developer to re-run `check` or `update`.

Affirmations are stored in `.rescribe/affirmations.toml`, anchored at the workspace root (next to `rescribe.toml`, or the discovered solution/project root if no `rescribe.toml` exists), and intended to be committed so CI and other clones honor them. The file is not created until the first `rescribe accept`. Entries use TOML `schema_version = 1` with a `[[affirmation]]` array sorted deterministically by `(member, claim)` and containing no volatile fields (no timestamps, usernames, or line numbers):

```toml
schema_version = 1

[[affirmation]]
member = "M:MyApp.Billing.DiscountEngine.Apply(System.Decimal,System.Int32)"
claim = "Returns zero when the discount code is expired."
code_hash = "sha256:4f8b9c...e1a2"
reason = "Expired codes are filtered before Apply is called." # optional
```

An affirmation suppresses its finding while valid. It expires when the member's code changes — including relevant semantic dependencies (its analysis context, section 7.1) and relevant parse options (such as `#if` symbols) — or when the affirmed claim text is edited or removed. Model, prompt, and unrelated configuration changes do not expire affirmations. After expiry the member is analyzed again, with the recorded reason supplied as context. `update` removes affirmations for members that no longer exist.

`accept` is not used to defer a real defect: a finding the developer agrees with remains open until the code or documentation changes.

## 8. Caching and incremental analysis

ReScribe caches analysis results by default to avoid unnecessary LLM calls. Repeated execution against unchanged code and documentation should be fast and should not incur additional LLM costs for already valid cached results.

| Option | Behavior |
| --- | --- |
| `--no-cache` | Neither read nor write persistent cached analysis results. |
| `--force` | Force fresh analysis, updating cached results. |
| `--cache-dir PATH` | Override the cache location. |
| `rescribe clean [--all]` | Clear cached analysis results (preserves local usage stats unless `--all` is specified). |
| `rescribe stats` | Display local supervision and cache usage statistics (supports `--output-format json`, `--cache-dir`). |

Cache validity uses exact content hashing of each target's freshly reconstructed analysis packet from the current Roslyn compilation, including canonical source, current documentation, sorted semantic dependencies (everything in the analysis context, section 7.1, including the documentation of called members), relevant parse options (language version and `#if` preprocessor symbols), effective per-target policy (rather than whole configuration files), prompt/schema/extractor version, and model identity. Semantic or similarity-based caching is not used.

In `update`, in-scope targets are analyzed bottom-up (callees before callers, breaking cycles deterministically by documentation ID) so a callee's documentation update is immediately visible to its callers within the same run. Deterministic checks and removals do not require model calls. Cache internals beyond these validity rules are outside the CLI specification.

The cache is a local SQLite database (`cache.db`) stored in `.rescribe/cache/` by default (overridable via `--cache-dir` or `cache_dir` in `rescribe.toml`). ReScribe creates the directory and database automatically when absent and writes a self-ignoring `.rescribe/cache/.gitignore` containing `*` so the machine-local cache is never accidentally committed while `.rescribe/affirmations.toml` remains tracked by Git. Deleting the cache never changes which findings are valid, only how much analysis must be repeated. Committed decisions such as affirmations are stored separately (section 7.4). The database also records local usage signals (total runs, cache hit rate, review items per run, accepted affirmations, and later manual edits to generated documentation while code is unchanged) to measure supervision in real use, viewable via `rescribe stats`. These signals are never sent anywhere. `rescribe clean` clears cached analysis entries while preserving usage stats unless `--all` is passed.

## 9. Diagnostic output

```text
--output-format <concise|full|json>
```

| Format | Behavior |
| --- | --- |
| `concise` | MSBuild-compatible single-line diagnostics. Default. |
| `full` | Detailed diagnostics with explanations and source context. |
| `json` | Structured, machine-readable results. |

Use stable 4-digit .NET-style diagnostic identifiers grouped by family:

- `RS1xxx` — Semantic behavioral contract findings (e.g., `RS1001`: contradicted claim).
- `RS2xxx` — Deterministic structural, policy, and inheritance findings (e.g., `RS2001`: missing required section, `RS2002`: prohibited section present, `RS2003`: obsolete tag, `RS2004`: malformed XML, `RS2005`: ambiguous `<inheritdoc/>`, `RS2006`: unresolved `<inheritdoc/>`, `RS2007`: duplicate partial documentation).
- `RS9xxx` — Operational and tool failures that exit with code `2` (e.g., `RS9001`: configuration error, `RS9002`: workspace/restore/load failure, `RS9003`: analysis/provider failure, `RS9004`: post-edit verification failure).

Findings do not have severity tiers (there is no error vs. warning split); all reported documentation findings (`RS1xxx` / `RS2xxx`) are flat and cause exit code `1`, while operational failures (`RS9xxx`) cause exit code `2`. Acceptable semantic findings carry a deterministic Git-style short **finding ID**: `f-` + the first 8 lowercase hex characters of `SHA256(memberDocId + "\0" + normalizedClaimText)` (e.g., `f-9a3c1e4b`). Example output:

```text
src/Metric.cs(24,9): RS1001 [f-9a3c1e4b]: Contradicted claim in summary
src/Prompt.cs(42,5): RS2001: Missing parameter description for 'template'

Checked 42 files. Found 2 findings.
```

The JSON format is the primary interface for the review skill and other automation. Both `check` and `update` emit one shared, versioned JSON envelope (`schema_version: 1`) containing:
- `schema_version`, `command` (`"check" | "update"`), and `complete` (`bool`)
- `summary`: counts (`files_checked`, `members_analyzed`, `cache_hits`, `applied_safe`, `applied_unsafe`, `review_required`, `findings_total`, `errors_total`)
- `findings`: array of remaining/blocking items (`diagnostic_id`, `finding_id` or `null`, `file`, `line`, `column`, `member`, `section`, `message`; plus for contract conflicts: `claim`, `observed_behavior`, `evidence`, and `recommendation` of `"likely_intentional_change" | "likely_defect" | "uncertain"`)
- `applied`: array of edits written by `update` (always `[]` on `check`), each with `file`, `member`, `section`, `action` (`"added" | "updated" | "removed" | "inheritdoc"`), and `category` (`"safe" | "unsafe"`)
- `errors`: array of `RS9xxx` operational failures (`diagnostic_id`, `file`, `member`, `message`)

Primary results go to stdout. Operational logs, retry notices, and progress go to stderr. Machine-readable stdout must not contain unrelated progress or log output, and `--output-format json` must always emit valid JSON — including on zero findings or mid-run operational failure (in which case the JSON report includes `"complete": false` alongside completed findings and error details, and the command exits with code `2`). Future formats may include SARIF and GitHub Actions annotations.

## 10. Exit codes

| Code | Meaning |
| --- | --- |
| `0` | Execution succeeded with no outstanding blocking issues. |
| `1` | `check`: documentation findings remain. `update`: changes requiring review remain. |
| `2` | Execution failed because of an operational or configuration error. |

| Option | Behavior |
| --- | --- |
| `--exit-zero` | Suppress failing exit status caused by documentation findings, but not operational failures. |

Exit-code precedence is strict: **`2` always wins over `1`** when both operational failures and documentation findings occur in the same run, and `2` is never suppressed by `--exit-zero`.

A failed project load, invalid configuration, failed model call (including refusals, truncations, or schema/ID validation failures after bounded retries), or other inability to complete required analysis must not be reported as successful verification. Transient provider errors (`429`, `5xx`, timeouts) use bounded exponential backoff honoring `Retry-After`. Completed member results are persisted to the local SQLite cache incrementally and updated source files are written atomically per file, so re-running after an interruption automatically resumes without re-analyzing completed members. When semantic analysis fails for a file (for example, syntax errors blocking the semantic model or unresolved metadata references), `update` maintains file-level atomicity: it applies no partial edits to that file, emits a distinct tool-failure diagnostic, and exits with code `2`. Applying safe changes does not by itself cause a nonzero exit.

## 11. General CLI options

| Option | Behavior |
| --- | --- |
| `-h`, `--help` | Display help. |
| `--version` | Display version. |
| `-q`, `--quiet` | Suppress informational output. |
| `-v`, `--verbose` | Increase verbosity; repeatable. |
| `--no-progress` | Disable progress indicators. |
| `--color <auto\|always\|never>` | Control colored output. Default: `auto`. |
| `--` | End option parsing. |

All commands must be suitable for unattended execution. Disable animated progress when output is not connected to a terminal. Errors should be actionable. Established command-line options and machine-readable output should be treated as public interfaces.

## 12. Git hooks and CI integration

ReScribe is Git-agnostic. Git state management, staged-file selection, and staging modified files are the responsibility of external hook managers.

- Both `check` and `update` accept multiple file paths as positional arguments.
- Both operate on filesystem contents, not directly on the Git index.
- Neither command stages changes or requires a Git repository.
- Both support unattended execution and meaningful exit codes.
- Native `--staged`, `--stage`, and other Git-aware options are outside V1 scope.

| Workflow | Example |
| --- | --- |
| Pre-commit | `rescribe update Foo.cs Bar.cs` (applies safe changes; fails only when review is needed) |
| Pre-push verification | `rescribe check` |
| Review | Review skill, or resolve `rescribe update` findings manually (section 7.3) |
| CI | `rescribe check --output-format json` |

Illustrative configuration for the pre-commit framework:

```yaml
repos:
  - repo: local
    hooks:
      - id: rescribe
        name: ReScribe documentation update
        entry: rescribe update
        language: system
        files: '\.cs$'
        pass_filenames: true
        stages: [pre-commit]
```

The hook manager selects filenames and manages staged/unstaged changes, including restaging files that `update` modified. Some hook managers restage automatically (for example, lefthook's `stage_fixed`); others, such as the pre-commit framework, treat any modification as a failure and require the commit to be retried. Pre-push filename selection does not, by itself, guarantee that working-tree contents match the commits being pushed. ReScribe does not promise Git snapshot verification.

## 13. .NET distribution and integration

ReScribe is distributed as a NuGet .NET tool supporting global installation and project-local, manifest-pinned installation, following CSharpier and other .NET developer tools.

- **NuGet PackageId:** `ReScribe` (falling back to `ReScribe.Tool` only if `ReScribe` is unavailable on nuget.org at initial publication).
- **ToolCommandName:** `rescribe` (global: `rescribe check`; local manifest: `dotnet rescribe check`). No extra shorthand aliases (such as `rs`) are registered.

```sh
dotnet tool install --local ReScribe
dotnet tool restore
dotnet rescribe check
```

MSBuild-compatible diagnostics and machine-readable output provide an integration foundation for Visual Studio, VS Code, and CI. A dedicated IDE extension or Roslyn analyzer is not required by this V1 CLI specification.

## 14. Consolidated CLI reference

```text
Usage: rescribe <COMMAND> [PATHS...] [OPTIONS]

Commands:
  check                     Check documentation for issues
  update                    Apply safe corrections; report changes needing review
  accept FINDING-ID...      Record that a finding is incorrect
  clean                     Clear cached analysis results
  stats                     Display local supervision and cache usage statistics
  install-skill             Install or update the rescribe-review agent skill
  help                      Display command help

File selection (check/update):
  [PATHS...]                Files, directories, projects or solutions
  --project PATH            Specify semantic analysis context
  --exclude GLOB            Exclude matching files
  --force-exclude           Enforce exclusions on explicit paths
  --show-files              Display selected files

Member selection (check/update):
  --min-visibility LEVEL    public, internal, private
                            [default: internal]

Documentation section policies (check/update):
  --require SECTION         Require and maintain documentation
  --optional SECTION        Maintain existing documentation
  --remove SECTION          Prohibit and remove documentation
  --ignore SECTION          Leave documentation unmanaged

  Selectors: summary, param, returns, typeparam, value,
             exception, remarks, example, seealso, all
  Section/policy support is defined in the V1 section matrix.
  Comma-separated selectors and repeated options are accepted.

Configuration:
  --config PATH             Specify TOML configuration file
  --isolated                Ignore discovered configuration
  --show-settings           Display effective configuration
  --provider NAME           Override configured LLM provider
  --model NAME              Override configured LLM model

Caching:
  --no-cache                Disable persistent cache usage
  --force                   Force fresh analysis
  --cache-dir PATH          Override cache location [default: .rescribe/cache]

Output:
  --output-format FORMAT    concise, full, json
                            [default: concise]
  -q, --quiet               Suppress informational output
  -v, --verbose             Increase verbosity (repeatable)
  --no-progress             Disable progress indicators
  --color MODE              auto, always, never [default: auto]

Exit behavior:
  --exit-zero               Do not fail on documentation findings

Update-only options:
  --allow-unsafe            Also apply contract changes (listed in output)

Accept-only options:
  --reason TEXT             Record why the finding is incorrect

Clean-only options:
  --all                     Also clear local usage statistics

Install-skill options:
  --project                 Install into .agents/skills/ in current workspace
  --path DIR                Install into a specific agent skills directory

General:
  -h, --help                Display help
  --version                 Display version
  --                        End option parsing
```

## 15. Deferred capabilities

| Capability | Status |
| --- | --- |
| Git staging and staged-file selection | Out of scope for V1 |
| `check --fix` | Replaced by `update` |
| General diagnostic rule selection and suppression | Deferred |
| Configurable per-rule diagnostic severity | Deferred |
| Semantic analysis of `exception`, `remarks`, `example`, and `seealso` | Deferred; removal and preservation supported in V1 |
| LLM cost limits (concurrency is configurable in `[llm]`) | Deferred |
| Offline and cache-only execution | Deferred |
| SARIF and GitHub Actions output formats | Deferred |
| Dedicated IDE extension or Roslyn analyzer | Not required for V1 CLI |
| Interactive review UI | Replaced by the review skill |
| `update --diff` | Removed; use version-control diffs and `update` output |
| `--exit-non-zero-on-update` | Removed; safe changes do not fail the run |
| `--error-on-warning` and finding severities | Removed; revisit only if needed |
| Agent integrations other than the review skill | Deferred |
| Documentation quality findings in `check` (verbosity, implementation detail, signature restatement) | Not planned; quality is handled by generation and measured by the evaluation suite |
| Execution-backed (deep) checking from documentation-derived tests | Deferred; reconsider if evaluation shows a large detection gain |
| Text-search or embedding retrieval of analysis context | Not planned; reconsider if evaluation shows missed contracts only they recover |

## 16. Product design principles

1. **Convention over invention.** Favor familiar developer-tool terminology and behavior.
2. **Explicit source modification.** Checking and updating are separate commands.
3. **Project-aware, file-addressable.** Understand the broader project while restricting operations to selected files.
4. **Configuration over repetition.** Routine execution should require few or no options.
5. **Automation first.** Support unattended operation, stable exit codes, and machine-readable results.
6. **Incremental by default.** Avoid unnecessary LLM analysis.
7. **Diagnosable behavior.** Make effective settings, their origins, and file selection inspectable.
8. **Minimal command surface.** Add options only when they serve distinct needs.
9. **Native to .NET.** Follow established .NET conventions for distribution, project discovery, diagnostics, and EditorConfig.
10. **Separation of concerns.** Delegate source-control management to external tools.
11. **No silent failures.** Inability to verify documentation is not successful verification.
12. **Section ownership.** Modify only documentation that ReScribe is configured to manage or remove.
13. **Minimal modification.** Preserve accurate managed documentation and all ignored content.
14. **Deterministic operations first.** Avoid LLM calls when semantic judgment is unnecessary.
15. **Predictable defaults.** Partial configuration overrides individual settings; newly supported sections do not silently become managed.
16. **Humans decide contract changes.** ReScribe never rewrites or removes an existing behavioral claim without developer review or explicit `--allow-unsafe`.

## 17. Remaining decisions and assumptions

All previously open V1 product and CLI specification decisions have been resolved as of 2026-12-05 and incorporated into the sections above (section defaults and closed 9-selector set in §5.3, `.gitignore`-style exclusion globs in §3, `rescribe.toml` schema and credentials-only env vars in §6.4/§6.7, context depth/budget/edge cases in §7.1, `rescribe install-skill` in §7.3, `.rescribe/affirmations.toml` in §7.4, `.rescribe/cache/` with auto-`.gitignore` and `rescribe stats` in §8, `RSxxxx`/`f-<8hex>` IDs and JSON envelope in §9, exit-code precedence in §10, and `ReScribe`/`rescribe` packaging in §13). No blocking product design questions remain before V1 PRD authoring.

## 18. Reference tools

These are design precedents rather than dependencies or claims that ReScribe reproduces their behavior exactly.

- [CSharpier CLI](https://csharpier.com/docs/CLI) and [configuration](https://csharpier.com/docs/Configuration): separate check/format operations and .NET tool conventions.
- [ty CLI](https://docs.astral.sh/ty/reference/cli/) and [rules](https://docs.astral.sh/ty/rules/): policy-based rule configuration, defaults, and the `all` selector.
- [Ruff configuration](https://docs.astral.sh/ruff/configuration/) and [settings](https://docs.astral.sh/ruff/settings/): file selection, configuration, diagnostics, and inspection.
- [dotnet format](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-format): .NET workspace awareness and file filtering.
- [C# XML documentation recommended tags](https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/xmldoc/recommended-tags): documentation section vocabulary.
- [EditorConfig](https://editorconfig.org/): hierarchical file-specific configuration.
- [pre-commit](https://pre-commit.com/): external Git hook integration.
- [Command Line Interface Guidelines](https://clig.dev/): automation-friendly CLI behavior.
