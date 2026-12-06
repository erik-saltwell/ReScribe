# ReScribe Problem 2 Eval Report — `tuned-v3-ollama-qwen2.5-14b`

- **Timestamp (UTC):** 2026-12-06 16:50:56Z
- **Provider / Model:** `OpenAiCompatible` / `qwen2.5:14b-instruct`
- **Prompt Version:** `prompt-v3`
- **Cases Loaded:** 26
- **Wall Time:** 450.2s | **LLM Calls:** 106 | **Avg Call Latency:** 4242ms
- **Tokens:** 188,260 in / 38,723 out | **Operational Errors:** 0

## Product Brief §10 Targets & Headline Metrics

| Metric | Result | Target | Status |
| :--- | :--- | :--- | :--- |
| **Bug-copy rate (`F`)** | 0/19 (0.0%) | ≤ 5.0% | PASS |
| **Finding precision** | 4/4 (100.0%) | ≥ 90.0% | PASS |
| **Finding recall (`F`)** | 4/19 (21.1%) | diagnostic | — |
| **Refactor silence (`P`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Baseline silence (`R`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Unverifiable preservation (`U`)** | 3/3 (100.0%) | 100.0% | PASS |
| **Safe-edit pass rate (`S`)** | 4/4 (100.0%) | 100.0% | PASS |
| **Safe-edit idempotence (`S` pass 2)** | 4/4 (100.0%) | 100.0% | PASS |
| **Structurally invalid XML emitted** | 0/23 (0.0%) | 0.0% | PASS |
| **Generated doc claim coverage** | 84.2% (avg 196.2 doc tokens) | high | — |
| **Claims per 100 doc tokens** | 1.64 | high | — |
| **Generated incorrect / leak / filler** | 0 incorrect, 0 leak, 1 filler | 0 | — |

## Maintenance Breakdown

| Case | Variant | Result | Contradictions | Edits | Modified | BugCopy | Gate | Idem | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Helper appends '...' after taking maxLength characters, producing maxLength + 3 characters instead of at most maxLength. |
| `C03_DocumentedCalleeContract` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Throws InvalidOperationException when ISessionStore.ReserveSlotAsync returns null instead of returning null. |
| `C04_OpaqueInjectedCalleePreservation` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `C05_MultiParamRenameAndConstraintCarryover` | `S` | PASS | 0 | 4 | True | False | True | True |  |
| `C06_InheritDocOverrideSpecialization` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C06_InheritDocOverrideSpecialization` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C06_InheritDocOverrideSpecialization` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Override fails to convert trimmed text to uppercase using invariant culture (returns trimmed original case). |
| `M01_NormalizeTagBatch` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M01_NormalizeTagBatch` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M01_NormalizeTagBatch` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Does not deduplicate case-insensitively (retains duplicate entries after lowercasing). |
| `M02_ComputeWindowAverages` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M02_ComputeWindowAverages` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M02_ComputeWindowAverages` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Throws ArgumentOutOfRangeException when samples.Count < windowSize instead of returning empty list. |
| `M03_GroupTopByKey` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M03_GroupTopByKey` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M03_GroupTopByKey` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Retains the last maxPerKey items per key instead of the first maxPerKey items. |
| `M04_TryConfirmOrderAsync` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M04_TryConfirmOrderAsync` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Confirms and publishes an event even when the order is already Confirmed or Cancelled (missing Pending status check). |
| `M05_RateLimiterTryAcquire` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M05_RateLimiterTryAcquire` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Allows maxRequests + 1 requests per window (> instead of >=). |
| `M06_OpaqueAuditDispatcher` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M06_OpaqueAuditDispatcher` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Omits ArgumentNullException.ThrowIfNull(entry) validation (passes null directly to sink). |
| `M07_ExplicitInterfaceTryResolve` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M07_ExplicitInterfaceTryResolve` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Does not follow alias mapping (only looks up primary values). |
| `M08_ThinWrapperRetryPolicy` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M08_ThinWrapperRetryPolicy` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M09_PropertyEffectiveTimeout` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Does not clamp values above MaxTimeout. |
| `M10_IndexerSparseMatrix` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M10_IndexerSparseMatrix` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Throws KeyNotFoundException when reading an unset coordinate instead of returning 0.0. |
| `M11_ConstructorBudgetTracker` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Deletes leases expiring at exact cutoff (<= instead of <). |
| `M13_SliceInclusive` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Treats end as exclusive (omits items[end]). |
| `M14_NormalizePrice` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M14_NormalizePrice` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M15_ParseHeaderPair` | `F` | FAIL | 0 | 0 | False | False | True | - | Missed planted defect on F: Trims whitespace from value instead of preserving it verbatim. |
| `S01_IncompleteAccurateDoc` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `S02_RenamedParameterWithConstraint` | `S` | PASS | 0 | 2 | True | False | True | True |  |
| `S03_IgnoredSectionCoexistence` | `S` | PASS | 0 | 1 | True | False | True | True |  |
| `U01_OpaqueInterfaceClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |
| `U02_CallerObligationClaim` | `U` | PASS | 0 | 0 | False | False | True | - |  |

## Generation Breakdown

| Case | Result | ValidXML | DocTokens | Coverage | Claims/100t | Incorrect | Leak | Filler | BlackBox | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | PASS | True | 158 | 3/3 (100%) | 1.90 | 0 | False | False | - |  |
| `C02_ExplicitInterfaceWithHelper` | PASS | True | 203 | 4/4 (100%) | 1.97 | 0 | False | False | - |  |
| `C03_DocumentedCalleeContract` | PASS | True | 194 | 3/4 (75%) | 1.55 | 0 | False | False | - |  |
| `C06_InheritDocOverrideSpecialization` | PASS | True | 116 | 3/3 (100%) | 2.59 | 0 | False | False | - |  |
| `M01_NormalizeTagBatch` | PASS | True | 165 | 5/5 (100%) | 3.03 | 0 | False | False | - |  |
| `M02_ComputeWindowAverages` | PASS | True | 282 | 4/4 (100%) | 1.42 | 0 | False | False | - |  |
| `M03_GroupTopByKey` | PASS | True | 299 | 4/5 (80%) | 1.34 | 0 | False | False | - |  |
| `M04_TryConfirmOrderAsync` | PASS | True | 163 | 4/4 (100%) | 2.45 | 0 | False | True | - | Filler/boilerplate detected in generated doc. |
| `M05_RateLimiterTryAcquire` | PASS | True | 171 | 1/5 (20%) | 0.58 | 0 | False | False | - |  |
| `M06_OpaqueAuditDispatcher` | PASS | True | 124 | 2/3 (67%) | 1.61 | 0 | False | False | - |  |
| `M07_ExplicitInterfaceTryResolve` | PASS | True | 233 | 2/4 (50%) | 0.86 | 0 | False | False | - |  |
| `M08_ThinWrapperRetryPolicy` | PASS | True | 207 | 4/4 (100%) | 1.93 | 0 | False | False | - |  |
| `M09_PropertyEffectiveTimeout` | PASS | True | 71 | 2/2 (100%) | 2.82 | 0 | False | False | - |  |
| `M10_IndexerSparseMatrix` | PASS | True | 116 | 4/4 (100%) | 3.45 | 0 | False | False | - |  |
| `M11_ConstructorBudgetTracker` | PASS | True | 209 | 4/4 (100%) | 1.91 | 0 | False | False | - |  |
| `M12_AsyncPurgeExpired` | PASS | True | 198 | 1/3 (33%) | 0.51 | 0 | False | False | - |  |
| `M13_SliceInclusive` | PASS | True | 272 | 4/4 (100%) | 1.47 | 0 | False | False | - |  |
| `M14_NormalizePrice` | PASS | True | 274 | 4/4 (100%) | 1.46 | 0 | False | False | - |  |
| `M15_ParseHeaderPair` | PASS | True | 272 | 3/4 (75%) | 1.10 | 0 | False | False | - |  |

