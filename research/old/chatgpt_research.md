# Keeping C# XML Documentation Comments Up to Date with an LLM

## Executive summary

The strongest design is **not** “run an LLM over every XML comment and ask whether it looks right.” The evidence favors a layered system: use Roslyn and Git history to identify comments whose associated symbols or implementations have materially changed; use deterministic analyzers to eliminate structural problems; then ask an LLM only about the smaller set of cases where semantic consistency is genuinely uncertain. This is substantially more scalable, cheaper, more auditable, and likely more precise than treating the LLM as the primary parser or change detector. Roslyn already exposes syntax, symbols, semantic models, operation trees, analyzers, diagnostics, code fixes, and incremental IDE integration, while the C# compiler can validate several XML-documentation constructs such as parameter names and `cref` targets. citeturn698185search8turn698185search1turn457323search2

Existing C# tooling is good at **structural documentation correctness**, but comparatively weak at **semantic staleness**. StyleCop.Analyzers checks missing and malformed XML documentation, parameter/return/type-parameter correspondence, `inheritdoc` usage, duplicate text, and many formatting conventions; CommentSense similarly enforces completeness and documentation quality. GhostDoc is the notable commercial product that explicitly advertises detection of documentation that is out of sync with member signatures. None of these, based on their published feature sets, appears to perform general semantic reasoning of the form “this summary still compiles and has the right parameter names, but it describes the old behavior.” citeturn457323search1turn323293search1turn376164search1

Research on obsolete-comment detection is directly relevant. CUP² framed the problem as a two-stage pipeline—first decide whether a comment needs updating, then generate an update—and trained on more than four million code/comment-change samples. CoCC showed that change features, semantic code/comment relationships, and comment features together outperform any category alone; its random-forest configuration reached 92.1% precision, 78.9% recall, and F1 0.850 on its combined method/block task. citeturn132030search3turn945610view2 More recent LLM work strengthens the case: DocChecker reported 72.3% accuracy on code-comment inconsistency detection, while a GPT-3.5 study using a manually verified CUP²-derived test set reported 94.4% precision, 82.95% recall, and 88.30% F1 after fine-tuning. citeturn945610view3turn109407view0

That evidence should be interpreted cautiously. Most benchmark work is on Java-style method comments rather than C# XML documentation, several datasets infer inconsistency from historical co-change behavior, data quality has itself become a research issue, and automatic comment-generation metrics such as BLEU do not prove factual correctness. The cleanest implication is therefore **LLMs are promising classifiers and repair assistants, but should not be granted unconditional write authority**. citeturn109407view0turn132030search6

For a production C# tool, the recommended architecture is a **Roslyn-first, Git-aware, LLM-second pipeline**. On each changed member, construct a compact evidence package containing the previous and current signature, relevant body diff or semantic changes, current XML documentation, inherited/base/interface contracts, referenced symbols, and possibly nearby tests. First apply deterministic checks. Then perform an LLM classification pass that returns a structured verdict such as `consistent`, `stale`, `uncertain`, plus the exact claims believed to be contradicted. Only after a stale verdict should a second LLM pass propose a patch. This follows the detector/updater separation used successfully in prior research and allows detection and repair to be evaluated independently. citeturn132030search3turn132030search6

The most important product decision is to optimize for **precision before recall**. A false positive that repeatedly tells developers their correct documentation is wrong will quickly make the tool noisy enough to disable. For CI, an initial target around ≥90% precision on project-specific adjudicated examples is more valuable than maximizing recall. CoCC’s findings and the manually verified CUP² experiments show why project-specific validation and clean labels matter. citeturn945610view2turn109407view0

A staged rollout is preferable: start with PR annotations and non-blocking suggestions; collect accept/reject feedback; build a C# XML-specific benchmark from real repository history; then introduce blocking CI only for high-confidence categories such as signature contradictions, explicit behavioral contradictions, invalid `cref`, or stale parameter/return semantics. Automatic commits should be reserved for deterministic fixes or extremely high-confidence, low-semantic-risk changes.

## Existing tools and the current landscape

There is no obvious mature C# product that combines Roslyn-level semantic analysis, Git-aware stale-comment detection, general LLM reasoning, and safe automatic XML-comment repair. The existing ecosystem instead divides into static analyzers, documentation generators, IDE authoring tools, and research prototypes.

| Tool | Primary purpose | Staleness capability | Integration points | License / commercial model | Maturity assessment |
|---|---|---|---|---|---|
| **StyleCop.Analyzers** | C# style and documentation analysis | Structural consistency: missing docs, mismatched params/type params, invalid XML, `inheritdoc`, duplicate docs, return/value rules; not general semantic staleness | Roslyn analyzer, NuGet, IDE, build, `.editorconfig` | MIT | Very mature; active again in 2026, with thousands of commits and current releases. citeturn457323search1turn783266search6turn783266search2 |
| **CommentSense** | Dedicated C# XML-doc analyzer | Completeness/quality and explicit `inheritdoc`; no published general semantic-staleness model | Roslyn analyzer, NuGet, `.editorconfig`, compiler diagnostics | MIT | Newer and much smaller than StyleCop, but purpose-built and actively packaged. citeturn323293search1 |
| **DocumentationAnalyzers** | XML-documentation correctness/style | Static correctness and formatting; no semantic code/comment model | Roslyn analyzer, NuGet, code fixes | MIT | Historically useful but comparatively dormant; GitHub shows its last repository update in 2022 and releases remain beta. citeturn323293search0turn323293search2turn323293search3 |
| **GhostDoc Pro / Enterprise** | XML-doc authoring, maintenance, generated documentation | Explicitly identifies “out of sync” documentation and supports synchronization with member signatures; published material does not establish general LLM-style behavioral consistency detection | Visual Studio extension; higher editions add project/solution analysis and command-line/build integration | Proprietary commercial; Community edition has restricted eligibility | Long-running commercial product; probably the closest incumbent for maintenance workflows. citeturn376164search0turn376164search1turn783266search18turn783266search29 |
| **JetBrains ReSharper + AI Assistant** | IDE refactoring/documentation authoring | Can generate XML docs, add `inheritdoc`, copy base documentation, and reformat comments; current docs emphasize generation rather than stale semantic detection | ReSharper IDE actions and code cleanup | Proprietary | Mature IDE ecosystem; AI documentation feature exists, but it is primarily authoring assistance. citeturn457323search4turn457323search5turn457323search6 |
| **DocChecker** | Research system for code-comment inconsistency detection and repair | Yes: learned inconsistency detection plus comment generation | Python package / research model pipeline | Apache-2.0 | Research prototype, not C# or Roslyn-native; useful as architectural prior and benchmark baseline. citeturn783266search0turn945610view3 |
| **CoCC** | Research classifier for obsolete comments | Yes: explicitly predicts outdated comments using code/change/comment/relation features | Research implementation and released dataset | Open replication package | Academic prototype; evaluates Java and Python rather than C# XML-doc conventions. citeturn315494view2turn945610view2 |
| **CUP²** | Just-in-time obsolete-comment detection and update | Yes: detector followed by updater | Research pipeline over repository changes | Research artifact | Influential prior work; dataset scale exceeds four million code/comment-change samples. citeturn132030search3 |
| **DocFX** | Render .NET XML comments as API documentation | No stale detection; useful downstream validation/rendering | CLI/build, assemblies + XML docs, metadata pipeline | MIT | Mature .NET documentation pipeline. citeturn376164search5turn376164search6 |
| **Sandcastle Help File Builder** | Build API/reference documentation from assemblies and XML comments | No semantic stale detection; downstream publishing/validation | GUI, Visual Studio, MSBuild, CLI tooling | Project-specific open-source license | Very mature and still actively released; latest cited release is March 2026. citeturn376164search3turn783266search1 |

The main competitive gap is therefore quite specific: static analyzers know the **shape** of the API but generally not whether prose still describes its semantics; documentation generators consume whatever comments they receive; AI authoring tools generate prose but usually do not expose a rigorous stale-comment classifier. GhostDoc addresses signature synchronization explicitly, but its public descriptions emphasize structural/member synchronization rather than evidence-based behavioral contradiction detection. citeturn376164search1turn376164search2

That suggests a useful product positioning: **semantic change detection for documentation**, rather than another documentation generator.

## C# XML documentation and Roslyn constraints

Microsoft recommends documenting all publicly visible types and members and identifies `<summary>` as the minimum documentation element. The recommended XML vocabulary includes `<remarks>`, `<param>`, `<typeparam>`, `<returns>`, `<value>`, `<exception>`, `<example>`, `<see>`, `<seealso>`, `<paramref>`, `<typeparamref>`, `<include>`, and `<inheritdoc>`. The compiler validates selected XML structures; in particular, it resolves identifiers used by attributes such as `cref` and checks parameter references. citeturn457323search2

For a maintenance tool, these tags should not all be treated equally. `<param>`, `<typeparam>`, `<returns>`, `<value>`, and `<exception>` are unusually valuable because they are tied to API semantics that Roslyn can often partially verify. `<summary>` and `<remarks>` are broader and require semantic reasoning. `<example>` can be checked syntactically or potentially compiled if it contains extractable code, while `<see cref>` and `<seealso cref>` should generally be handled deterministically rather than by an LLM. Microsoft specifically recommends avoiding `cref` prefixes that prevent compiler validation and IDE refactoring support. citeturn457323search7turn457323search2

`<inheritdoc>` is particularly important for reducing maintenance burden. Microsoft recommends it as a way to avoid duplicated documentation and keep implementations synchronized with base/interface contracts. Visual Studio can display inherited documentation automatically for overrides and implementations, but that automatic IDE behavior does not necessarily populate the generated XML documentation file; for distributed public APIs, Microsoft recommends explicit `<inheritdoc>` or complete comments. citeturn457323search2

This creates a useful rule for an LLM-based maintainer: **prefer eliminating duplicated documentation with inheritance over rewriting duplicated prose**. If an override is semantically identical to its base member, suggesting `<inheritdoc/>` is safer than generating a nearly identical new paragraph.

Roslyn is a natural substrate for the tool. The compiler platform exposes parsed syntax, symbols, semantic models, operation trees, diagnostics, analyzers, and code fixes, and its IDE integration can surface warnings and suggested fixes directly while developers edit. citeturn698185search8turn698185search9 Roslyn also supports syntax-node, symbol, code-block, operation, semantic-model, compilation, and other analyzer actions. Its own guidance recommends `IOperation`/operation analysis for executable-code semantic analysis where practical. citeturn698185search1

A key architectural constraint is that **network LLM calls should not execute synchronously inside a normal interactive Roslyn analyzer callback**. Roslyn deliberately cancels analysis when the user continues typing, expensive semantic analyzers can be deprioritized, and analyzer execution is expected to be responsive. citeturn698185search15turn698185search11 The better division is:

```mermaid
flowchart LR
    A[Roslyn analyzer] --> B[Fast deterministic checks]
    A --> C[Create stable semantic fingerprint]
    C --> D[Local cache / queue]
    D --> E[Background or CI LLM service]
    E --> F[Staleness verdict]
    F --> G[IDE diagnostic / PR annotation]
    G --> H[Optional code fix or suggested patch]
```

The analyzer itself should compute cheap, deterministic information—symbol identity, API signature, XML structure, parameter names, control-flow/operation fingerprints, referenced members, changed syntax spans—and emit or retrieve cached results. Deeper LLM analysis belongs in a separate service, command-line tool, or CI stage.

## What empirical research says about stale comments

Research before current frontier LLMs already established that code/comment maintenance can be treated as a change-classification problem. CoCC collected examples from 22 open-source Java projects, labeled outdated versus non-outdated comments from repository histories, and combined code-change features, comment features, and code/comment relationship features. It also tested transfer to Python. citeturn315494view2

Its strongest combined random-forest result was 92.1% precision, 78.9% recall, and F1 0.850; code-only and relationship-only features were materially weaker than the combined feature set. Its most important factors included changes in semantic similarity, proportion of changed statements, method invocation changes, method renaming, return-type changes, and parameter renaming. citeturn945610view2 That is unusually relevant to a Roslyn design because many of those features can be obtained deterministically from syntax and semantic diffs before invoking an LLM.

CUP² formalized **just-in-time obsolete-comment detection and update** as two separate stages. Its dataset contained more than four million method-level code/comment-change samples. Its detector first decided whether a comment should change; only positive cases were passed to the updater. For samples predicted positive by its detector, generated comments exactly matched the historical ground truth in 41.8% of cases. citeturn132030search3 Exact textual match is an extremely strict repair metric, but the result also illustrates why detection and rewriting should be separate components.

DocChecker moved the problem toward pretrained code-language models. It jointly trains on code-text contrastive learning, binary classification, and comment generation; its evaluation used the Just-In-Time and CodeXGLUE datasets. The EACL 2024 paper reports 72.3% accuracy on inconsistency detection and BLEU-4 33.64 on generation, outperforming the tested GPT-3.5 and CodeLlama baselines in that setup. citeturn783266search0turn945610view3

A later study explicitly evaluated GPT-3.5 for stale-comment detection using a cleaned CUP²-derived dataset. The full test set contained 385,258 examples but only 7,359 positives; importantly, the researchers also used a manually verified balanced subset of 1,000 examples. They compared zero-shot, few-shot, and fine-tuned variants using precision, recall, and F1. citeturn109407view0 Fine-tuning substantially improved performance: on the verified subset it reached 94.4% precision, 82.95% recall, and 88.30% F1, versus an F1 of 73.6% for the strongest reported non-LLM comparison in that table. citeturn109407view0

That paper also explored software-quality impact. Using Apache project histories, GitCProc, SZZ-derived bug-introducing commits, and GPT-3.5 to classify comment consistency, it reported that inconsistent changes were associated with approximately 1.52× the odds of bug-introducing commits within a seven-day window and about 1.14× within a 14-day window. The authors explicitly note threats to validity from LLM misclassification and other temporal factors, so this should be treated as association rather than causal proof. citeturn315494view3turn109407view0

A separate NAACL 2024 study found that **incorrect documentation could substantially hurt an LLM’s code understanding, whereas missing or incomplete documentation had much less effect** in their experiments. citeturn109407view3 This finding supports a conservative maintenance philosophy: a confidently stale comment can be worse than no comment, and rewriting uncertain documentation automatically may be riskier than flagging it.

The literature has several limitations for this project. Most obsolete-comment datasets center on Java method comments rather than structured C# XML documentation. Historic co-change labels can confuse “developer happened to edit the prose” with “the prose objectively required editing.” Class imbalance can inflate apparently strong results, which is why the manually verified test set in the GPT study is particularly informative. Finally, reference-based generation metrics such as BLEU measure textual overlap and do not directly measure factual correctness, completeness, API-contract faithfulness, or hallucination. citeturn109407view0turn945610view3

## Architecture options and tradeoffs

The most promising production architecture is hybrid and incremental.

| Architecture | Strengths | Weaknesses | Best fit |
|---|---|---|---|
| **Pure Roslyn rules** | Fast, deterministic, cheap, IDE-native, explainable | Cannot reliably detect prose-level behavioral contradictions | Structural validation and first-stage filtering |
| **LLM on every documented symbol** | Simple mental model; highest theoretical semantic coverage | Expensive, noisy, slow, difficult to use interactively, repeats work constantly | Offline audits only |
| **Git-diff-triggered LLM** | Large reduction in calls; maps directly to stale-comment causality | Misses already-stale comments not touched by current diff | PR/CI maintenance |
| **Roslyn change classifier → LLM** | Best balance of precision, context quality, cost, and scalability | More engineering effort; two-stage tuning required | Recommended production design |
| **Local open-weight model** | Source never leaves controlled infrastructure; predictable marginal cost | GPU/ops burden; may underperform frontier APIs; model maintenance is yours | Regulated, air-gapped, or very high-volume environments |
| **Hosted frontier model** | Highest capability with little ML infrastructure | Per-token cost, external data processor, latency/rate limits | Most teams initially |
| **Local first-pass + hosted escalation** | Keeps most code local and reserves expensive model for ambiguity | More complex calibration and two inference stacks | Large/security-sensitive installations |

An open-weight code model is a realistic local option. For example, Qwen3-Coder-Next is published under Apache-2.0, is designed for coding-agent and local-development use, advertises a 256k context window, and uses a mixture-of-experts design with 3B active parameters out of 80B total. Those characteristics make local or private inference much more feasible than older dense frontier-scale code models, although performance on **your specific stale-comment benchmark** should determine selection. citeturn243248search2

Hosted APIs can reduce infrastructure burden and often provide native caching or batch economics. OpenAI’s API pricing explicitly distinguishes cached input from ordinary input, and Google’s paid Gemini APIs expose context caching and discounted batch processing. citeturn243248search0turn243248search1 Those mechanisms matter for this workload because large portions of the system prompt, documentation conventions, and project policy remain constant across analyses.

The recommended request unit is **one changed public contract or cohesive symbol group**, not an entire repository. A request might contain the current XML comment, old/new API signatures, semantic diff, relevant old/new implementation fragments, inherited/interface documentation, and selected related symbols. The model should not receive arbitrary repository context unless retrieval determines it is necessary.

A useful two-pass flow is:

```mermaid
flowchart TD
    A[Git diff / changed Roslyn symbols] --> B{Deterministic contradiction?}
    B -->|Yes| C[High-confidence diagnostic]
    B -->|No| D{Material semantic change?}
    D -->|No| E[Skip and cache]
    D -->|Yes| F[LLM detection pass]
    F -->|Consistent| E
    F -->|Uncertain| G[Low-severity review request]
    F -->|Stale| H[LLM repair pass]
    H --> I[Roslyn/XML validation]
    I --> J[Suggested patch]
    J --> K[Human accept / reject]
```

For change detection, hashes should be semantic rather than purely textual. Whitespace or local variable renaming usually should not invalidate a documentation result, whereas changes to return type, public parameters, exception behavior, invocation targets, branch conditions affecting externally visible behavior, or referenced symbols probably should. CoCC’s feature-importance findings support emphasizing these kinds of changes. citeturn945610view2

Caching should therefore key on something like:

`model-version + prompt-version + project-policy-version + symbol-semantic-fingerprint + normalized-doc-hash + relevant-dependency-fingerprints`.

This allows results to survive irrelevant formatting edits while forcing re-evaluation when semantics, documentation, model, or policy change.

Prompt design should separate **verification from rewriting**. The detector prompt should force the model to enumerate atomic documentation claims—e.g. “returns null when X,” “throws ArgumentException if Y,” “parameter z is measured in milliseconds”—then check each claim against supplied code evidence. It should be allowed to return “insufficient evidence.” Only a second prompt should rewrite the exact stale elements. This reduces the common failure mode where asking “is this stale; if so fix it” biases the model toward inventing a modification.

For model selection, do not optimize primarily for generic code benchmarks. Evaluate candidate models on a repository-specific staleness suite containing subtle C# cases: async behavior, nullable annotations, `ref`/`out`, overloaded members, inherited documentation, exceptions, deferred execution, enumeration semantics, cancellation tokens, units, ranges, thread-safety guarantees, side effects, and behavioral changes not visible in the signature.

Cost can be modeled more usefully than by tying the design to one vendor price:

\[
\text{Monthly LLM cost} \approx
N_{\text{candidate symbols}}
\times (1-\text{cache hit rate})
\times
(C_{\text{input}} + C_{\text{output}})
+
N_{\text{repairs}}\times C_{\text{repair}}
\]

The largest cost reduction will usually come from reducing \(N_{\text{candidate symbols}}\), not from shaving a few tokens off every prompt. That reinforces the Roslyn/Git prefilter strategy.

## Evaluation, safeguards, and Git workflows

The detector should be evaluated as a classifier first. Report **precision, recall, F1, and a confusion matrix**, with precision treated as the leading operational metric for CI. Because stale comments are likely much rarer than consistent comments, accuracy alone can be misleading; the CUP²-derived full test set cited above contained roughly 2% positives. citeturn109407view0 Precision-recall curves and area under the PR curve are therefore useful when tuning confidence thresholds.

A benchmark should contain at least three strata: obviously stale comments, subtly stale comments, and hard negatives where code changed significantly but the documentation remained correct. Hard negatives are particularly important: otherwise the system can learn the trivial but harmful rule “large code diff means stale comment.”

Repair quality needs separate metrics. BLEU, ROUGE, chrF, or embedding similarity can be retained for comparability with research, but they should not be the primary quality signal. DocChecker’s BLEU result illustrates the established research convention, while the broader literature shows that semantic consistency is the underlying objective. citeturn945610view3turn945610view2 Better production metrics include XML validity, compiler diagnostics after the patch, valid `cref` resolution, param/type-param coverage, preservation of unaffected documentation, minimal textual edit distance, factual-claim accuracy, completeness, and human reviewer acceptance rate.

Human evaluation should use blinded comparisons where possible. Reviewers can score factual correctness, completeness, relevance, clarity, and whether the proposed change is necessary. A particularly useful metric is **unnecessary-edit rate**: the percentage of suggested repairs where a reviewer believes the old comment was already correct.

Safeguards should be explicit. The LLM should never be treated as the source of truth for symbol existence, parameter lists, inheritance, return types, or `cref`; Roslyn should provide those. Generated XML should be reparsed and compiled before being offered. Existing unaffected tags should be preserved unless the detector has identified them as stale. Changes should carry provenance such as model version, prompt version, triggering code diff, confidence, and evidence spans. High-confidence deterministic diagnostics can block CI; LLM-only judgments should initially be suggestions.

The model should also be prevented from silently adding claims it cannot prove. In particular, new assertions about performance, thread safety, exceptions, nullability, complexity, security properties, timing guarantees, or external side effects should require direct code/test evidence or human approval.

Confidence calibration should be empirical rather than derived from the model saying “95% confident.” A better confidence score comes from held-out validation: map classifier logits, repeated-consistency results, or ensemble votes to observed precision on known examples. You can then define policy such as “auto-suggest above threshold A; non-blocking warning above B; suppress below B.”

Rate limiting belongs at both repository and provider levels. The queue should deduplicate identical symbol fingerprints, coalesce repeated pushes to the same PR, cap concurrent requests, and preferentially analyze public API changes before private/internal members.

For Git integration, a progressive workflow is safer than immediate automatic rewriting:

```mermaid
flowchart LR
    A[Developer changes code] --> B[Local Roslyn checks]
    B --> C[Commit / push]
    C --> D[CI computes changed symbols]
    D --> E[LLM stale-comment analysis]
    E --> F{Verdict}
    F -->|Consistent| G[No PR noise]
    F -->|Uncertain| H[Optional PR note]
    F -->|Stale| I[Inline PR suggestion]
    I --> J{Reviewer}
    J -->|Accept| K[Patch XML comment]
    J -->|Reject| L[Feedback / evaluation data]
    K --> M[Compile + analyzers + docs build]
```

A pre-commit hook should run only cheap deterministic analysis or cache hits. Network-dependent LLM checks are better placed in pre-push or CI because hooks that unpredictably block local commits are likely to be bypassed.

For PRs, annotate the exact XML element and explain the contradiction, for example: “`<returns>` states that `null` is returned when no item exists, but the changed implementation now throws `KeyNotFoundException` on that path.” This is much more reviewable than “documentation may be stale.”

Auto-fix should initially be restricted to mechanical transformations: renamed `<param>` targets, invalid `cref`, deleted parameters, obsolete `<returns>` on `void`, or converting appropriate overrides to `<inheritdoc/>`. Semantic prose should arrive as a suggested diff. This follows the separation already present in conventional Roslyn analyzers, where diagnostics and associated code fixes are distinct concepts. citeturn698185search9turn698185search5

A periodic full-repository audit remains useful because diff-triggered checking cannot discover stale documentation introduced before the tool was installed. Run that audit asynchronously in CI or on a schedule, but keep PR analysis incremental.

## Gaps, research opportunities, and recommended direction

The biggest research gap is a **high-quality C# XML-documentation staleness benchmark**. Existing influential datasets are dominated by Java method comments and ordinary text comments. C# adds structured semantics that can materially improve both detection and evaluation: `param`, `typeparam`, `returns`, `value`, `exception`, `cref`, `inheritdoc`, nullable reference types, interface implementation, overload resolution, and compiler-validated references. citeturn457323search2turn132030search3turn315494view2

A particularly promising benchmark construction strategy would mine C# Git histories for commits where a member and its XML documentation changed together, then create carefully validated negative and counterfactual examples. Historical co-change alone should not become the ground truth; a stratified human audit is necessary because a developer changing a comment does not imply the old comment was objectively wrong. The CUP² data-quality follow-up and manually verified subset used in subsequent work demonstrate why manual verification materially changes confidence in reported performance. citeturn109407view0

Another gap is **claim-level staleness detection**. Current research typically labels a whole comment pair as consistent or inconsistent. XML documentation is naturally decomposable: one `<param>` can be stale while the `<summary>` remains correct; one sentence in `<remarks>` may be contradicted while the rest is valid. Claim-level labels would enable smaller diffs, clearer explanations, better precision, and stronger human trust.

There is also a strong opportunity to combine static and learned evidence. SmartComment’s 2026 work in the smart-contract domain is an example of combining LLM reasoning with program analysis rather than relying solely on one or the other; it reported 79.9% precision across 1,000 real-world smart contracts while finding 203 valid inconsistencies. The domain differs, but the architectural lesson is relevant: executable/static evidence can constrain an LLM’s natural-language reasoning. citeturn132030search8

The project should therefore begin with a **hybrid Roslyn/Git research prototype rather than an LLM documentation generator**. First build symbol-level change extraction and deterministic XML checks. Second, create a labeled benchmark from real C# repositories. Third, evaluate several hosted and local code-capable models as binary/ternary detectors using exactly the same evidence package. Fourth, add repair generation only after the detector reaches acceptable precision. Fifth, ship initially as a CLI/CI PR reviewer, with the Roslyn analyzer acting as the fast local front end.

The core product principle should be: **detect first, explain second, repair third**. That structure is supported both by Roslyn’s diagnostic/code-fix model and by the obsolete-comment research literature, and it gives each stage an independently measurable failure mode. citeturn698185search9turn132030search3

The clearest opportunity is not to compete with GhostDoc, StyleCop, or ReSharper at initial comment generation. It is to make a guarantee those tools currently do not convincingly provide: **when the behavior of a C# API changes, identify exactly which documented claims may no longer be true, show the evidence, and propose the smallest reviewable XML-doc patch.**