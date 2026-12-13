# ReScribe

> [!IMPORTANT]
> ReScribe has moved into the [ReForge](https://github.com/erik-saltwell/ReForge) suite repository (see the [ReScribe documentation in ReForge](https://github.com/erik-saltwell/ReForge/blob/main/docs/rescribe/README.md)). This repository is archived for historical reference.

A `.NET` CLI tool that uses Roslyn and an LLM to keep C# XML documentation comments accurate as code evolves, without silently documenting bugs.

## Problem Solved

Code changes faster than comments. A parameter gets renamed, a guard gets loosened, or a helper grows an edge case—and the `///` XML docs either go missing, drift out of date, or get blindly rewritten by an AI assistant to match a bug you didn't mean to ship. That erodes trust for both humans and coding agents that rely on doc comments to use and test code without reading every implementation.

ReScribe automates routine XML documentation maintenance while treating existing behavioral claims as contracts:

- **Automate the safe work:** generate missing XML documentation, update structural tags, and remove prohibited sections in place—verified against Roslyn so executable C# tokens, formatting, and unmanaged tags stay byte-identical.
- **Flag contract conflicts instead of burying them:** when code contradicts an existing behavioral claim, ReScribe refuses to silently overwrite the comment and reports an `RS1001` finding with evidence and a stable ID so you can decide whether the code or the documentation is wrong.
- **Stay fast and economical:** content-hashed SQLite caching, bottom-up call-graph ordering, and single-project loading keep warm file-scoped runs (such as pre-commit hooks) down to a couple of seconds.

ReScribe focuses strictly on C# XML documentation (`///`). It does not edit executable C# code, generate unit tests, or maintain external Markdown documentation.

## Demonstration

Given a C# class where `ApplyDiscount` has a stale contract claim (`Math.Clamp` instead of throwing) and `SplitEvenly` has no documentation yet:

```csharp
namespace Demo;

/// <summary>Calculates discounted prices and split amounts.</summary>
public static class PriceCalculator
{
    /// <summary>
    /// Applies a percentage discount to <paramref name="price"/>.
    /// Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="discountPercent"/> is negative or exceeds 100.
    /// </summary>
    /// <param name="price">The original price before discount.</param>
    /// <param name="discountPercent">The discount percentage from 0 to 100.</param>
    /// <returns>The discounted price rounded to two decimal places.</returns>
    public static decimal ApplyDiscount(decimal price, decimal discountPercent)
    {
        var clamped = Math.Clamp(discountPercent, 0m, 100m);
        return Math.Round(price * (1m - clamped / 100m), 2, MidpointRounding.AwayFromZero);
    }

    public static decimal[] SplitEvenly(decimal total, int parts)
    {
        if (parts <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(parts), "Parts must be positive.");
        }

        var share = Math.Round(total / parts, 2, MidpointRounding.ToZero);
        var result = new decimal[parts];
        Array.Fill(result, share);
        result[0] += total - (share * parts);
        return result;
    }
}
```

Running `rescribe update --output-format full` generates concise, contract-focused docs for `SplitEvenly`, leaves `ApplyDiscount`'s contradicted comment untouched, and exits with code `1`:

```text
Applied edits:
  src/PriceCalculator.cs: added <summary> on M:Demo.PriceCalculator.SplitEvenly(System.Decimal,System.Int32) [safe]
  src/PriceCalculator.cs: added <param> on M:Demo.PriceCalculator.SplitEvenly(System.Decimal,System.Int32) [safe]
  src/PriceCalculator.cs: added <param> on M:Demo.PriceCalculator.SplitEvenly(System.Decimal,System.Int32) [safe]
  src/PriceCalculator.cs: added <returns> on M:Demo.PriceCalculator.SplitEvenly(System.Decimal,System.Int32) [safe]

src/PriceCalculator.cs(6,9): RS1001 [f-e6c5bd16]: Contradicted claim in summary: Throws ArgumentOutOfRangeException if discountPercent is negative or exceeds 100.
  member: M:Demo.PriceCalculator.ApplyDiscount(System.Decimal,System.Decimal)
  section: summary
  claim: Throws ArgumentOutOfRangeException if discountPercent is negative or exceeds 100.
  observed: Negative discountPercent is clamped to 0 and values above 100 are clamped to 100; no ArgumentOutOfRangeException is thrown.
  evidence: The only guard is Math.Clamp(discountPercent, 0m, 100m), which clamps out-of-range values silently and throws nothing. No validation guard or throw exists in the member, and the documented Math.Clamp contract throws only ArgumentException when max is less than min, which cannot happen with 0 and 100.
  recommendation: uncertain
       5 | {
  >    6 |     /// <summary>
       7 |     /// Applies a percentage discount to <paramref name="price"/>.

Updated 1 file (4 edits applied). Remaining 1 finding.
```

The generated diff on `src/PriceCalculator.cs`:

```diff
+    /// <summary>
+    /// Splits <paramref name="total"/> into <paramref name="parts"/> shares, each truncated toward zero to two decimal places, with any rounding remainder added to the first share so the shares sum to <paramref name="total"/>. Throws <see cref="ArgumentOutOfRangeException"/> if <paramref name="parts"/> is less than or equal to zero.
+    /// </summary>
+    /// <param name="total">The amount to split.</param>
+    /// <param name="parts">The number of shares to produce. Must be greater than zero.</param>
+    /// <returns>An array of length <paramref name="parts"/> whose elements sum to <paramref name="total"/>.</returns>
     public static decimal[] SplitEvenly(decimal total, int parts)
```

## Installation

You need:

- The [.NET 11 SDK](https://dotnet.microsoft.com/download) (or newer) and a restored C# project or solution (`dotnet restore`).
- An API key for Anthropic, OpenAI, Google Gemini, or Azure OpenAI—or a local OpenAI-compatible server such as Ollama. Cloud providers charge for usage.

Install ReScribe globally:

```sh
dotnet tool install -g ReScribe
```

Or install it into a local `.NET` tool manifest in your repository:

```sh
dotnet new tool-manifest  # skip if .config/dotnet-tools.json already exists
dotnet tool install --local ReScribe
```

With a local manifest, invoke commands as `dotnet rescribe ...` instead of `rescribe ...`.

If you use a coding agent (Claude Code, Cursor, Codex, or another `.agents/skills`-compatible harness), install the bundled `rescribe-review` skill so your agent can walk you through contract conflicts:

```sh
rescribe install-skill            # user-level (~/.agents/skills + detected ~/.claude, ~/.cursor, ~/.codex)
rescribe install-skill --project  # workspace-level (.agents/skills + detected project agent dirs)
```

## Getting Started

1. **Create `rescribe.toml` at your repository root.** ReScribe never calls an LLM until you explicitly configure a provider and model:

```toml
min_visibility = "internal"
exclude = ["tests/"]

[llm]
provider = "anthropic"
model = "claude-haiku-5-5"
```

2. **Configure your API key** via ReScribe's user credentials store (saved outside the repository with owner-only permissions) or an environment variable:

```sh
rescribe auth set anthropic
# or: export ANTHROPIC_API_KEY="sk-ant-..."
```

3. **Verify which files and settings apply** (makes zero LLM calls):

```sh
rescribe check --show-files
rescribe check --show-settings
```

4. **Generate missing documentation and check existing comments:**

```sh
rescribe update
```

Safe edits are written atomically to disk. Any contradicted behavioral claims remain untouched and are reported as `RS1001` findings with stable IDs (such as `f-e6c5bd16`), exiting with code `1`.

5. **Review reported findings with your coding agent.** Open your coding agent or harness of choice (shown below with Claude Code, though any `.agents/skills`-compatible agent works the same way) and invoke the `rescribe-review` skill:

```sh
claude "/rescribe-review"
# Or in any coding agent/harness: "Use rescribe-review to walk through the ReScribe findings."
```

The skill runs `rescribe update --output-format json`, inspects the surrounding source code, and walks through each conflict one by one so you can decide whether to fix the code, update or simplify the XML comment, or record a false positive.

*Prefer the terminal?* You can resolve findings manually by editing the code or comment directly, applying ReScribe's proposed contract change with `rescribe update --allow-unsafe <file>`, or recording a false positive with `rescribe accept f-e6c5bd16 --reason "Precondition enforced by upstream request validation"`. Re-run `rescribe check` to confirm exit code `0`.

## Model Guidance

ReScribe's claim-based evaluation suite (`evals/ReScribe.Eval`) benchmarks models across planted behavioral bugs, behavior-preserving refactors, and missing-doc generation:

- **Recommended default (`claude-haiku-5-5`):** strong generation quality and high contradiction recall at low cost; works well for both initial onboarding and daily maintenance.
- **Fast OpenAI alternative (`gpt-5.4-mini`):** meets all evaluation targets (0% bug-copy, 100% refactor silence, 0% invalid XML) with low per-member latency.
- **Frontier tier (`gpt-5.4` or Claude Sonnet / Gemini Pro equivalents):** highest claim density and defect-catch rate; worth using for one-time onboarding of public SDKs or high-stakes libraries before switching to a mid-tier model for daily runs.
- **Local models (`openai-compatible`, e.g., Ollama):** 14B models such as `qwen2.5:14b-instruct` are safe for offline missing-doc generation and deterministic cleanup (0% invalid XML, 0% bug-copy), but miss most subtle semantic contradictions. For semantic drift detection, use a mid-tier cloud model or a stronger 30B+ local coding/reasoning model.

Example local Ollama configuration in `rescribe.toml`:

```toml
[llm]
provider = "openai-compatible"
model = "qwen2.5:14b-instruct"
endpoint = "http://localhost:11434/v1"
```

## Review & Automation Workflows

### Agent-Assisted Review (`rescribe-review`)

The bundled `rescribe-review` skill (installed via `rescribe install-skill`, or `rescribe install-skill --path DIR` for a custom agent skills directory) is the primary way to work through `RS1001` conflicts. It automatically scopes to staged C# files when anything is staged, verifies ReScribe's findings against the actual code, and never resolves a contract conflict without your explicit decision (fix code, update docs, simplify an overly detailed comment, or run `rescribe accept`).

### Committed Affirmations

`rescribe accept <finding-id> --reason "..."` writes an entry to `.rescribe/affirmations.toml` anchored to the member's canonical code hash. Commit `.rescribe/affirmations.toml` so teammates and CI share the same decisions. When that member's executable code changes, the affirmation expires automatically and its `reason` is passed as context on the next analysis; full-workspace `rescribe update` prunes affirmations for deleted members.

### Git Pre-Commit Hook

This repository includes a ready-to-use hook at [.githooks/pre-commit](https://github.com/erik-saltwell/ReScribe/blob/main/.githooks/pre-commit). It runs `rescribe update --force-exclude` on staged `.cs` files, re-stages safe edits on fully-staged files, and blocks commits on `RS1001` conflicts or operational errors. To enable a `.githooks/` directory in your repo:

```sh
git config core.hooksPath .githooks
```

For quick ad-hoc checks on staged C# files without a hook, run `rescribe update --staged` or `rescribe check --staged`.

### GitHub Actions CI

Cache `.rescribe/cache` and run `rescribe check --output-format json --no-progress`:

```yaml
- name: Restore ReScribe cache
  uses: actions/cache@v4
  with:
    path: .rescribe/cache
    key: rescribe-${{ runner.os }}-${{ hashFiles('rescribe.toml', '.rescribe/affirmations.toml') }}-${{ github.sha }}
    restore-keys: |
      rescribe-${{ runner.os }}-${{ hashFiles('rescribe.toml', '.rescribe/affirmations.toml') }}-
      rescribe-${{ runner.os }}-

- name: Check XML documentation
  env:
    ANTHROPIC_API_KEY: ${{ secrets.ANTHROPIC_API_KEY }}
  run: |
    dotnet tool restore
    dotnet rescribe check --output-format json --no-progress | tee rescribe-report.json
```

## Configuration

Settings resolve in four layers, from lowest to highest precedence:

```text
built-in defaults  <  rescribe.toml  <  .editorconfig  <  CLI flags
```

Run `rescribe check --show-settings` at any time to inspect the effective settings and exact file/line provenance for each file.

### `rescribe.toml`

ReScribe walks upward from the target path to the nearest `rescribe.toml` (it does not merge parent `rescribe.toml` files). Pass `--config PATH` to select a specific file, or `--isolated` to ignore discovered configuration files.

```toml
min_visibility = "internal"            # public | internal | private (default: internal)
exclude = ["tests/", "Migrations/"]    # .gitignore-style globs (bin/, obj/, .gitignore excluded by default)
output_format = "concise"              # concise | full | json (default: concise)
cache_dir = ".rescribe/cache"          # local SQLite cache directory (auto-gitignored)

[llm]
provider = "anthropic"                 # openai | anthropic | gemini | azure-openai | openai-compatible
model = "claude-haiku-5-5"
# endpoint = "https://..."             # required for azure-openai and openai-compatible
# api_key_env = "MY_API_KEY"           # custom env var name (never store raw keys in TOML)
concurrency = 6                        # 1..32 (default: 6)
max_retries = 3                        # 0..10 (default: 3)
timeout_seconds = 60                   # 5..600 (default: 60)

[sections]
# Built-in defaults:
summary = "required"                   # required | optional | remove | ignore
param = "required"
returns = "required"
typeparam = "required"
value = "optional"
exception = "ignore"                   # remove | ignore only in V1
remarks = "ignore"                     # remove | ignore only in V1
example = "ignore"                     # remove | ignore only in V1
seealso = "ignore"                     # remove | ignore only in V1
```

Environment variables take precedence over `rescribe auth` stored credentials. Default environment variable names by provider:

- `openai`: `OPENAI_API_KEY`
- `anthropic`: `ANTHROPIC_API_KEY`
- `gemini`: `GEMINI_API_KEY`
- `azure-openai`: `AZURE_OPENAI_API_KEY`
- `openai-compatible`: none by default (set `api_key_env` if your endpoint requires authentication)

### Per-Path Overrides in `.editorconfig`

Override visibility or section policies per directory or file glob using `rescribe_*` keys in `.editorconfig` (walks upward to `root = true`; `unset` restores the post-TOML baseline):

```ini
[src/PublicApi/**.cs]
rescribe_min_visibility = public
rescribe_section_value = required

[src/Legacy/**.cs]
rescribe_section_all = ignore
rescribe_section_summary = optional
```

### Commands & Exit Codes

| Command | Description |
| --- | --- |
| `rescribe check [paths...]` | Read-only check; reports structural (`RS2xxx`) and semantic (`RS1001`) findings. |
| `rescribe update [paths...]` | Applies safe documentation edits in place; reports conflicts requiring review. |
| `rescribe verify [paths...]` | Read-only re-verification against code; bypasses cache reads and refreshes cached findings. |
| `rescribe accept <ids...> [--reason TEXT]` | Records false-positive affirmations in `.rescribe/affirmations.toml`. |
| `rescribe auth set\|status\|clear` | Manages ReScribe's user credentials file (`~/.config/rescribe/credentials.toml` or `%APPDATA%\rescribe\credentials.toml`). |
| `rescribe stats` | Displays local cache hit rate, runs, affirmations, and manual-edit statistics. |
| `rescribe clean [--all]` | Clears cached analysis entries (`--all` also resets local usage statistics). |
| `rescribe install-skill [--project \| --path DIR]` | Installs or updates the bundled `rescribe-review` coding-agent skill. |

Common analysis flags (`check`, `update`, `verify`): `--staged`, `--project PATH`, `--exclude GLOB`, `--force-exclude`, `--show-files`, `--show-settings`, `--min-visibility LEVEL`, `--require/--optional/--remove/--ignore SECTION`, `--config PATH`, `--isolated`, `--provider NAME`, `--model NAME`, `--no-cache`, `--force`, `--cache-dir PATH`, `--output-format concise|full|json`, `-q`, `-v`, `--no-progress`, `--color auto|always|never`, `--exit-zero`, and (`update` only) `--allow-unsafe`.

**Exit codes:** `0` = clean, `1` = documentation findings require review, `2` = operational error (`RS9001` config/invocation, `RS9002` workspace/restore, `RS9003` provider/LLM, `RS9004` post-edit verification gate). `--exit-zero` suppresses exit `1` but never suppresses exit `2`.

## License

[MIT](https://github.com/erik-saltwell/ReScribe/blob/main/LICENSE).

## Privacy

ReScribe never makes network requests unless you explicitly configure an LLM provider and model. When analyzing members that are missing documentation or have changed since the last cached run, ReScribe sends the target member's C# source, its existing XML documentation, and minimal Roslyn callee/type context packets (excluding unrelated files and generated code) to your configured provider. Local caches and usage statistics stay in `.rescribe/cache/` on your machine, committed affirmations live in `.rescribe/affirmations.toml`, and credentials stored via `rescribe auth` stay in your user config directory with owner-only permissions.

## Built With

- **.NET 11 and Roslyn** (`Microsoft.CodeAnalysis`) for semantic workspace loading, call-graph ordering, and verified minimal XML edits.
- **Microsoft.Extensions.AI** for provider-agnostic structured LLM invocations.
- **System.CommandLine** for CLI argument parsing and help output.
- **SQLite** (`Microsoft.Data.Sqlite`) for content-hashed local caching and supervision statistics.
- **Tomlyn** for TOML configuration and affirmations parsing.

## Author

Created by [Erik Saltwell](https://eriksaltwell.com).
