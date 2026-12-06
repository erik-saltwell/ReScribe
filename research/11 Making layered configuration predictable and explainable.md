# Configuration Precedence and Resolution in ReScribe

ReScribe must merge settings from built-in defaults, project config files (e.g. TOML), per-file EditorConfig, and CLI arguments. Existing tools follow well-defined rules: closer files override distant ones; later sections override earlier ones; and explicit “unset” resets a key to defaults. We surveyed the **EditorConfig spec** and implementations, **Roslyn analyzer** precedence, and Python tools **Ruff** and **Ty**, extracting their merge rules. Below we summarize each approach, provide examples of nested and conflicting settings, and recommend a V1 policy for ReScribe.

## EditorConfig (spec and implementations) 

The EditorConfig specification (v0.17.2) defines how `.editorconfig` files are found and merged. When resolving an EditorConfig property for a file, cores search from the file’s directory upward until the filesystem root or a `root = true` is found. All matching sections (file globs) in each file are applied in order; within one `.editorconfig`, *later* sections override earlier ones, and among multiple `.editorconfig` files, the *closest* (deepest) file wins. In addition, any section named `[*]` (all files) provides a baseline that more specific globs may override. For example, in
```ini
# /project/.editorconfig
[*]
indent_style = space

[*.cs]
indent_size = 4
```
C# files (`*.cs`) will inherit `indent_style = space` from `[*]`, then apply `indent_size = 4` from `[*.cs]` (which overrides the baseline indent size). If `[*.cs]` appeared below `[*]` (as above), its pairs override the earlier ones. If two `[*.cs]` sections occur, the **last one wins** for any overlapping keys.

The special value `unset` can appear as a value to remove a previously set pair. For instance:
```ini
[*]
indent_size = 4

[*.md]
indent_size = unset
```
Here a Markdown file (`.md`) ends up with no `indent_size` from EditorConfig, falling back to ReScribe’s built-in default (because `indent_size = unset` “removes the effect of that pair”). EditorConfig cores accept unknown keys but editors/plugins must ignore unsupported keys, so tools should simply skip any settings they don’t handle.

**Edge cases:** Because of the “closest wins” rule, if there are nested directories with multiple `.editorconfig` files, only the closest one (unless it has `root=true`) provides settings for deeper files. For example:

```
/project/.editorconfig:      [*] indent_size = 4
/project/foo/.editorconfig: [*.cs] indent_size = 2
```

A C# file in `project/foo/` sees `indent_size = 2` from the deeper file (overriding the parent’s 4). Within a single `.editorconfig`, a later section overrides an earlier one for the same key; e.g., if one wrote

```ini
[*.cs]
indent_size = 4

[*.cs]
indent_size = 2
```

then `indent_size = 2` wins. These rules (closest file, later wins) are codified in the official spec and implemented by all conformant cores.

## Roslyn Analyzers (C# code analysis)

Roslyn (the .NET compiler platform) uses EditorConfig files (and an optional global analyzer config) for code analysis settings. Its merging rules align with the EditorConfig spec, with a few .NET-specific aspects. Inside a single EditorConfig, later entries win; between two EditorConfigs, the deeper file’s entries win. Unlike EditorConfig, Roslyn also supports **global analyzer config files** (which lack section headers) and legacy `.ruleset` files, but those are generally superseded by EditorConfig.

The documented precedence is: for two `editorconfig` vs `editorconfig`, deeper wins; between `editorconfig` and a global config, **EditorConfig wins**. Within the same file, later lines override earlier ones. For *severity levels*, Roslyn adds that CLI compiler options (`-nowarn`, `-warnaserror`) override any EditorConfig or global settings. In summary, for ReScribe (which follows a similar model), we can adopt: built-ins < project config < `.editorconfig` < CLI, with the EditorConfig rules as above. 

One nuance: Roslyn’s global config files use a `global_level` number to break ties if multiple globals apply. For ReScribe, we won’t need that complexity, but we do note that *rule severities* set on the CLI should override anything in an `.editorconfig` (analogous to Roslyn’s treatment).

## Ruff (Python linter) 

[Ruff](https://docs.astral.sh/ruff) uses TOML config (`ruff.toml`, `.ruff.toml`, or `pyproject.toml`) instead of EditorConfig. **Hierarchy:** Ruff finds the _closest_ config file in the directory tree (similar to ESLint) and ignores parent configs. If none is found, it falls back to a default or user-level config. Importantly, Ruff does **not merge** multiple files up the tree; only one config (per directory) is used. A parent can be explicitly included via an `extend` field, but by default no cascade occurs. If several config files exist in the same directory, Ruff chooses in order: `.ruff.toml` > `ruff.toml` > `pyproject.toml` (another example of “later in priority list wins”). 

**CLI and conflicts:** Any settings supplied via CLI (e.g. `--select`, `--config`, etc.) override all config files. For instance, running `ruff --select "E501"` will force that rule to be selected regardless of settings in `ruff.toml`. In editor integrations (LSP), there is further priority: editor-specific settings override inline/LSP `configuration`, which overrides the project config file (Editor settings > inline config > file). 

**Limitations:** Ruff’s “closest-only” design means you cannot have cumulative cascading settings as in EditorConfig. This simplifies reasoning (one source) but lacks flexibility for large repos. Also, Ruff’s documentation is clear, but unpublished quirks (like how it finds a `pyproject.toml` without a `[tool.ruff]` section) exist: it skips those unless `--config` is explicit. In summary: for ReScribe we can adopt a similar rule for project TOML: use the closest project-level config (if any) as a base, rather than merging parents.

## Ty (Python type checker) 

Ty’s configuration is similar to Ruff’s but adds a user-level config. It looks for a project config in the current or parent directories: either a `pyproject.toml` with a `[tool.ty]` table, or a `ty.toml` file. A plain `pyproject.toml` without `[tool.ty]` is ignored for Ty (except for project metadata). If both `ty.toml` and `[tool.ty]` appear in one directory, `ty.toml` takes precedence and the other is ignored.

Ty then merges **user vs project** settings. It will load `~/.config/ty/ty.toml` (or the OS equivalent) and treat that as a base; any overlapping keys in the project config override user values. Array-valued settings are merged (user entries first, then project). Finally, CLI flags take ultimate precedence over all persistent configs. For example, if the user’s `~/.config/ty/ty.toml` sets `python-version = "3.10"` but the project `ty.toml` sets `"3.12"`, Ty will use 3.12. This “project over user, CLI highest” model is explicit in Ty’s docs.

**Limitations:** Ty currently **does not support hierarchical merging beyond one project** (no monorepo cascade). The user-level config is a nice extra, but for ReScribe (which doesn’t need user-level), the key takeaway is: built-in defaults < user config (ignored here) < project TOML < CLI.

## Example Cases

1. **Nested `.editorconfig` files:** Suppose  
   `/project/.editorconfig` contains `[ * ] indent_size=4` and  
   `/project/src/.editorconfig` contains `[ * ] indent_size=2`.  
   For any file under `/project/src/`, the value from `src/.editorconfig` (indent_size=2) **wins** (closer file). 

2. **Multiple sections in one file:**  
   ```
   [*]
   indent_style = space
   indent_size = 2

   [*.cs]
   indent_size = 4
   ```
   A file `Foo.cs` first matches both `[*]` and `[*.cs]`. EditorConfig applies `indent_style=space` and `indent_size=2` from `[*]`, then overrides `indent_size=4` from `[*.cs]` (later in the file).

3. **Resetting a key:**  
   ```
   [*]
   indent_size = 4

   [README.md]
   indent_size = unset
   ```
   For `README.md`, the `indent_size` pair is removed by the `unset` value, so the result is “no editorconfig indent_size,” falling back to the built-in default. This matches the spec example.

4. **Conflicting CLI assignment:**  
   If built-in indent=4, project config sets indent=2, `.editorconfig` sets indent=8, but the user runs `--indent 10` on CLI, the CLI wins (10). This follows Ty/Roslyn style: CLI flags override all config files.

5. **Unsupported section policy:**  
   If an `.editorconfig` has a section like `[docs/**/*.md]` (assuming the tool doesn’t match this glob), it is simply ignored for unmatched files. According to the spec, only syntactically valid sections are read, and plugins ignore unknown keys. Thus, ReScribe should similarly ignore settings from any EditorConfig sections that do not match the target file.

Each example’s “winning source” aligns with the above rules. In unsettled cases (e.g. equal-depth EditorConfig files with contradictory values), following the spec, we treat the one with the longer path as “closer.” If still tied (e.g. same folder), then by convention the later file in processing order wins (though that situation normally doesn’t occur, as EditorConfig filenames are unique). For CLI conflicts (two CLI flags for same key), we recommend the *last* flag win, or report an error if contradictory.  

## Comparative Table of Precedence Mechanisms

| Tool/Approach       | Mechanism & Precedence                                                   | Evidence (docs/source)                                         | Limitations                                 | Relevance to ReScribe                    |
| ------------------- | ------------------------------------------------------------------------- | -------------------------------------------------------------- | ------------------------------------------- | ---------------------------------------- |
| **EditorConfig spec** | Search `.editorconfig` files upward; in each file read top→bottom. Later sections override earlier. Closer (deeper) files override parent files. `unset` removes a setting. | EditorConfig spec v0.17.2; editorconfig.org | No per-key merge; keys are global or per-glob. Behavior fixed (no extensibility). Must ignore unknown keys. | Base model: use for any `.editorconfig`-style settings. Ensures compatibility with standard EditorConfig behavior. |
| **Roslyn/.NET analyzers** | Uses EditorConfig plus optional global config. Within each file, later lines win; deeper files override. Global configs (.globalconfig) have tie-breakers (`global_level`). CLI severity flags override EditorConfig. | Microsoft docs on analyzer config; Roslyn source (AnalyzerConfig) | Ruleset files deprecated; merging of severity entries undefined. Complexity of global-level. | Confirms EditorConfig precedence; CLI override aligns with ReScribe. ReScribe need not implement global configs or rulesets. |
| **Ruff (Linting)**  | Hierarchical config: pick the closest `pyproject.toml`/`ruff.toml`/`.ruff.toml` up tree. No merge of parent configs (except via explicit `extend`). Within one directory, `.ruff.toml` > `ruff.toml` > `pyproject.toml`. CLI args override all config file settings. | Ruff docs (configuration section) | No built-in cascading beyond “closest” directory. Breaking changes if custom hierarchy needed. Extended inheritance only via user-specified path. | Illustrates treating “project TOML” as a single source (no cascade). Suggests ReScribe can simplify by using one project config per target (like Ruff). |
| **Ty (Type checker)** | Looks for a `pyproject.toml` or `ty.toml` in cwd or parents. If found, reads `[tool.ty]` (in pyproject) or `ty.toml` (prefers `ty.toml` when both exist). Merges user-level `ty.toml` (~/.config) with project (project overrides). CLI flags override all. Supports per-file overrides via `[tool.ty.overrides]` globs. | Ty docs (config section) | No hierarchical merging (monorepo support lacking). User-level config format fixed. | Provides a model for combining global vs project vs CLI: project beats user, CLI beats both. Suggests ReScribe should prioritize project config just above built-ins, with CLI highest. |

*Table:* Each row lists how that tool finds and merges settings. “Evidence” cites official docs or source code. “Limitations” notes what the approach cannot do. “Relevance” explains how this informs ReScribe’s design.

## Recommendation

For ReScribe V1, we recommend following the EditorConfig convention for merging and extending settings, with an analogous ordering of sources: **built-in defaults < project config file < `.editorconfig` settings < CLI**. Specifically:

- **Built-in defaults**: The tool’s shipped defaults (indent 4, etc.) provide the baseline.
- **Project-level config**: A single TOML file (e.g. `ReScribe.toml` or `pyproject.toml`) applies to all files. If present, its settings override defaults. We *do not* merge multiple project configs in parent/child; use the closest project file (like Ruff) or require explicit “extends” if needed.
- **EditorConfig layers**: Per-file settings come from `.editorconfig` files. Apply them as the spec dictates: search upward, stop at `root=true`, apply matching sections in each file (later sections override earlier, closer files override parents). Within a single file’s settings, [specific-pattern] overrides [*] baseline, and the last definition wins. Support `unset` to reset to default.
- **CLI arguments**: Any option given on the command line should override both project and EditorConfig settings (aligning with Ty/Roslyn practice). If multiple CLI flags conflict, we can decide the last one wins or treat it as an error.

**Strongest Alternative:** An alternative is the “closest config only” model (like Ruff)—i.e., ignore `.editorconfig` parent files and only use the nearest config file. This simplifies resolution but diverges from EditorConfig’s intent. Another is fully merge hierarchies (like ESLint’s extends), but that adds complexity and ambiguity. We favor the standard cascading model to maximize compatibility with editors and user expectations.

## Experiment to Validate

To ensure correctness, implement a small prototype or test suite:

- Create a mock codebase with nested directories and multiple `.editorconfig` and project config files. Include cases of conflicting rules (different indent sizes, `unset`, etc.) and run ReScribe’s resolution logic. For example, have `/project/.editorconfig` and `/project/src/.editorconfig` with different settings and verify which applies.
- Compare results against a known EditorConfig parser or Roslyn’s behavior. For instance, use a C# file and the Roslyn EditorConfigProcessor (if available) to ensure ReScribe’s merging matches.
- Try varying the order of sections within one `.editorconfig` (swap [*] and [*.cs]) to test that last-in wins.
- Test CLI overrides by passing conflicting flags (e.g. `--indent 3` when configs say 2 or 4) and confirm ReScribe uses the CLI value.

The outcome of this experiment could prompt changes: if, for example, we find our closest-only logic misses a case, we may adjust to allow parent fallback. Or if CLI precedence has edge cases, we would refine the rules. The experiment distinguishes *reported* spec rules from *inferred* choices, ensuring our final design matches real-world behavior.

**Sources:** Official specs and docs were used. EditorConfig rules are from the EditorConfig spec. Roslyn precedence from Microsoft docs. Ruff and Ty rules from their documentation. Where behavior was undocumented, we made clear inferences (e.g. if two equal-depth `.editorconfig` files appear, how to break ties) and noted them as our own.