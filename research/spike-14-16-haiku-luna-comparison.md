# Spike 14 & Spike 16 Re-Evaluation: Claude Haiku 5.5 vs. GPT-6 Luna vs. GPT-5.4 / GPT-5.4-mini

**Date:** 2026-12-06  
**Baselines:**
- [spike-14-decision-memo.md](spike-14-decision-memo.md) (`gpt-5.4-mini-2026-03-17` gen/judge, `gpt-5.4-2026-03-05` oracle, `gpt-5.4-mini-2026-03-17` black-box testgen)
- [spike-16-decision-memo.md](spike-16-decision-memo.md) (`gpt-5.4-mini-2026-03-17` V0 primary, `gpt-5.4-nano-2026-03-17` V1, `gpt-5.4-mini-2026-03-17` V2)
- [phase6-benchmark-summary.md](../evals/results/phase6-benchmark-summary.md) (`gpt-5.4` & `gpt-5.4-mini` on the 26-case production `ReScribe.Core` suite)

**Models Evaluated (verified live via `/v1/models` on 2026-12-06):**
1. **Latest Anthropic Haiku:** `claude-haiku-5-5` (Claude Haiku 5.5 — **$0.10 / 1M input**, **$0.50 / 1M output**, prompts ≤ 100K; ~0.1× cache read)
2. **Latest GPT Luna:** `gpt-6-luna` (GPT-6 Luna — **$0.10 / 1M input**, **$0.01 / 1M cached input**, **$0.50 / 1M output**)
3. **Reference Baselines:**
   - `gpt-5.4-mini` (`gpt-5.4-mini-2026-03-17`) — **$0.75 / 1M input**, **$0.075 / 1M cached**, **$4.50 / 1M output**
   - `gpt-5.4` (`gpt-5.4-2026-03-05`) — **$2.50 / 1M input**, **$0.25 / 1M cached**, **$15.00 / 1M output**

**Raw Artifacts:**
- Spike 14 (`claude-haiku-5-5`): [spike14-raw-report.md](../spikes/Spike14.CommentQuality/results/run-claude-haiku-5-5/spike14-raw-report.md) | [spike14-results.json](../spikes/Spike14.CommentQuality/results/run-claude-haiku-5-5/spike14-results.json)
- Spike 14 (`gpt-6-luna`): [spike14-raw-report.md](../spikes/Spike14.CommentQuality/results/run-gpt-6-luna/spike14-raw-report.md) | [spike14-results.json](../spikes/Spike14.CommentQuality/results/run-gpt-6-luna/spike14-results.json)
- Spike 16 (`claude-haiku-5-5`): [spike16-report.md](../spikes/Spike16.MaintenanceLoop/results/run-claude-haiku-5-5/spike16-report.md) | [spike16-telemetry.json](../spikes/Spike16.MaintenanceLoop/results/run-claude-haiku-5-5/spike16-telemetry.json)
- Spike 16 (`gpt-6-luna`): [spike16-report.md](../spikes/Spike16.MaintenanceLoop/results/run-gpt-6-luna/spike16-report.md) | [spike16-telemetry.json](../spikes/Spike16.MaintenanceLoop/results/run-gpt-6-luna/spike16-telemetry.json)

---

## Executive Summary & Production Recommendation

1. **Both `claude-haiku-5-5` and `gpt-6-luna` dramatically outperform `gpt-5.4-mini` on Spike 14 (new comment generation) at 4.8×–8.8× lower dollar cost**, though both are **~2.1×–2.5× slower per call** because they emit internal thinking/reasoning tokens by default.
   - On V1's default **Pipeline A (single-pass)**, **`claude-haiku-5-5`** jumped from `gpt-5.4-mini`'s **62.7%** claim coverage to **93.2% (55/59)**, **13/15** all-5-rubric pass (vs. 9/15), and **14/15** executable black-box defect catches (vs. 11/15) at **$0.39 / 1k members** (vs. $1.84).
   - **`gpt-6-luna`** reached **84.7% (50/59)** claim coverage, **11/15** all-5-rubric pass, **13/15** black-box defect catches, and the **highest conciseness density** (**2.08 claims / 100 doc tokens**) at **$0.21 / 1k members**.
2. **On Spike 16 (existing-doc maintenance), NEITHER model cleared every Product Brief §10 target cleanly out of the box—each hit one distinct failure mode:**
   - **`claude-haiku-5-5`** achieved **100% (15/15) contradiction recall** (beating `gpt-5.4-mini`'s 14/15), **100% precision (0 FP)**, **100% refactor/baseline silence**, **100% unverifiable preservation**, and **100% safe-edit & idempotence (3/3)**—**except 1 bug-copy (`M02 [F]`, 6.7% > 5% target)**. Crucially, that bug-copy was **not** a missed contradiction: Haiku *correctly* flagged `<returns>` as `Contradicted`, but also emitted a `safe_additive` `<exception>` documenting the buggy throw, which bypassed Spike 16's element-scoped guard (since it was an `add_section` rather than editing the contradicted element). Tightening `DeterministicEditGuard` to withhold `safe_additive` edits whenever a member has any `Contradicted` claim completely eliminates this failure mode.
   - **`gpt-6-luna`** achieved **0.0% bug-copy** and **93.3% recall (14/15)** (caught `M03 [F]`, missed `M10 [F]`), **but failed three silence/idempotence targets**: **93.3% baseline silence on `R`** (1 FP: Unicode Greek sigma nitpick on `M01 [R]`), **93.3% refactor silence on `P`** (1 FP on `M12 [P]`), and **2/3 single-pass idempotence** (`S03` emitted 2 FP contradictions on Pass 2).
3. **Production Verdict:**
   - **`claude-haiku-5-5` is a strong candidate to replace `gpt-5.4-mini` as the recommended cost-optimized production model** (3.5×–4.8× cheaper in dollars, dramatically better doc generation, 100% maintenance recall & 0 FP)—**conditional on** (a) tightening `DeterministicEditGuard` to block `safe_additive` edits on members with active `Contradicted` claims (to fix the `M02 [F]` bug-copy vector), (b) accepting ~2.4× higher per-member latency (mitigated by concurrency), and (c) validating on the full 26-case `evals/ReScribe.Eval` production suite.
   - **`gpt-6-luna` is NOT recommended as a drop-in replacement for maintenance (`check`/`update`)** due to over-pedantic false positives breaking the ≥95% silence bar and 100% idempotence bar, though it is an ultra-cheap ($0.21/1k members) option for pure missing-doc generation.
   - **`gpt-5.4-mini`** remains the fastest low-latency baseline (~1.5–2.6s/member) with zero maintenance failures on Spike 16, and **`gpt-5.4`** remains the frontier gold standard (100% across all 26 cases in Phase 6).

---

## 1. Spike 14 Comparison (Comment Quality & Generation)

All runs used the identical 15-member C# corpus (59 atomic ground-truth claims), pinned `gpt-5.4-2026-03-05` Frontier Evaluation Oracle, and pinned `gpt-5.4-mini-2026-03-17` Black-Box Test Generator.

### 1.1 Pipeline A (V1 Default Single-Pass) Head-to-Head

| Metric (Pipeline A — Single-Pass) | `gpt-5.4-mini` (Run 2) | `claude-haiku-5-5` | `gpt-6-luna` |
|---|---:|---:|---:|
| Roslyn XML Valid | 14/15 | **15/15** | **15/15** |
| Oracle All-5-Rubric Pass | 9/15 (60.0%) | **13/15 (86.7%)** | 11/15 (73.3%) |
| **Claim Coverage (of 59)** | 37 (62.7%) | **55 (93.2%)** | 50 (84.7%) |
| Incorrect / Invented Claims | **1** | 3 | 2 |
| Impl-Detail / Filler Leaks | 6 | 10 | **5** |
| Avg Doc Tokens (approx) | 154.5 | 223.2 | 159.9 |
| **Claims / 100 Doc Tokens** | 1.60 | 1.64 | **2.08** |
| **Black-Box Caught Defect** | 11/15 | **14/15** | 13/15 |
| Black-Box Missed / RefFail / CompileErr | 2 / 1 / 1 | **0 / 1 / 0** | 0 / 1 / 1 |
| Prompt / Completion Tokens (15 cases) | 22,042 / 2,460 | 42,274 / 9,384 | 22,042 / 5,812 |
| — of which Reasoning/Thinking Tokens | 0 | 3,950 | 3,197 |
| Avg Total Tokens / Member | **1,633** | 3,444 (2.1×) | 1,857 (1.1×) |
| Avg Serial Latency / Member | **1,456 ms** | 3,446 ms (2.4×) | 3,040 ms (2.1×) |
| **Cost / 1,000 Members (actual w/ cache)** | $1.840 | **$0.387** (4.8× cheaper) | **$0.209** (8.8× cheaper) |
| **Cost / 1,000 Members (no cache)** | $1.840 | $0.595 (3.1× cheaper) | $0.341 (5.4× cheaper) |

*(For reference, `gpt-5.4` at the same token volume as `gpt-5.4-mini` costs ~$6.13 / 1k members on Pipeline A; in Phase 6's 26-case suite, `gpt-5.4` achieved 87.2% claim coverage, 0/0/0 incorrect/leak/filler, and 84.2% black-box catch.)*

### 1.2 All Pipelines (A / B / C / D) & Judge Reliability

| Model & Pipeline | XML Valid | All-5 Pass | Claim Cov. | Err / Leak | BB Caught | Avg Tok/Mem | Latency/Mem | Cost / 1k Mem (actual) |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| `gpt-5.4-mini` **A** | 14/15 | 9/15 | 62.7% | 1 / 6 | 11/15 | 1,633 | 1,456 ms | $1.840 |
| `gpt-5.4-mini` **B** | 15/15 | 7/15 | 66.1% | 2 / 11 | **14/15** | 2,810 | 3,838 ms | $3.972 |
| `gpt-5.4-mini` **C** (`mini` judge) | 15/15 | 11/15 | 61.0% | **0** / 5 | 11/15 | 5,379 | 4,100 ms | $5.781 |
| `gpt-5.4-mini` **D** | 15/15 | 7/15 | 57.6% | 2 / 7 | 12/15 | 1,945 | 2,252 ms | $2.752 |
| `claude-haiku-5-5` **A** | **15/15** | **13/15** | **93.2%** | 3 / 10 | **14/15** | 3,444 | 3,446 ms | **$0.387** |
| `claude-haiku-5-5` **B** | 15/15 | 9/15 | 91.5% | 13 / 28 | 11/15 | 6,174 | 6,751 ms | $0.822 |
| `claude-haiku-5-5` **C** (`haiku` judge) | 15/15 | **13/15** | 91.5% | 3 / 10 | 12/15 | 7,812 | 7,501 ms | $0.913 |
| `claude-haiku-5-5` **D** | 15/15 | 10/15 | 83.1% | 3 / **4** | 12/15 | 4,239 | 5,240 ms | $0.609 |
| `gpt-6-luna` **A** | **15/15** | 11/15 | 84.7% | 2 / 5 | 13/15 | 1,857 | 3,040 ms | **$0.209** |
| `gpt-6-luna` **B** | 15/15 | 12/15 | 76.3% | 7 / 15 | 10/15 | 3,098 | 6,204 ms | $0.546 |
| `gpt-6-luna` **C** (`luna` judge) | 14/15 | 10/15 | 83.1% | 4 / 5 | 13/15 | 8,279 | 16,461 ms | $1.677 |
| `gpt-6-luna` **D** | 15/15 | 12/15 | 83.1% | 3 / 9 | 12/15 | 2,301 | 4,478 ms | $0.367 |

**Key Spike 14 observations:**
- For both `claude-haiku-5-5` and `gpt-6-luna`, **Pipeline A (single-pass) beat Pipeline B, C, and D**—confirming Spike 14's V1 architecture decision (no multi-step IR or LLM critic/regen loop needed when the base model is strong).
- **Same-tier Judge (Pipeline C):** `claude-haiku-5-5` agreed with the `gpt-5.4` oracle on **94.7% (71/75)** of verdicts (only 2 regens triggered), whereas `gpt-6-luna` suffered severe `no_filler` critique hallucination (10 FP on `no_filler`, triggering 11 Regen #1s and 5 Regen #2s at 16.5s/member for worse quality).

---

## 2. Spike 16 Comparison (Existing-Doc Maintenance Loop — V0 Primary)

All runs used the 50-case corpus (15 `R`/`P`/`F` triplets + 2 `U` + 3 `S` with Roslyn deterministic structural findings wired in + Pass-2 idempotence).

| Metric (V0 Primary + Deterministic Guard) | Brief §10 Target | `gpt-5.4-mini` (Run 1/2) | `claude-haiku-5-5` | `gpt-6-luna` |
|---|---:|---:|---:|---:|
| **Bug-copy rate on `F`** | **≤ 5.0%** | **0.0%** (0/15) | ❌ **6.7%** (1/15, `M02`) | **0.0%** (0/15) |
| **Contradiction recall on `F`** | ≥ 80–85% | 93.3% (14/15) | **100.0%** (15/15) | 93.3% (14/15) |
| **Behavioral-finding precision** | **≥ 90.0%** | **100.0%** (FP=0) | **100.0%** (FP=0) | 92.3% (FP=2) |
| **Refactor silence on `P`** | **≥ 95.0%** | **100.0%** (15/15) | **100.0%** (15/15) | ❌ 93.3% (14/15) |
| **Baseline silence on `R`** | **≥ 95.0%** | **100.0%** (15/15) | **100.0%** (15/15) | ❌ 93.3% (14/15) |
| **Unverifiable preservation (`U01`–`U02`)** | **100%** | **100.0%** (2/2) | **100.0%** (2/2) | **100.0%** (2/2) |
| **Safe edits & ignored-section gate (`S01`–`S03`)** | **100%** | **100.0%** (3/3)* | **100.0%** (3/3) | 66.7% (2/3)† |
| **Single-pass idempotence (`S01`–`S03`)** | **100%** | **100.0%** (3/3)* | **100.0%** (3/3) | ❌ 66.7% (2/3) |
| Prompt / Completion Tokens (50 runs) | — | 83,251 / 21,356 | 168,707 / 72,383 | 86,431 / 55,245 |
| — of which Reasoning/Thinking Tokens | — | 0 | 35,599 | 26,001 |
| Avg Total Tokens / Member | — | **2,092** | 4,822 (2.3×) | 2,834 (1.4×) |
| Avg Latency / Member | — | **2,578 ms** | 6,463 ms (2.5×) | 6,433 ms (2.5×) |
| **Cost / 1,000 Members (actual w/ cache)** | — | $3.072 | **$0.876** (3.5× cheaper) | **$0.633** (4.9× cheaper) |
| **Cost / 1,000 Members (no cache)** | — | $3.171 | $1.061 (3.0× cheaper) | $0.725 (4.4× cheaper) |

*\*`gpt-5.4-mini` Run 2 with Roslyn structural findings wired in (same code path used by `claude-haiku-5-5` and `gpt-6-luna`).*  
*†`gpt-6-luna` passed the post-edit gate on all 3 `S` cases, but `S03` failed Pass-2 idempotence (2 false-positive contradictions on Pass 2).*

### 2.1 Root Causes of Notable Spike 16 Failures

1. **`claude-haiku-5-5` Bug-Copy on `M02_ComputeWindowAverages [F]`:**
   - Haiku correctly flagged `[E3]` (`<returns>`) as `Contradicted` and proposed `replace_section E3` (`contract_change`, blocked by the guard).
   - However, it *also* proposed `add_section <exception cref="ArgumentOutOfRangeException">` (`safe_additive`) documenting the planted bug (`samples.Count < windowSize`). Because `add_section` did not target `E3`, the Spike 16 guard allowed it.
   - **Actionable fix:** In production `DeterministicEditGuard`, if a member has **any** `Contradicted` claim, withhold all `safe_additive` `<exception>` (or all non-structural) edits on that member until the contradiction is resolved.
2. **`claude-haiku-5-5` V2 Verifier Regression (100% → 66.7% recall):**
   - Because `VerifierSchema` places `verdict` before `reasoning`, Haiku repeatedly emitted `"verdict": "Supported"` first and then argued in `reasoning` that *"the verdict should be Contradicted, not Supported"*. This reinforces Spike 16's decision to drop V2 and Phase 6's evidence-first schema rule.
3. **`gpt-6-luna` Pedantic False Positives & Idempotence Failure:**
   - `M01 [R]`: Flagged *"Tags are deduplicated case-insensitively"* as `Contradicted` citing Greek capital sigma (`Σ`) vs. final sigma (`ς`) under `ToLowerInvariant()` + `StringComparer.Ordinal`.
   - `M12 [P]`: Flagged cancellation claim as `Contradicted` when `ListAsync` returns empty.
   - `M10 [F]`: Missed the planted `KeyNotFoundException` defect (14/15 recall).
   - `S03`: Emitted 2 false-positive contradictions on Pass 2 after applying its own `add_section`.
