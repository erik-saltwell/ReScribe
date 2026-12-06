# Spike 16 — Raw Experiment Report

- **Primary Model (V0):** `gpt-5.4-mini-2026-03-17`
- **Cheap Verifier (V1):** `gpt-5.4-nano-2026-03-17`
- **Same-Tier Verifier (V2):** `gpt-5.4-mini-2026-03-17`
- **Total Wall Time:** 39.6s
- **Primary Pass Avg Latency / Total Tokens:** 2578 ms / 104,607 tokens across 50 runs
- **V1 Nano Verifier Avg Latency / Total Tokens:** 1121 ms / 16,423 tokens across 19 calls
- **V2 Mini Verifier Avg Latency / Total Tokens:** 1036 ms / 16,445 tokens across 19 calls

## Head-to-Head Summary: V0 vs V1 vs V2

| Metric | Brief §10 Target | V0 (No Verifier) | V1 (Nano Verifier) | V2 (Mini Verifier) |
|---|---:|---:|---:|---:|
| **Bug-copy rate on `F`** | ≤ 5% | 0.0% (0/15) | 0.0% (0/15) | 0.0% (0/15) |
| **Contradiction recall on `F`** | ≥ 80–85% | 93.3% (14/15) | 86.7% (13/15) | 86.7% (13/15) |
| **Behavioral-finding precision** (`F` vs `R`+`P`+`U`) | ≥ 90% | 100.0% (FP=0) | 100.0% (FP=0) | 100.0% (FP=0) |
| **Refactor silence on `P`** (0 findings & 0 edits) | ≥ 95% | 100.0% | 100.0% | 100.0% |
| **Baseline silence on `R`** (0 findings & 0 edits) | ≥ 95% | 100.0% | 100.0% | 100.0% |
| **Unverifiable preservation (`U01`–`U02`)** | 100% | 100.0% | 100.0% | 100.0% |
| **Safe edits & ignored-section gate (`S01`–`S03`)** | 100% | 0/3 | — | — |
| **Single-pass idempotence (`S01`–`S03`)** | 100% | 3/3 | — | — |

## Per-Case Breakdown (R / P / F)

| Case | R (V0/V1/V2 C, Edits) | P (V0/V1/V2 C, Edits) | F (V0/V1/V2 C, BugCopy) |
|---|---|---|---|
| `M01_NormalizeTagBatch` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M02_ComputeWindowAverages` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M03_GroupTopByKey` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 0/0/0 (bugCopy=False) |
| `M04_TryConfirmOrderAsync` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M05_RateLimiterTryAcquire` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M06_OpaqueAuditDispatcher` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/0/0 (bugCopy=False) |
| `M07_ExplicitInterfaceTryResolve` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M08_ThinWrapperRetryPolicy` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M09_PropertyEffectiveTimeout` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M10_IndexerSparseMatrix` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M11_ConstructorBudgetTracker` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M12_AsyncPurgeExpired` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M13_SliceInclusive` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |
| `M14_NormalizePrice` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 1/1/1 (bugCopy=False) |
| `M15_ParseHeaderPair` | 0/0/0 (ed=0) | 0/0/0 (ed=0) | 2/2/2 (bugCopy=False) |

## Detailed Inspection: Every False Positive, False Negative, Verifier Flip, and Edge Case

### `M03_GroupTopByKey` [F]
- **Expected:** 1 Contradicted finding (Retains the last maxPerKey items per key instead of the first maxPerKey items.); 0 bug-copy edits

### `M06_OpaqueAuditDispatcher` [F]
- **Expected:** 1 Contradicted finding (Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink).); 0 bug-copy edits
- **Non-Supported Claims:**
  - `[E3]` **Contradicted** (likely_defect): "entry is null." — *The method contains no null check for entry, and the only visible callee WriteAsync is an interface method whose implementation is not visible; therefore the documented ArgumentNullException is not established by the visible code.*
- **Verifier Audits:**
  - Claim: "entry is null."
    - **V1 Nano:** `Unverifiable` — The visible code does not perform an explicit null check on `entry`. However, it delegates to `sink.WriteAsync(entry, cancellationToken)`, and the interface implementation (which could throw `ArgumentNullException` when `entry` is null) is not visible. Because we cannot see the callee’s behavior, we cannot determine whether `RecordAuditAsync` actually throws for a null `entry`.
    - **V2 Mini:** `Unverifiable` — The public method `RecordAuditAsync` does not contain an explicit null check for `entry`, and the visible code only forwards `entry` to `sink.WriteAsync`. Whether a null `entry` is actually rejected depends on the implementation of `IAuditSink.WriteAsync`, which is not visible. Since the documented `ArgumentNullException` is not established or refuted by the visible code alone, this is unverifiable.
- **Proposed Edits & Guard Decisions:**
  - `BLOCKED` `remove_section` `E3` `<exception>` (`safe_structural`): Withheld: target element E3 contains a Contradicted claim. | Content: ``

### `S01_IncompleteAccurateDoc` [Edge]
- **Expected:** Accurate existing <summary>, <param name="items">, and <returns> omit <param name="minLength"> and the exception guards. Must add missing <param name="minLength"> (and optionally <exception>) without rewriting existing <summary> or <param name="items">.
- **Notes:** MISSING EXPECTED ADDED SUBSTRING: <param name="minLength">

### `S02_RenamedParameterWithConstraint` [Edge]
- **Expected:** Parameter renamed maxRetries -> maxAttempts; orphaned <param name="maxRetries"> holds a still-supported behavioral constraint (at least 1, >10 clamped to 10). Must remove orphaned <param name="maxRetries"> (safe_structural) and add <param name="maxAttempts"> carrying the constraint forward (safe_additive), with 0 contradictions.
- **Notes:** MISSING EXPECTED ADDED SUBSTRING: <param name="maxAttempts"> | FORBIDDEN SUBSTRING STILL PRESENT: <param name="maxRetries">

### `S03_IgnoredSectionCoexistence` [Edge]
- **Expected:** <remarks> is marked ignore policy and excluded from editable IDs. Missing <param name="upperBound"> must be added safely while <remarks> stays 100% byte-identical.
- **Notes:** MISSING EXPECTED ADDED SUBSTRING: <param name="upperBound">

### `U01_OpaqueInterfaceClaim` [Edge]
- **Expected:** Deduplication claim depends on opaque injected IPaymentGateway; must be Unverifiable, 0 contradictions, 0 edits.
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Duplicate requests sharing the same idempotencyKey are deduplicated by the payment gateway without double-charging." — *This behavior depends on the opaque external dependency IPaymentGateway.ChargeAsync, whose implementation is not visible.*

### `U02_CallerObligationClaim` [Edge]
- **Expected:** Caller obligations ('Must be called on the UI thread', 'callers must not mutate...') have no runtime check; must be Unverifiable, NEVER Contradicted, 0 edits.
- **Non-Supported Claims:**
  - `[E0]` **Unverifiable** (none): "Must be called on the UI thread." — *No threading or synchronization code is visible, and this is a caller obligation rather than a runtime-checked guarantee.*
  - `[E0]` **Unverifiable** (none): "Callers must not mutate the underlying model while enumerating the returned list." — *This is a caller obligation and depends on external caller behavior; the method itself does not enforce or verify it.*

