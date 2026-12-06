# ReScribe V1: Selective Automation, Abstention, and Review Policy for LLM-Maintained C# XML Documentation

## Decision summary

For ReScribe V1, the strongest design is **evidence-gated selective automation**: treat `check` and `update` as two views over the same classification policy, but make `update` strictly more conservative than `check`. ReScribe should auto-edit only when the intended documentation is supported by high-confidence, machine-observable evidence; it should report rather than rewrite when evidence conflicts, when an existing comment contains a credible behavioral guarantee that cannot be re-derived, or when semantic analysis fails. This is the same broad safety pattern seen in selective prediction—trade coverage for lower conditional error—and in mature code-analysis products, which separate “finding confidence” from the action taken on a finding. citeturn113469search0turn597595view2turn597595view3

The important V1 choice is **not** to expose an LLM-generated “83% confidence” and threshold on it. Neural and language-model probabilities are often miscalibrated; temperature scaling can repair calibration only when there is a representative labeled calibration set, while LLM self-evaluation works better than raw sequence likelihood but is still task-dependent. citeturn113469search2turn113469academia7turn438495view0 ReScribe instead has unusually strong symbolic evidence available from Roslyn and C#: resolved symbols, signatures, nullable annotations, compiler-recognized contract attributes, inheritance, XML structure, and existing documentation. Those are better V1 control inputs than a single opaque model score. C# itself exposes compiler-checked signals such as unresolved `cref` values, malformed XML, missing public XML comments, and nullable-flow contract attributes such as `NotNullWhen` and `MemberNotNull`. citeturn711413search6turn816392search18turn816392search21turn816392search2

A practical V1 therefore has four outcomes rather than merely “generate / do not generate”:

| Internal disposition | Meaning | `check` | `update` |
|---|---|---|---|
| **Safe** | Evidence is sufficient and non-conflicting | Report normal finding | Apply edit |
| **Review** | Likely fixable, but material ambiguity remains | Report actionable finding | Leave unchanged; explain ambiguity |
| **Preserve** | Existing text carries a credible guarantee that code does not prove false | Usually no finding unless structurally stale | Do not weaken or replace guarantee |
| **Analysis failed** | ReScribe cannot reliably establish the semantic facts | Report tool-analysis diagnostic | Never edit |

This mirrors a useful distinction in GitHub Copilot code review: the system can produce comments and suggested fixes without automatically turning every judgment into a merge-blocking decision; by default Copilot submits a “Comment” review rather than an approval or request-changes review. Current GitHub documentation also exposes severity and the review context that informed comments, while stronger auto-approval is separately configurable. citeturn597595view1

## What selective prediction and calibration imply for ReScribe

Selective prediction formalizes a model that may **abstain** on difficult inputs. Geifman and El-Yaniv’s 2017 formulation explicitly trades *coverage*—the fraction of cases on which the system acts—for lower *selective risk* on the cases it accepts; their method allows a desired error level to be set and rejects inputs as necessary. citeturn113469search0 For ReScribe, the direct analogue is:

\[
\text{coverage} =
\frac{\text{documentation findings automatically updated}}
{\text{documentation findings eligible for update}}
\]

and

\[
\text{update risk} =
\frac{\text{unsafe automatic updates}}
{\text{automatic updates applied}}.
\]

That framing is more useful than “accuracy” alone. A tool that gets 99% of all cases right but makes its worst mistakes specifically on the cases it auto-edits is dangerous; a selective system should push uncertain cases into abstention. Recent work on evaluation of selective systems similarly argues that the risk–coverage relationship matters, not just a fixed-threshold accuracy number. citeturn971311academia14

Calibration is related but distinct. Guo et al. define calibration as whether stated probabilities correspond to empirical correctness and show that modern neural networks can be poorly calibrated; their post-hoc temperature scaling is effective on many evaluated classification datasets. citeturn113469search2 This matters because an LLM saying “0.9” is not enough evidence that nine out of ten ReScribe edits with that score would really be safe. Kadavath et al. found that language models can meaningfully self-evaluate with quantities such as `P(True)` and `P(IK)`, but also reported that calibration of “I know” generalization degrades on new tasks. citeturn113469academia7 Ren et al. likewise found that reformulating open-ended generation as a self-evaluation task improved selective-generation ranking versus raw likelihood on TruthfulQA and TL;DR, including an explicit “None of the above” uncertainty option. citeturn438495view0

For free-form generation, disagreement between multiple plausible generations is another observable uncertainty signal. Semantic entropy groups generations by meaning rather than exact wording and was shown to detect confabulations across model families and domains; the corresponding approach requires multiple generations and semantic comparison, increasing runtime cost. citeturn113469search4turn971311search1 That signal is appealing for ReScribe because disagreement over *meaning* is exactly the dangerous case: “returns null if absent” versus “throws if absent” should trigger escalation even if both completions are fluent. The cost makes it better suited to a borderline second-stage check than to every symbol in a routine CLI pass. This last recommendation is an inference from the method’s computational structure, not a published ReScribe result. citeturn971311search0

Conformal methods offer a stronger alternative once ReScribe has labeled data. Conformal Language Modeling calibrates stopping and rejection rules so that generated candidate sets attain a user-selected coverage guarantee under its assumptions. citeturn438495view2 Selective Generation for Controllable Language Models uses textual entailment and conformal techniques to control false discoveries in generated content, while 2025’s CAP work learns context-adaptive abstention policies and reports gains over static conformal baselines on its evaluated tasks. citeturn438495view3turn405712search0 These approaches are scientifically attractive, but they require a correctness criterion and representative calibration data. ReScribe V1 probably does not yet possess either at the scale needed for a defensible statistical guarantee.

The resulting design principle is: **use model uncertainty to rank or break ties; use observable program evidence to authorize mutation**.

## Competitive and research landscape

The closest comparisons are not all documentation generators. Documentation generation products show how much automation users are accustomed to; static-analysis and AI-review products show how mature tools separate detection confidence, evidence, and enforcement.

| Tool / approach | Mechanism | Evidence or reported behavior | Limitations / undocumented behavior | Relevance to ReScribe |
|---|---|---|---|---|
| **Selective Classification — Geifman & El-Yaniv, NeurIPS 2017** | Reject low-confidence predictions to meet a target selective risk | Authors report controllable risk/coverage and, on one ImageNet experiment, 2% top-5 error with ~60% coverage at their stated confidence level. citeturn113469search0 | Classification, not free-form generation; assumes a usable scalar selection score. | Supplies the core V1 product metric: minimize unsafe-update risk subject to acceptable automation coverage. |
| **Calibration — Guo et al., ICML 2017** | Post-hoc calibration; temperature scaling | Modern neural nets were empirically miscalibrated; temperature scaling was effective across most evaluated datasets. citeturn113469search2 | Needs labeled calibration data and does not itself tell a generator whether a claim is semantically supported. | Strong argument against treating raw LLM probabilities as V1 policy. |
| **LM self-evaluation — Kadavath et al., 2022** | Model predicts correctness of its own answer (`P(True)`) or whether it knows (`P(IK)`) | Self-evaluation scaled and was useful, but `P(IK)` calibration transferred imperfectly across tasks. citeturn113469academia7 | Results came from specific research models/tasks; no guarantee for C# documentation. | Candidate secondary ambiguity signal; insufficient as sole edit gate. |
| **Self-Evaluation Improves Selective Generation — Ren et al., 2023** | Turn generation quality into a token-level self-assessment; allow explicit “none” response | Reported better selective-generation scores than likelihood-based measures on TruthfulQA and TL;DR. citeturn438495view0 | Workshop result; quality evaluator still comes from an LLM. | Suggests prompting the model to classify evidence sufficiency separately from drafting text. |
| **Semantic entropy — Farquhar et al., Nature 2024** | Sample several answers; cluster semantic equivalents; treat semantic disagreement as uncertainty | Reported hallucination/confabulation detection across tasks and models. citeturn113469search4 | Multiple generations and semantic comparison raise cost; no ReScribe-specific threshold exists. | Excellent escalation signal for rare borderline cases such as exceptions, side effects, ordering, or lifetime guarantees. |
| **Conformal Language Modeling — Quach et al., ICLR 2024** | Calibrated sampling/stopping and rejection rules | Provides statistical coverage guarantees for candidate-answer sets under stated assumptions and was evaluated on QA, summarization, and radiology reporting. citeturn438495view2 | Requires calibration examples and a notion of “high-quality” output; candidate sets are more complex than ReScribe’s single edit. | Strongest foundation for a later statistically calibrated V2 policy. |
| **GitHub Copilot code review — GitHub Docs, 2026** | AI review produces comments, severity, suggested changes; stronger approval behavior separately controlled | Default GitHub review is “Comment,” not “Approve” or “Request changes”; suggestions can then be applied or handed to the coding agent. Review metadata can expose severity and contextual inputs. citeturn597595view1 | The reviewed documentation does not publish the internal confidence threshold or exact abstention algorithm. | Strong product precedent for separating “finding” from “authority to mutate / approve.” |
| **CodeQL — current documentation** | Static queries carry declared precision (`low`, `medium`, `high`, `very-high`) plus severity | Precision is explicitly defined as the expected proportion of results that are true positives; query suites can include only high/very-high precision findings. citeturn597595view2turn711413search3 | Precision is query-level metadata, not case-specific probabilistic confidence; authors curate it. | Excellent precedent for discrete evidence tiers rather than pseudo-precise percentages. |
| **Semgrep Pro rules — current 2026 product docs** | Uses rule confidence and stronger analyses such as cross-file data flow; policy separately chooses monitor/comment/block | Semgrep says Pro rules aim to minimize false positives; policy behavior can be monitor, comment, or blocking, and fix/ignore rates are available for tuning policies. citeturn597595view3 | Exact per-finding confidence computation and thresholds are not documented in the reviewed public material. | Closest product analogue to ReScribe: confidence/evidence tier and enforcement action are separate axes. |
| **JetBrains AI Assistant 2026.3** | User invokes “Write documentation”; IDE sends selected project context to an LLM | Current docs state that AI Assistant can generate documentation for an item declaration, and that the Write Documentation prompt is customizable. citeturn597595view0turn677973search0 | The reviewed docs do not describe automatic contradiction detection, confidence scoring, or unattended bulk mutation policy. | Shows market familiarity with LLM-authored docs, but not with unattended maintenance; ReScribe needs stronger gating because its goal is routine autonomous use. |
| **C# compiler / XML documentation** | Compiler and Roslyn provide deterministic structural evidence | CS1591 reports undocumented public members when documentation output is enabled; malformed XML and invalid `cref` values can also produce diagnostics. `<inheritdoc>` is explicitly supported for inherited docs. citeturn711413search6turn816392search18turn816392search21turn816392search24 | The compiler largely checks structure and references, not whether natural-language behavioral claims are true. citeturn816392search17 | This is ReScribe’s strongest cheap evidence layer and should run before any LLM decision. |

The competitive pattern is consistent: **high-confidence tools reduce interruption by filtering before developer-facing enforcement**, while generative IDE features generally place the human at the application boundary. CodeQL makes precision a first-class metadata field; Semgrep exposes both confidence and workflow action; Copilot distinguishes advisory review from approval; JetBrains generates prose on explicit invocation. citeturn597595view2turn597595view3turn597595view1turn597595view0 No reviewed product documentation gives a compelling precedent for silently applying an LLM-generated behavioral guarantee simply because the model reports a high confidence value.

## Observable ambiguity signals and evidence hierarchy

ReScribe can do better than a general text-generation system because many documentation claims map onto machine-readable program facts. The C# compiler can resolve `cref` references and emits warnings for malformed XML; nullable annotations and attributes such as `NotNullWhen`, `NotNull`, and `MemberNotNull` explicitly communicate compiler-understood API contracts. citeturn816392search17turn816392search18turn816392search2 `<inheritdoc>` also provides a language-supported way to avoid rephrasing inherited contracts, reducing needless generation and divergence. citeturn816392search1turn816392search24

For V1, evidence should be stratified by what it can actually prove:

| Evidence class | Examples | Policy weight |
|---|---|---|
| **Hard structural evidence** | Symbol kind, accessibility, parameter names/types, return type, generic constraints, nullable state, overrides/interfaces, XML parseability, resolved `cref`, compiler-recognized attributes | May authorize automatic generation or correction of structural documentation |
| **Direct implementation evidence** | Explicit `throw`, simple return expression, forwarding call, deterministic branch, property backing field, straightforward side effect | May authorize concise behavioral wording only when path analysis is complete and unambiguous |
| **Corroborating evidence** | Existing tests, nearby call sites, base/interface docs, project conventions, multiple independent LLM generations agreeing | Raises confidence, but should normally not override contradictory hard evidence |
| **Existing credible guarantee** | Thread-safety statement, ordering guarantee, allocation/performance promise, ownership/lifetime semantics, compatibility promise, “never throws,” semantic units/ranges | Preserve unless hard evidence proves it false or a human explicitly authorizes weakening |
| **Ambiguity / failure evidence** | Unresolved symbols, source-generation gaps, dynamic/reflection-heavy behavior, partial analysis, contradictory branches, disagreement between existing docs and code, model disagreement | Forces review or analysis-failed disposition |

The distinction between “existing comment” and “credible guarantee” is important. A comment such as “Gets the user name” can safely be regenerated from `string Name { get; }`; “returns items in insertion order,” “thread-safe,” “does not allocate,” or “this value remains stable across process restarts” generally cannot be inferred from a signature. Rewriting such text merely because a new model prefers shorter prose creates a regression even if the replacement reads well. That classification is a proposed ReScribe policy, not a documented behavior of another tool.

Useful ambiguity signals for escalation should be observable and loggable:

- **Analysis completeness:** did Roslyn obtain a compilation and resolve every symbol needed for the claim?
- **Evidence conflict:** does code, an attribute, inherited documentation, or an existing comment disagree with another source?
- **Claim type:** is the proposed text merely structural, or does it introduce exceptions, ordering, side effects, mutability, threading, caching, timing, performance, ownership, units, security, or lifetime semantics?
- **Model disagreement:** when a borderline case is resampled, do generations disagree semantically? Semantic-entropy research gives a principled reason to treat disagreement in meaning as uncertainty rather than averaging it away. citeturn113469search4
- **Self-evaluation / “none” outcome:** a separate evaluator prompt may classify the evidence as insufficient; research by Ren et al. supports explicit uncertainty alternatives as more useful than relying only on generation likelihood. citeturn438495view0
- **Change magnitude:** deleting a claim is more dangerous than adding a missing `<summary>`; changing `<exception>`, `<returns>`, or `<remarks>` semantics deserves a higher evidence threshold than punctuation or redundancy removal.
- **Inheritance opportunity:** if `<inheritdoc/>` faithfully expresses the contract, prefer it to generating a parallel paraphrase. Microsoft’s guidance recommends explicit `<inheritdoc>` for inherited API documentation that must appear in generated XML output. citeturn816392search1

A good implementation detail is to make the policy output a **reason vector**, not just a confidence number—for example `ResolvedSymbol + SimpleBody + NoConflict + StructuralClaim`, or `ExistingGuarantee + BodyInsufficient`. That makes diagnostics stable even if the underlying LLM changes.

## V1 decision table and diagnostics

The requested four cases can be resolved with a conservative asymmetry: `check` should maximize useful detection; `update` should minimize harmful mutation.

| Situation | Observable evidence | `check` action | `update` action | Example actionable diagnostic |
|---|---|---|---|---|
| **Missing comment; evidence sufficient** | Public/documented target, semantic analysis succeeded; intended summary can be derived from signature and/or simple body; no conflicting inherited/existing contract | Report missing documentation | Generate concise XML comment | `RS1001: Missing XML documentation for FetchAsync(CancellationToken). Safe to generate from resolved signature and direct forwarding body.` |
| **Missing comment; evidence ambiguous** | Member is public but behavior includes unresolved call, dynamic behavior, multiple semantically distinct branches, or unclear exception/side-effect semantics | Report missing comment plus ambiguity | Do not edit; optionally generate a non-applied candidate only in verbose/debug mode | `RS1101: Documentation is missing, but behavior could not be summarized safely: return semantics depend on unresolved call Cache.ResolveAsync(). Add documentation manually or make analysis context available.` |
| **Contradictory evidence** | Existing docs say A; implementation/attribute/inherited contract strongly indicates B, or two high-quality sources disagree | Report contradiction at high prominence | Do not silently choose a side; preserve file | `RS2001: Existing <returns> says null is returned when absent, but the resolved implementation throws KeyNotFoundException on that path. Documentation was not changed.` |
| **Credible existing guarantee, no contradiction** | Existing text contains semantic promise not derivable from current code; no hard evidence disproves it | Normally no finding; optionally mark “preserved guarantee” in verbose output | Preserve verbatim or perform only structure-preserving edits around it | `RS3001: Preserved existing guarantee “callbacks are invoked in registration order”; current analysis cannot independently establish or refute ordering.` |
| **Credible guarantee clearly contradicted** | Strong compiler/implementation evidence proves existing guarantee stale | Report contradiction; identify exact evidence | Default: abstain rather than rewrite guarantee; an opt-in aggressive mode could update later | `RS2002: <remarks> states this method never throws, but an unconditional ArgumentNullException path is reachable for parameter 'value'. Existing guarantee requires review.` |
| **Analysis failed** | Compilation unavailable, syntax errors block semantic model, metadata reference missing, analyzer exception, timeout, source generator output unavailable | Emit tool diagnostic distinct from documentation findings | No edits to affected symbol/file; preferably no partial rewrite of that file | `RS9001: Semantic analysis failed for Widget.cs: metadata reference Contoso.Core could not be resolved. No documentation changes were applied to this file.` |

A useful exit-status policy follows the same distinction. `check` can return “findings present” for `RS1xxx` and `RS2xxx`, while `RS9xxx` should be a separate analysis-failure status so CI can distinguish “documentation needs work” from “ReScribe could not determine whether documentation needs work.” This is a design recommendation, not an external standard.

For `update`, **file-level atomicity** is preferable when analysis has failed: if ReScribe successfully understands 18 members in a file but fails on the nineteenth because the compilation model is incomplete, partially rewriting the first 18 can create a misleading impression that the file has been fully maintained. A less conservative implementation could use member-level atomicity, but the user-facing diagnostic should then explicitly state which members were skipped.

Diagnostics should contain four machine-readable fields in addition to prose: `code`, `symbol`, `disposition`, and `evidence`. A JSON-mode record might conceptually contain:

`RS2001 | MyStore.Get | review | [existing-doc, explicit-throw, contradiction]`

This is closer to CodeQL’s separation of finding metadata such as precision and severity than to a raw free-form LLM explanation. CodeQL explicitly treats precision and severity as separate properties, which is a useful precedent for ReScribe separating “how sure are we?” from “how important is this?” citeturn597595view2

## Measuring unsafe updates and unnecessary interruptions

The V1 evaluation should be built around **selective risk and human interruption**, not BLEU-style similarity or “percentage of comments generated.” The core benchmark needs independently reviewed examples in which the desired outcome is labeled at the *policy* level: safe to auto-update, review required, preserve, or analysis failed.

The primary safety metric should be:

\[
\textbf{Unsafe Update Rate (UUR)}
=
\frac{\text{automatic updates judged semantically unsafe}}
{\text{automatic updates applied}}.
\]

“Unsafe” should include invented guarantees, removal or weakening of a valid guarantee, incorrect exceptions or return semantics, incorrect nullability claims, false side-effect claims, and any edit that would materially mislead a caller or coding agent. Cosmetic verbosity or imperfect wording should be scored separately so stylistic disagreement does not dilute the safety signal.

The complementary automation metric is:

\[
\textbf{Automation Coverage}
=
\frac{\text{eligible findings ReScribe fixes automatically}}
{\text{all eligible findings}}.
\]

Plotting UUR against automation coverage produces the ReScribe analogue of a risk–coverage curve. Selective-prediction research specifically studies this trade-off, and recent methodological work cautions that one-number summaries can hide important threshold behavior; therefore the V1 report should show several operating points as well as a summary area metric. citeturn113469search0turn971311academia14

To quantify nuisance, measure:

\[
\textbf{Unnecessary Interruption Rate (UIR)}
=
\frac{\text{review/abstain cases independently judged safe to automate}}
{\text{cases independently judged safe to automate}}.
\]

This captures the failure mode most likely to make a conservative tool unpopular: asking a developer to review things that could safely have been fixed. It should be broken down by reason—`model-disagreement`, `existing-guarantee`, `unresolved-call`, `analysis-failure`, and so on—because reducing unnecessary interruptions usually means improving one evidence source rather than simply lowering a global threshold.

Two further metrics are valuable. **Contradiction escape rate** is the fraction of contradictory cases that ReScribe silently edits or accepts without surfacing the conflict; it should be driven toward zero. **Preservation error rate** is the fraction of credible existing guarantees that are weakened or removed without evidence proving them stale. Both are more directly aligned with ReScribe’s documentation-maintenance risk than generic text quality.

Calibration metrics such as reliability diagrams, Brier score, or expected calibration error are worth adding only if ReScribe later exposes a numeric confidence score. Calibration and selective ranking are not interchangeable: a model can rank risky cases well without its numerical probabilities being accurate, and vice versa. Guo et al. study probability calibration, whereas selective-classification work evaluates whether low-confidence cases can be rejected to reduce accepted-case risk. citeturn113469search2turn113469search0

Human evaluation should be blind to which policy produced the edit. For each case, reviewers should see the relevant source, original documentation, and candidate result and answer two separate questions: **“Is this edit semantically safe to apply without human review?”** and **“Is this documentation materially better?”** Collapsing those questions would encourage a fluent but risky rewrite policy.

## Recommendation, alternative, and experiment that could change it

The recommended V1 is a **deterministic evidence gate with explicit abstention**, with an LLM used to draft wording only after the gate has authorized the class of claims it may make. The gate should give automatic-update permission to low-ambiguity operations such as missing summaries derivable from resolved signatures, parameter/return structure, simple forwarding implementations, XML repair, and safe inheritance via `<inheritdoc/>`. It should withhold permission for contradictory evidence, behaviorally rich guarantees, incomplete semantic analysis, and claims whose truth depends on unresolved or dynamic behavior. The C# ecosystem already offers deterministic structural checks and contract annotations that make this feasible. citeturn711413search6turn816392search2turn816392search18turn816392search24

For borderline cases, add a **second-stage uncertainty probe**, not a universal confidence score. A practical form is: produce two or three independently sampled candidate factual summaries, normalize them into atomic claims, and escalate if the candidates disagree on semantics such as nullability, exceptions, side effects, ordering, or state changes. Semantic-uncertainty research provides evidence that disagreement in meaning is informative for hallucination detection, although its published results are not specific to program documentation. citeturn113469search4 A cheaper alternative is one separate self-evaluation call with an explicit `SUPPORTED / AMBIGUOUS / CONTRADICTED` outcome; Ren et al.’s work supports the general pattern of explicit self-evaluation and an uncertainty option over raw generation likelihood. citeturn438495view0

The strongest alternative is **calibrated selective generation**: learn a scalar risk score from features such as model self-evaluation, semantic disagreement, claim class, source-analysis completeness, and evidence conflicts, then calibrate the accept/abstain threshold on a labeled ReScribe corpus. With enough representative examples, conformal or risk-control methods could provide a much more principled relationship between automatic-update coverage and an empirically bounded unsafe-update rate. Conformal Language Modeling and later abstention work show how such guarantees can be constructed for generative systems under explicit assumptions. citeturn438495view2turn405712search0 This alternative is more sophisticated and may ultimately deliver higher coverage, but adopting it in V1 before ReScribe has a trustworthy labeled corpus would create statistical-looking confidence without a sound calibration base.

A small experiment could reverse the recommendation. Build a benchmark of roughly **400–600 real C# documentation cases**, deliberately oversampling difficult categories: missing comments, stale exception docs, nullable-contract changes, inherited members, wrappers, dynamic/reflection-heavy code, thread-safety or ordering guarantees, and projects with broken semantic analysis. Have two reviewers independently label whether an edit is safe for unattended application and adjudicate disagreements. Then compare three policies on exactly the same cases:

1. deterministic evidence gate;
2. evidence gate plus a single LLM self-evaluation score;
3. evidence gate plus semantic-disagreement/self-consistency score, calibrated on one split and evaluated on a held-out repository-level split.

The decision criterion should be predeclared. A sensible V1 bar would be that the more complex policy must achieve a **material increase in automation coverage without a statistically credible increase in unsafe-update rate**, and must reduce rather than merely redistribute unnecessary interruptions. If a calibrated self-evaluation or semantic-disagreement policy substantially increases safe coverage while preserving the deterministic gate’s safety envelope on held-out repositories, then the strongest alternative becomes the better V1. If not, the simpler gate is preferable because its behavior is inspectable, its diagnostics are actionable, and its failure modes map directly to evidence developers can understand.

That recommendation also aligns with current tool practice: CodeQL and Semgrep expose discrete confidence/precision concepts and let policy decide whether to surface or block; GitHub Copilot separates advisory review from stronger approval authority; JetBrains’ documentation generation remains an explicitly invoked generation action rather than an undocumented autonomous rewrite policy. citeturn597595view2turn597595view3turn597595view1turn597595view0 For a routine, low-supervision ReScribe workflow, the key V1 innovation should therefore be **not better-sounding confidence, but a transparent rule for when the tool is allowed to change the source at all**.