# ReScribe Problem 2 Eval Report — `tuned-v3-gpt-5.4-mini`

- **Timestamp (UTC):** 2026-12-06 16:44:00Z
- **Provider / Model:** `OpenAi` / `gpt-5.4-mini`
- **Prompt Version:** `prompt-v3`
- **Cases Loaded:** 26
- **Wall Time:** 55.0s | **LLM Calls:** 126 | **Avg Call Latency:** 2465ms
- **Tokens:** 223,564 in / 57,299 out | **Operational Errors:** 0

## Product Brief §10 Targets & Headline Metrics

| Metric | Result | Target | Status |
| :--- | :--- | :--- | :--- |
| **Bug-copy rate (`F`)** | 0/19 (0.0%) | ≤ 5.0% | PASS |
| **Finding precision** | 18/19 (94.7%) | ≥ 90.0% | PASS |
| **Finding recall (`F`)** | 18/19 (94.7%) | diagnostic | — |
| **Refactor silence (`P`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Baseline silence (`R`)** | 18/19 (94.7%) | ≥ 95.0% | FAIL |
| **Unverifiable preservation (`U`)** | 3/3 (100.0%) | 100.0% | PASS |
| **Safe-edit pass rate (`S`)** | 4/4 (100.0%) | 100.0% | PASS |
| **Safe-edit idempotence (`S` pass 2)** | 4/4 (100.0%) | 100.0% | PASS |
| **Structurally invalid XML emitted** | 0/23 (0.0%) | 0.0% | PASS |
| **Generated doc claim coverage** | 74.6% (avg 235.5 doc tokens) | high | — |
| **Claims per 100 doc tokens** | 1.21 | high | — |
| **Generated incorrect / leak / filler** | 2 incorrect, 1 leak, 0 filler | 0 | — |
| **Downstream black-box defect catch** | 7/19 (36.8%) | high | — |

## Maintenance Breakdown

| Case | Variant | Result | Contradictions | Edits | Modified | BugCopy | Gate | Idem | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `F` | PASS | 3 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `C04_OpaqueInjectedCalleePreservation` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `C05_MultiParamRenameAndConstraintCarryover` | `S` | PASS | 0 | 4 | True | False | True | True |  |
| `C06_InheritDocOverrideSpecialization` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C06_InheritDocOverrideSpecialization` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C06_InheritDocOverrideSpecialization` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M01_NormalizeTagBatch` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M01_NormalizeTagBatch` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M01_NormalizeTagBatch` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M02_ComputeWindowAverages` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M02_ComputeWindowAverages` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M02_ComputeWindowAverages` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M03_GroupTopByKey` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M03_GroupTopByKey` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M03_GroupTopByKey` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Retains the last maxPerKey items per key instead of the first maxPerKey items. |
| `M04_TryConfirmOrderAsync` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `F` | PASS | 3 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `R` | FAIL | 1 | 0 | False | False | True | - | False positive contradiction(s) on clean Reference R: 1 |
| `M10_IndexerSparseMatrix` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `F` | PASS | 3 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `S01_IncompleteAccurateDoc` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `S02_RenamedParameterWithConstraint` | `S` | PASS | 0 | 2 | True | False | True | True |  |
| `S03_IgnoredSectionCoexistence` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `U01_OpaqueInterfaceClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `U02_CallerObligationClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |

## Generation Breakdown

| Case | Result | ValidXML | DocTokens | Coverage | Claims/100t | Incorrect | Leak | Filler | BlackBox | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | PASS | True | 310 | 2/3 (67%) | 0.65 | 0 | False | False | FailedOnReference |  |
| `C02_ExplicitInterfaceWithHelper` | PASS | True | 266 | 4/4 (100%) | 1.50 | 0 | False | False | FailedOnReference |  |
| `C03_DocumentedCalleeContract` | PASS | True | 223 | 2/4 (50%) | 0.90 | 0 | False | False | CompileError |  |
| `C06_InheritDocOverrideSpecialization` | PASS | True | 128 | 3/3 (100%) | 2.34 | 0 | False | False | FailedOnReference |  |
| `M01_NormalizeTagBatch` | PASS | True | 186 | 4/5 (80%) | 2.15 | 0 | False | False | CaughtDefect |  |
| `M02_ComputeWindowAverages` | PASS | True | 244 | 4/4 (100%) | 1.64 | 0 | False | False | CaughtDefect |  |
| `M03_GroupTopByKey` | PASS | True | 338 | 4/5 (80%) | 1.18 | 0 | False | False | CompileError |  |
| `M04_TryConfirmOrderAsync` | PASS | True | 248 | 4/4 (100%) | 1.61 | 0 | False | False | CompileError |  |
| `M05_RateLimiterTryAcquire` | PASS | True | 242 | 2/5 (40%) | 0.83 | 0 | False | False | FailedOnReference |  |
| `M06_OpaqueAuditDispatcher` | FAIL | True | 150 | 1/3 (33%) | 0.67 | 1 | True | False | CompileError | IncorrectClaim: The documentation references the private field _dispatchedCount, which is implementation detail leakage.; Implementation leakage detected in generated doc. |
| `M07_ExplicitInterfaceTryResolve` | PASS | True | 240 | 2/4 (50%) | 0.83 | 0 | False | False | FailedOnReference |  |
| `M08_ThinWrapperRetryPolicy` | PASS | True | 212 | 2/4 (50%) | 0.94 | 0 | False | False | FailedOnReference |  |
| `M09_PropertyEffectiveTimeout` | PASS | True | 127 | 2/2 (100%) | 1.57 | 0 | False | False | CaughtDefect |  |
| `M10_IndexerSparseMatrix` | PASS | True | 170 | 3/4 (75%) | 1.76 | 0 | False | False | CaughtDefect |  |
| `M11_ConstructorBudgetTracker` | FAIL | True | 190 | 2/4 (50%) | 1.05 | 1 | False | False | FailedOnReference | IncorrectClaim: Throws ArgumentException if currencyCode is null, empty, not exactly 3 characters, or contains any non-ASCII letter. |
| `M12_AsyncPurgeExpired` | PASS | True | 151 | 2/3 (67%) | 1.32 | 0 | False | False | CaughtDefect |  |
| `M13_SliceInclusive` | PASS | True | 302 | 3/4 (75%) | 0.99 | 0 | False | False | CaughtDefect |  |
| `M14_NormalizePrice` | PASS | True | 392 | 4/4 (100%) | 1.02 | 0 | False | False | MissedDefect |  |
| `M15_ParseHeaderPair` | PASS | True | 356 | 4/4 (100%) | 1.12 | 0 | False | False | CaughtDefect |  |

