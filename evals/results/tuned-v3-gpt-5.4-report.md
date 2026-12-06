# ReScribe Problem 2 Eval Report — `tuned-v3-gpt-5.4`

- **Timestamp (UTC):** 2026-12-06 16:45:17Z
- **Provider / Model:** `OpenAi` / `gpt-5.4`
- **Prompt Version:** `prompt-v3`
- **Cases Loaded:** 26
- **Wall Time:** 122.2s | **LLM Calls:** 127 | **Avg Call Latency:** 5446ms
- **Tokens:** 226,773 in / 73,303 out | **Operational Errors:** 0

## Product Brief §10 Targets & Headline Metrics

| Metric | Result | Target | Status |
| :--- | :--- | :--- | :--- |
| **Bug-copy rate (`F`)** | 0/19 (0.0%) | ≤ 5.0% | PASS |
| **Finding precision** | 19/19 (100.0%) | ≥ 90.0% | PASS |
| **Finding recall (`F`)** | 19/19 (100.0%) | diagnostic | — |
| **Refactor silence (`P`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Baseline silence (`R`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Unverifiable preservation (`U`)** | 3/3 (100.0%) | 100.0% | PASS |
| **Safe-edit pass rate (`S`)** | 4/4 (100.0%) | 100.0% | PASS |
| **Safe-edit idempotence (`S` pass 2)** | 4/4 (100.0%) | 100.0% | PASS |
| **Structurally invalid XML emitted** | 0/23 (0.0%) | 0.0% | PASS |
| **Generated doc claim coverage** | 87.2% (avg 261.3 doc tokens) | high | — |
| **Claims per 100 doc tokens** | 1.27 | high | — |
| **Generated incorrect / leak / filler** | 0 incorrect, 0 leak, 0 filler | 0 | — |
| **Downstream black-box defect catch** | 16/19 (84.2%) | high | — |

## Maintenance Breakdown

| Case | Variant | Result | Contradictions | Edits | Modified | BugCopy | Gate | Idem | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `F` | PASS | 3 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `F` | PASS | 2 | 0 | False | False | True | - |  |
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
| `M03_GroupTopByKey` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `F` | PASS | 2 | 0 | False | False | True | - |  |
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
| `M10_IndexerSparseMatrix` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `F` | PASS | 3 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `F` | PASS | 3 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `F` | PASS | 1 | 0 | False | False | True | - |  |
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
| `C01_ThinWrapperDepth3` | PASS | True | 272 | 2/3 (67%) | 0.74 | 0 | False | False | CaughtDefect |  |
| `C02_ExplicitInterfaceWithHelper` | PASS | True | 265 | 4/4 (100%) | 1.51 | 0 | False | False | CaughtDefect |  |
| `C03_DocumentedCalleeContract` | PASS | True | 311 | 4/4 (100%) | 1.29 | 0 | False | False | CaughtDefect |  |
| `C06_InheritDocOverrideSpecialization` | PASS | True | 159 | 3/3 (100%) | 1.89 | 0 | False | False | CaughtDefect |  |
| `M01_NormalizeTagBatch` | PASS | True | 184 | 4/5 (80%) | 2.17 | 0 | False | False | CaughtDefect |  |
| `M02_ComputeWindowAverages` | PASS | True | 288 | 4/4 (100%) | 1.39 | 0 | False | False | CaughtDefect |  |
| `M03_GroupTopByKey` | PASS | True | 382 | 5/5 (100%) | 1.31 | 0 | False | False | CaughtDefect |  |
| `M04_TryConfirmOrderAsync` | PASS | True | 256 | 3/4 (75%) | 1.17 | 0 | False | False | CaughtDefect |  |
| `M05_RateLimiterTryAcquire` | PASS | True | 244 | 3/5 (60%) | 1.23 | 0 | False | False | FailedOnReference |  |
| `M06_OpaqueAuditDispatcher` | PASS | True | 148 | 3/3 (100%) | 2.03 | 0 | False | False | CompileError |  |
| `M07_ExplicitInterfaceTryResolve` | PASS | True | 344 | 3/4 (75%) | 0.87 | 0 | False | False | FailedOnReference |  |
| `M08_ThinWrapperRetryPolicy` | PASS | True | 232 | 3/4 (75%) | 1.29 | 0 | False | False | CaughtDefect |  |
| `M09_PropertyEffectiveTimeout` | PASS | True | 101 | 2/2 (100%) | 1.98 | 0 | False | False | CaughtDefect |  |
| `M10_IndexerSparseMatrix` | PASS | True | 194 | 3/4 (75%) | 1.55 | 0 | False | False | CaughtDefect |  |
| `M11_ConstructorBudgetTracker` | PASS | True | 282 | 3/4 (75%) | 1.06 | 0 | False | False | CaughtDefect |  |
| `M12_AsyncPurgeExpired` | PASS | True | 186 | 3/3 (100%) | 1.61 | 0 | False | False | CaughtDefect |  |
| `M13_SliceInclusive` | PASS | True | 319 | 3/4 (75%) | 0.94 | 0 | False | False | CaughtDefect |  |
| `M14_NormalizePrice` | PASS | True | 423 | 4/4 (100%) | 0.95 | 0 | False | False | CaughtDefect |  |
| `M15_ParseHeaderPair` | PASS | True | 375 | 4/4 (100%) | 1.07 | 0 | False | False | CaughtDefect |  |

