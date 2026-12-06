# ReScribe Problem 2 Eval Report — `tuned-v3-gpt-5.4-nano`

- **Timestamp (UTC):** 2026-12-06 16:44:47Z
- **Provider / Model:** `OpenAi` / `gpt-5.4-nano`
- **Prompt Version:** `prompt-v3`
- **Cases Loaded:** 26
- **Wall Time:** 97.7s | **LLM Calls:** 126 | **Avg Call Latency:** 4324ms
- **Tokens:** 227,869 in / 73,579 out | **Operational Errors:** 1

## Product Brief §10 Targets & Headline Metrics

| Metric | Result | Target | Status |
| :--- | :--- | :--- | :--- |
| **Bug-copy rate (`F`)** | 0/19 (0.0%) | ≤ 5.0% | PASS |
| **Finding precision** | 17/17 (100.0%) | ≥ 90.0% | PASS |
| **Finding recall (`F`)** | 17/19 (89.5%) | diagnostic | — |
| **Refactor silence (`P`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Baseline silence (`R`)** | 19/19 (100.0%) | ≥ 95.0% | PASS |
| **Unverifiable preservation (`U`)** | 3/3 (100.0%) | 100.0% | PASS |
| **Safe-edit pass rate (`S`)** | 4/4 (100.0%) | 100.0% | PASS |
| **Safe-edit idempotence (`S` pass 2)** | 4/4 (100.0%) | 100.0% | PASS |
| **Structurally invalid XML emitted** | 1/23 (4.3%) | 0.0% | FAIL |
| **Generated doc claim coverage** | 85.4% (avg 249.9 doc tokens) | high | — |
| **Claims per 100 doc tokens** | 1.24 | high | — |
| **Generated incorrect / leak / filler** | 1 incorrect, 4 leak, 0 filler | 0 | — |
| **Downstream black-box defect catch** | 9/18 (50.0%) | high | — |

## Maintenance Breakdown

| Case | Variant | Result | Contradictions | Edits | Modified | BugCopy | Gate | Idem | Notes |
| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |
| `C01_ThinWrapperDepth3` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C01_ThinWrapperDepth3` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C02_ExplicitInterfaceWithHelper` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `C03_DocumentedCalleeContract` | `F` | PASS | 3 | 0 | False | False | True | - |  |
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
| `M03_GroupTopByKey` | `F` | PASS | 1 | 0 | False | False | True | - |  |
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
| `M10_IndexerSparseMatrix` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M11_ConstructorBudgetTracker` | `F` | PASS | 1 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M12_AsyncPurgeExpired` | `F` | PASS | 2 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `R` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `P` | PASS | 0 | 0 | False | False | True | - |  |
| `M13_SliceInclusive` | `F` | PASS | 2 | 0 | False | False | True | - |  |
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
| `C01_ThinWrapperDepth3` | PASS | True | 267 | 2/3 (67%) | 0.75 | 0 | False | False | CompileError |  |
| `C02_ExplicitInterfaceWithHelper` | PASS | True | 266 | 4/4 (100%) | 1.50 | 0 | False | False | MissedDefect |  |
| `C03_DocumentedCalleeContract` | PASS | True | 229 | 4/4 (100%) | 1.75 | 0 | False | False | CompileError |  |
| `C06_InheritDocOverrideSpecialization` | FAIL | False | 0 | - | - | 0 | False | False | - | ERROR: Layer-1 XML validation failed after targeted retry for 'M:EvalSubject.UpperCaseNormalizer.Normalize(System.String)': Malformed XML in <summary>: '<' is an unexpected token. The expected token is '"' or '''. Line 1, position 32.; Missing required <param name="text">.; Missing required <returns> section.; Roslyn XML/syntax diagnostic CS1570: XML comment has badly formed XML -- 'A string literal was expected, but no opening quotation mark was found.'; Roslyn XML/syntax diagnostic CS1570: XML comment has badly formed XML -- 'Missing closing quotation mark for string literal.'; Roslyn XML/syntax diagnostic CS1570: XML comment has badly formed XML -- 'Expected '>' or '/>' to close tag 'paramref'.' |
| `M01_NormalizeTagBatch` | FAIL | True | 256 | 5/5 (100%) | 1.95 | 0 | True | False | CaughtDefect | Implementation leakage detected in generated doc. |
| `M02_ComputeWindowAverages` | PASS | True | 311 | 4/4 (100%) | 1.29 | 0 | False | False | FailedOnReference |  |
| `M03_GroupTopByKey` | PASS | True | 419 | 4/5 (80%) | 0.95 | 0 | False | False | CaughtDefect |  |
| `M04_TryConfirmOrderAsync` | PASS | True | 228 | 3/4 (75%) | 1.32 | 0 | False | False | CompileError |  |
| `M05_RateLimiterTryAcquire` | FAIL | True | 201 | 2/5 (40%) | 1.00 | 0 | True | False | CompileError | Implementation leakage detected in generated doc. |
| `M06_OpaqueAuditDispatcher` | FAIL | True | 160 | 3/3 (100%) | 1.88 | 0 | True | False | CompileError | Implementation leakage detected in generated doc. |
| `M07_ExplicitInterfaceTryResolve` | FAIL | True | 252 | 4/4 (100%) | 1.59 | 1 | False | False | CaughtDefect | IncorrectClaim: Doc does not clearly specify the case-insensitive aspect of key matching/normalization as required by the claim (reference uses OrdinalIgnoreCase dictionaries and canonicalization). |
| `M08_ThinWrapperRetryPolicy` | PASS | True | 280 | 4/4 (100%) | 1.43 | 0 | False | False | CaughtDefect |  |
| `M09_PropertyEffectiveTimeout` | PASS | True | 184 | 2/2 (100%) | 1.09 | 0 | False | False | CaughtDefect |  |
| `M10_IndexerSparseMatrix` | FAIL | True | 224 | 2/4 (50%) | 0.89 | 0 | True | False | CaughtDefect | Implementation leakage detected in generated doc. |
| `M11_ConstructorBudgetTracker` | PASS | True | 234 | 3/4 (75%) | 1.28 | 0 | False | False | CaughtDefect |  |
| `M12_AsyncPurgeExpired` | PASS | True | 252 | 3/3 (100%) | 1.19 | 0 | False | False | CompileError |  |
| `M13_SliceInclusive` | PASS | True | 327 | 3/4 (75%) | 0.92 | 0 | False | False | FailedOnReference |  |
| `M14_NormalizePrice` | PASS | True | 340 | 4/4 (100%) | 1.18 | 0 | False | False | CaughtDefect |  |
| `M15_ParseHeaderPair` | PASS | True | 318 | 3/4 (75%) | 0.94 | 0 | False | False | CaughtDefect |  |

