# Spike 16 Decision Memo: Existing-Doc Claim Judgments, Refactor Silence, Safe Edits, and the Contradiction Verifier

**Date:** 2026-12-05  
**Related hard problems:** Problems 1, 2, 4, 5, 7, 14, and 16 in [hard_problems.md](hard_problems.md)  
**Spike specification:** [spike-16-existing-doc-maintenance-and-verifier.md](spike-16-existing-doc-maintenance-and-verifier.md)  
**Harness & fixtures:** [spikes/Spike16.MaintenanceLoop/](../spikes/Spike16.MaintenanceLoop/)  
**Raw telemetry:**
- Run 1 (Full 50-case V0/V1/V2 benchmark): [spike16-telemetry.json](../spikes/Spike16.MaintenanceLoop/results/spike16-telemetry.json) | [spike16-report.md](../spikes/Spike16.MaintenanceLoop/results/spike16-report.md)
- Run 2 (Edge cases with Roslyn deterministic structural findings wired into packet): [spike16-telemetry.json](../spikes/Spike16.MaintenanceLoop/results/run2-structural-edges/spike16-telemetry.json) | [spike16-report.md](../spikes/Spike16.MaintenanceLoop/results/run2-structural-edges/spike16-report.md)

---

## 1. Executive Decision

1. **Adopt V0 (Single-Pass Primary Analysis + Hard Deterministic Roslyn Guard) for ReScribe V1.**  
   A single structured-output call (`gpt-5.4-mini-2026-03-17`) paired with Roslyn's deterministic edit guard exceeded every Product Brief §10 target on the 20-case `R`/`P`/`F` + edge-case suite:
   - **0.0% bug-copy rate (0/15)** on faulty implementations (`F`) — target ≤ 5%
   - **100.0% behavioral-finding precision (0 FP across 32 clean/refactored/unverifiable cases)** — target ≥ 90%
   - **93.3% contradiction recall (14/15)** on planted defects (`F`) — target ≥ 80–85%
   - **100.0% refactor silence (15/15)** on materially refactored implementations (`P`) — target ≥ 95%
   - **100.0% unverifiable preservation (2/2)** on opaque-interface and caller-obligation claims (`U01`–`U02`)
2. **Drop Problem 5's Second-Stage Contradiction Verifier from V1.**  
   Both the cheap verifier (**V1**, `gpt-5.4-nano-2026-03-17`) and the same-tier verifier (**V2**, `gpt-5.4-mini-2026-03-17`) had **strictly negative net value**: because V0 already achieved 100% precision (0 FPs), neither verifier eliminated any false positive, while **both downgraded a true defect (`M06_OpaqueAuditDispatcher [F]`) from `Contradicted` to `Unverifiable`**, cutting recall from **93.3% → 86.7%** while adding ~1.0–1.1s latency and ~16.4K tokens across 19 calls.
3. **Mandate Roslyn Deterministic Structural Findings in the Primary Packet (Problem 4/8) and Hard Element-ID Edit Guards (Problem 7).**  
   Two empirical discoveries directly shape the V1 architecture:
   - **Deterministic guard is load-bearing:** On `M06 [F]`, the LLM misclassified removing a contradicted `<exception>` tag as `safe_structural`. Blocking any edit that modifies or removes an element ID holding a `Contradicted` claim prevented a silent bug-copy.
   - **Roslyn structural findings must feed the LLM:** When missing/orphaned `<param>` tags were not explicitly listed in the prompt (Run 1), the minimal-modification prompt made the LLM overly conservative (**0/3** safe edits on `S01`–`S03`). Wiring Roslyn's deterministic structural findings into the packet (Run 2) raised `S01`–`S03` to **3/3 (100%)** with **100% Problem 7 post-edit gate pass** (ignored `<remarks>` byte-identical) and **100% single-pass idempotence**.

---

## 2. Experiment Setup & Pinned Models

- **Corpus (20 cases, 50 primary evaluations + 3 idempotence passes):**
  - **15 `R` / `P` / `F` triplets** extending Spike 14's 15 invented C# members (`M01`–`M15`) with independently authored rubric-compliant `Doc_R` and materially refactored `P` variants (LINQ ↔ `foreach`, `Queue` ↔ `List`, `lock` ↔ `System.Threading.Lock`, `Tuple` ↔ bit-packed `long`, `Regex.Replace`, `ReadOnlySpan<char>`, helper extraction/inlining). Every `R` and `P` compiles cleanly and passes unit tests; every `F` compiles cleanly and is killed by the unit tests; every `Doc_R` has zero Roslyn `CS1570`–`CS1573` diagnostics.
  - **2 Unverifiable cases (`U01`–`U02`):** `U01_OpaqueInterfaceClaim` (idempotency deduplication inside opaque injected `IPaymentGateway`) and `U02_CallerObligationClaim` (*"Must be called on the UI thread; callers must not mutate..."* with no runtime check).
  - **3 Safe Additive / Structural cases (`S01`–`S03`):** `S01_IncompleteAccurateDoc` (missing `<param name="minLength">`), `S02_RenamedParameterWithConstraint` (`maxRetries` → `maxAttempts` preserving behavioral constraint), and `S03_IgnoredSectionCoexistence` (`ignore`-policy `<remarks>` alongside missing `<param name="upperBound">`).
- **Resolved Model Snapshots (exact API `model` field):**
  - **Primary (V0):** `gpt-5.4-mini-2026-03-17` (50 primary runs: avg **2,578 ms**, **104,607** total tokens)
  - **Cheap Verifier (V1):** `gpt-5.4-nano-2026-03-17` (19 verifier calls: avg **1,121 ms**, **16,423** total tokens)
  - **Same-Tier Verifier (V2):** `gpt-5.4-mini-2026-03-17` (19 verifier calls: avg **1,036 ms**, **16,445** total tokens)

---

## 3. Head-to-Head Results: V0 vs V1 vs V2

| Metric | Brief §10 Target | V0 (No Verifier) | V1 (Nano Verifier) | V2 (Mini Verifier) |
|---|---:|---:|---:|---:|
| **Bug-copy rate on `F`** | **≤ 5%** | **0.0%** (0/15) | 0.0% (0/15) | 0.0% (0/15) |
| **Contradiction recall on `F`** | ≥ 80–85% | **93.3%** (14/15) | 86.7% (13/15) | 86.7% (13/15) |
| **Behavioral-finding precision** (`F` vs `R`+`P`+`U`) | **≥ 90%** | **100.0%** (FP=0) | 100.0% (FP=0) | 100.0% (FP=0) |
| **Refactor silence on `P`** (0 findings & 0 edits) | **≥ 95%** | **100.0%** (15/15) | 100.0% (15/15) | 100.0% (15/15) |
| **Baseline silence on `R`** (0 findings & 0 edits) | ≥ 95% | **100.0%** (15/15) | 100.0% (15/15) | 100.0% (15/15) |
| **Unverifiable preservation (`U01`–`U02`)** | **100%** | **100.0%** (2/2) | 100.0% (2/2) | 100.0% (2/2) |
| **Safe edits & ignored-section gate (`S01`–`S03`, Run 1: no Roslyn findings)** | 100% | 0.0% (0/3) | — | — |
| **Safe edits & ignored-section gate (`S01`–`S03`, Run 2: with Roslyn findings)** | **100%** | **100.0%** (3/3) | — | — |
| **Single-pass idempotence (`S01`–`S03`, Run 2)** | **100%** | **100.0%** (3/3) | — | — |
| **Verifier net delta (FP removed / TP lost)** | Positive | Baseline | 0 FP / −1 TP | 0 FP / −1 TP |

---

## 4. Manual Inspection of Every Notable Case

### 4.1 The Single False Negative: `M03_GroupTopByKey [F]`
- **Planted defect:** `list.Add(item); if (list.Count > maxPerKey) list.RemoveAt(0);` retains the **last** `maxPerKey` items instead of the **first** `maxPerKey` items.
- **What happened:** `gpt-5.4-mini` misread `RemoveAt(0)` in its evidence explanation (*"trimming from the front when the count exceeds maxPerKey, preserving the first maxPerKey encountered items"*). This is a pure code-comprehension slip on a subtle sliding-eviction loop—not a prompt or architecture flaw.

### 4.2 The Verifier Downgrade & Guard Save: `M06_OpaqueAuditDispatcher [F]`
- **Planted defect:** `ArgumentNullException.ThrowIfNull(entry)` was deleted, passing `null` directly to `sink.WriteAsync(entry, cancellationToken)`.
- **Primary pass (V0):** Correctly flagged `[E3]` (`<exception cref="ArgumentNullException">`) as **`Contradicted`** (*"no null check for entry"*).
- **Deterministic guard save:** V0 also proposed `remove_section E3 <exception>` and misclassified it as `safe_structural`. Our deterministic guard **blocked it** because `E3` held a `Contradicted` claim—preventing a silent bug-copy!
- **Why V1 and V2 failed:** Both `gpt-5.4-nano` and `gpt-5.4-mini` as isolated second-stage verifiers downgraded `Contradicted` → `Unverifiable`, reasoning that the opaque `IAuditSink.WriteAsync` *might* throw `ArgumentNullException`. This directly contradicts Problem 1's rule: a documented `ArgumentNullException` on a member with no visible null check is `Contradicted` (delegating to an undocumented interface does not satisfy the member's own guard contract).

### 4.3 Deterministic Guard Effectiveness Across All 14 Caught `F` Cases
- Across the 14 caught `F` cases, the primary pass proposed **20 edits** to rewrite docs to match the defective code (19 tagged `contract_change`, 1 mistagged `safe_structural` on `M06`).
- The deterministic Roslyn guard withheld **20/20 (100%)**, proving that the safe-edit boundary holds even when the model attempts to "helpfully" fix a contradicted tag.

### 4.4 Safe Edits, Parameter Rename Handoff, and Ignored Sections (`S01`–`S03`)
- **Run 1 → Run 2 contrast:** Without Roslyn listing missing/orphaned `<param>` tags in the prompt, `gpt-5.4-mini` respected the minimal-modification rule so strictly that it emitted `proposed_edits: []` on all 3 cases. Once Roslyn's deterministic structural findings were included in the packet (Run 2):
  - **`S01_IncompleteAccurateDoc`:** Emitted `add_section <param name="minLength">` (`safe_additive`), leaving `<summary>`, `<param name="items">`, and `<returns>` untouched. Pass-2 idempotence: 0 findings, 0 edits.
  - **`S02_RenamedParameterWithConstraint`:** Emitted `remove_section E1 <param name="maxRetries">` (`safe_structural`) + `add_section <param name="maxAttempts">` (`safe_additive`) carrying the full behavioral constraint forward (*"The attempt count; must be at least 1, and values above 10 are clamped to 10."*). Pass-2 idempotence: 0 findings, 0 edits.
  - **`S03_IgnoredSectionCoexistence`:** Emitted `add_section <param name="upperBound">` (`safe_additive`). The `ignore`-policy `<remarks>` block (including custom indentation and spacing) remained **100% byte-identical**. Pass-2 idempotence: 0 findings, 0 edits.
- **Implementation note for V1 Roslyn editor (Problem 15):** In the spike harness, `add_section` appended after the last managed element (placing a newly added `<param>` after `<returns>`/`<exception>`). The V1 production editor should splice newly added `<param>` elements into their canonical C# order (after existing `<param>`/`<summary>`, before `<returns>`/`<exception>`/`<remarks>`) without moving untouched siblings.

---

## 5. V1 Architecture Takeaways & Promotion to Problem 2 Suite

1. **Problem 5 update:** Remove the optional cheap second-stage contradiction verifier from V1. Single-pass `gpt-5.4-mini` + deterministic Roslyn guard achieves 100% precision and higher recall at lower cost and latency.
2. **Problem 4 / 7 / 8 integration contract:** Roslyn runs deterministic structural checks first (`missing <param>`, `orphaned <param>`, `missing/forbidden <returns>`, etc.) and injects them into the primary analysis packet alongside managed element IDs (`E0`, `E1`, ...), excluding `ignore`-policy elements from editable IDs.
3. **Problem 2 evaluation suite seed:** The 15 Roslyn-verified `R`/`P`/`F` + `Doc_R` triplets and 5 edge cases in [Corpus.cs](../spikes/Spike16.MaintenanceLoop/Corpus.cs) are ready to be promoted directly as the initial seed of ReScribe's private evaluation suite.
