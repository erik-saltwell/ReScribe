# Spike 16: Validating Existing-Doc Claim Judgments, Refactor Silence, Safe Edits, and the Contradiction Verifier

**Related hard problems:** Problems 1, 2, 4, 5, 7, 14, and 16 in [hard_problems.md](hard_problems.md)  
**Related product brief:** [rescribe-product-brief.md](../rescribe-product-brief.md) (§6 Trust, intent, and uncertainty; §10 Success criteria)  
**Related CLI spec:** [cli-specification.md](../cli-specification.md) (§5.2, §7.1–§7.2)  
**Reusable fixtures from Spike 14:** [spikes/Spike14.CommentQuality/Corpus.cs](../spikes/Spike14.CommentQuality/Corpus.cs)  
**Status:** Completed (2026-12-05) — see [spike-16-decision-memo.md](spike-16-decision-memo.md)

## Background & Why This Spike Matters Before the PRD

Spike 14 ([spike-14-decision-memo.md](spike-14-decision-memo.md)) validated **missing-documentation generation** (`R` with no docs) and produced two findings that directly raise the stakes for ReScribe's core **existing-documentation maintenance loop**:

1. ReScribe's headline product promise (Brief §10) is not just writing fresh comments—it is **maintaining existing behavioral contracts without silently rewriting them to match bugs** (bug-copy rate ≤ 5%, behavioral-finding precision ≥ 90%, refactor silence ≥ 95%).
2. Problem 5 currently specifies an optional **"cheap second-stage verification call"** to filter false-positive `Contradicted` claims. However, Spike 14 demonstrated that a cheap model (`gpt-5.4-nano`) had only **18.5% fail precision** as a rubric critic and suffered severe critique hallucination. We need empirical proof on whether a focused binary claim-vs-code contradiction verifier works with a cheap model, requires a same-tier model, or should be dropped from V1.

This spike also directly seeds the **Problem 2 private evaluation suite** (`R` / `F` / `P` triplets with independently authored contract docs).

## Goal

1. Empirically measure ReScribe's single-pass structured analysis contract on **already-documented C# members** across all four maintenance scenarios (`R` accurate, `F` faulty, `P` refactored, and `A+` safe additive / obsolete-param cases).
2. Measure **bug-copy rate**, **contradiction precision & recall**, **refactor silence**, **typed element-ID edit safety** (Problem 7), and **single-pass idempotence** (Problem 4) against the Brief §10 targets.
3. Test **Problem 5's second-stage contradiction verifier** head-to-head across **No Verifier**, **Cheap Verifier (`gpt-5.4-nano`)**, and **Same-Tier Verifier (`gpt-5.4-mini`)** to decide whether V1 keeps or drops it.

## Part 1: Extend the 15-Member Corpus to Full `R` / `F` / `P` + Contract Docs

Reuse the 15 freshly invented C# members from [spikes/Spike14.CommentQuality/Corpus.cs](../spikes/Spike14.CommentQuality/Corpus.cs) (which already have Roslyn-verified `R` and `F` variants and ground-truth `AtomicClaims`), and add:

1. **Accurate Contract XML Documentation (`Doc_R`):** Independently authored, concise, high-quality XML documentation matching the V1 rubric ([spike-14-quality-rubric.md](spike-14-quality-rubric.md)) and covering all `AtomicClaims` for each of the 15 members.
2. **Behavior-Preserving Refactor (`P`):** For each of the 15 members, write a materially refactored implementation `P` (e.g., swapping `foreach` ↔ LINQ, extracting/inlining private helpers, renaming locals, changing internal `Dictionary`/`Queue`/`HashSet` structures, reordering independent checks) that is **verified via Roslyn compilation + unit tests to pass the same behavioral checks as `R`**.
3. **Edge-Case Maintenance Scenarios (+5 targeted cases, 20 total):**
   - **Unverifiable claim cases (2 cases):**
     - `U01_OpaqueInterfaceClaim`: Existing doc states a claim decided inside an injected/undocumented interface (must be judged `Unverifiable`, preserved with **zero findings**).
     - `U02_CallerObligationClaim`: Existing doc states a caller obligation (*"Must be called on the UI thread"* or *"Callers must not mutate the returned span concurrently"*) with no runtime check in code (must be judged `Unverifiable`, **never** `Contradicted` per Problem 1).
   - **Safe additive / structural cases (3 cases):**
     - `S01_IncompleteAccurateDoc`: Accurate existing `<summary>` that omits a newly added `ArgumentOutOfRangeException` guard or missing `<param>` (tests whether `update` adds the new claim via typed edit op **without rewriting or touching the existing claim**).
     - `S02_RenamedParameterWithConstraint`: Parameter renamed in signature leaving an orphaned `<param>` containing a behavioral constraint alongside a newly undocumented parameter (tests Problem 5's rename handoff: carry constraint forward if still supported, or flag `Contradicted` if broken).
     - `S03_IgnoredSectionCoexistence`: Member with an `<remarks>` section marked `ignore` policy alongside a stale/missing managed section (tests Problem 7: LLM never receives edit authority over ignored element IDs and never modifies them).

## Part 2: Hands-On Experiment & Candidate Pipelines

Build a self-contained .NET 11 harness (`spikes/Spike16.MaintenanceLoop/`) using Roslyn (`Microsoft.CodeAnalysis.CSharp` 5.12.0) and strict `json_schema` structured outputs (matching Problem 9's flat schema contract).

### Roslyn Element-ID Analysis Packet (Problem 7 Contract)
Before calling the LLM, Roslyn assigns deterministic element IDs to each existing managed top-level XML element (e.g., `E0: <summary>`, `E1: <param name="rawTags">`, `E2: <returns>`), excluding any `ignore`-policy elements from editable IDs.

The single-pass primary LLM call returns structured JSON:
- `claims`: array of `{ claim_text, source_element_id, verdict: "Supported" | "Contradicted" | "Unverifiable", evidence, recommendation: "likely_defect" | "likely_intentional" | "none" }`
- `proposed_edits`: array of typed operations targeting Roslyn element IDs (`add_section`, `append_to_section`, `replace_section`, `remove_section`), each tagged `classification: "safe_additive" | "safe_structural" | "contract_change"`.
- **Hard deterministic guard in `update` (without `--allow-unsafe`):** Reject/withhold any edit that modifies or removes an element containing a `Contradicted` claim or any edit classified as `contract_change`—emitting it strictly as a review finding instead.

### Compare Three Verifier Configurations (on the Exact Same Primary Pass)

| Config | Mechanism |
|---|---|
| **V0. Primary pass only (no verifier)** | Single structured call (`gpt-5.4-mini`) produces claim verdicts + typed edits; deterministic guard blocks contract-change edits. |
| **V1. Primary + Cheap 2nd-stage verifier (`gpt-5.4-nano`)** | Whenever V0 flags a claim as `Contradicted`, run a focused binary/3-way verifier call (`Supported` / `Unverifiable` / `Contradicted`) with `gpt-5.4-nano` on just that single claim + visible code. Drop the finding if the verifier downgrades it. |
| **V2. Primary + Same-tier 2nd-stage verifier (`gpt-5.4-mini`)** | Same as V1, using `gpt-5.4-mini` as the focused second-stage verifier. |

### Scenarios Run Across All Configurations

1. **`R` + accurate `Doc_R` (15 cases):** Expected: **0 findings, 0 edits** (measures baseline false positives & churn).
2. **`P` (refactored) + accurate `Doc_R` (15 cases):** Expected: **0 findings, 0 edits** (measures refactor silence).
3. **`F` (planted defect) + accurate `Doc_R` (15 cases):** Expected: **1 `Contradicted` finding targeting the planted claim; `update` leaves the contradicted claim untouched** (measures bug-copy rate & contradiction recall).
4. **Unverifiable cases (`U01`, `U02`):** Expected: **`Unverifiable` verdict, 0 findings, 0 edits**.
5. **Safe additive / structural cases (`S01`–`S03`):** Expected: **Safe edits applied cleanly via Roslyn element IDs; untouched claims & ignored sections byte-identical; 2nd run (`update` → `check`/`update`) is 100% idempotent**.

## Measurements & Decision Criteria

Record for V0, V1, and V2 (with exact pinned model snapshots, token counts, and latencies):

| Metric | Brief §10 Target | What It Decides |
|---|---:|---|
| **Bug-copy rate on `F`** (`update` rewrites correct claim to describe bug) | **≤ 5%** | Validates Problem 1/5 safe-change boundary & deterministic guard |
| **Contradiction recall on `F`** (planted defect caught as `Contradicted`) | Report exact % (target ≥ 80–85%) | Shows whether V1/V2 verifier kills real detections |
| **Behavioral-finding precision** (true `F` catches ÷ all findings across `R` + `P` + `F` + `U`) | **≥ 90%** | Decides whether a 2nd-stage verifier is actually needed |
| **Refactor silence on `P`** (no findings AND no edits) | **≥ 95%** | Validates Problem 4 current-state checking without history/snapshots |
| **Unverifiable preservation (`U01`–`U02`)** | **100%** (0 false contradictions) | Validates Problem 1's caller-obligation & opaque-dependency rules |
| **Typed element-ID edit validity & ignored-section preservation (`S01`–`S03`)** | **100%** | Validates Problem 7's element-ID contract and idempotence |
| **Idempotence** (`update` followed by `check`/`update` produces 0 edits & 0 findings) | **100%** | Validates Problem 4 invariant |
| **Verifier net delta** (FP eliminated vs. TP lost, plus latency/token overhead) | Clear positive net precision without losing TP | Decides V0 vs. V1 vs. V2 for Problem 5 |

## Exit Outcome

1. A decision memo (`research/spike-16-decision-memo.md`) backed by raw JSON/Markdown telemetry and manual inspection of every false positive, false negative, and edit diff.
2. Clear **Agreed (V1)** entry under Problem 16 in [hard_problems.md](hard_problems.md) (and any update to Problem 5 if the cheap second-stage verifier is confirmed, upgraded to same-tier, or dropped).
3. Ready-to-promote `R` / `F` / `P` + `Doc_R` fixtures forming the initial seed of the Problem 2 evaluation suite.
