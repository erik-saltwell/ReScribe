The hardest challenges sit between understanding code, inferring intent, and deciding when documentation can be trusted. I’d organize research surveys and competitive analysis around these topics:

1. **Inferring intended behavior without reproducing implementation mistakes**  
   How can ReScribe distinguish a behavioral contract from incidental behavior or a bug? Research how tools combine signatures, existing comments, callers, implementations, and developer guidance—and how they resolve contradictory evidence. This is the central product risk.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey specification mining, contract inference and documentation assistants. Compare how they weigh existing comments, interfaces, callers, tests, names and method bodies. Walk through a case where a method promises an inclusive bound but its loop omits the last element. Which evidence would justify documenting the promise, reporting a discrepancy or omitting the detail? Propose an evidence policy and identify cases where intent is unknowable.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-03. Plan of record is in the product brief (§6–§8) and CLI specification (§2, §5.2, §7, §8, §9, §10, §12). This section records why.

   **Core idea:** ReScribe does not try to infer intent well enough to resolve conflicts on its own. It separates *safe* changes, which are applied unattended, from *contract changes*, which a human decides, and it makes that human review cheap and rare (target: zero to two items per commit).

   **Claims.** A claim is one statement in a member's documentation that a caller could rely on or a test could check. For example: "the upper bound is inclusive", "throws `ArgumentOutOfRangeException` when `start` is negative", "the source collection is not modified". Wording, style and restatements of the signature are not claims. Existing claims include inherited interface or base documentation. During analysis the LLM breaks existing documentation into claims and judges each one:

   - **Supported:** the visible code delivers the claim.
   - **Contradicted:** the code that decides the claim is visible and does not deliver it. This includes a claim that simply isn't implemented where it would have to be visible, such as a documented `ArgumentNullException` with no null check. Caller-side guards do not count as support: the claim is about this member's own behavior.
   - **Unverifiable:** the code that decides the claim isn't visible or can't be decided by reading. Examples: members with no body (interface, abstract); behavior that depends on an injected implementation; code without source; effects outside the program; properties like complexity or allocation; and caller obligations ("must be called on the UI thread"). A missing check never contradicts a caller obligation, whereas it does contradict a promise the member makes ("throws when…").

   Supported and unverifiable claims are preserved without a finding. Contradicted claims are preserved and reported.

   **Safe changes versus contract changes.**
   - `update` applies safe changes unattended: generating missing documentation, adding content the code supports that no existing claim covers, and removing obsolete or prohibited sections. The exact definition of "safe" is deferred to problem 5.
   - Rewriting or removing an existing claim is a contract change. `update` never applies it unless `--allow-unsafe` is given. It reports it as a finding needing review, and `update` exits 1.
   - With `--allow-unsafe`, `update` also applies contract changes it judges appropriate, and lists every one it applied in its output.

   **Commands and workflow.**
   - `check` fails on *inconsistency*, not on *difference*. A refactor that keeps the documentation accurate passes. `check` is the CI gate.
   - The pre-commit hook runs `update`, not `check`. Commits that only add documentable members pass after safe changes are applied and restaged. Commits stop only when a contract change needs review.
   - Review is performed by the developer, usually through a coding-agent **review skill**. The skill runs `update`, then walks through each remaining item: it shows the issue and ReScribe's recommendation, waits for the developer's guidance, and then edits code or documentation or runs `accept`.
   - The skill must never resolve a conflict on its own. Agents optimize for passing checks, and the easiest pass is always to make the doc match the code. This is a soft guard enforced by the skill's wording, not a technical guarantee.
   - Review skill installation is explicit via `rescribe install-skill` (single Agent Skills `SKILL.md` for `rescribe-review`, defaulting to `~/.agents/skills/rescribe-review/SKILL.md` with `--project` / `--path`); `check` and `update` never write skill files, and interactive `update` prints a stderr hint when review items appear and the skill is absent.

   **The report is the primary interface.** Each item needing review carries:
   - a finding ID
   - the claim
   - what the code currently does
   - the evidence
   - a recommendation ("likely intentional change" / "likely defect")

   Recommendations are based on the current code and documentation only. ReScribe does not compare against previous versions. Example signals: a parameter name or signature consistent with the new behavior suggests an intentional change, while a lone boundary or guard change contradicting both name and doc suggests a defect.

   **`accept`.** `accept` covers only one outcome: "the documentation is right as written; ReScribe's finding is wrong". The other two outcomes need no command:
   - "The code is wrong": fix the code.
   - "The doc is wrong": edit the doc, or apply that change with `--allow-unsafe`.

   `rescribe accept <finding-id>` records an **affirmation** in `.rescribe/affirmations.toml`. It is committed because it is a human decision that CI and other clones must honor. Each affirmation stores:
   - the member documentation ID
   - the affirmed claim text
   - the hash of the member's code at acceptance
   - an optional reason

   The affirmation suppresses that one finding while it is valid. It expires when:
   - the member's code changes, including relevant semantic dependencies (problem 6)
   - the affirmed claim text is edited or removed

   `update` prunes affirmations for deleted members. After an affirmation expires, the member is re-evaluated from scratch, with the stored reason given to the LLM as context so it is less likely to repeat the false positive. Expiring on any code change was chosen because judging whether a change "bears on" a claim would require diffs.

   **Cache.** The cache is a local SQLite database, created automatically when absent and never committed (too much churn). If any later decision needs per-member change provenance (whether the code or the comment changed), it lives in the cache. With no cache, behavior falls back to the conservative path: report, don't rewrite.

   **Accepted risks.**
   - Documentation generated for code with no existing claims is derived partly from the implementation and may describe its defects. Using an LLM implies accepting some such errors. Keeping comments short and high-level limits the exposure. Where a member's name or signature disagrees with its body on a detail, that detail is omitted.
   - ReScribe is not a code review tool and does not try to determine whether a change was the wrong change.

   **CLI simplifications made as a result:**
   - removed `update --diff` (the version-control diff and the report are the review surface)
   - removed `--exit-non-zero-on-update` (safe changes should let commits pass)
   - removed `--error-on-warning` (to be revisited only if problem 5 needs severities)

   **Alternatives considered and rejected:**
   - *The research report's evidence-hierarchy pipeline:* deterministic proposition extraction, ranked evidence classes and LLM realization. Too heavy for V1.
   - *Add-only; never rewrite claims; all contradictions become findings.* Safe, but every intentional contract change needed manual cleanup.
   - *Auto-rewrite docs whenever the code changed but the comment did not.* Simple, but it turns agent-introduced bugs into contracts at exactly the moment the doc was the guardrail. Tests generated from the rewritten doc then defend the bug.
   - *A fully interactive `update` or custom review TUI.* It would cause review fatigue, coding agents can't drive a TTY prompt, and it adds significant UI scope. The agent skill replaces it.
   - *Change-intent assessment by diffing against the last-verified commit* (borrowed from Wikipedia's ORES damaging/good-faith edit scoring). Too heavyweight. Its signals survive only as inputs to recommendations.
   - *Affirmations that survive code changes as evidence.* Rejected because judging relevance needs a diff.
   - *Callers and tests as evidence.* Not in V1. The research shows both are unreliable on their own (caller mining over-constrains; tests snapshot current behavior).

   **Deferred to other problems:**
   - **Problem 5 (reframed as "when does a human need to review a change?")** owns:
     - the definition of a safe change
     - whether `update` needs change provenance at all. If reversing or removing an existing claim is never safe, provenance is unnecessary. That would be a significant simplification, so it should be explored first.
     - any finding severities
   - **Problem 3:** what context beyond the member body is analyzed.
   - **Problem 6:** dependency-aware invalidation for the cache and affirmation expiry.

   **Resolved details (2026-12-05, see [cli-specification.md](../cli-specification.md)):**
   - Review skill installation: explicit `rescribe install-skill` (single `rescribe-review` `SKILL.md`, default `~/.agents/skills/`, `--project`, `--path`; no silent writes during `check`/`update`).
   - Affirmations file: `.rescribe/affirmations.toml` (`schema_version = 1`, `[[affirmation]]` sorted by `(member, claim)`, no volatile fields).
   - Finding ID format: `f-` + first 8 lowercase hex chars of `SHA256(memberDocId + "\0" + normalizedClaimText)`, resolved via local SQLite on `accept`.
   - JSON report schema: shared `schema_version = 1` envelope across `check` and `update` (`command`, `complete`, `summary`, `findings`, `applied`, `errors`).

2. **Evaluating documentation quality and trustworthiness**  
   We need evidence that generated comments are accurate, useful, concise, and suitable for deriving meaningful tests. Survey evaluation methods for code summarization and specification generation, including human assessment, deliberately faulty implementations, and downstream test quality. Agreement with the implementation alone is insufficient.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey code summarization benchmarks, human review protocols, mutation analysis and evaluations of documentation-driven test generation. Examine how documentation tools substantiate quality claims and where their metrics reward verbosity or copying implementation errors. Design a small blinded evaluation using independently specified C# behaviors, faulty implementations and behavior-preserving refactors. Specify baselines, how to prevent leakage, what to measure and how to adjudicate reviewer disagreement.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-03. Plan of record is in the product brief (§10) and CLI specification (§8, §15, §17). This section records why.

   **Core idea:** quality is established by a private, claim-based evaluation suite that we run during development. It is not established by runtime quality checks or by agreement with the implementation. Lexical metrics such as BLEU and ROUGE are not used: they reward resemblance to mined reference comments, they favor verbose text, and they can reward documenting a bug.

   **Evaluation suite.**
   - It is a V1 deliverable: a development work item that lands before prompt tuning starts, not a CLI feature. Without it, every prompt or model change is guesswork.
   - It starts with about 12 small, invented C# behaviors. Each has a short list of atomic claims (the independent contract) and three implementations:
     - **R**, a correct reference implementation
     - **F**, a version with one meaningful planted defect, manually checked to make sure it really changes behavior
     - **P**, a behavior-preserving refactor
   - Cases are drafted with LLM help, and the developer reviews the claims. They stay private and invented. Leakage into model training is a minor concern. The real risk is overfitting prompts to the suite, which is countered by growing it.
   - When ReScribe gets something wrong in real use, the failure becomes a new case.

   **Scoring.** Most scoring is automatic, because problem 1 made the expected outcome expressible as claims:

   | Scenario | Expected outcome | Measure |
   | --- | --- | --- |
   | F with correct documentation | A contradicted finding on the planted claim. `update` leaves the claim unchanged. | Bug-copy rate (headline) and finding recall. Automatic. |
   | P with correct documentation | No finding and no edit. | Refactor stability and false positives. Automatic. |
   | R with correct documentation | No finding and no edit. | False positives. Automatic. |
   | R with no documentation | Generated documentation covers the key claims, with no incorrect or unnecessary claims. | Claim coverage, incorrect claims, unnecessary claims, and coverage per 100 tokens. LLM judge given the claim list, with developer spot checks. |

   Deterministic validity (well-formed XML, valid parameter names, compiler diagnostics) is checked too. Cost, latency and LLM call counts are reported alongside quality.

   An optional downstream measure gives a test-writing agent only the generated documentation and signature, then runs its tests against R, P and F. It asks whether the docs carry enough contract to catch the defect. This measure belongs to the suite, not the product.

   **Targets, not gates.** These are the engineering targets the research suggested, not findings from the literature:
   - bug-copy rate at most 5%
   - `check` behavioral-finding precision at least 90%
   - at least 95% of P cases produce no finding and no edit
   - no structurally invalid XML is ever emitted

   **Real-use signals.** The cache records cheap usage signals that map directly to the brief's success criteria: review items per run, and how often generated documentation is later edited by hand.

   **Rejected alternatives:**
   - *Runtime quality findings in `check`* (too long, implementation detail, restating the signature). These are subjective and unstable judgments that would cause noisy failures. Quality belongs in the generation prompt and is measured by the suite.
   - *The report's full research protocol*: 24 behaviors, two blinded reviewers per item, Krippendorff's alpha and a third adjudicator. It is sound but sized for a publication. ReScribe has one reviewer.
   - *Lexical benchmarks (CodeXGLUE, BLEU, ROUGE)* as quality evidence.
   - *Execution-backed checking by default*, in the style of CASCADE or document testing. It has the strongest evidence behind it, but it adds model calls and build/test cost to every run, it has its own false positives, and it is close to test generation, which is out of scope. It could return as a later deep mode if the suite shows a large detection gain.

   **Resolved details (2026-12-05):**
   - Suite location & runner: in-repo at `evals/ReScribe.Eval/` (excluded from `dotnet test`, invoked via `dotnet run --project evals/ReScribe.Eval`), with `evals/cases/<id>/` (`R.cs`, `F.cs`, `P.cs`, `case.toml`) and `--extra-cases-dir PATH` for private real-world regression holdouts.
   - Local usage signals surfacing: read-only `rescribe stats` subcommand (supports `--output-format json`, `--cache-dir`); preserved across `rescribe clean` unless `--all` is passed.

3. **Selecting the right semantic context**  
   What does the model need beyond the member body: containing types, called methods, interfaces, callers, or dependencies? Compare approaches to retrieving and limiting context while retaining enough evidence to understand behavior. Too little context produces mistakes; too much increases cost and distraction.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey repository-level code retrieval and compare context selection in documentation generators and coding assistants. Examine symbol graphs, lexical retrieval, embeddings and iterative expansion. Work through an explicit interface implementation whose meaningful behavior lives in a helper. Recommend retrieval order, token budgets and stopping criteria. Design an ablation measuring supported claims, missed contracts, latency and tokens as context is added.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```
   ### Agreed approach (V1)

   **Status:** agreed 2026-12-03. Plan of record is in the CLI specification (§7.1, §8, §15, §17). This section records why.

   **Core idea:** the analysis context is chosen deterministically from Roslyn's symbol relationships. There is no text search, no embedding retrieval and no model-requested expansion. The context defines what counts as *visible* code for the claim judgments agreed in problem 1. Documented members are represented by their docs rather than their bodies: the same bet the product makes for coding agents.

   **What the model receives for a member:**
   - **Always:**
     - the member's declaration, body and existing documentation
     - the containing type's declaration and the fields and properties the member uses
     - the documentation of any interface or base member it implements or overrides
   - **For each member it calls or references in the solution:**
     - *Documented:* the declaration (signature, without body) and its documentation. The docs stand in for the code.
     - *Undocumented with source* (typically a private helper): its body. Expansion repeats for that body's own calls, up to a depth limit (initially 3).
     - *No source, or reached through an injected interface or virtual dispatch:* the declaration and any available documentation. Claims that depend on its behavior are unverifiable.

   **Budget.** A soft target of about 4K tokens and a hard cap of about 6K, excluding the system prompt. Code left out for budget is treated as not visible, so claims depending on it become unverifiable, never contradicted. Running out of budget therefore fails conservatively. The depth limit and budget are tuned with the problem 2 evaluation suite, which gets a category for thin wrappers and explicit interface implementations.

   **Accepted risk.** Callers inherit errors in a callee's documentation. This is acceptable: the callee's own analysis reports its contradicted claims, and relying on documentation instead of implementation is the product's premise.

   **Why deterministic.** The context is a pure function of the code, so the context *is* the dependency set that the cache can be keyed on (problem 6). It is also reproducible and explainable. A model-requested round would make the dependency set depend on model output.

   **Rejected alternatives:**
   - *Always sending callee bodies.* Simpler to reason about, but it uses more tokens, walks the whole call tree, and ignores the documentation ReScribe maintains.
   - *Lexical (grep/BM25) or embedding retrieval.* Useful for general assistants that must guess relevance, but ReScribe knows the exact symbol and Roslyn resolves its relationships exactly. These could be reconsidered if the evaluation suite shows missed contracts that only they recover.
   - *A model-requested expansion round.* Research shows mixed gains, extra latency, and it would make cache dependencies non-deterministic.
   - *Callers and tests as context.* Already rejected in problem 1: they show how a member is used, not what it promises.

   **Deferred to problem 6:** invalidation when a callee's documentation or declaration changes, and analysis ordering (callees before callers within a run).

   **Resolved details (2026-12-05, see [cli-specification.md](../cli-specification.md) §7.1):**
   - Depth = 3; 4K soft / 6K hard token budget (excluding system prompt), BFS sorted by DocId, no user-facing budget knobs; target member body is never truncated; omitted callees emit `[omitted for context budget]`.
   - Overloads: exact Roslyn-resolved called overload only. Properties: auto-properties → declaration + initializer; undocumented computed properties → expand accessor body. Delegates/lambdas: inline lambdas already in body, method groups expand, delegate parameters/fields/events opaque. Source-generated callees: declaration + attributes + doc comment only.
   - Large containing types: type signature header + only referenced fields/properties.


4. **Detecting stale documentation while preserving valid contracts**  
   A code change does not necessarily require a documentation change. Research approaches to comparing code and documentation semantically, identifying actual contract changes, and avoiding unnecessary wording changes. Examine both documentation maintenance tools and change-impact analysis techniques.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey comment inconsistency detection, comment updating and change-impact analysis. Compare tools that use diffs, snapshots or semantic analysis. Evaluate three changes against the same documented member: an internal refactor, an intentional contract revision and an accidental regression. Explain which observations distinguish the cases and how approaches work when Git history is unavailable. Propose measures for missed staleness and needless edits.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-03. Plan of record is in the CLI specification (§2, §7.2). This section records why.

   **Core idea:** problems 1 and 3 already settle most of this problem. ReScribe checks the current code against the current documentation; it keeps no history or contract snapshot. The research report's preferred design was snapshot-based, and its strongest alternative was a current-state LLM check. We chose the alternative, because each of the report's objections to it is already answered:
   - *Untouched members are re-examined repeatedly.* The cache answers this: nothing in a member's context changed, so there is no LLM call (problems 3 and 6).
   - *Nothing stops rewrites after refactors.* The claims model answers this: supported claims are preserved verbatim, and rewriting a claim requires review.
   - *Deterministic and speculative judgments are mixed.* Structural checks (parameter names, `cref`, missing or obsolete sections) stay deterministic and run first, without an LLM.

   **Decisions:**
   - **No contract fingerprint file.** It would be a second committed artifact plus history machinery, which problem 1 rejected, and it would complicate review and accept.
   - **Detection is the claim judgment.** It runs whenever anything in the member's analysis context changed. There is no separate "did the contract change?" gate. Without history, findings say *contradicted*, never "became stale".
   - **Claim-level editing.** `update` edits specific claims rather than regenerating the comment. Unaffected text is preserved verbatim. XML editing mechanics belong to problem 7.
   - **Idempotence is a product invariant.** `update` followed by `update` or `check` on unchanged code produces no edits and no findings.
   - **Omissions are not `check` findings.** `check` reports contradicted claims and policy violations, such as missing required sections, but not behavior the documentation merely omits. `update` may add omitted, material behavior as a safe change. This keeps `check` failing on inconsistency, not difference, and avoids subjective CI failures.

   **Accepted risks:**
   - If a developer bypasses the hook, CI will not catch documentation that is merely incomplete.
   - `update` may keep finding more to add. The "minimum sufficient detail" principle in the generation prompt, and the suite's refactor-silence measure, are the controls.

   **Evaluation additions (problem 2 suite):**
   - refactor silence: P cases produce no finding and no edit
   - idempotence
   - retained-text ratio for necessary edits

   **Rejected alternatives:**
   - *Committed contract snapshot* (`.rescribe/contracts.json`, modeled on PublicApiAnalyzers).
   - *Diff-conditioned detection* (old and new code).
   - *Regenerating the whole comment on change.*
   - *Reporting material omissions in `check`.*

5. **Handling uncertainty and intent–implementation conflicts**  
   When should ReScribe update, preserve, report a conflict, or decline to make a claim? Survey evidence-based decision policies and uncertainty reporting. The challenge is making unattended operation useful without quietly treating guesses as verified facts.

   **Reframed by problem 1:** the central question is now *when does a human need to review a change?* `update` applies safe changes unattended and stops only on changes that need review; the target is zero to two review items per commit. This problem must define a safe change, decide whether `update` needs change provenance (whether code or comment changed) or whether reversing or removing an existing claim is simply never safe, and decide whether findings need severities.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey selective prediction, abstention and confidence calibration alongside review policies in automated documentation and code review tools. Compare observable signals used to escalate ambiguity. Construct a decision table for missing comments, contradictory evidence, credible existing guarantees and failed analysis. Specify the action for check and update, show an actionable diagnostic, and propose how to measure unsafe updates and unnecessary interruptions.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§7.2, §9, §10). This section records why.

   **Core idea (OLC):** *ReScribe may freely fill in blanks and fix invalid structure, but it never edits or deletes an existing promise.*

   **Safe boundary.**
   - **Safe changes** (applied unattended by `update`):
     - Generating missing documentation for undocumented members. When behavior is opaque or partially visible (e.g., calls to injected interfaces, reflection, or context-budget truncation), `update` writes a minimal, high-level description supported by visible evidence and omits unverifiable claims rather than abstaining.
     - Adding new, material claims that visible code supports and no existing claim contradicts (governed by "minimum sufficient detail" in the generation prompt and measured by refactor silence).
     - Additive clarifications that do not conflict with existing wording (the **caller-surprise test**: if a caller relying on the existing wording could be surprised or broken by the new wording, it is a contract change, not a clarification).
     - Deterministic structural and policy cleanup: removing prohibited sections, removing structurally invalid tags (e.g., an orphaned `<param>` for a deleted parameter or `<returns>` on a `void` method), and applying `<inheritdoc/>` where appropriate. When an orphaned `<param>` exists alongside a newly undocumented parameter (possible rename), the LLM sees the existing comment before cleanup so any behavioral constraint can be carried forward if still supported or reported as contradicted if not.
   - **Contract changes** (reported for human review; applied only with `--allow-unsafe`):
     - Modifying, weakening, narrowing, or removing any existing behavioral claim.

   **No change provenance needed.** Because modifying or removing an existing behavioral claim is never safe unattended, `update` does not need to track whether the code or the documentation changed. Analysis remains purely current-state (matching problem 4), and the cache does not store change provenance.

   **Uncertainty and noise reduction.**
   - **No numeric confidence scores or thresholds.** Decisions rely on Roslyn evidence and discrete claim judgments (`Supported`, `Unverifiable`, `Contradicted`).
   - **No second-stage contradiction verifier in V1 (updated 2026-12-05 via Spike 16).** Originally considered as an optional cheap second-stage check on flagged contradictions, Spike 16 ([spike-16-decision-memo.md](spike-16-decision-memo.md)) showed that single-pass `gpt-5.4-mini` already achieved 100% behavioral-finding precision (0 FPs across 32 clean/refactored/unverifiable cases), while both `gpt-5.4-nano` and `gpt-5.4-mini` second-stage verifiers eliminated 0 FPs and downgraded a real defect (`M06`) to `Unverifiable` (−6.6pp recall, +1s latency). ReScribe V1 therefore drops the second-stage verifier and relies on single-pass analysis + Roslyn's hard deterministic edit guard.
   - **File-level atomicity on analysis failure.** When semantic analysis fails for a file (broken compilation, syntax errors blocking the semantic model, missing metadata references, or provider failure), `update` makes no partial edits to that file, emits a distinct tool-failure diagnostic, and exits with code `2`.

   **No finding severities.** Findings are flat — there is no `error` vs. `warning` split. Any remaining documentation finding causes `check` (and any remaining review item causes `update`) to exit `1`; operational or analysis failures exit `2`. `--error-on-warning` stays removed.

   **Rejected alternatives:**
   - *Abstaining on undocumented members with opaque/DI-heavy bodies.* In real .NET codebases, most service methods call injected interfaces; abstaining on them would break unattended pre-commit workflows.
   - *Numeric LLM confidence scores or calibrated/conformal thresholds in V1.* Poorly calibrated without a large labeled corpus; discrete evidence rules plus Roslyn's hard deterministic edit guard are inspectable and simpler.
   - *Multi-tier finding severities (`error` / `warning` / `info`).* Adds configuration and CLI complexity (`--error-on-warning`) without solving a V1 need.

   **Evaluation additions (problem 2 suite):**
   - Adding new claims on already-documented members without introducing noisy or incidental edits.
   - Renamed parameters carrying behavioral constraints.
   - Minimal high-level summaries on opaque/DI-heavy members without invented guarantees.
   - Precision/recall and cost impact of the cheap second-stage contradiction verifier.

6. **Incremental analysis and dependency-aware cache invalidation**  
   Changes outside a member can invalidate its documentation analysis. Research how compilers, build systems, static analyzers, and AI coding tools track dependencies and invalidate cached work. We need reliable reuse without repeatedly analyzing large portions of a project.

   **Input from problem 3:** context selection is deterministic, so the code and documentation sent to the model is exactly the member's dependency set, and the cache can be keyed on it. Because called members are represented by their documentation, a change to a callee's docs must invalidate its callers. Within a run, callees should be analyzed before their callers.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey incremental compilers, build systems, analyzers and LLM result caches. Compare dependency discovery, fingerprints, granularity and invalidation costs. Trace a caller whose body is unchanged when a callee contract changes, then consider changes to comments, conditional symbols, model, prompt and per-file policy. Propose a cache validity rule and a workload comparing incremental results with clean analysis for correctness and model calls avoided.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§7.4, §8). This section records why.

   **Core idea (OLC):** *Rebuild the cheap Roslyn context every time, hash it exactly, and only cache the expensive LLM answer.*

   **Architecture: exact packet hashing over live Roslyn compilation.**
   - ReScribe does not persist a dependency graph across runs in V1. On every `check` or `update`, Roslyn loads the current compilation and deterministically constructs each target's canonical analysis packet (problem 3). ReScribe hashes that packet and looks up the cached LLM result in local SQLite.
   - Rebuilding from live Roslyn eliminates stale-graph and silent-rebinding bugs (new overloads, `#if` symbol toggles, changed metadata references) while keeping the implementation simple.
   - **Free early cutoff:** because problem 3 represents documented callees by their signature and XML documentation (not their body), refactoring a callee's internals without changing its docs leaves callers' packets byte-identical and yields an automatic cache hit.
   - **Exact hashing only:** no semantic/embedding similarity caching, since single-token differences (`T` vs. `T?`, `<` vs. `<=`) are contract-critical. Provider-side prompt caching may be used opportunistically as a cost/latency optimization, never as a correctness cache.

   **Analysis ordering.**
   - In `update`, in-scope targets are ordered bottom-up (callees before callers) by topological sort of strongly connected components so a callee's doc update is immediately visible to its callers in the same pass, preserving single-pass idempotence (problem 4).
   - Mutual recursion cycles (`A ↔ B`) are broken deterministically by documentation ID in a single pass (no fixed-point iteration).
   - `check` does not modify documentation, so target order does not affect results and targets may be analyzed in parallel.

   **Two distinct hashes.**
   - **LLM cache key** (local SQLite, never committed): exact content hash of:
     - canonical target code, current XML documentation, and sorted dependency context (problem 3)
     - relevant Roslyn parse options (language version, `#if` preprocessor symbols)
     - effective per-target policy (not whole config files, so editing one file's policy does not invalidate other files)
     - prompt template, structured-output schema, and extractor version
     - model identity (provider, model identifier, generation/reasoning parameters, plus an optional cache-bust epoch for mutable aliases)
   - **Affirmation code hash** (committed in `.rescribe/affirmations.toml`): exact content hash of **only** the canonical target code, sorted dependency context, and relevant parse options — excluding model identity, prompt version, and configuration. Human affirmations should not expire merely because ReScribe's prompt or model was upgraded.

   **Verification.** Cache correctness is tested with a differential oracle using a deterministic fake model (a pure function of the canonical packet bytes): incremental runs must match clean runs byte-for-byte across refactors, callee doc changes, `#if` toggles, per-file policy edits, and overload rebinding without caller text changes.

   **Rejected alternatives:**
   - *Persistent red-green query engine (rustc/Salsa or Bazel/Skyframe).* Avoids Roslyn packet reconstruction on untouched regions, but adds substantial graph-maintenance and invalidation complexity for a V1 where LLM calls dominate runtime and cost. Can be reconsidered if profiling shows Roslyn packet construction is a bottleneck on large solutions.
   - *Semantic/vector LLM response caching (GPTCache, vCache).* Unacceptable false-hit risk for code contracts.
   - *File-content or member-body-only hashing.* Misses callee contract changes and silent rebinding.

   **Handed off to problem 13:** exact canonicalization rules for member code and XML documentation (whitespace, formatting, non-XML comments) to keep hashes stable.

7. **Editing XML documentation safely and minimally**  
   Updates must preserve executable code, ignored sections, valid XML markup, formatting, and useful existing wording. Compare syntax-tree editing, structured patching, and constrained model output. Include malformed comments, mixed section ownership, and repeated tags.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey Roslyn documentation trivia editing, .NET code fixes, formatter behavior and constrained model patches. Compare edit granularity, ownership checks and preservation guarantees. Walk through removing repeated exception sections beside ignored remarks, inline references and malformed XML. Propose a division of labor between model and deterministic editor, safe failure behavior and checks for unchanged executable tokens, untouched content and idempotence.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§5.4, §7.2). This section records why.

   **Core idea (OLC):** *The LLM proposes typed section edits, Roslyn splices only the owned XML spans, and nothing is written unless untouched code and bytes are proven identical.*

   **Division of labor.**
   - **LLM owns semantic intent only:** it returns small, typed section-level operations targeting Roslyn-assigned element IDs (e.g., `add param`, `add exception`, `remove element`, `update section text`). It never emits raw source diffs, `///` prefixes, or full comment blocks, and never receives edit authority over `ignore`-policy sections.
   - **Deterministic Roslyn editor owns all bytes:** it splices only the approved owned XML spans into `SourceText`, matching the declaration's existing indentation, `///` prefix style, and line endings (CRLF/LF). Whole-document Roslyn `Formatter` passes are never run. Before applying an edit, the editor verifies that the declaration identity and original element hash still match.

   **Inline XML markup (`<see>`, `<paramref>`, `<c>`).**
   - In V1, real inline XML is passed directly to the LLM rather than replacing inline nodes with synthetic placeholders (`{REF0}`, `{PARAM0}`). This avoids mapping overhead and token-mangling bugs on smaller models, while post-edit Roslyn XML validation catches broken markup. Placeholders remain a fallback option only if the problem 2 evaluation suite shows models dropping or corrupting inline tags.

   **Malformed existing XML (CS1570 / Roslyn XML diagnostics).**
   - When an existing documentation block has malformed XML, `update` does not attempt to edit or auto-repair it — Roslyn's recovery tree can mis-nest ignored sections inside unclosed tags. Mirroring the C# compiler, `update` leaves the block untouched and reports the malformed XML finding (exiting `1`) so a human fixes the tag first.

   **Hard post-edit verification gate (before writing any file).**
   A file write is aborted with a diagnostic unless all three deterministic invariants pass:
   - **Byte-identical outside owned spans:** every byte outside the approved XML spans is unchanged (proving ignored sections, whitespace, line endings, and untouched comments did not move).
   - **Identical executable code and directives:** reparsing with the same parse options produces identical non-documentation C# tokens and compilation-affecting trivia (`#if`, `#pragma`, `#region`, etc.).
   - **Zero new XML/syntax diagnostics:** reparsing with `DocumentationMode.Diagnose` introduces no new XML or syntax diagnostics.
   - *Idempotence* (`update(update(x)) == update(x)`) is verified continuously in the fixture and evaluation suite rather than by running a second LLM pass in production.

   **Rejected alternatives:**
   - *Whole-comment block regeneration by the LLM.* Too easy to drop ignored sections, reword unaffected claims, or churn formatting.
   - *Exact unique search/replace strings from the LLM.* Pushes `///` prefixes, indentation, and surrounding-context fidelity onto the model unnecessarily.
   - *Synthetic inline-XML placeholders (`{REF0}`) in V1.* Unneeded complexity unless the eval suite shows inline-tag corruption.
   - *Silent LLM repair of malformed XML.* Too risky when recovery trees mis-nest ignored content.

8. **Understanding C# documentation applicability and inheritance**  
   Required sections depend on member kind and semantic context. Research how established .NET tools handle `inheritdoc`, overrides, interface implementations, overloads, partial declarations, async returns, indexers, and effective accessibility. These rules determine whether findings are correct before an LLM is involved.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey the C# compiler, Roslyn, DocFX and documentation analyzers. Distinguish compiler XML output, inherited documentation resolution and IDE presentation. Build a cited applicability matrix for summary, param, typeparam, returns and value across overrides, explicit interfaces, partial members, indexers and async methods. Include ambiguous or unresolved inheritdoc and members inside less accessible types. Recommend deterministic rules and identify remaining product choices.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§4, §5.4). This section records why.

   **Core idea (OLC):** *Roslyn decides what needs docs and where `<inheritdoc/>` uniquely points; never guess on ambiguity, never duplicate partial docs, and skip boilerplate `<returns>` on bare `Task`.*

   **Deterministic applicability (Roslyn symbol shape, never LLM judgment).**
   Applicability is derived from Roslyn symbol kinds (not syntax keywords, so C# 13/14/15 partial properties, events, and constructors work automatically):
   - `<summary>`: all in-scope types and members.
   - `<param>`: methods, constructors, delegates, indexers, and primary-constructor / record types with parameters.
   - `<typeparam>`: types, methods, and delegates that declare type parameters.
   - `<value>`: properties and indexers (never `<returns>`). Built-in V1 default is `optional` (never generated unless configured `required`, but existing `<value>` claims are checked).
   - `<returns>`: non-`void` methods and delegates, **excluding bare `Task` and `ValueTask`** (no result value). Requiring `<returns>` on bare `Task`/`ValueTask` only produces filler (*"A task representing the asynchronous operation"*), which violates the brief's *minimum sufficient detail* and *information density* principles. `<returns>` on bare `Task`/`ValueTask` is not required (still checked if present), while `Task<T>`/`ValueTask<T>` require `<returns>` describing the resulting `T`.

   **Effective visibility and explicit interface implementations.**
   - Default `--min-visibility` remains `internal` (coding agents and developers need internal application code documented, not only public library APIs).
   - Effective visibility walks the entire containing-type chain (a `public` member inside an `internal` type is effectively `internal`).
   - **Explicit interface implementations** take the effective visibility of the *interface* they implement rather than `private`, because callers invoke them through that interface contract.

   **Conservative, source-level `<inheritdoc/>`.**
   - ReScribe treats `<inheritdoc/>` as an explicit source-level delegation contract and never copies Visual Studio Quick Info's undocumented "first matching interface" behavior.
   - **When `update` emits `<inheritdoc/>`:** for an override or interface implementation with **exactly one** resolvable target whose contract it does not materially alter, `update` emits `<inheritdoc/>` rather than duplicating prose.
   - **Ambiguity:** multiple plausible interface targets produce an `ambiguous-inheritdoc` finding requiring an explicit `cref` or local documentation.
   - **Unresolved inheritance:** a broken `cref`, cycle, or an in-solution target that itself lacks documentation does not satisfy `check` and produces an `unresolved-inheritdoc` finding.
   - **External metadata exception:** if `<inheritdoc/>` resolves cleanly to a valid external metadata symbol (e.g., BCL or NuGet) whose side-by-side XML file is not available locally, treat it as valid rather than failing CI over missing third-party XML files.
   - **Ordinal parameter remapping and local specialization:** inherited `<param>` and `<typeparam>` are mapped by ordinal/position during analysis so renamed parameters in overrides do not cause false findings. `<inheritdoc/>` alongside local tags is valid; local tags override inherited content and inherited content fills remaining applicable sections.

   **Single canonical owner for partials.**
   - Never maintain competing doc blocks across partial declarations.
   - *Partial members:* follow C# compiler precedence (implementing half wins if both are documented; otherwise the documented defining half). When adding missing docs, write to the defining declaration if writable, or to the implementing declaration if the defining half is source-generated.
   - *Partial types:* enforce one canonical documented part; a duplicate `<summary>` on another part is reported.

   **Rejected alternatives:**
   - *Copying Visual Studio's "first matching interface" fallback.* Undocumented IDE behavior, not a stable cross-tool contract.
   - *Materializing copied inherited prose into source.* Creates duplication and drift whenever base/interface docs change.
   - *Requiring `<returns>` on bare `Task`/`ValueTask`.* Generates boilerplate filler with no behavioral contract value.
   - *Failing `check` on external metadata `<inheritdoc/>` when third-party XML is absent.* Causes noisy CI failures outside the developer's control.

9. **Obtaining reliable structured results across models and providers**  
   ReScribe needs actionable analysis and edits from cloud and local models of varying capability. Compare structured-output mechanisms, validation, retry strategies, provider abstractions, and model evaluation practices. Determine what minimum model capability the product requires.

   **Deep research prompt**

   ```text
   ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

   Survey hosted and local inference systems and .NET provider abstractions. Compare schema-constrained generation, tool calls and validated JSON with respect to supported schema features, refusals, truncation, retries and latency. Trace a syntactically valid result that attributes a claim to the wrong member. Recommend a portable response contract, semantic validation and a capability probe. External transmission of source requires explicit provider configuration.

   Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
   ```

   ### Agreed approach (V1)

   **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§6.7, §10). This section records why.

   **Core idea (OLC):** *Talk to every provider through `IChatClient` with one flat, portable JSON schema, one member per call, and hard deterministic validation on every response.*

   **Provider abstraction and opt-in boundary.**
   - ReScribe uses `Microsoft.Extensions.AI` (`IChatClient`) as its single .NET provider abstraction, supporting OpenAI, Azure OpenAI, Anthropic, Google Gemini, and local OpenAI-compatible/Ollama servers without custom vendor HTTP plumbing.
   - **Explicit provider opt-in:** source code is never sent to an external provider unless a provider is explicitly configured; running without a configured provider fails immediately with exit code `2`.

   **Portable structured-output contract.**
   - Use **one flat, lowest-common-denominator JSON schema** across all providers: basic JSON types, enums, arrays, explicit nullable fields, `additionalProperties: false`, shallow nesting, and no recursion or `oneOf`/`not`. This guarantees compatibility across OpenAI, Claude, Gemini, and local grammar engines.
   - Prefer **native structured-output mode** (`json_schema` / `GetResponseAsync<T>`) over repurposed function/tool calling (single-turn, no fake tool execution).
   - For local or non-strict providers that do not enforce schemas at decode time, fall back to JSON parsing (stripping markdown fences) with **bounded retries (at most 1–2)** feeding the validation error back. Exhausted retries fail with exit code `2` and are never treated as "no findings".

   **One member per request + deterministic semantic validation.**
   - Analyze **one target member per LLM request** (parallelizing across members for throughput). This eliminates cross-member misattribution by construction, aligns 1-to-1 with problem 6's per-target cache, and keeps context compact.
   - Deterministically reject any response that:
     - ends in `refusal` or `max_tokens` truncation (bounded retry or operational failure exit `2`, never silent success), or
     - references a section, parameter, or claim ID that Roslyn did not emit for that member (problem 7).

   **Model capability bar.** No separate runtime capability-probe CLI command in V1. Minimum capable cloud and local model tiers are established and documented by running the problem 2 evaluation suite against candidate models.

   **Rejected alternatives:**
   - *Multi-member batching in a single LLM response.* Invites cross-member misattribution and complicates per-target caching and retry.
   - *Repurposed function/tool calling as the primary output contract.* Adds unnecessary tool-call protocol overhead when native `json_schema` structured outputs are available.
   - *Custom per-provider REST clients or Python-side grammar engines (Outlines).* Unnecessary maintenance burden for a .NET CLI when `Microsoft.Extensions.AI` covers the target providers.

10. **Loading real .NET workspaces consistently**  
    Project analysis must work across solutions, multi-targeted projects, conditional compilation, linked files, generated code, and differing SDK environments. Survey how .NET developer tools obtain semantic context, select project configurations, and report incomplete analysis.

    **Deep research prompt**

    ```text
    ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

    Survey project loading in dotnet format, Roslyn workspaces, MSBuild and C# developer tools. Compare discovery, SDK selection, restore assumptions, design-time builds and failure reporting. Trace a linked file compiled by two projects with different symbols and target frameworks. Recommend how to select or report ambiguous context, restrict edits to requested files and distinguish partial loading from successful verification.

    Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
    ```

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05 (refined by Spike 17 — [spike-17-decision-memo.md](spike-17-decision-memo.md)). Plan of record is in the CLI specification (§3, §10). This section records why.

    **Core idea (OLC):** *Load real workspaces via Roslyn 5.12's out-of-process `MSBuildWorkspace` (owning-project closure for file-scoped runs, full solution for repo-wide runs), pre-check restore assets deterministically, and restrict edits strictly to selected non-generated files.*

    **Workspace loading.**
    - Use Roslyn's `MSBuildWorkspace` (`Microsoft.CodeAnalysis.Workspaces.MSBuild` 5.12+ out-of-process `BuildHost-netcore`), supporting `.slnx`, `.sln`, and `.csproj` as first-class inputs. Do **not** install `Microsoft.Build.Locator` in the CLI project (`BuildHost-netcore` bundles its own locator; adding it to the host triggers `MSBL001` and adds startup overhead).
    - **No implicit `dotnet restore`:** to keep pre-commit hooks fast and avoid surprise network/disk activity, ReScribe does not auto-run `dotnet restore`. Because `DesignTimeBuild=true` suppresses `NETSDK1004` and fires zero `WorkspaceFailed` diagnostics when `obj/project.assets.json` is missing (silently dropping NuGet references), ReScribe runs a mandatory `<1 ms` deterministic pre-check for `obj/project.assets.json` across the target transitive `<ProjectReference>` closure before invoking MSBuild, failing fast with exit code `2` (*"Run `dotnet restore` first"*).

    **Deterministic discovery & file-scoped loading (no silent guessing).**
    - Explicit `--project` or a `.csproj`/`.sln`/`.slnx` positional path is loaded directly.
    - When given `.cs` files (routine pre-commit hook invocations), ReScribe walks upward to locate the nearest `.slnx`/`.sln` (failing with exit `2` if multiple solutions exist at that level), cheaply scans `.slnx`/`.sln` + `.csproj` XML (`<Compile Include/Remove>` and SDK default globs, ~6 ms, no MSBuild) to resolve each file's owning `.csproj` and catch linked-file ambiguity early, and loads **only the owning project(s) + transitive `<ProjectReference>` closure** (`OpenProjectAsync` for 1 owning project; a single-`BuildHost` temporary subset `.slnx` via `OpenSolutionAsync` for 2+ owning projects). If dynamic MSBuild `<Compile>` rules leave a file unmatched, ReScribe falls back cleanly to loading the full `.slnx`/`.sln`.
    - When given directories or no paths, ReScribe discovers and loads the nearest `.slnx`/`.sln` (or `.csproj` if no solution exists), failing with exit code `2` if ambiguous.

    **Multi-targeting and linked files.**
    - **Multi-targeted project** (same project, multiple TFMs): let `MSBuildWorkspace` load default TFMs without a global `TargetFramework` override (which Spike 17 proved silently corrupts single-targeted sibling projects in mixed solutions), group Roslyn `Project` entries by `Project.FilePath`, select the **highest TFM deterministically** by default, and log the selected TFM in verbose (`-v`) output.
    - **Linked file across multiple distinct projects:** fail with exit code `2` listing the candidate projects and require `--project`, so shared source is never silently analyzed or edited under the wrong project's `#if` symbols.

    **Strict load-failure detection (no silent partial verification).**
    - Subscribe to `WorkspaceFailed` / `ws.Diagnostics` AND verify actual target-project health (restore assets, non-empty documents/metadata references, absence of broken stub projects). Spike 17 showed Roslyn 5.12 maps benign `.NET 11` SDK warnings (such as package-pruning notices) to `WorkspaceDiagnosticKind.Failure`, so ReScribe treats `WorkspaceFailed` as a health signal paired with project-load verification rather than blindly aborting on every MSBuild warning.
    - If a project containing or referenced by a selected file fails to load, apply no edits to files in that project, emit a clear tool diagnostic, and exit `2`. Unrelated broken projects in the same solution emit a stderr warning (under full-solution loads) or are never touched at all (under owning-project-first loads).

    **Edit scope and generated code.**
    - Load full owning-project transitive context (including source-generated syntax trees) for semantic resolution, but restrict findings and edits strictly to user-selected non-generated files. Exclude `bin/`, `obj/`, `.gitignore` matches, and auto-generated files (`*.g.cs`, `*.Designer.cs`, `<auto-generated>` headers, and `[GeneratedCode]` attributes **declared in that syntax tree**, never merged from a source-generated `partial` half).

    **Rejected alternatives:**
    - *Manual `AdhocWorkspace` parser.* High maintenance burden; reimplements MSBuild globs, `Directory.Build.props`, and reference resolution poorly.
    - *Auto-running `dotnet restore` on every invocation.* Adds latency and surprise network/disk activity in pre-commit hooks.
    - *Silently picking the first solution/project when ambiguous or silently verifying partially loaded projects.* Violates the "no silent failures" principle.

11. **Making layered configuration predictable and explainable**  
    The interaction between TOML, EditorConfig, CLI overrides, and the `all` reset is unusually consequential. Compare configuration inheritance, conflict handling, `unset`, discovery, and settings provenance in established tools. Users must be able to explain why a section was changed or preserved.

    **Deep research prompt**

    ```text
    ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

    Survey EditorConfig implementations, Roslyn analyzers, Ruff and ty for precedence, resets, conflicts and settings provenance. ReScribe resolves built-ins, project TOML, per-file EditorConfig and CLI in ascending priority. Within a layer a specific section overrides the all baseline. Work through nested files, later matching blocks, unset, conflicting CLI assignments and unsupported section policies. Provide input/output examples with winning sources and recommend rules for unsettled cases.

    Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
    ```

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§5.5, §6.3–§6.7). This section records why.

    **Core idea (OLC):** *One closest `rescribe.toml`, standard cascading `.editorconfig` with `unset`, fail fast on conflicts or unsupported effective policies, and prove every winning value in `--show-settings`.*

    **Resolution rules.**
    - **Four layers (ascending priority):** built-in defaults < `rescribe.toml` < `.editorconfig` < CLI.
    - **`rescribe.toml` discovery (closest single file):** walk upward from the workspace/target directory to find the nearest `rescribe.toml` (or use `--config PATH`). Never cascade-merge multiple `rescribe.toml` files; one project config file keeps provenance simple.
    - **`.editorconfig` cascade:** follow the standard EditorConfig spec and Roslyn model — walk upward until `root = true` or filesystem root; apply parent → child, top → bottom (closer file wins, later matching glob block wins).
      - `unset` removes that key's EditorConfig assignment so it falls back to the lower layer (`rescribe.toml`, or built-in default if absent from TOML).
      - `rescribe_section_all` resets the section baseline at the point that matching block is applied (wiping inherited overrides from lower layers and earlier blocks), while explicit section keys in the same or later matching blocks override it.
    - **`all` and unsupported V1 policies:** `all` sets the baseline for all V1-known sections, and explicit assignments in the same layer override it. If any section's resulting effective policy is unsupported in V1 (e.g., bare `all = "required"` leaving `exception` as `required`), fail fast with exit code `2` naming the unsupported sections. `all = "ignore"` and `all = "remove"` work cleanly, as does `all = "required"` when unsupported sections are explicitly overridden in the same layer.
    - **Conflicting explicit CLI assignments:** assigning two different policies to the same specific section in a single CLI invocation (e.g., `--require summary --ignore summary`) is a configuration error (exit code `2`), not silent last-flag-wins. (`--ignore all --require summary` is not a conflict because specific overrides `all`.)
    - **No user-level global config in V1:** skip `~/.config/rescribe/` so behavior stays identical between local developer machines and CI; credentials live in environment variables.
    - **Full provenance:** every resolved setting records its winning origin (`[default]`, `[rescribe.toml:line]`, `[.editorconfig:line]`, `[cli]`) for `--show-settings`.

    **Rejected alternatives:**
    - *Cascading/merging multiple parent `rescribe.toml` files.* Harder to reason about than one project config plus standard `.editorconfig` hierarchy.
    - *Last-flag-wins on conflicting explicit CLI section assignments.* Too risky when one of the flags may be `--remove`.
    - *User-level global config (`~/.config/rescribe/`).* Creates local-vs-CI drift and adds an unnecessary fifth precedence layer.

12. **Keeping unattended execution fast, economical, and recoverable**  
    Survey how comparable tools batch work, limit repeated requests, handle provider failures, preserve partial progress, and communicate actionable failures through hooks and CI. Research should establish whether routine execution can meet the brief’s low-friction goal without weakening verification.

    **Deep research prompt**

    ```text
    ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

    Survey unattended LLM processing tools and developer tools used in hooks and CI. Compare batching, request reuse, bounded retries, interruption recovery, partial writes and reporting. Trace a cold onboarding run, a warm single-file check and a provider failure halfway through update. Recommend completion and retry semantics that keep JSON stdout clean and distinguish findings from operational failures. Propose a benchmark for end-to-end latency, cost and correctness after restart.

    Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
    ```

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Plan of record is in the CLI specification (§9, §10). This section records why.

    **Core idea (OLC):** *Persist every member result to SQLite as it finishes, write each file atomically, bound concurrency and retries, and always emit valid JSON with `"complete": false` + exit `2` on interruption.*

    **Execution, concurrency, and retries.**
    - Process independent members with **bounded concurrency** (sensible default of 4–8 concurrent LLM calls, configurable), respecting problem 6's bottom-up dependency order during `update`.
    - Retry transient provider errors (`429`, `5xx`, timeouts) up to a small fixed limit (e.g., 3 attempts) with exponential backoff and jitter, honoring `Retry-After` headers. Exhausted retries abort with exit code `2` rather than looping indefinitely.
    - Structure prompts with static instructions/schema first and variable member context last so providers with automatic KV prefix caching reduce cost and latency opportunistically.

    **Automatic crash and interrupt recovery (no `--resume` flag).**
    - Commit each member's LLM result to the local SQLite cache as soon as it completes.
    - Write each updated `.cs` file **atomically** (write temp + replace) only after all in-scope members in that file succeed and pass problem 7's post-edit verification gate.
    - If a cold onboarding run is interrupted by `Ctrl+C` or a provider outage halfway through, completed files stay cleanly written and completed analyses stay cached. Re-running the exact same command automatically skips finished work — no separate checkpoint file or `--resume` CLI option is needed.

    **Clean machine-readable output under failure.**
    - Primary output goes strictly to stdout; progress indicators, retry notices, and operational errors go strictly to stderr.
    - In `--output-format json`, stdout is always valid JSON (even on zero findings or mid-run failure). An interrupted or partially failed run emits valid JSON containing completed findings so far, `"complete": false`, and operational error details, and exits with code `2`.

    **Rejected alternatives:**
    - *Asynchronous provider Batch APIs (e.g., 24-hour JSONL upload/poll jobs) in V1.* Poor fit for pre-commit hooks and CI; adds heavy job-management complexity.
    - *Separate `--resume` flag and checkpoint files.* Redundant once member results are persisted incrementally to SQLite and files are written atomically.
    - *Discarding all completed work on mid-run failure.* Wastes tokens and time during large cold onboarding runs.

13. **Canonicalizing member code and XML documentation comments for stable hashing**
    Fast, inexpensive checking depends on caching hashes of normalized member code and XML documentation comments so trivial surface edits (such as trailing spaces, indentation shifts, or line rewrapping) do not cause unnecessary cache misses. Research programmatic C# formatters and Roslyn normalization options that can run in-process on individual member snippets, and establish what a canonically formatted C# XML doc comment looks like and whether existing tools handle it reliably.

    **Deep research prompt**

    ```text
    ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

    Survey programmatic C# code formatters, Roslyn syntax/trivia normalization APIs and XML documentation comment formatters or canonicalizers for building stable member-level content hashes. Compare in-process options callable on a C# member string or syntax node (such as CSharpier's library API, Roslyn NormalizeWhitespace/Formatter and token-based normalization) alongside tools and standards for canonicalizing C# XML documentation comments. Define what a canonically formatted XML doc comment should look like at the surface level (/// prefixes, indentation, trailing spaces, line wrapping, tag spacing and whitespace-sensitive regions such as <code> blocks and verbatim/raw string literals). Walk through trivial formatting edits that must preserve the hash versus subtle changes that must invalidate it, plus malformed XML or partial snippets. Propose a canonicalization pipeline for member code and XML doc comments and a small benchmark measuring false cache misses, false cache hits and per-member latency.

    Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
    ```

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Supported by Spike 13 ([spike-13-decision-memo.md](spike-13-decision-memo.md)). Plan of record for cache and affirmation hashing is in the CLI specification (§7.4, §8). This section records why.

    **Core idea (OLC):** *Hash a length-prefixed Roslyn token stream with compilation context for code, and a custom whitespace-aware `XDocument`/`XmlWriter` canonical form for XML docs — zero pretty-printing and zero extra dependencies.*

    **Member code canonicalization (affirmation code hash & LLM cache key):**
    - Stream `(SyntaxKind, byteLength, utf8Payload)` directly from `MemberDeclarationSyntax.DescendantTokens(descendIntoTrivia: false)` into SHA-256 (`IncrementalHash`), with zero AST rewriting or formatting passes.
    - Prefix the stream with compilation and enclosing directive context: `LanguageVersion`, sorted `PreprocessorSymbolNames`, and active enclosing `#nullable`, `#if`/`#elif`/`#else`, and `#pragma` directives preceding the member.
    - Include non-`#region` preprocessor directives inside the member's trivia (canonicalized by directive tokens); skip the member's leading XML documentation trivia so doc edits never invalidate Problem 1's affirmation code hash.
    - Handle string literals without false misses or false hits:
      - Multi-line raw string literals (`"""..."""`) and `InterpolatedStringTextToken` use Roslyn's `token.ValueText` (with `\r\n` → `\n`), which already strips the closing delimiter's common indentation while preserving all internal whitespace/indentation edits; raw interpolated start/end delimiter tokens use `token.Text.Trim()`.
      - Verbatim strings (`@"..."`) normalize only `\r\n` → `\n`, preserving all spaces and tabs.
    - Ordinary `//` and `/* */` comments are excluded from the affirmation code hash; for the LLM cache key, inclusion matches whether Problem 3's packet builder sends ordinary comments to the LLM.

    **XML documentation canonicalization (LLM cache key):**
    - Extract raw XML from Roslyn's leading `///` and `/** ... */` doc comment trivia by stripping exterior indentation, `///` (or `/**` / leading `*` / `*/`), and at most one space after the prefix.
    - Wrap in `<doc>...</doc>` and parse via `XmlReader` (`DtdProcessing.Prohibit`) into `XDocument` (`LoadOptions.PreserveWhitespace`).
    - Sort attributes lexicographically, normalize entities and empty tags (`<see cref="T"/>` == `<see cref="T"></see>`), and collapse prose whitespace (`[ \t\r\n]+` → single space, trimming block boundaries and blank lines between block elements while keeping spaces adjacent to inline tags).
    - Preserve whitespace and indentation verbatim inside `<code>`, `<c>`, and `xml:space="preserve"` regions (normalizing `\r\n` → `\n` only).
    - On `XmlException` (malformed XML), never crash: fall back to a `MALFORMED:`-prefixed, line-trimmed canonical text representation.

    **Rejected alternatives:**
    - *Roslyn `SyntaxNode.NormalizeWhitespace()`.* Rewrites the syntax tree (~3.6× slower, ~8× more allocations), does not re-indent multi-line raw string literals on indentation shifts (2/15 false cache misses in Spike 13), and misses enclosing directives unless separately hashed.
    - *`CSharpier.Core` (`CSharpFormatter` + `XmlFormatter`).* Requires a synthetic class wrapper for bare members (`CS0106`), intentionally preserves blank lines between statements (false cache misses), fails prose/tag canonicalization in `XmlFormatter` (5/15 XML false misses), and adds external NuGet dependencies (`CSharpier.Core`, `LovettSoftware.XmlDiff`, `System.IO.Abstractions`).
    - *W3C C14N (`System.Security.Cryptography.Xml.XmlDsigC14NTransform`).* Preserves all prose whitespace raw (5/15 false misses); adding prose normalization beforehand makes C14N redundant while doubling XML latency/allocations and pulling in `System.Security.Cryptography.Xml`/`.Pkcs`.

14. **Generating the highest possible quality XML documentation comments**
    Once ReScribe knows *when* to edit and *what* context to send, the remaining product differentiator is the quality of the prose itself. LLMs naturally lapse into line-by-line code narration ("iterates over the list, checks a dictionary, calls a private helper"), bloated boilerplate, or hollow signature restatements ("Gets the user"). When we work through this problem we will also define a concrete qualitative rubric for what "high quality" means for ReScribe (covering observable effects vs. implementation details, abstraction level, conciseness and information density, black-box testability for coding agents, and style across C# member kinds). Research what makes API documentation genuinely high quality for both humans and coding agents, and compare prompting, intermediate representations, examples, and rubric-guided generation techniques that consistently produce it.

    **Deep research prompt**

    ```text
    ReScribe is an open-source .NET CLI that uses LLMs to maintain concise C# XML documentation for developers and coding agents. Its check command reports findings and its update command edits documentation. Routine use should require little supervision.

    Survey empirical studies of API documentation quality, code summarization, behavioral specification generation, and LLM prompt or pipeline designs aimed at producing high-quality documentation for both human developers and coding agents. First, identify the concrete dimensions that distinguish high-quality API documentation from line-by-line code narration, bloated boilerplate, and hollow signature restatements—including observable effects versus implementation details, appropriate level of abstraction, information density, black-box testability, and member-kind conventions (types, methods, properties, constructors, exceptions). Second, compare generation techniques: single-pass rubric-guided prompting, few-shot contrasting examples, structured intermediate representations (e.g., extracting preconditions, postconditions, state mutations, side effects, and failure modes before drafting prose), and lightweight self-critique or refinement passes. Walk through three contrasting C# members—a data-processing method using internal helpers and caching, a stateful coordinator with external side effects, and a thin wrapper or property—showing what high-quality concise XML documentation looks like and why. Propose a V1 quality rubric, a generation approach, and an ablation on ReScribe's claim-based evaluation suite measuring claim coverage, unnecessary implementation claims, conciseness (coverage per 100 tokens), refactor stability, and downstream black-box test quality.

    Write a research survey and competitive analysis aimed at a V1 design decision. Compare named tools and published approaches in a table covering mechanism, evidence, limitations and relevance to ReScribe. Cite primary papers, official documentation or source code beside factual claims, with dates or versions where relevant. Identify undocumented behavior and distinguish reported results from your own inferences. Close with a recommended approach, its strongest alternative and a small experiment that could change the recommendation.
    ```

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Supported by Spike 14 ([spike-14-decision-memo.md](spike-14-decision-memo.md)) and the finalized V1 rubric ([spike-14-quality-rubric.md](spike-14-quality-rubric.md)). Complements the product brief (§5, §10), problem 2's offline evaluation suite, problem 7/15's deterministic Roslyn editor, and problem 9's single-call structured-output contract. This section records why.

    **Core idea (OLC):** *Put the 5-dimension quality rubric and contrasting C# examples directly in the single-pass generation prompt, enforce XML/tag/langword rules deterministically with Roslyn (max 1 targeted retry on failure), and skip runtime LLM critic/regen loops in V1.*

    **V1 Documentation Quality Rubric (5 orthogonal binary dimensions):**
    Consolidated from 7 draft dimensions to 5 pass/fail dimensions with concrete good/bad C# examples ([spike-14-quality-rubric.md](spike-14-quality-rubric.md)):
    - **D1 `no_impl_leakage` (Observable Behavior Only & Refactor Stability):** Describes *what* the member accomplishes, returns, mutates, throws, or triggers externally — never internal data structures, loops/LINQ, private helpers, internal caches, or `ConfigureAwait`. Survives clean refactors unchanged.
    - **D2 `no_filler` (Non-Redundant Concision):** Every clause adds contract value not already obvious from names/types; zero signature restatements, boilerplate (*"Initializes a new instance..."*, *"A task representing..."*), or wasteful summary/returns duplication.
    - **D3 `evidence_grounded` (Evidence-Grounded Accuracy):** Every claim is strictly supported by visible code and callee docs; zero factual errors and zero invented guarantees (no guessed thread-safety, retries, persistence, or exceptions on opaque/DI-heavy bodies).
    - **D4 `testable_contract` (Black-Box Contract & Testability):** Concrete enough for a caller or coding agent to use and write black-box unit tests without reading the body (preconditions, inclusive/exclusive bounds, null/empty/zero/miss outcomes, return invariants, observable side effects, directly thrown exception types).
    - **D5 `csharp_xml_conventions` (C# Member-Kind & XML Conventions):** Well-formed XML, exact `<param>`/`<typeparam>` names, Problem 8 `<returns>` rules (forbidden on `void`, bare `Task`/`ValueTask`, properties, indexers, constructors; `Task<T>` describes `T`), valid `<see langword="..."/>` keywords, no markdown backticks.

    **V1 default generation pipeline (Pipeline A + Deterministic Gate):**
    - Run a single structured-output LLM call per member (matching problem 9) embedding the 5-dimension rubric and 2–3 contrasting good/bad C# examples.
    - Run a `<1ms` deterministic Layer-1 validator before accepting or writing any generated comment:
      - `XDocument` XML parse + Roslyn `DocumentationMode.Diagnose` (zero new syntax or `CS1570`–`CS1573` XML diagnostics)
      - Exact `<param>` and `<typeparam>` name matching (no missing, extra, duplicate, or empty tags)
      - Problem 8 `<returns>` applicability rules
      - Valid C# `<see langword="..."/>` allowlist and zero markdown backticks
      - Optional zero-false-positive hygiene check flagging literal `private` field/helper symbol names from Roslyn
    - Trigger at most **1 targeted retry** *only* when deterministic validation fails ($0 extra cost and 0ms LLM latency on the ~93–100% happy path).

    **Validation split (runtime vs. offline evaluation suite):**
    - **Runtime (`check` / `update`):** D5 is 100% deterministically validated by Roslyn/XML rules (plus problem 7/15 post-edit invariants); D3 for existing docs is validated by problem 1's claim-judgment pass (`Supported` / `Unverifiable` / `Contradicted`). D1, D2, D4, and brand-new D3 are steered by the prompt and are **not** policed by a runtime LLM judge or reported as subjective `check` findings (problem 2, problem 4).
    - **Offline (Problem 2 evaluation suite):**
      - D1: refactor silence on `P` (target ≥95%) + oracle leak count
      - D2: claims covered per 100 doc tokens + oracle filler count
      - D3: bug-copy rate on `F` (target ≤5%), finding precision (≥90%), black-box tests passing `R`, + oracle error/invention count
      - D4: Roslyn-compiled downstream black-box tests catching `F` + oracle atomic claim coverage
      - D5: deterministic Roslyn gate (target 100% valid XML)

    **Strongest alternative / V1.1 candidate:**
    - *Pipeline B (Two-Step Structured Contract Extraction → Concise XML Realization).* In Spike 14, Pipeline B achieved the highest claim coverage (+7.6pp over A: 68.6% vs. 61.0%) and 14/15 executable black-box defect detection (100% of compilable tests, 0 missed, 0 failed on `R`, vs. A's 11/15), at 1.72× tokens (2,810 vs. 1,633), 2.6× latency (3.84s vs. 1.46s), and +22% longer docs. Keep as a strong candidate for an opt-in thorough mode or missing-doc generation path once Step 2 concision is tuned on problem 2's full 24-case suite.

    **Rejected alternatives:**
    - *Cheap LLM Judge + Bounded Regen Loop (`gpt-5.4-nano` judge, Pipeline C).* Failed catastrophically in Spike 14: 18.5% fail precision against the `gpt-5.4` oracle, 13/15 triggered regens with only 1/13 converging, severe critique hallucination stripping real behavioral claims (`59.3% → 50.8%` claim coverage) and inducing an unsupported claim on `M06`, at 5.4× token cost and 5.9× latency.
    - *Same-Tier LLM Judge + Bounded Regen Loop (`gpt-5.4-mini` judge, Pipeline C).* Reached 90.7% overall agreement (100% on D1/D3/D5) but had 0% recall (`0/3`) on `testable_contract` omissions (self-blindness) and 4 false-fail nitpicks on `no_filler`, costing 3.3× tokens and 2.8× latency for zero net lift in claim coverage (`62.7% → 61.0%`) or black-box defect detection (`11/15`). Every high-value structural fix it caught (`M01`, `M10`) is caught deterministically by Roslyn + `langword` allowlist in `<1ms`.
    - *Parallel 5-call per-dimension LLM judging.* Underperformed batched single-call judging on both accuracy (−4pp to −9pp) and cost (2.0× more tokens) across both model tiers, and made weak judges more trigger-happy.
    - *Multi-retry regen loops (2+ retries).* Regen #2 delivered zero genuine quality improvements in either run.
    - *Single-Pass Contract-First JSON scratchpad (Pipeline D).* Over-compressed the final summary after filling leading scratchpad fields (57.6% claim coverage, dropping extracted exceptions/bounds).

15. **Normalizing generated and edited XML documentation text when writing to C# source**
    Hashing canonicalization (problem 13) intentionally discards human layout so cache keys stay stable, while safe editing (problem 7) forbids touching existing documentation outside owned spans. When `update` actually writes newly generated or edited XML documentation sections into a C# file, what surface normalization should the deterministic Roslyn editor apply so the written comments are clean, idiomatic, valid XML, respectful of the host file's formatting, and immediately idempotent under problem 13's hash?

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Extends problem 7's deterministic Roslyn editor ([cli-specification.md](../cli-specification.md) §5.4) and complements problem 13's hashing canonicalizer. This section records why.

    **Core idea (OLC):** *Never normalize untouched documentation; apply lightweight, file-matched XML hygiene strictly to newly emitted or edited spans.*

    **Hard boundary — untouched spans stay byte-identical:**
    - Never reformat, reflow, or reorder untouched sections (`ignore` sections, unchanged claims, untouched `/** ... */` blocks, or existing `<see></see>` styles outside owned spans).
    - Never write problem 13's hash-canonicalized XML (collapsed single-line XML) back into source, and never run whole-document Roslyn `Formatter` or CSharpier passes.

    **Deterministic write-time normalization for emitted / edited spans only:**
    - **Host-file surface matching:**
      - Copy the member declaration's exact leading indentation (spaces vs. tabs, exact column).
      - Match the host file's line endings (`\r\n` vs. `\n`).
      - Prefix emitted lines with `/// ` (matching existing `///` prefix style when splicing into an existing block), strip all trailing spaces, and emit bare `///` with no trailing space for intentional blank lines.
    - **LLM text sanitization and XML safety:**
      - Strip any accidental `///` prefixes or markdown code fences leaked by a model into section text.
      - Normalize incoming `\r\n`/`\r` → `\n` before applying the file's EOL; collapse stray internal multi-spaces and blank lines in prose (outside `<code>`/`<c>`) and trim leading/trailing blank lines inside the emitted section.
      - Preserve whitespace and indentation inside `<code>` and `<c>` verbatim (adjusting only line endings and the exterior `/// ` prefix).
      - Validate the emitted XML fragment (escaping stray `<`/`&` in plain prose where unambiguous, and enforcing problem 7's `DocumentationMode.Diagnose` zero-new-diagnostics gate before any write).
    - **Consistent tag layout and section ordering:**
      - Emit newly generated tags in one consistent C# convention (e.g., predictable `<summary>` line layout, concise single-line `<param>`/`<typeparam>`/`<returns>`/`<value>`/`<exception>` when short and cleanly wrapped when multi-line, self-closing `<see cref="..."/>`, `<paramref name="..."/>`, and `<inheritdoc/>`).
      - For brand-new documentation blocks only, emit sections in canonical C# order: `<summary>` → `<typeparam>` (declaration order) → `<param>` (declaration order) → `<returns>`/`<value>` → `<exception>` → `<remarks>`. When splicing into an existing block, insert new sections in the natural position without reordering untouched siblings.

    **Why this composes cleanly with problem 13:**
    - Problem 13's XML hash canonicalizer maps any valid host-file layout (spaces vs. tabs, CRLF vs. LF, 1-line vs. 3-line `<summary>`, wrapped prose) to the same canonical hash. Writing readable, file-matched XML therefore guarantees immediate cache hits and single-pass idempotence (`update` → `check`/`update`), and remains cache-stable even if the developer later runs `dotnet format` or CSharpier.

    **Rejected alternatives:**
    - *Writing problem 13's hash-canonicalized XML into source.* Produces unreadable, unindented single-line XML and violates file style conventions.
    - *Normalizing the entire doc block whenever one section is edited.* Violates problem 7's byte-identical-outside-owned-spans invariant and introduces noisy diffs on untouched/ignored sections.
    - *Writing raw LLM strings verbatim without sanitization.* Risks leaked `///`/markdown fences, trailing spaces, mixed CRLF/LF, and `CS1570` malformed XML failures.

16. **Validating existing-documentation claim judgments, refactor silence, safe edits, and the contradiction verifier**
    Spike 14 validated missing-documentation generation, and also revealed that a cheap (`nano`) LLM critic suffered severe critique hallucination (18.5% fail precision). Before locking the V1 PRD, ReScribe must empirically validate its core maintenance loop on *already-documented* members: decomposing existing XML docs into claims (`Supported` / `Contradicted` / `Unverifiable`), keeping bug-copy rate low on faulty implementations (`F`), staying silent on behavior-preserving refactors (`P`), emitting safe typed element-ID edits without touching valid claims (problem 7), and testing whether problem 5's optional second-stage contradiction verifier actually improves precision or repeats Spike 14's cheap-judge failure mode. See [spike-16-existing-doc-maintenance-and-verifier.md](spike-16-existing-doc-maintenance-and-verifier.md).

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Supported by Spike 16 ([spike-16-decision-memo.md](spike-16-decision-memo.md)). Validates Problems 1, 4, 5, 7, and 8 on already-documented members, updates Problem 5, and seeds Problem 2's private evaluation suite.

    **Core idea (OLC):** *Run one `gpt-5.4-mini` claim-and-edit pass fed by Roslyn's deterministic structural findings, enforce the safe-edit boundary deterministically on element IDs, and drop the second-stage contradiction verifier from V1.*

    **Key empirical outcomes (20-case `R`/`P`/`F` + edge-case suite):**
    - **Single-pass V0 beats V1/V2 across the board:** 0.0% bug-copy rate (0/15, target ≤ 5%), 100.0% behavioral-finding precision (0 FPs across 32 clean/refactored/unverifiable cases, target ≥ 90%), 93.3% contradiction recall (14/15), 100.0% refactor silence on `P` (15/15, target ≥ 95%), and 100.0% unverifiable preservation (`U01`–`U02`).
    - **Second-stage verifier dropped from V1 (Problem 5 updated):** Both `gpt-5.4-nano` (V1) and `gpt-5.4-mini` (V2) verifiers eliminated 0 FPs while downgrading a real missing-null-check defect (`M06`) to `Unverifiable` (recall 93.3% → 86.7%, +1.0–1.1s latency, +16.4K tokens).
    - **Hard deterministic edit guard is load-bearing:** The guard blocked 20/20 bug-copying edit proposals on `F`, including one (`M06`) where the LLM misclassified removing a contradicted `<exception>` as `safe_structural`.
    - **Roslyn structural findings must feed the LLM packet:** Without deterministic structural findings in the prompt, the minimal-modification rule suppressed safe additive/rename edits (`0/3` on `S01`–`S03`). Feeding Roslyn's missing/orphaned `<param>` findings raised `S01`–`S03` to `3/3` (100%) with 100% Problem 7 post-edit gate pass (ignored `<remarks>` byte-identical) and 100% single-pass idempotence.

17. **Validating `.NET 11` `MSBuildWorkspace` `.slnx` loading, edge cases, and pre-commit hook latency**
    Problem 6 commits to rebuilding live Roslyn semantic context on every run and caching only LLM answers, while problem 10 commits to out-of-process `MSBuildWorkspace` + `Microsoft.Build.Locator` with `.slnx` as a first-class input on `.NET 11` (Roslyn 5.12+). Before locking the V1 PRD's discovery and workspace-loading contract, we must verify `.slnx` loading, multi-targeting, source generators, linked files, and missing-restore failure diagnostics in practice—and measure warm/cold load latency on realistic multi-project solutions to determine whether file-scoped pre-commit runs (`rescribe update src/Foo.cs`) can afford full-solution loading or should load only the owning `.csproj` plus transitive project references. See [spike-17-msbuild-workspace-slnx-latency.md](spike-17-msbuild-workspace-slnx-latency.md).

    ### Agreed approach (V1)

    **Status:** agreed 2026-12-05. Supported by Spike 17 ([spike-17-decision-memo.md](spike-17-decision-memo.md)). Refines problem 10 and [cli-specification.md](../cli-specification.md) §3; validates problem 6's live-Roslyn pre-commit latency floor.

    **Core idea (OLC):** *Drop `Microsoft.Build.Locator` (Roslyn 5.12's out-of-process `BuildHost` handles it), pre-check restore assets deterministically, and load only the owning project(s)' transitive closure via a single `BuildHost` for file-scoped runs.*

    **Key empirical decisions from Spike 17:**
    - **Owning-project-first with single-`BuildHost` subset `.slnx` (Strategy B+):** For file-scoped invocations (`rescribe update src/Foo.cs ...`), cheaply scan `.slnx`/`.sln` + `.csproj` XML (~6 ms, no MSBuild) to resolve owning `.csproj` files and catch linked-file ambiguity (E4). Open 1 owning project via `OpenProjectAsync`, or 2+ owning projects via a tiny temporary subset `.slnx` passed to `OpenSolutionAsync` (saving ~443 ms by avoiding a second `BuildHost` boot). Fall back to the full solution only if dynamic MSBuild `<Compile>` rules leave a file unmatched.
    - **Proven 100% semantic equivalence & flat scaling:** Strategy B/B+ produced byte-identical SHA-256 Problem 3 context packets for 20/20 members across 3 workloads on the 20-project solution while cutting warm median latency by 18–33% (`1.87–2.49 s` vs. `2.80–3.08 s`), lowering combined Peak RSS (`262–284 MB` vs. `299 MB`), and isolating broken sibling projects completely. Measured open latency follows `~550 ms + ~65 ms × N_loaded_projects`, meaning full-solution loading crosses the 4 s pre-commit UX cliff at ~35 projects while Strategy B+ stays flat at ~1.9–2.5 s across 50–100+ project solutions.
    - **Live Roslyn per-run confirmed viable for V1:** Cold and warm runs are nearly identical (ephemeral `BuildHost-netcore` per invocation), sitting comfortably under the 4 s UX risk threshold without a persistent dependency graph or background daemon (confirming problem 6).
    - **Mandatory Roslyn 5.12 / `.NET 11` implementation guards:**
      1. Omit `Microsoft.Build.Locator` from ReScribe's CLI `.csproj` (prevents `MSBL001`, saves ~12 ms).
      2. Always pre-check `obj/project.assets.json` across the transitive `<ProjectReference>` closure (`<1 ms`), because `DesignTimeBuild=true` suppresses `NETSDK1004` and emits zero `WorkspaceFailed` diagnostics when NuGet packages are unrestored.
      3. Never pass a global `TargetFramework` property to a multi-project solution (silently overrides single-targeted siblings); deduplicate multi-targeted `Project` entries by `Project.FilePath` selecting the highest TFM.
      4. Restrict `[GeneratedCode]` auto-generated exclusion to attributes whose `ApplicationSyntaxReference?.SyntaxTree == tree`, preventing false exclusion of hand-written `partial` types using `[JsonSerializable]` or `[GeneratedRegex]`.
      5. Pair `WorkspaceFailed` with actual target-project health checks so benign `.NET 11` SDK warnings (e.g., package-pruning notices mapped to `WorkspaceDiagnosticKind.Failure`) do not abort valid runs.
