# Spike 14 Decision Memo: Comment Quality Rubric, Generation Pipeline, and Cheap Judge + Bounded Regen

**Status:** Agreed (V1) — 2026-12-05 (recorded under Problem 14 in [hard_problems.md](hard_problems.md))  
**Spike specification:** [spike-14-comment-quality-and-judge.md](spike-14-comment-quality-and-judge.md)  
**Finalized V1 Quality Rubric:** [spike-14-quality-rubric.md](spike-14-quality-rubric.md)  
**Literature & Known-Solutions Notes:** [spike-14-literature-notes.md](spike-14-literature-notes.md)  
**Experiment Harness:** [spikes/Spike14.CommentQuality/](../spikes/Spike14.CommentQuality/Program.cs)  
**Raw Data & Reports:**
- Run 1 (`gpt-5.4-mini` gen + `gpt-5.4-nano` cheap judge): [run-gpt54mini/spike14-raw-report.md](../spikes/Spike14.CommentQuality/results/run-gpt54mini/spike14-raw-report.md), [spike14-results.json](../spikes/Spike14.CommentQuality/results/run-gpt54mini/spike14-results.json)
- Run 2 (`gpt-5.4-mini` gen + `gpt-5.4-mini` judge + Pipeline D + fixed black-box harness): [run-mini-judge-and-d/spike14-raw-report.md](../spikes/Spike14.CommentQuality/results/run-mini-judge-and-d/spike14-raw-report.md), [spike14-results.json](../spikes/Spike14.CommentQuality/results/run-mini-judge-and-d/spike14-results.json)

---

## Executive Summary & Recommendation

1. **Finalized V1 Quality Rubric:** Consolidated the 7 draft principles into **5 orthogonal, binary (`PASS`/`FAIL`) dimensions** ([spike-14-quality-rubric.md](spike-14-quality-rubric.md)): `no_impl_leakage`, `no_filler`, `evidence_grounded`, `testable_contract`, and `csharp_xml_conventions`, each paired with concrete pass/fail C# examples.
2. **Reject LLM Judge + Bounded Regen (Pipeline C) for V1.**
   - A **cheap judge (`gpt-5.4-nano`)** actively **degraded** documentation quality (`59.3% → 50.8%` claim coverage) at **5.4× token cost** and **5.9× latency**, driven by severe critique hallucination (**18.5% precision** on fail verdicts; only 1/13 triggered regens converged).
   - A **same-tier judge (`gpt-5.4-mini`)** was much more accurate on objective flaws (`100%` agreement with the `gpt-5.4` oracle on `no_impl_leakage`, `evidence_grounded`, and `csharp_xml_conventions`), **but** had **0% recall (`0/3`) on `testable_contract` omissions** (self-bias / generation–discrimination gap) and **4 false-fail nitpicks on `no_filler`**, costing **3.3× tokens** and **2.8× latency** for **zero net lift** in claim coverage (`62.7% → 61.0%`) or black-box defect detection (`11/15 → 11/15`).
   - Across both judge tiers, **batched single-call judging beat parallel 5-call judging** on both accuracy (`+4–9pp`) and cost (`2.0×` fewer tokens). **Regen #2 added zero genuine quality improvement** in either run.
3. **Recommended V1 Generation Pipeline:**
   - **Default (all routine `check`/`update`):** **Pipeline A (Single-Pass Rubric + Contrasting Good/Bad C# Examples)** paired with a **Deterministic Layer-1 Roslyn/XML Validation Gate** (XML well-formedness, Roslyn `DocumentationMode.Diagnose`, exact `<param>`/`<typeparam>` matching, Problem 8 `<returns>` rules, valid C# `<see langword="..."/>` allowlist, no markdown backticks) and **at most 1 targeted retry** *only* when deterministic validation fails. This captures the structural fixes Pipeline C caught (`M01`, `M10`) at **$0 extra cost and 0ms LLM latency** on the ~93–100% happy path, fits cleanly into Problem 9's single-call-per-member architecture (`1.45s`, `1,633 tokens/member`), and yields the highest conciseness density (`1.60 claims / 100 doc tokens`).
   - **Strongest Alternative / Optional High-Thoroughness Mode (`--thorough` or missing-doc generation experiment):** **Pipeline B (Two-Step Structured Contract Extraction → Concise Prose)** delivered the highest claim coverage in **both** runs (**68.6% avg** vs. A's **61.0%**, `+7.6pp`) and an extraordinary **14/15 executable black-box defect catch rate** (**100% of all 14 compilable tests caught the planted bug, 0 missed, 0 failed on Reference `R`**), at `1.72×` total tokens (`2,810/member`), `2.6×` latency (`3.84s`), and `+22%` longer prose (`188` vs. `154` doc tokens). It is worth keeping as a candidate upgrade for missing-doc generation once Step 2's `<returns>`/filler prompt is tightened and benchmarked on Problem 2's full 24-case suite.

---

## Experimental Setup

- **Corpus:** 15 freshly invented, non-leaked C# members across all 5 Spike 14 categories (59 ground-truth atomic behavioral claims total):
  - *Data-processing with private helpers, LINQ, caching* (`M01`–`M03`)
  - *Stateful coordinators with side effects / injected interfaces (documented & opaque)* (`M04`–`M06`)
  - *Explicit interface implementation & thin wrapper* (`M07`–`M08`)
  - *Property, indexer, constructor, bare `async Task`* (`M09`–`M12`)
  - *Boundary & validation methods (inclusive bounds, rounding mode, delimiter parsing)* (`M13`–`M15`)
- **Executable Sanity Check:** Before any LLM call, Roslyn compiled all 15 Reference (`R`) and Faulty (`F`, 1 planted behavioral defect each) implementations in-memory and verified every sanity test passed `R` and killed `F`.
- **Pinned Models (OpenAI strict `json_schema` structured outputs):**
  - Generator: `gpt-5.4-mini-2026-03-17`
  - Judge (Run 1 — cheap): `gpt-5.4-nano-2026-03-17`
  - Judge (Run 2 — same-tier): `gpt-5.4-mini-2026-03-17`
  - Independent Frontier Evaluation Oracle: `gpt-5.4-2026-03-05`
  - Downstream Black-Box Test Generator: `gpt-5.4-mini-2026-03-17` (given **ONLY** member signature + generated XML doc; tests compiled and executed via Roslyn against `R` and `F`)
- **Pipelines Evaluated:**
  - **A:** Single-pass V1 rubric + 3 contrasting good/bad C# examples.
  - **B:** Two-step IR: Step 1 extracts structured observable contract JSON (excluding internals); Step 2 drafts concise XML doc from signature + extracted JSON only.
  - **C:** Starts from A's exact Pass-1 draft (zero seed variance) → deterministic Roslyn check + batched 5-dimension judge → targeted regen feeding back only failed dimensions/critiques with explicit anti-bloat & anti-hallucination guardrails (max 2 retries).
  - **D (Run 2 follow-up):** Single-pass Contract-First JSON (places B's contract extraction fields as leading scratchpad fields inside A's single structured call).

---

## Quantitative Results

### 1. Pipeline Comparison Across Both Runs

| Metric | Run 1: A (1-Pass) | Run 1: B (2-Step IR) | Run 1: C (`nano` judge) | Run 2: A (1-Pass) | Run 2: B (2-Step IR) | Run 2: C (`mini` judge) | Run 2: D (Contract-First 1-Pass) |
|---|---:|---:|---:|---:|---:|---:|---:|
| Roslyn XML Valid | 15/15 | 15/15 | 15/15 | 14/15 | 15/15 | 15/15 | 15/15 |
| Oracle All-5-Rubric Pass | 9/15 | 8/15 | 8/15 | 9/15 | 7/15 | **11/15** | 7/15 |
| **Claim Coverage (of 59)** | 35 (59.3%) | **42 (71.2%)** | 30 (50.8%) | 37 (62.7%) | **39 (66.1%)** | 36 (61.0%) | 34 (57.6%) |
| Incorrect / Invented Claims | 2 | 1 | 1 | 1 | 2 | **0** | 2 |
| Impl-Detail / Filler Leaks | 8 | 8 | 4 | 6 | 11 | **5** | 7 |
| Avg Doc Tokens (approx) | 152.5 | 189.0 | 149.8 | 154.5 | 187.9 | 145.8 | **136.4** |
| **Claims / 100 Doc Tokens** | **1.53** | 1.48 | 1.34 | 1.60 | 1.38 | 1.65 | **1.66** |
| **Black-Box Caught Defect** | 8/15* | 6/15* | 7/15* | 11/15 | **14/15** | 11/15 | 12/15 |
| Black-Box Missed Defect | 2/15* | 0/15* | 2/15* | 2/15 | **0/15** | 1/15 | 0/15 |
| Black-Box Failed on Ref (`R`) | 1/15* | 3/15* | 2/15* | 1/15 | **0/15** | 1/15 | 2/15 |
| Black-Box Compile Errors | 4/15* | 6/15* | 4/15* | 1/15 | 1/15 | 2/15 | 1/15 |
| Avg Total Tokens / Member | **1,629** | 2,844 | 8,800 | **1,633** | 2,810 | 5,379 | 1,945 |
| Avg Serial Latency / Member | **1,445 ms** | 3,921 ms | 8,560 ms | **1,456 ms** | 3,838 ms | 4,100 ms | 2,252 ms |
| Total LLM Calls (15 cases) | **15** | 30 | 82 | **15** | 30 | 52 | **15** |

*\*Run 1 had a test-harness scoping bug (`private class` fakes emitted at namespace scope causing 4–6 CS1527 compile errors); fixed in Run 2 by nesting `helper_types` inside `Runner`, dropping compile errors to 1–2/15.*

---

### 2. Judge Reliability & Mechanics (Answering Every Spike 14 Question)

#### Pass-1 Pass Rate & Convergence

| Metric | Cheap Judge (`gpt-5.4-nano`) | Same-Tier Judge (`gpt-5.4-mini`) | Frontier Oracle (`gpt-5.4`) |
|---|---:|---:|---:|
| Pass-1 all-pass rate | 2/15 (13.3%) | 6/15 (40.0%) | 9/15 (60.0%) |
| Triggered Regen #1 | 13/15 | 9/15 | — |
| Triggered Regen #2 | 13/15 | 2/15 | — |
| Converged to ALL PASS after regen | 1/13 (7.7%) | 7/9 (77.8%) | — |

#### Per-Dimension Reliability vs. Frontier Oracle (`gpt-5.4`, N=15 Pass-1 Drafts Each)

| Dimension | `nano` Batched Agree (TP/FP/FN) | `nano` Parallel Agree (TP/FP/FN) | `mini` Batched Agree (TP/FP/FN) | `mini` Parallel Agree (TP/FP/FN) |
|---|---|---|---|---|
| `no_impl_leakage` | 67% (1 / 5 / 0) | 40% (1 / 9 / 0) | **100%** (2 / 0 / 0) | 93% (1 / 0 / 1) |
| `no_filler` | 40% (1 / 8 / 1) | 27% (1 / 10 / 1) | 73% (1 / 4 / 0) | 80% (0 / 2 / 1) |
| `evidence_grounded` | 80% (0 / 2 / 1) | 47% (0 / 7 / 1) | **100%** (1 / 0 / 0) | 87% (0 / 1 / 1) |
| `testable_contract` | 53% (3 / 6 / 1) | 87% (2 / 0 / 2) | 80% (0 / 0 / **3**) | 80% (0 / 0 / **3**) |
| `csharp_xml_conventions` | 93% (0 / 1 / 0) | 87% (0 / 2 / 0) | **100%** (2 / 0 / 0) | 93% (1 / 0 / 1) |
| **Overall (75 verdicts)** | **66.7%** (5 TP, **22 FP**, 3 FN) | **57.3%** (4 TP, **28 FP**, 4 FN) | **90.7%** (6 TP, 4 FP, 3 FN) | **86.7%** (2 TP, 3 FP, 7 FN) |

#### Batched (1 Call) vs. Parallel (5 Calls) Judge Overhead (15 Pass-1 Drafts)

| Mode & Model | Total Tokens (15 members) | Avg Wall Latency | Calls/Member | Agreement vs. Oracle |
|---|---:|---:|---:|---:|
| `nano` Batched (1 call) | 24,181 | 1,733 ms | 1 | **66.7%** |
| `nano` Parallel (5 calls) | 47,953 (1.98×) | 1,065 ms | 5 | 57.3% |
| `mini` Batched (1 call) | 23,022 | 1,058 ms | 1 | **90.7%** |
| `mini` Parallel (5 calls) | 47,077 (2.04×) | 772 ms | 5 | 86.7% |

---

### 3. Manual Audit of Regen Trajectories (Key Qualitative Findings)

1. **Critique hallucination on `gpt-5.4-nano` actively destroyed good documentation:**
   - `M01_NormalizeTagBatch`: `nano` falsely flagged trimming, lowercasing, and ascending ordinal order as "internal implementation details", causing the regen to strip them (`3/5 → 1/5` claims) and causing black-box tests to fail on `R`.
   - `M03_GroupTopByKey`: `nano` falsely flagged encounter-order retention as implementation leakage (`4/5 → 3/5`).
   - `M06_OpaqueAuditDispatcher`: `nano` critiqued an already-perfect `3/3` draft (0 errors, 0 leaks) and induced the regen to **hallucinate an unsupported claim** (*"Any exception or cancellation from the sink call is propagated"*).
   - `M02` / `M08` / `M13`: `nano` repeatedly misidentified valid C# `<see cref="IReadOnlyList{T}"/>` syntax as "malformed XML".
2. **Even `gpt-5.4-mini` as judge exhibited two structural failure modes:**
   - **Self-blindness on omissions (`testable_contract`):** `0/3` recall on missing contract rules — when the generator omitted a subtlety (e.g., `maxPerKey == 0` in `M03`, out-of-range exceptions in `M10`, verbatim whitespace preservation in `M15`), the same-tier judge also missed it.
   - **Over-aggressive `no_impl_leakage` stripping on borderline contracts:** On `M07_ExplicitInterfaceTryResolve`, `mini` flagged *"follows a matching alias once"* as implementation leakage, dropping claims from `3/4 → 2/4`.
   - **Genuine catches by `mini` judge were mostly deterministic or single-shot:**
     - `M01`: malformed `<paramref name="rawTags"&gt;` → **100% catchable by Roslyn in <1ms**.
     - `M10`: invalid `<see langword="0.0"/>` → **100% catchable by deterministic `langword` allowlist in <1ms**.
     - `M02`: leaked `_lastOutput` internal cache (`"Reuses the most recently computed result..."`) → the **one genuine semantic catch** that improved accuracy (`err: 1 → 0`, `leak: 1 → 0`) in 1 retry.
3. **Why Pipeline D (Single-Pass Contract-First JSON) underperformed Pipeline B:**
   - In Pipeline D, the model populated the leading scratchpad arrays accurately, then over-compressed the final `<summary>` (`136.4` avg doc tokens vs. B's `187.9`), dropping explicit exceptions (`M03`, `M05`) and range bounds (`M09`) it had just extracted.
   - In Pipeline B, separating Step 1 (extract contract JSON from code) from Step 2 (draft XML from signature + JSON only) prevented both body-induced distraction and over-compression, driving **14/14 black-box defect catches** on all compilable tests. Its only weakness — slightly verbose `<returns>` phrasing (`"A task whose result indicates..."`) and minor repetition (`11` filler hits in Run 2) — is a straightforward Step-2 prompt-tuning target.
4. **No verbosity creep under explicit anti-bloat guardrails:**
   - Average doc tokens in Pipeline C slightly *decreased* (`154.5 → 145.8` in Run 2; `152.5 → 149.8` in Run 1), showing that targeted critiques with anti-bloat instructions successfully prevent the length inflation common in naive Self-Refine loops.

---

## Proposed "Agreed approach (V1)" Entry for Problem 14 in `hard_problems.md`

*(Ready to record upon user approval)*

> **Core idea (OLC):** *Put the 5-dimension quality rubric and contrasting C# examples directly in the generation prompt, enforce XML/tag/langword rules deterministically with Roslyn (max 1 retry on failure), and skip LLM critic/regen loops in V1.*
>
> - **V1 Quality Rubric:** 5 orthogonal binary dimensions (`no_impl_leakage`, `no_filler`, `evidence_grounded`, `testable_contract`, `csharp_xml_conventions`), defined with concrete C# pass/fail examples in [spike-14-quality-rubric.md](spike-14-quality-rubric.md).
> - **V1 Default Generation Pipeline (Pipeline A + Deterministic Gate):** Single-pass structured generation embedding the 5-dimension rubric and contrasting good/bad C# examples, followed by a deterministic Layer-1 Roslyn validator (XML parse + `DocumentationMode.Diagnose`, exact `<param>`/`<typeparam>` names, Problem 8 `<returns>` rules, valid C# `<see langword="..."/>` allowlist, no markdown backticks). Trigger at most **1 targeted retry** *only* if deterministic validation fails ($0 extra cost on the happy path).
> - **No LLM Judge + Regen Loop in V1:** Spike 14 demonstrated that a weaker/cheap judge (`gpt-5.4-nano`) suffers severe critique hallucination (18.5% fail precision; degraded claim coverage from 59.3% → 50.8% at 5.4× token cost), and even a same-tier judge (`gpt-5.4-mini`) had 0% recall on contract omissions while costing 3.3× tokens / 2.8× latency for zero claim-coverage or black-box testability lift.
> - **Strongest Alternative / V1.1 Experiment (Pipeline B):** Two-step structured contract extraction → concise XML realization achieved +7.6pp higher claim coverage (68.6% vs. 61.0%) and 14/15 executable black-box defect detection (vs. A's 11/15) at 1.72× tokens and 2.6× latency. Keep as a candidate opt-in mode (`--thorough` or missing-doc generation path) once Step 2 concision is tuned on Problem 2's full evaluation suite.
