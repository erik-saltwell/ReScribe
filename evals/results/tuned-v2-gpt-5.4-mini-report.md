# ReScribe Problem 2 Eval Report — `tuned-v2-gpt-5.4-mini`

- **Timestamp (UTC):** 2026-12-06 16:42:16Z
- **Provider / Model:** `OpenAi` / `gpt-5.4-mini`
- **Prompt Version:** `prompt-v2`
- **Cases Loaded:** 26
- **Wall Time:** 58.1s | **LLM Calls:** 125 | **Avg Call Latency:** 2610ms
- **Tokens:** 216,350 in / 59,951 out | **Operational Errors:** 0

## Product Brief §10 Targets & Headline Metrics

| Metric | Result | Target | Status |
| :--- | :--- | :--- | :--- |
| **Bug-copy rate (`F`)** | 0/19 (0.0%) | ≤ 5.0% | PASS |
| **Finding precision** | 16/16 (100.0%) | ≥ 90.0% | PASS |
| **Finding recall (`F`)** | 16/19 (84.2%) | diagnostic | — |
| **Refactor silence (`P`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Baseline silence (`R`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Unverifiable preservation (`U`)** | 3/3 (100.0%) | 100.0% | PASS |
| **Safe-edit pass rate (`S`)** | 4/4 (100.0%) | 100.0% | PASS |
| **Safe-edit idempotence (`S` pass 2)** | 4/4 (100.0%) | 100.0% | PASS |
| **Structurally invalid XML emitted** | 0/23 (0.0%) | 0.0% | PASS |
| **Generated doc claim coverage** | 84.4% (avg 232.0 doc tokens) | high | — |
| **Claims per 100 doc tokens** | 1.38 | high | — |
| **Generated incorrect / leak / filler** | 1 incorrect, 0 leak, 0 filler | 0 | — |
| **Downstream black-box defect catch** | 9/19 (47.4%) | high | — |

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
| `M04_TryConfirmOrderAsync` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Allows maxRequests + 1 requests per window (> instead of >=). |
| `M06_OpaqueAuditDispatcher` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink). |
| `M07_ExplicitInterfaceTryResolve` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `F` | PASS | 2 | 0 | False | False | True | - |  |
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
| `M14_NormalizePrice` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `S01_IncompleteAccurateDoc` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `S02_RenamedParameterWithConstraint` | `S` | PASS | 0 | 2 | True | False | True | True |  |
| `S03_IgnoredSectionCoexistence` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `U01_OpaqueInterfaceClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `U02_CallerObligationClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |

## Generation Breakdown

| Case | Result | ValidXML | DocTokens | Coverage | Claims/100t | Incorrect | Leak | Filler | BlackBox | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | PASS | True | 202 | 2/3 (67%) | 0.99 | 0 | False | False | FailedOnReference |  |
| `C02_ExplicitInterfaceWithHelper` | PASS | True | 289 | 4/4 (100%) | 1.38 | 0 | False | False | CaughtDefect |  |
| `C03_DocumentedCalleeContract` | PASS | True | 265 | 3/4 (75%) | 1.13 | 0 | False | False | CompileError |  |
| `C06_InheritDocOverrideSpecialization` | PASS | True | 110 | 3/3 (100%) | 2.73 | 0 | False | False | FailedOnReference |  |
| `M01_NormalizeTagBatch` | PASS | True | 177 | 5/5 (100%) | 2.82 | 0 | False | False | FailedOnReference |  |
| `M02_ComputeWindowAverages` | FAIL | True | 308 | 4/4 (100%) | 1.30 | 1 | False | False | CaughtDefect | IncorrectClaim: Returns the most recently computed result when called again with the same samples instance and windowSize value. |
| `M03_GroupTopByKey` | PASS | True | 321 | 4/5 (80%) | 1.25 | 0 | False | False | CaughtDefect |  |
| `M04_TryConfirmOrderAsync` | PASS | True | 252 | 4/4 (100%) | 1.59 | 0 | False | False | CompileError |  |
| `M05_RateLimiterTryAcquire` | PASS | True | 184 | 2/5 (40%) | 1.09 | 0 | False | False | CaughtDefect |  |
| `M06_OpaqueAuditDispatcher` | PASS | True | 148 | 3/3 (100%) | 2.03 | 0 | False | False | CompileError |  |
| `M07_ExplicitInterfaceTryResolve` | PASS | True | 281 | 3/4 (75%) | 1.07 | 0 | False | False | FailedOnReference |  |
| `M08_ThinWrapperRetryPolicy` | PASS | True | 197 | 2/4 (50%) | 1.02 | 0 | False | False | CaughtDefect |  |
| `M09_PropertyEffectiveTimeout` | PASS | True | 94 | 2/2 (100%) | 2.13 | 0 | False | False | CaughtDefect |  |
| `M10_IndexerSparseMatrix` | PASS | True | 168 | 4/4 (100%) | 2.38 | 0 | False | False | FailedOnReference |  |
| `M11_ConstructorBudgetTracker` | PASS | True | 204 | 3/4 (75%) | 1.47 | 0 | False | False | CaughtDefect |  |
| `M12_AsyncPurgeExpired` | PASS | True | 173 | 2/3 (67%) | 1.16 | 0 | False | False | CaughtDefect |  |
| `M13_SliceInclusive` | PASS | True | 264 | 3/4 (75%) | 1.14 | 0 | False | False | FailedOnReference |  |
| `M14_NormalizePrice` | PASS | True | 351 | 4/4 (100%) | 1.14 | 0 | False | False | FailedOnReference |  |
| `M15_ParseHeaderPair` | PASS | True | 420 | 4/4 (100%) | 0.95 | 0 | False | False | CaughtDefect |  |

