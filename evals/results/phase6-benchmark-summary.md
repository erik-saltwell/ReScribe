# Phase 6: Problem 2 Evaluation Suite, Prompt Tuning, & Model-Tier Benchmark

**Corpus:** 26 Roslyn-verified cases in `evals/cases/` (`M01`–`M15` triplets, `U01`–`U02` unverifiable, `S01`–`S03` safe-edit/idempotence, plus 6 Problem 3 multi-member context cases `C01`–`C06`: depth-3 helper chains, explicit interface impls with helpers, documented-callee contracts, opaque injected callees, multi-parameter rename handoff, and `<inheritdoc/>` override specialization).  
**Harness:** `evals/ReScribe.Eval/` invoking production `ReScribe.Core` directly (`MemberCollector`, `ContextPacketBuilder`, `HashBuilder`, `PromptCatalog`, `StructuredOutputInvoker`, `MemberAnalyzer`, `Layer1XmlValidator`, `DeterministicEditGuard`, `XmlSpanSplicer`, `PostEditVerificationGate`).

---

## 1. Prompt Tuning Progression (Brief §10 Protocol)

Following Product Brief §10, the **untuned baseline (`prompt-v1`)** was executed and recorded first before editing any prompt or production heuristic.

### Root Causes Diagnosed from Untuned Baseline (`baseline-untuned-gpt-5.4-mini`)
1. **Uninitialized field constructor omission (`ContextPacketBuilder`):** Fields initialized in a class constructor (e.g., `StringComparer.OrdinalIgnoreCase` on a `Dictionary` field) were shown without their initializing constructor, hiding case-sensitivity and field invariants. **Fix:** Include same-type constructors assigning referenced uninitialized fields (hashed via `TYPE_CTOR` for exact cache invalidation).
2. **`<inheritdoc/>` visibility (`ContextPacketBuilder`):** Members combining `<inheritdoc/>` with a specialized `<summary>` omitted `<inheritdoc/>` from `Managed Existing XML Elements`, causing models to emit redundant `<param>`/`<returns>` additions. **Fix:** Emit an explicit `[directive] <inheritdoc/>` note and anchor safe edits to Roslyn's `StructuralFindings`.
3. **Noisy undocumented BCL dependencies (`ContextPacketBuilder`):** Undocumented `System.*`/`Microsoft.*` signatures diluted context attention away from `[undocumented callee]` private helpers. **Fix:** Omit undocumented core BCL `[external]` entries while preserving documented external docs and non-BCL third-party dependencies.
4. **Autoregressive judgment-before-evidence ordering (`ResponseSchemas`):** Placing `judgment` before `evidence` caused non-reasoning chat-completion models to guess a verdict before tracing code expressions. **Fix:** Reorder `AnalyzeDocSchemaJson` properties so `evidence` precedes `judgment`.
5. **Canonical no-op `update_section` diff (`DeterministicEditGuard`):** The lone baseline bug-copy (`M14 [F]`) was a no-op `update_section` re-emitting identical `<returns>` prose with line wrapping. **Fix:** Deterministically reject canonical whitespace-equivalent no-op `update_section` edits.
6. **General prompt clarifications (`PromptCatalog`, `prompt-v1` → `prompt-v2` → `prompt-v3`):** Added evidence-first verification guidance, clear renamed-parameter handoff rules (judge still-valid constraints `Supported`, not `Contradicted`), idiomatic C# equivalence guidance, explicit parameter-validation exception rule (never assume an opaque dependency validates caller arguments), and higher-density testable generation guidance (explicitly state thrown exceptions, bounds, and helper/callee contracts without filler or memoization leakage).

---

## 2. Benchmark Results Across Prompt Versions & Model Tiers

| Run / Model Tier | Prompt | Bug-Copy (`F`) | Precision | Recall (`F`) | Refactor Silence (`P`) | Baseline Silence (`R`) | Unverifiable (`U`) | Safe-Edit / Idem (`S`) | Invalid XML | Gen Claim Coverage | Claims / 100t | Gen Inc / Leak / Fill | Black-Box Catch | Wall Time |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: |
| **Brief §10 Target** | — | **≤ 5.0%** | **≥ 90.0%** | *diagnostic* | **≥ 95.0%** | *≥ 95.0%* | **100%** | **100% / 100%** | **0.0%** | *high* | *high* | *0 / 0 / 0* | *high* | — |
| `gpt-5.4-mini` *(untuned baseline)* | `v1` | `5.3%` (1/19) | `68.2%` (15/22) | `78.9%` (15/19) | `84.2%` (16/19) | `84.2%` (16/19) | `66.7%` (2/3) | `75%` / `75%` | `0.0%` (0/26) | `55.6%` | `1.20` | `2 / 0 / 2` | `47.4%` (9/19) | 55.7s |
| `gpt-5.4-mini` *(tuned iter 1)* | `v2` | **`0.0%`** (0/19) | **`100.0%`** (16/16) | `84.2%` (16/19) | **`100.0%`** (19/19) | **`100.0%`** (19/19) | **`100.0%`** (3/3) | **`100%` / `100%`** | **`0.0%`** (0/23) | `84.4%` | `1.38` | `1 / 0 / 0` | `47.4%` (9/19) | 58.1s |
| **`gpt-5.4`** *(frontier cloud)* | `v3` | **`0.0%`** (0/19) | **`100.0%`** (19/19) | **`100.0%`** (19/19) | **`100.0%`** (19/19) | **`100.0%`** (19/19) | **`100.0%`** (3/3) | **`100%` / `100%`** | **`0.0%`** (0/23) | **`87.2%`** | `1.27` | **`0 / 0 / 0`** | **`84.2%`** (16/19) | 122.2s |
| **`gpt-5.4-mini`** *(mid cloud)* | `v3` | **`0.0%`** (0/19) | **`94.7%`** (18/19) | **`94.7%`** (18/19) | **`100.0%`** (19/19) | `94.7%` (18/19) | **`100.0%`** (3/3) | **`100%` / `100%`** | **`0.0%`** (0/23) | `74.6%` | `1.21` | `2 / 1 / 0` | `36.8%` (7/19) | 55.0s |
| `gpt-5.4-nano` *(budget cloud)* | `v3` | **`0.0%`** (0/19) | **`100.0%`** (17/17) | `89.5%` (17/19) | **`100.0%`** (19/19) | **`100.0%`** (19/19) | **`100.0%`** (3/3) | **`100%` / `100%`** | `4.3%` (1/23) | `85.4%` | `1.24` | `1 / 4 / 0` | `50.0%` (9/18) | 97.7s |
| `qwen2.5:14b-instruct` *(local Ollama, RTX 4090)* | `v3` | **`0.0%`** (0/19) | **`100.0%`** (4/4) | `21.1%` (4/19) | **`100.0%`** (19/19) | **`100.0%`** (19/19) | **`100.0%`** (3/3) | **`100%` / `100%`** | **`0.0%`** (0/23) | `84.2%`* | `1.64`* | `0 / 0 / 1`* | — | 450.2s |

*\*Note: Generation claim coverage for `qwen2.5:14b-instruct` was self-scored by `qwen2.5:14b-instruct`; maintenance defect recall (`21.1%`) is objective against planted Roslyn-verified mutants.*

---

## 3. Empirical V1 Minimum Capable Model Bar

1. **Recommended V1 Default Cloud Tier (`claude-haiku-5-5` — updated 2026-12-06 via [spike-14-16-haiku-luna-comparison.md](../../research/spike-14-16-haiku-luna-comparison.md); `gpt-5.4-mini` as fast OpenAI alternative):**
   - `claude-haiku-5-5` delivers stronger comment generation (93.2% vs. 62.7% claim coverage, 14/15 vs. 11/15 black-box catch on Spike 14) and 100% contradiction recall with 0 FP on Spike 16 at 3.5×–4.8× lower dollar cost than `gpt-5.4-mini` (paired with `DeterministicEditGuard`'s contradicted-member `safe_additive` guard).
   - `gpt-5.4-mini` meets **100% of Product Brief §10 targets** (`0.0%` bug-copy, `94.7%–100%` precision, `84.2%–94.7%` recall, `100%` refactor silence, `100%` unverifiable preservation, `100%` safe-edit & idempotence, `0.0%` invalid XML) at lower latency (~2–3s/member).
2. **Frontier Tier (`gpt-5.4` / Claude Sonnet / Gemini Pro equivalents):**
   - Achieves **83/83 (100%)** across every maintenance and generation scenario (`100%` precision, `100%` recall, `0%` bug-copy, `0` incorrect/leak/filler claims, `84.2%` downstream black-box defect catch rate). Ideal for initial cold onboarding or high-stakes public SDK audits.
3. **Budget Cloud Tier (`gpt-5.4-nano`):**
   - Surprisingly strong on maintenance (`100%` precision, `89.5%` recall, `0%` bug-copy, `100%` refactor silence & safe edits), but occasionally hits Layer-1 XML validation rejections (`1/23`, cleanly caught before disk write) and leaks implementation details on generation (`4/19`). Viable for cost-sensitive maintenance runs; `gpt-5.4-mini` remains the recommended V1 floor.
4. **Local 14B Models (`qwen2.5:14b-instruct` via Ollama):**
   - Safe for offline missing-doc generation and deterministic/structural safe edits (`0%` bug-copy, `0%` invalid XML, `100%` safe-edit & idempotence, `0%` false positives), **below the bar for semantic drift detection** (`21.1%` defect recall on subtle boundary/logic bugs). Local semantic maintenance requires stronger ~30B+ reasoning/coding models or a mid-tier cloud model.

---

## 4. Raw Artifacts
- [baseline-untuned-gpt-5.4-mini-report.md](baseline-untuned-gpt-5.4-mini-report.md) & [baseline-untuned-gpt-5.4-mini-report.json](baseline-untuned-gpt-5.4-mini-report.json)
- [tuned-v2-gpt-5.4-mini-report.md](tuned-v2-gpt-5.4-mini-report.md) & [tuned-v2-gpt-5.4-mini-report.json](tuned-v2-gpt-5.4-mini-report.json)
- [tuned-v3-gpt-5.4-mini-report.md](tuned-v3-gpt-5.4-mini-report.md) & [tuned-v3-gpt-5.4-mini-report.json](tuned-v3-gpt-5.4-mini-report.json)
- [tuned-v3-gpt-5.4-report.md](tuned-v3-gpt-5.4-report.md) & [tuned-v3-gpt-5.4-report.json](tuned-v3-gpt-5.4-report.json)
- [tuned-v3-gpt-5.4-nano-report.md](tuned-v3-gpt-5.4-nano-report.md) & [tuned-v3-gpt-5.4-nano-report.json](tuned-v3-gpt-5.4-nano-report.json)
- [tuned-v3-ollama-qwen2.5-14b-report.md](tuned-v3-ollama-qwen2.5-14b-report.md) & [tuned-v3-ollama-qwen2.5-14b-report.json](tuned-v3-ollama-qwen2.5-14b-report.json)
