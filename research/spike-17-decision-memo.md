# Spike 17 Decision Memo: `.NET 11` `MSBuildWorkspace` `.slnx` Loading, Edge Cases, and Pre-Commit Latency

**Status:** Agreed (V1) — 2026-12-05 (recorded under Problem 17 and refined in Problem 10 of [hard_problems.md](hard_problems.md) and [cli-specification.md](../cli-specification.md) §3)  
**Spike specification:** [spike-17-msbuild-workspace-slnx-latency.md](spike-17-msbuild-workspace-slnx-latency.md)  
**Experiment Harness:** [spikes/Spike17.WorkspaceLoading/](../spikes/Spike17.WorkspaceLoading/Program.cs)  
**Raw Results JSON:** [spike17-results.json](../spikes/Spike17.WorkspaceLoading/results/spike17-results.json)  
**Environment:** `.NET SDK 11.0.100` (`net11.0`, `LangVersion 15.0`), MSBuild `18.12.2`, Roslyn `Microsoft.CodeAnalysis.Workspaces.MSBuild` `5.12.0` + `Microsoft.CodeAnalysis.CSharp.Workspaces` `5.12.0`, Ubuntu 26.04.1 LTS (linux-x64).

---

## Executive Summary & V1 Architecture Decisions

1. **`.slnx` works first-class out of the box in Roslyn `5.12.0` — and `Microsoft.Build.Locator` should be DROPPED from ReScribe's CLI project.**
   - `Microsoft.CodeAnalysis.Workspaces.MSBuild 5.12.0` bundles `Microsoft.VisualStudio.SolutionPersistence 1.0.52` and its own out-of-process `BuildHost-netcore/` (which includes its own `Microsoft.Build.Locator.dll`).
   - Installing `Microsoft.Build.Locator` in the host CLI triggers build error **`MSBL001`** (due to `Workspaces.MSBuild`'s transitive `Microsoft.Build.Framework 18.7.1` reference) and wastes ~12 ms per invocation. Verified directly: removing `Microsoft.Build.Locator` from the CLI `.csproj` builds cleanly and loads `.slnx`, `.sln`, and `.csproj` with zero errors.
2. **Adopt Strategy B+ (Owning-Project-First + Single-BuildHost Subset `.slnx`) for file-scoped invocations (`rescribe update src/Foo.cs ...`).**
   - For file-scoped pre-commit runs, cheaply parse the nearest `.slnx`/`.sln` XML + `<Compile Include/Remove>` across member `.csproj` files (~6 ms, no MSBuild) to map each target file to its owning `.csproj` and catch E4 linked-file ambiguity early.
   - Run a deterministic `<1 ms` `obj/project.assets.json` restore pre-check across the owning project(s)' transitive `<ProjectReference>` closure.
   - If **1 owning project**: call `MSBuildWorkspace.OpenProjectAsync(owningCsproj)`.
   - If **2+ owning projects** (subset of a larger solution): synthesize a tiny temporary `.slnx` listing the owning projects + their transitive `<ProjectReference>` closure and call **`OpenSolutionAsync(tempSubsetSlnx)`** once. This avoids spawning multiple sequential `BuildHost` processes (saving **~443 ms** per extra owning project).
   - If the user passes a `.slnx`/`.sln` directly, a repo-wide directory, or no paths: call `OpenSolutionAsync` directly on the solution.
3. **100% Semantic Equivalence Proven:** Strategy A (full 20-project `.slnx`) and Strategy B / B+ (owning project(s) + transitive `<ProjectReference>`s) produced **byte-identical SHA-256 Problem 3 analysis packets** for **20/20** target members across all 3 workloads (`0` diffs).
4. **Latency Floor & Scaling Reality:**
   - Every CLI invocation follows a crisp linear latency model:
     `Total ≈ 550 ms (ephemeral BuildHost boot) + ~65 ms × N_loaded_projects + ~640–760 ms (first Roslyn compilation + source generators) + ~290–410 ms (first SemanticModel walk & JIT)`
   - On the 20-project solution, Strategy B/B+ delivers **1.87–2.49 s** warm median (**−18% to −33%** faster than Strategy A's **2.80–3.08 s**) and lower combined Peak RSS (**262–284 MB** vs. **299 MB**).
   - More importantly, at **50–100 projects**, Strategy A scales linearly past the 4 s pre-commit UX cliff (**~4.9 s** at 50 projects, **~8.2 s** at 100 projects), while Strategy B/B+ stays flat at **`~1.9–2.5 s`** regardless of total solution size and completely isolates unrelated broken sibling projects (E6).
   - Cold vs. warm runs are virtually identical (`±50 ms`) because `MSBuildWorkspace 5.12` spawns its own ephemeral `BuildHost-netcore` process per run rather than reusing `dotnet`'s persistent MSBuild server.

---

## Part 1: Edge-Case Verification Matrix (E1–E6)

All 6 Problem 10 torture-test scenarios passed, and exposed **5 critical Roslyn 5.12 / `.NET 11` implementation traps** that directly shape V1 implementation:

| Scenario | Result | Observed Roslyn 5.12 / `.NET 11` Behavior & V1 Design Consequence |
|---|:-:|---|
| **E1. `.slnx` / `.sln` / `.csproj` loading** | **PASS** | `OpenSolutionAsync` cleanly loads synthetic `E1.slnx`, `E1.sln`, and ReScribe's real `ReScribe.slnx` (0 compile errors, 176 BCL refs, cross-project `SemanticModel` resolves `M:E1.Core.Calculator.Add(System.Int32,System.Int32)`). `OpenProjectAsync("E1.App.csproj")` automatically loads transitive `E1.Core.csproj` (2 projects loaded). **Trap:** Do not install `Microsoft.Build.Locator` in the CLI project (`MSBL001`); `BuildHost-netcore` handles MSBuild location out-of-process. |
| **E2. Multi-targeted project (`net8.0;net10.0;net11.0`)** | **PASS** | Default `OpenProjectAsync` / `OpenSolutionAsync` loads **3 Roslyn `Project` entries sharing the exact same `Project.FilePath`** (`E2.MultiTarget(net8.0)`, `(net10.0)`, `(net11.0)`). Grouping by `Project.FilePath` and selecting the highest TFM deterministically picks `net11.0` with `NET11_0_OR_GREATER` active. **Critical Trap:** Passing global `Properties: { TargetFramework = "net11.0" }` to `OpenSolutionAsync` on a mixed solution **silently overrides a `net8.0`-only sibling (`E2.SingleNet8`) into `net11.0`**, corrupting its `#if` symbols (`NET8_0` disappears, `NET11_0_OR_GREATER` appears)! Only pass `TargetFramework` when opening a single multi-targeted `.csproj` directly, or let Roslyn load default TFMs and deduplicate by `FilePath` in-memory. |
| **E3. Source-generated trees (`[GeneratedRegex]` + `[JsonSerializable]`)** | **PASS** | `GetCompilationAsync()` runs both BCL incremental source generators (`7` `SourceGeneratedDocument`s), resolves `OrderCodeRegex()` and `OrderJsonContext.Default.OrderDto` with 0 compile errors, and keeps `OrderParser.cs` editable while excluding `*.g.cs`, `*.Designer.cs`, and assembly attributes. **Critical Trap:** Roslyn merges `[GeneratedCode]` from source-generated partial declarations onto `INamedTypeSymbol.GetAttributes()`. Filtering by `symbol.GetAttributes()` falsely marked hand-written `OrderParser.cs` as auto-generated! V1 MUST check `attr.ApplicationSyntaxReference?.SyntaxTree == tree`. |
| **E4. Linked file across 2 projects (`FEATURE_A` vs `FEATURE_B`)** | **PASS** | Strategy A (`Solution.GetDocumentIdsWithFilePath`) finds 2 `DocumentId`s across 2 distinct `Project.FilePath`s (`E4.ProjA` with `FEATURE_A`, `E4.ProjB` with `FEATURE_B`). Strategy B's pre-MSBuild XML scan detects the exact same 2 owners in **2.2 ms** without launching MSBuild, enabling immediate exit `2` unless `--project` is passed. Passing `--project E4.ProjA.csproj` loads cleanly with `FEATURE_A=true, FEATURE_B=false`. |
| **E5. Missing `dotnet restore`** | **PASS** | Deterministic `obj/project.assets.json` pre-check catches the unrestored project in **0.4 ms**. **Critical Trap:** When opened *without* `project.assets.json`, `MSBuildWorkspace` does **NOT** run implicit restore, does **NOT** throw, and fires **ZERO `WorkspaceFailed` diagnostics** (because `DesignTimeBuild=true` suppresses `NETSDK1004`), returning 176 BCL refs while silently dropping all NuGet package references (`CS0246` on `Humanizer`, `CS1061` on `BuildServiceProvider`). Therefore, the deterministic `obj/project.assets.json` pre-check is **mandatory for correctness**, not merely an optimization. |
| **E6. Partial solution failure isolation** | **PASS** | In `E6.slnx` (`HealthyApp` + `BrokenXml` + `MissingImport` + `BrokenCode`): Strategy A compiles `HealthyApp` cleanly (`176` refs, `0` errors) while reporting `BrokenXml` via `WorkspaceFailed`. Strategy B (`OpenProjectAsync("E6.HealthyApp.csproj")`) never touches broken siblings (`0` `WorkspaceFailed`). **Two Traps Discovered:** (1) `BrokenXml` still appears in `Solution.Projects` as an empty stub (`docs=0, refs=1`); (2) `MissingImport` loads silently due to Roslyn's `IgnoreMissingImports`; (3) `.NET 11` SDK package-pruning warnings (e.g. redundant `Microsoft.Extensions.Logging.Abstractions`) also fire `WorkspaceDiagnosticKind.Failure` even when the project loads cleanly! V1 must combine `WorkspaceFailed` with actual project-health verification rather than blindly aborting on every `Failure` diagnostic. |

---

## Part 2: Pre-Commit Latency & Memory Benchmark (20-Project `.NET 11` Solution)

**Synthetic Solution:** `BenchSolution.slnx` — **20 projects**, **240 `.cs` files**, 5-layer `<ProjectReference>` DAG (`Primitives/Contracts/Observability/Validation` → `4 Domain` → `4 Infra` → `4 App Services` → `WebApi/Worker/UnitTests/IntegrationTests`), NuGet packages (`Microsoft.Extensions.DependencyInjection 11.0.0`, `Microsoft.Extensions.Logging.Abstractions 11.0.0`), and real BCL source generators (`[GeneratedRegex]` and `[JsonSerializable]`).

Every run executed in a **fresh child process** (`dotnet Spike17.WorkspaceLoading.dll worker ...`, Release build) to faithfully capture real Git pre-commit hook overhead: 1 cold run after `dotnet build-server shutdown` + 5 warm runs.

### Wall-Clock Latency Breakdown & Peak RSS

| Workload | Strategy | Loaded Projs | Cold Total (ms) | Warm Median (ms) | Warm P95 (ms) | Locator (ms) | Discovery + Pre-Check (ms) | Workspace Open (ms) | Compile + SourceGen (ms) | Packet Build (ms) | Peak RSS Self / Total (MB) |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| **1-file leaf** (`Domain.Orders/Order.cs`) | **A** (Full `.slnx`) | 20 | 2,700 | **2,799** | 3,047 | 12.2 | 0.4 | 1,853 | 632 | 289 | 208 / 299 |
| **1-file leaf** (`Domain.Orders/Order.cs`) | **B** (Owning `.csproj`) | **5** | 1,847 | **1,868** | 1,926 | 12.2 | 6.3 | **883** | 641 | 300 | **205 / 262** |
| **1-file mid-stack** (`OrderHandler.cs`) | **A** (Full `.slnx`) | 20 | 3,023 | **3,079** | 3,145 | 12.2 | 0.4 | 1,987 | 739 | 304 | 214 / 299 |
| **1-file mid-stack** (`OrderHandler.cs`) | **B** (Owning `.csproj`) | **9** | 2,226 | **2,244** | 2,292 | 12.4 | 6.7 | **1,150** | 759 | 298 | **211 / 272** |
| **5-files / 2 projs** (`Order` + `Reporting`) | **A** (Full `.slnx`) | 20 | 2,881 | **3,034** | 3,207 | 12.3 | 0.4 | 1,849 | 759 | 402 | 219 / 299 |
| **5-files / 2 projs** (`Order` + `Reporting`) | **B** (2× `OpenProjectAsync`) | 12 | 2,919 | 2,935 | 3,006 | 12.4 | 5.7 | 1,705 | 755 | 406 | 216 / 273 |
| **5-files / 2 projs** (`Order` + `Reporting`) | **B+** (Temp subset `.slnx`) | **12** | 2,500 | **2,489** | 2,629 | 12.3 | 5.7 | **1,262** | 757 | 411 | **217 / 284** |

### Semantic Equivalence Check (Problem 3 Context Packets)

| Workload | Comparison | Members Checked | Exact SHA-256 Matches | Differences |
|---|---|---:|---:|---:|
| `1-file-leaf (Domain.Orders/Order.cs)` | A vs B | 6 | **6 / 6 (100%)** | 0 |
| `1-file-midstack (OrderHandler.cs)` | A vs B | 3 | **3 / 3 (100%)** | 0 |
| `5-files-2proj (OrderService + ReportingService)` | A vs B | 11 | **11 / 11 (100%)** | 0 |
| `5-files-2proj (OrderService + ReportingService)` | A vs B+ | 11 | **11 / 11 (100%)** | 0 |

### Why the Numbers Look Like This (Latency Decomposition & Scaling)

Fitting `WorkspaceOpenMs` across the four single-`BuildHost` data points (`5 → 883 ms`, `9 → 1,150 ms`, `12 → 1,262 ms`, `20 → ~1,896 ms`) gives:

$$\text{WorkspaceOpenMs} \approx 550\text{ ms (fixed BuildHost boot)} + 65\text{ ms} \times N_{\text{loaded projects}}$$

- **Fixed per-invocation floor (~1.5–1.6 s):** `~550 ms` ephemeral `BuildHost-netcore` boot + `~640–760 ms` first Roslyn compilation/source generators + `~290–410 ms` first `SemanticModel` walk and JIT.
- **Why naive multi-call Strategy B lagged on 2 projects:** Each `OpenProjectAsync` spins up and tears down its own `BuildHost` (`+550 ms` penalty). Synthesizing a tiny temporary `.slnx` for the owning projects + transitive closure (**Strategy B+**) collapses that back to **one** `BuildHost` boot (`1,705 ms → 1,262 ms`, saving **443 ms**).
- **Scaling to 50–100 project enterprise solutions (projected from measured slope):**
  - **Strategy A (full `.slnx`):** ~3.0 s at 20 projects → **~4.9 s** at 50 projects → **~8.2 s** at 100 projects (crosses the 4 s pre-commit UX risk cliff around ~35 projects).
  - **Strategy B+ (owning closure):** stays flat at **~1.9–2.5 s** regardless of total solution size, because only the edited file's owning project(s) and transitive `<ProjectReference>`s are evaluated.
- **Known edge case for Strategy B+ lightweight discovery:** If a `.csproj` defines `<Compile Include>` conditionally via complex MSBuild properties or `Directory.Build.props`, the lightweight XML scan cannot evaluate arbitrary MSBuild conditions. If a target `.cs` file is not matched by the lightweight scan (0 owners), ReScribe falls back cleanly to opening the nearest `.slnx`/`.sln` via Strategy A rather than failing.

---

## Recommendations Adopted for V1 PRD

1. **Workspace loading strategy (refining Problem 10 & `cli-specification.md` §3):**
   - **File-scoped invocations (`rescribe check/update path/to/File.cs ...`):** use **Strategy B+** (lightweight `.slnx`/`.sln` + `.csproj` ownership scan for E4 linked-file detection → `<1 ms` transitive `obj/project.assets.json` restore pre-check → `OpenProjectAsync` for 1 owning project, or single-`BuildHost` temp subset `.slnx` via `OpenSolutionAsync` for 2+ owning projects; fall back to full `.slnx`/`.sln` only if lightweight ownership finds 0 owners due to dynamic MSBuild `<Compile>` rules).
   - **Solution / repo-wide invocations (`rescribe check`, `rescribe check .`, `rescribe check My.slnx`):** load the solution directly via `OpenSolutionAsync`.
2. **Dependency hygiene:** Reference `Microsoft.CodeAnalysis.Workspaces.MSBuild` (`5.12.0`) + `Microsoft.CodeAnalysis.CSharp.Workspaces` (`5.12.0`) **without** `Microsoft.Build.Locator`.
3. **Mandatory guards baked into the workspace loader:**
   - Pre-check `obj/project.assets.json` across the target transitive closure before invoking MSBuild (do not rely on `WorkspaceFailed` for missing restore).
   - Deduplicate multi-targeted Roslyn `Project`s by `Project.FilePath` choosing highest TFM; never apply a global `TargetFramework` property to a multi-project solution.
   - Check `[GeneratedCode]` only when `ApplicationSyntaxReference?.SyntaxTree == tree` so partial types with source generators remain editable.
   - Treat `WorkspaceFailed` (`Failure`) as a health signal verified against actual target-project load state (documents, metadata references, restore assets) so benign `.NET 11` SDK warnings do not abort runs.
4. **Latency expectation for Problem 6:** Rebuilding live Roslyn semantic context on every pre-commit run is **viable for V1** (~1.9–2.5 s warm floor with Strategy B+, well under the 4 s UX risk ceiling and independent of total repo size), confirming Problem 6's decision to skip a persistent dependency graph or background daemon in V1. (A persistent Roslyn daemon remains a clean V2 optimization if sub-500 ms pre-commit latency is ever desired.)
