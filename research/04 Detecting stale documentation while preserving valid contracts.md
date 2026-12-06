# ReScribe V1: Research Survey and Competitive Analysis for Documentation Consistency

## Decision summary

For a V1 whose routine operation should require little supervision, ReScribe should **not treat “code changed” as equivalent to “documentation should change.”** The strongest design is a **hybrid, evidence-gated pipeline**: deterministic C#/XML checks and a lightweight semantic snapshot establish cheap, high-confidence facts; structural or semantic change evidence decides whether a documented member deserves attention; an LLM is used only for the smaller set of cases where documentation meaning must be compared with code meaning, and `update` should make the smallest justified edit rather than regenerate the whole comment.

The central distinction is between three questions that existing work often conflates:

1. **Did the member change?** Textual or AST diffs answer this well, but say little about whether the documented contract changed. GumTree, for example, computes syntax-aware tree differences rather than ordinary line differences. citeturn965986search3turn965986search4
2. **Did the externally relevant contract change?** Snapshot tools such as Roslyn PublicApiAnalyzers and .NET ApiCompat are much closer to this question: the former stores declared public API signatures in `PublicAPI.Shipped.txt` / `PublicAPI.Unshipped.txt`, while ApiCompat compares assemblies or packages against a baseline and can perform strict equality checks. citeturn960519view5turn960519view6
3. **Does the documentation still truthfully describe the implementation or contract?** This requires semantic evidence. Research systems ranging from iComment and `@tComment` to upDoc, the Panthaplackel just-in-time detector, CUP², and DocChecker attack versions of this problem using program analysis, NLP, learned change models, or code-language models. citeturn663008search0turn663008search11turn960519view1turn960519view4

A key limitation applies to every approach: **intent is not observable from code alone.** A behavioral change that contradicts an old XML comment can be an intentional contract revision with stale documentation, or an accidental regression where the old documentation remains correct. iComment explicitly framed an inconsistency as potentially either a software bug or a bad comment, not as something the analyzer can intrinsically disambiguate. citeturn663008search0 ReScribe therefore should report *evidence*—“implementation now contradicts `<exception>`” or “return nullability changed”—rather than asserting “the comment is wrong” when the evidence does not establish which artifact is authoritative.

## Competitive landscape

The closest prior work separates naturally into **diff-driven**, **snapshot-driven**, and **semantic-consistency** approaches. The table distinguishes published findings from design inferences for ReScribe.

| Tool / approach | Mechanism | Published or documented evidence | Important limitations | Relevance to ReScribe V1 |
|---|---|---|---|---|
| **C# compiler XML-doc validation** | Current-snapshot structural validation. The compiler validates well-formed XML, verifies that `<param>` names exist, and resolves `cref` references. citeturn929852search7 | Microsoft documents compiler warnings for malformed XML, invalid parameter references and unresolved `cref`; generated XML is used by IntelliSense and documentation tooling. citeturn929852search7turn929852search6 | It does not establish that prose such as “returns a sorted collection” matches behavior; Microsoft also notes that the generated XML file does not itself contain complete type/member information. citeturn929852search7 | **Mandatory low-cost layer.** ReScribe should never spend an LLM call detecting facts Roslyn/compiler semantics can prove. |
| **Microsoft.CodeAnalysis.PublicApiAnalyzers** | **Snapshot** of declared public API in `PublicAPI.Shipped.txt` and `PublicAPI.Unshipped.txt`; diagnostics identify additions/removals and can track nullable annotations. citeturn960519view5turn854960search1 | Roslyn’s official analyzer documentation says the files are used to declare public APIs; nullable reference types can be encoded with `?`, `!`, and `~`. citeturn960519view5 | Captures API shape, not implementation semantics. A method can retain an identical signature while changing exceptions, ordering, normalization rules or side effects. | **Strong model for ReScribe’s own baseline format.** A compact per-member “documentation-relevant contract snapshot” can work without Git. |
| **Microsoft.DotNet.ApiCompat** | **Baseline comparison** of assemblies/packages; compatibility rules or strict equality mode identify API differences. citeturn960519view6 | .NET documentation states that a newer assembly can be checked against a baseline; strict mode treats even compatible API additions or assembly changes as differences. citeturn960519view6 | Binary/API compatibility is narrower than documentation consistency. Its documentation explicitly notes that source-compatible changes can still have runtime compatibility implications, illustrating that different notions of “same contract” exist. citeturn854960search5 | Useful as **high-confidence change evidence**, especially for public libraries, but insufficient as the documentation oracle. |
| **GumTree / AST differencing** | **Structural diff**: matches syntax trees and produces fine-grained edit scripts rather than line changes. citeturn965986search3turn965986search4 | GumTree’s project describes it as syntax-aware; its original work was published as *Fine-grained and Accurate Source Code Differencing* at ASE 2014. citeturn965986search1turn965986search3 | Syntax changes are not synonymous with behavioral changes. Large refactorings can create substantial edit scripts while preserving the documented contract. | Good **triage signal**, not an update trigger. For C#, Roslyn syntax/operation trees are a more natural implementation substrate than adding a Java-oriented diff stack. |
| **upDoc, SCAM 2020** | Maps Javadoc sentences to AST-derived method information using normalized text and similarity; planned/outlined change analysis combines AST diffs with mapped comment sentences. citeturn707877search20turn707877search23 | In its preliminary evaluation, 50 of 67 analyzed documentation changes increased similarity as expected; 10 produced no change and 7 unexpectedly decreased. The authors attribute the seven decreases to the prototype considering only method signatures. citeturn707877search21 | Prototype scope was narrow: method docs, Java, and principally signature-derived vocabulary. The paper itself reports cases that require method-body information. citeturn707877search21 | Supports **fact-level mapping** between specific documentation clauses and program elements. ReScribe should go beyond lexical similarity and bind XML elements to Roslyn facts. |
| **Panthaplackel et al., AAAI 2021** | **Diff-conditioned learned detector**: learns whether an existing comment becomes inconsistent as a result of a code change. citeturn960519view1 | The paper reports significant improvements over multiple baselines and demonstrates an end-to-end detector plus comment-update model. citeturn960519view1 | Requires old/new code change information by construction; the task is “became inconsistent,” which is different from detecting inconsistency in a single current snapshot. | Very relevant to `check` when a base revision exists. Less useful as the sole V1 mechanism because ReScribe must also operate without history. |
| **Panthaplackel et al., ACL 2020** | Generates **edits to the existing comment**, conditioned on the code change, rather than always regenerating prose. citeturn960519view2 | The model was trained on concurrent code/comment updates mined from open-source histories; automatic and human evaluations found it better than baselines at making comment edits. citeturn960519view2 | Training examples come from commits where both method and comment changed; that does not establish that every code change warrants a comment edit. | The **edit-existing-document** framing is important for low-churn `update`: preserve unaffected prose and XML structure. |
| **CUP / CUP², ASE 2020 / TSE 2023** | Two-stage **detect then update** architecture. CUP² first predicts whether a comment is obsolete, then generates an updated comment only for predicted positives. citeturn774003search11turn774003search7 | CUP was evaluated on more than 108K co-change samples and exactly matched developer updates in 16.7% of test samples; CUP² used a dataset exceeding four million samples and reports exact developer-comment matches for 41.8% of samples predicted positive by its detector. citeturn774003search11turn774003search7 | Java/method-header datasets and exact-match metrics do not directly measure whether generated documentation is semantically correct; developer-written text is only one acceptable wording. | Strong architectural precedent: **detection should gate generation**. V1 should not make LLM generation the detection mechanism and automatically write every proposed rewrite. |
| **iComment, SOSP 2007** | Extracts implicit rules from natural-language comments and checks them against code using NLP, statistical techniques and program analysis. citeturn663008search0 | Authors report 1,832 extracted rules at 90.8–100% accuracy and 60 inconsistencies in Linux, Mozilla, Wine and Apache, divided into 33 bugs and 27 bad comments; 19 had been confirmed at publication time. citeturn663008search0 | Domain-specific rule extraction; results do not imply general prose-level consistency checking. | Important conceptual precedent: compare **claims** with **facts**, and represent contradictions without assuming whether code or comment is authoritative. |
| **`@tComment`, ICST 2012** | Converts documentation claims about null values/exceptions into properties, then uses generated tests to check them dynamically. citeturn663008search11 | Evaluated on seven open-source projects; authors found 29 inconsistencies, reported 16, and stated that five had already been confirmed and fixed. citeturn663008search11 | Deliberately restricted to null-related behavior and exceptions; dynamic testing cannot prove absence of mismatches. | Excellent model for **high-value contract facts** such as nullability and documented exceptions. A later V1.x could augment static analysis with tests rather than asking the LLM to infer runtime behavior blindly. |
| **Jdoctor, ISSTA 2018** | Translates Javadoc into executable procedure specifications using pattern, lexical and semantic matching. citeturn663008search6 | Reported 92% precision and 83% recall for translating documentation into specifications, and used those specifications with Randoop test generation. citeturn663008search6 | Java/Javadoc and a constrained specification language; cannot translate arbitrary natural-language claims. | Suggests a valuable middle representation for ReScribe: extract machine-checkable facts from `<param>`, `<returns>`, `<exception>` and concise `<summary>` clauses before invoking an LLM. |
| **DocChecker, EACL 2024** | Code-language-model framework jointly trained for code/text contrast, binary inconsistency classification and text generation. citeturn539757search1turn960519view4 | Authors report 72.3% accuracy on their inconsistency-detection task and BLEU-4 33.64 for summarization, using Just-In-Time and CodeXGlue-derived evaluation scenarios. citeturn960519view4 | A benchmark classification score does not establish production precision for C# XML docs or safe unattended rewriting; BLEU measures textual overlap rather than contract truth. | Demonstrates that learned semantic comparison is viable, but argues for **LLM-as-semantic-judge behind deterministic evidence**, not LLM-only V1 behavior. |

Two gaps in public documentation are material. First, the Roslyn/API-compatibility tools document what they compare, but do **not** claim to distinguish an intended behavior change from a regression; treating them as intent detectors would be an inference beyond their documented scope. citeturn960519view5turn960519view6 Second, the learned comment-maintenance papers report benchmark behavior, but none of the cited results establishes a production guarantee that arbitrary generated prose is factually correct for C# XML documentation. The recommendation below therefore treats their reported numbers as evidence for architectures and signals, not as transferable V1 accuracy estimates. citeturn960519view1turn774003search7turn960519view4

## The three-change test

Consider the same documented C# member throughout:

```csharp
/// <summary>Returns the canonical key for <paramref name="input"/>.</summary>
/// <param name="input">A non-null key.</param>
/// <returns>The trimmed, lower-case key.</returns>
/// <exception cref="ArgumentNullException">
/// Thrown when <paramref name="input"/> is null.
/// </exception>
public static string Normalize(string input)
```

The three cases expose what each evidence source can and cannot tell ReScribe.

### Internal refactor

Suppose `Normalize` originally performs `Trim().ToLowerInvariant()` inline, and is changed to call a private helper or rewritten into an equivalent implementation. The source diff may be large and an AST differencer will legitimately report structural edits; GumTree-style differencing is designed to expose such source-tree changes. citeturn965986search3turn965986search4 But the public signature, nullability, documented exception condition and observable normalization behavior remain unchanged.

A signature snapshot therefore emits **no public-contract delta**. ApiCompat likewise has no reason to report an API difference if the assembly contract is unchanged. citeturn960519view6 A semantic consistency pass over the current implementation and XML comment should also still find the claims compatible. **Inference for ReScribe:** `check` should normally be silent and `update` should perform no edit, even though a Git diff says the method changed. This is the primary mechanism for suppressing needless documentation churn.

### Intentional contract revision

Now suppose the intended new contract is:

```csharp
public static string? Normalize(string? input)
```

and null input deliberately returns `null` rather than throwing. Nullable signature information is directly observable through Roslyn and is the kind of public-API fact Roslyn’s API snapshot machinery can record; PublicApiAnalyzers explicitly supports nullable public API annotations. citeturn960519view5 The existing `<param>`, `<returns>` and `<exception>` clauses are now contradicted by the new contract.

With history or a saved baseline, ReScribe gets unusually strong evidence: **signature delta + changed null handling + old documentation contradiction**. With no history, the current-snapshot contradiction is still detectable; the compiler can validate XML references and Roslyn supplies current symbols/semantic information through `SemanticModel`. citeturn854960search3turn929852search7

What ReScribe cannot establish from code alone is that this change was *intentional*. A matching new test, an explicit API-baseline acceptance, an updated nullable signature, a changed comment, or human-authored change metadata increases the evidence for intentional revision, but absence of such evidence does not prove regression. That epistemic boundary matches iComment’s observation that a code/comment inconsistency may represent either faulty code or faulty documentation. citeturn663008search0

### Accidental regression

Finally, keep the public signature unchanged but accidentally remove the null guard:

```csharp
public static string Normalize(string input)
{
    if (input is null)
        return ""; // unintended regression
    return input.Trim().ToLowerInvariant();
}
```

A public-signature snapshot sees **nothing**. PublicApiAnalyzers and ordinary ApiCompat are deliberately focused on API declarations/compatibility rather than this implementation-level behavioral change. citeturn854960search1turn960519view6 A source or AST diff sees the deleted throw and added return, but cannot determine whether this is a bug or a new intended contract.

This is where semantic checking matters. `@tComment` demonstrated the narrower version of precisely this idea: derive null/exception properties from documentation and test whether the implementation satisfies them. citeturn663008search11 iComment similarly treated natural-language rules and program behavior as two independent sources whose disagreement is worth reporting. citeturn663008search0

The observable pattern is therefore:

| Observation | Internal refactor | Intentional revision | Accidental regression |
|---|---:|---:|---:|
| Source/AST diff | Yes | Yes | Yes |
| Public signature / nullability delta | Usually no | Often yes | No |
| Existing doc contradicts current code | No | Yes until doc update | Yes |
| Matching documentation update | No need | Often yes | Usually no |
| Matching test/spec/baseline update | Usually no behavioral change | Strong evidence of intent | Often absent or failing |
| Can code alone prove intent? | No need to | **No** | **No** |

The last row is the design-critical one: **“stale documentation” and “regression against documentation” can be observationally identical in a single code snapshot.** ReScribe should preserve that ambiguity in its diagnostic model rather than force a binary stale/not-stale label.

## Operating without Git history

History is useful but should be an accelerator, not a prerequisite. The AAAI 2021 just-in-time detector and the ACL 2020 updater explicitly consume code changes or old/new versions, which makes them naturally dependent on some before-state. citeturn960519view1turn960519view2 ReScribe needs a second mode because source archives, generated worktrees, downloaded packages, coding-agent sandboxes and initial adoption on existing repositories may have no usable Git base.

A practical V1 can use three levels of evidence.

**Current-snapshot facts** require no baseline. Roslyn can identify symbols, types and referenced entities from a semantic model; the compiler already validates XML structure, parameter references and `cref`s. citeturn854960search3turn929852search7 ReScribe can add deterministic extraction of documentation-relevant facts: parameter names/types/nullability, return type/nullability, accessibility, generic constraints, declared attributes, explicitly thrown exception sites, obvious constant/range checks, and inheritance/`<inheritdoc>` relationships. The LLM then receives *the documented claims plus these extracted facts and a deliberately bounded body slice*, rather than an undifferentiated source file.

**ReScribe-owned snapshots** provide change information without Git. The precedent is PublicApiAnalyzers: a small checked-in textual representation becomes the baseline against which a future build is compared. citeturn960519view5 A `.rescribe/contracts.json` or similarly deterministic file could store, per symbol, only documentation-relevant facts and stable hashes—not full source. This means a source tree copied without `.git` can still distinguish “implementation refactored but contract fingerprint unchanged” from “documentation-relevant fact changed.”

**External baselines** can be opportunistic. If the project already uses PublicApiAnalyzers, a previously released assembly, NuGet package validation, or ApiCompat baseline, ReScribe can consume that evidence rather than inventing its own public-API history. .NET explicitly supports validating a newer version against a previous baseline assembly/package. citeturn854960search5turn854960search6

If **no baseline of any kind exists**, ReScribe can still identify present-day contradictions, but it should not claim that a comment “became stale,” because that is a temporal proposition for which it lacks evidence. The appropriate diagnostic is closer to `DOC_CONTRADICTION`: “documentation says null throws; current implementation appears to return an empty string.” Whether `update` should change the documentation should depend on confidence and policy; for ambiguous behavioral contradictions, unattended V1 should report rather than automatically rewrite.

## Measuring missed staleness and needless edits

Traditional text-generation metrics are not sufficient for ReScribe. CUP² reports exact matches against developer-written updates, and DocChecker reports BLEU for summarization, but multiple concise XML comments may be semantically equivalent while differing lexically. citeturn774003search7turn960519view4 The V1 evaluation should instead measure the two operational costs named in the design brief: **missed stale documentation** and **unnecessary documentation churn**.

A useful evaluation suite has one primary list of metrics:

- **Staleness recall:** of documentation clauses that genuinely became false after a change, the fraction `check` flags. Report this separately for summary claims, `<param>`, `<returns>`, `<exception>`, nullability, side effects and explicitly supported semantic categories. This is the main measure of missed staleness.
- **Finding precision:** among reported stale/contradictory clauses, the fraction adjudicated as real. This matters directly to “little supervision”; a high-recall tool that repeatedly alarms on harmless refactors will be disabled.
- **Needless-edit rate:** among members whose documented contract did not change, the fraction for which `update` modifies documentation. For routine automation this should be treated as a first-class failure, not cosmetic noise.
- **Minimality / retained-text ratio:** for a necessary edit, measure how much unaffected documentation is preserved. This directly tests the edit-in-place strategy motivated by the ACL 2020 comment-editing formulation. citeturn960519view2
- **Semantic update correctness:** human or oracle adjudication of whether the resulting documentation matches the post-change contract, independent of wording. Exact string match can be reported secondarily but should not be the acceptance criterion.
- **Idempotence:** after `update`, a second `check` + `update` on unchanged code should produce no findings and no diff. For an unattended CLI this is a product invariant, not merely a benchmark metric.
- **Refactor silence:** on behavior-preserving transformations, the percentage producing zero findings and zero edits. This isolates the failure mode that ordinary diff-triggered systems are most vulnerable to.
- **High-impact contradiction recall:** separately score exception conditions, nullability, returned-value semantics and other facts that materially affect callers. A missed comma or stylistic mismatch should not have equal weight to falsely documenting that a method cannot return null.

The benchmark should contain both **naturally mined cases and controlled mutations**. Mining reflects real developer distributions but inherits ambiguity about whether concurrent comment edits are truly necessary; Panthaplackel’s updater training data, for example, uses commits where code and comments changed together, while upDoc’s authors found that some candidate documentation changes were merely formatting changes or otherwise outside its target semantics. citeturn960519view2turn707877search21 Controlled mutations let ReScribe establish ground truth: rename a local, extract a private helper, change a parameter’s nullability, invert a guard, remove a throw, alter a boundary comparison, or change an output ordering rule while keeping everything else fixed.

## Recommended V1 and the experiment that could overturn it

The recommended architecture is **snapshot-assisted semantic checking with conservative, fact-scoped LLM editing**.

On every run, ReScribe should first let Roslyn establish symbol identity and deterministic XML/API facts. The current Roslyn API exposes semantic information through `SemanticModel`, and its syntax APIs can also compare syntax while ignoring trivia when that is useful for inexpensive normalization. citeturn854960search3turn854960search2 Next, compute a compact “documentation contract fingerprint” for each documented member: signature and nullability, parameter/return facts, relevant attributes and constraints, selected control-flow facts such as explicit throws/guards, and hashes or normalized representations of the remaining implementation regions. If a previous ReScribe snapshot exists, compare these fingerprints; if Git is available, its diff can additionally localize changed bodies, but Git should not define correctness.

`check` should use a tiered verdict. Deterministically false XML facts are high-confidence errors. Contract-fingerprint changes with a still-compatible comment need no finding. Fingerprint changes that touch facts asserted by the comment go to a semantic judge. Current-snapshot contradictions with no history are reported as contradictions rather than temporal “staleness.” Only findings above an update threshold should reach `update`, and the LLM should receive the particular XML clause, the old clause, relevant Roslyn facts and the smallest required code context. This follows the detect-then-update separation demonstrated by CUP² while retaining the edit-oriented rather than full-regeneration philosophy of Panthaplackel et al. citeturn774003search7turn960519view2

The **strongest alternative** is an LLM-first current-snapshot checker: for every documented member, present code plus XML documentation to a model and ask whether they agree, with no persistent snapshot and little deterministic gating. DocChecker provides evidence that learned code/comment consistency models can perform this task at useful benchmark accuracy. citeturn960519view4 This alternative is substantially simpler and handles history-free operation naturally. Its disadvantage is that every untouched member must repeatedly be semantically reconsidered, deterministic facts and speculative semantic judgments are mixed together, and there is no intrinsic mechanism to suppress rewrites after behavior-preserving refactors. Those are **inferences about the architectural trade-off**, not reported DocChecker results.

The small experiment that could change the recommendation is a **three-arm, blinded benchmark of roughly 150–300 C# member changes**, balanced among the three cases from this report: behavior-preserving refactors, intentional contract revisions, and regressions that contradict the old documentation. Include both signature-visible and signature-invisible contract changes. Run:

**A.** current documentation + post-change source only, using the LLM;  
**B.** old/new diff + documentation + LLM;  
**C.** ReScribe’s proposed deterministic contract fingerprint/snapshot + selectively invoked LLM.

Have reviewers label whether `check` should report, whether documentation or implementation is more likely to need correction, and the minimal acceptable XML edit. The decision statistic should be the pair **staleness recall at a fixed low needless-edit rate**, with a target such as comparing systems at ≤2–5% edits on behavior-preserving refactors, rather than overall accuracy. If arm A matches or exceeds arm C on stale-clause recall while staying within that low churn envelope and remaining idempotent, the persistent snapshot machinery is probably unnecessary for V1. If arm C materially reduces false findings and no-op rewrites while preserving recall, it validates the hybrid design.

On the present evidence, arm C is the better V1 bet: snapshot tools demonstrate that stable baselines can cheaply isolate meaningful API changes; comment-maintenance research repeatedly benefits from separating detection from updating; semantic-analysis work shows that some documentation claims can be converted into checkable program properties; and the literature also demonstrates that disagreement does not, by itself, reveal whether the comment or the code is at fault. citeturn960519view5turn774003search7turn663008search11turn663008search0 For a CLI expected to run routinely with little supervision, those properties favor **evidence-backed silence on refactors, precise reporting on contradictions, and minimal edits only when the evidence supports them**.