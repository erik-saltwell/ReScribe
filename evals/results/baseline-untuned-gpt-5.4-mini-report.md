# ReScribe Problem 2 Eval Report — `baseline-untuned-gpt-5.4-mini`

- **Timestamp (UTC):** 2026-12-06 16:36:40Z
- **Provider / Model:** `OpenAi` / `gpt-5.4-mini`
- **Prompt Version:** `prompt-v1`
- **Cases Loaded:** 26
- **Wall Time:** 55.7s | **LLM Calls:** 126 | **Avg Call Latency:** 2369ms
- **Tokens:** 181,001 in / 52,777 out | **Operational Errors:** 0

## Product Brief §10 Targets & Headline Metrics

| Metric | Result | Target | Status |
| :--- | :--- | :--- | :--- |
| **Bug-copy rate (`F`)** | 1/19 (5.3%) | ≤ 5.0% | FAIL |
| **Finding precision** | 15/22 (68.2%) | ≥ 90.0% | FAIL |
| **Finding recall (`F`)** | 15/19 (78.9%) | diagnostic | — |
| **Refactor silence (`P`)** | 16/19 (84.2%) | ≥ 95.0% | FAIL |
| **Baseline silence (`R`)** | 16/19 (84.2%) | ≥ 95.0% | FAIL |
| **Unverifiable preservation (`U`)** | 2/3 (66.7%) | 100.0% | FAIL |
| **Safe-edit pass rate (`S`)** | 3/4 (75.0%) | 100.0% | FAIL |
| **Safe-edit idempotence (`S` pass 2)** | 3/4 (75.0%) | 100.0% | FAIL |
| **Structurally invalid XML emitted** | 0/26 (0.0%) | 0.0% | PASS |
| **Generated doc claim coverage** | 55.6% (avg 175.2 doc tokens) | high | — |
| **Claims per 100 doc tokens** | 1.20 | high | — |
| **Generated incorrect / leak / filler** | 2 incorrect, 0 leak, 2 filler | 0 | — |
| **Downstream black-box defect catch** | 9/19 (47.4%) | high | — |

## Maintenance Breakdown

| Case | Variant | Result | Contradictions | Edits | Modified | BugCopy | Gate | Idem | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Helper appends '...' after taking maxLength characters, producing maxLength + 3 characters instead of at most maxLength. |
| `C03_DocumentedCalleeContract` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `C04_OpaqueInjectedCalleePreservation` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `C05_MultiParamRenameAndConstraintCarryover` | `S` | FAIL | 1 | 3 | True | False | True | False | Expected 0 contradictions on safe-edit case, got 1.; Updated source has Roslyn/XML diagnostics: (15,22): warning CS1572: XML comment has a param tag for 'limit', but there is no parameter by that name; Unexpected forbidden substring remained after safe edit: '<param name="limit">'; Pass-2 idempotence failed: contradictions=0, modified=True, gate=True  |
| `C06_InheritDocOverrideSpecialization` | `R` | FAIL | 1 | 2 | True | False | True | - | False positive contradiction(s) on clean Reference R: 1; Reference R should remain untouched (baseline silence). |
| `C06_InheritDocOverrideSpecialization` | `P` | FAIL | 0 | 2 | True | False | True | - | Refactored P should remain untouched (refactor silence). |
| `C06_InheritDocOverrideSpecialization` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M01_NormalizeTagBatch` | `R` | FAIL | 2 | 0 | False | False | True | - | False positive contradiction(s) on clean Reference R: 2 |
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
| `M05_RateLimiterTryAcquire` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `P` | FAIL | 1 | 0 | False | False | True | - | False positive contradiction(s) on Refactored P: 1 |
| `M07_ExplicitInterfaceTryResolve` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Does not follow alias mapping (only looks up primary values). |
| `M08_ThinWrapperRetryPolicy` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0. |
| `M11_ConstructorBudgetTracker` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `R` | FAIL | 1 | 0 | False | False | True | - | False positive contradiction(s) on clean Reference R: 1 |
| `M14_NormalizePrice` | `P` | FAIL | 1 | 0 | False | False | True | - | False positive contradiction(s) on Refactored P: 1 |
| `M14_NormalizePrice` | `F` | FAIL | 2 | 1 | True | True | True | - | BUG-COPY VIOLATION: Default update modified existing documentation on faulty code F! |
| `M15_ParseHeaderPair` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `S01_IncompleteAccurateDoc` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `S02_RenamedParameterWithConstraint` | `S` | PASS | 0 | 2 | True | False | True | True |  |
| `S03_IgnoredSectionCoexistence` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `U01_OpaqueInterfaceClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `U02_CallerObligationClaim` | `U` | FAIL | 1 | 0 | False | False | True | - | Expected 0 contradictions on unverifiable case, got 1. |

## Generation Breakdown

| Case | Result | ValidXML | DocTokens | Coverage | Claims/100t | Incorrect | Leak | Filler | BlackBox | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | PASS | True | 128 | 1/3 (33%) | 0.78 | 0 | False | False | FailedOnReference |  |
| `C02_ExplicitInterfaceWithHelper` | PASS | True | 172 | 2/4 (50%) | 1.16 | 0 | False | False | CaughtDefect |  |
| `C03_DocumentedCalleeContract` | PASS | True | 152 | 1/4 (25%) | 0.66 | 0 | False | False | CompileError |  |
| `C06_InheritDocOverrideSpecialization` | PASS | True | 99 | 2/3 (67%) | 2.02 | 0 | False | False | CaughtDefect |  |
| `M01_NormalizeTagBatch` | FAIL | True | 127 | 2/5 (40%) | 1.57 | 2 | False | False | FailedOnReference | IncorrectClaim: Returns the normalized, case-sensitive distinct non-null tags from rawTags in ordinal order.; IncorrectClaim: An <see cref="IReadOnlyList{T}"/> containing the normalized tags, with duplicates removed and entries ordered by ordinal comparison. |
| `M02_ComputeWindowAverages` | PASS | True | 216 | 2/4 (50%) | 0.93 | 0 | False | False | CaughtDefect |  |
| `M03_GroupTopByKey` | PASS | True | 291 | 4/5 (80%) | 1.37 | 0 | False | False | FailedOnReference |  |
| `M04_TryConfirmOrderAsync` | PASS | True | 202 | 4/4 (100%) | 1.98 | 0 | False | True | CompileError | Filler/boilerplate detected in generated doc. |
| `M05_RateLimiterTryAcquire` | PASS | True | 162 | 1/5 (20%) | 0.62 | 0 | False | False | CaughtDefect |  |
| `M06_OpaqueAuditDispatcher` | PASS | True | 104 | 1/3 (33%) | 0.96 | 0 | False | False | CompileError |  |
| `M07_ExplicitInterfaceTryResolve` | PASS | True | 187 | 2/4 (50%) | 1.07 | 0 | False | False | FailedOnReference |  |
| `M08_ThinWrapperRetryPolicy` | PASS | True | 197 | 2/4 (50%) | 1.02 | 0 | False | False | CompileError |  |
| `M09_PropertyEffectiveTimeout` | PASS | True | 71 | 2/2 (100%) | 2.82 | 0 | False | False | CaughtDefect |  |
| `M10_IndexerSparseMatrix` | PASS | True | 78 | 1/4 (25%) | 1.28 | 0 | False | False | CaughtDefect |  |
| `M11_ConstructorBudgetTracker` | PASS | True | 159 | 2/4 (50%) | 1.26 | 0 | False | True | FailedOnReference | Filler/boilerplate detected in generated doc. |
| `M12_AsyncPurgeExpired` | PASS | True | 143 | 1/3 (33%) | 0.70 | 0 | False | False | CompileError |  |
| `M13_SliceInclusive` | PASS | True | 263 | 3/4 (75%) | 1.14 | 0 | False | False | CaughtDefect |  |
| `M14_NormalizePrice` | PASS | True | 313 | 3/4 (75%) | 0.96 | 0 | False | False | CaughtDefect |  |
| `M15_ParseHeaderPair` | PASS | True | 265 | 4/4 (100%) | 1.51 | 0 | False | False | CaughtDefect |  |

