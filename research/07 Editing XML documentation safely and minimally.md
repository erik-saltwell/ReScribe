# ReScribe V1: Safe LLM-Assisted Maintenance of C# XML Documentation

## Executive assessment

For ReScribe V1, the strongest architecture is **model-generated documentation intent plus a Roslyn-backed deterministic editor**, rather than giving the model direct ownership of source-file patches. Roslyn already gives ReScribe the primitives it needs for precise ownership: C# documentation comments are structured trivia attached to syntax tokens; the syntax tree is full-fidelity and round-trippable; malformed constructs remain represented through diagnostics, missing tokens, and skipped text rather than disappearing. citeturn253643search0turn253643search1turn196636search3

The important design consequence is that ReScribe does not need to choose between “let the LLM rewrite the comment” and “write a complete XML formatter.” A better split is narrower: the model decides **what prose or documentation fact should change**; deterministic code decides **which declaration and XML element ReScribe owns, whether the proposed edit is still applicable, exactly which source span may change, and whether the resulting file satisfies preservation invariants**. That resembles the separation seen in Aider’s architect/editor mode and Agentless’s localization/repair/validation pipeline, but ReScribe can make the editor substantially more constrained because its target language is just C# documentation trivia rather than arbitrary source code. citeturn975013search0turn793639academia7

The V1 recommendation is therefore:

**Use Roslyn to locate and parse documentation trivia, send the model a normalized but provenance-preserving representation of only the owned documentation units, have the model return typed edit operations rather than source text, apply those operations with a deterministic text/tree editor, and reject the update unless source outside the owned spans is byte-identical, non-documentation syntax and directives are unchanged, the resulting documentation parses as expected, and a second ReScribe pass produces no further edits.**

This favors reliability and unattended operation over maximum model freedom. It also directly supports the semantic difference between `check` and `update`: `check` can tolerate ambiguity and report it, while `update` should require a substantially stronger proof of safe applicability.

## What Roslyn actually guarantees

Roslyn’s syntax model is unusually favorable to this problem. Ordinary comments, whitespace, directives, and documentation comments are represented as *trivia* rather than ordinary child syntax nodes, but Roslyn retains them specifically to preserve source fidelity. Documentation comments are structured trivia: calling `GetStructure()` yields a `DocumentationCommentTriviaSyntax`, whose `Content` contains XML syntax nodes. citeturn253643search0turn253643search1turn253643search2

That gives ReScribe three useful edit granularities.

At the broadest level, ReScribe can replace an entire documentation trivia block. This is straightforward but has a large preservation surface: whitespace, ignored tags, line wrapping, custom XML elements, and inline markup all become the model/editor’s responsibility. At the narrowest level, it can replace an exact source span corresponding to one XML node or a text token inside one node. Between those sits a structured-tree edit: replace or remove a particular `XmlElementSyntax` or `XmlEmptyElementSyntax` while retaining surrounding nodes and trivia.

Roslyn’s full-fidelity property is important but easy to overstate. A parsed tree can round-trip to the original source, including malformed source, because skipped text and missing constructs are represented in the syntax model. That does **not** mean that arbitrary transformations automatically preserve surrounding text; preservation comes from limiting which nodes or spans are replaced. citeturn196636search3

Malformed documentation is also visible to ReScribe. `DocumentationCommentTriviaSyntax` inherits `ContainsDiagnostics`; structured trivia can expose diagnostics on itself or descendants, and Roslyn’s `DocumentationMode` explicitly distinguishes no parsing, parsing without diagnostics, and parsing with diagnostics. The compiler reports CS1570 for badly formed documentation XML. citeturn196636search2turn196636search8turn196636search6turn741396search6 The compiler’s own documentation-processing path treats parse failure conservatively: when documentation XML for a symbol has a parse error, it can abandon further XML processing for that symbol and emit an “XML ignored” result rather than attempting to infer the intended structure. citeturn196636search4 That behavior is a useful precedent for ReScribe’s safe-failure policy.

Roslyn’s editing APIs provide useful machinery but not a preservation theorem. `SyntaxEditor` and `DocumentEditor` support targeted node replacement, insertion, deletion, and tracking, while explicitly defining ordering constraints when edits affect parents and children. citeturn741396search4turn741396search5 For ReScribe, those APIs are appropriate when the existing documentation is structurally sound. For malformed documentation, direct `SourceText` edits against validated exact spans are often easier to reason about because a recovering XML syntax tree can contain missing or skipped constructs whose structural boundaries do not correspond to the author’s likely intent.

Formatter use should be deliberately narrow. Roslyn’s `Formatter` formats whitespace for documents, spans, or annotated nodes; formatter annotations allow callers to restrict the requested formatting region, and elastic trivia is explicitly intended to be replaced during formatting. citeturn741396search0turn741396search1turn741396search2turn741396search3 However, “format only this span” is not equivalent to “no bytes outside my logical documentation edit will change.” `dotnet format`, which is built around Roslyn formatting/analyzer infrastructure, applies EditorConfig preferences and its whitespace mode intentionally changes whitespace. citeturn558384search2turn558384search5 ReScribe should therefore avoid running a whole-document formatter after documentation edits. The safe default is to synthesize indentation and `///` prefixes from the existing comment and, if Roslyn formatting is used at all, constrain it to freshly constructed nodes and still enforce a post-edit byte-preservation check.

One subtle ownership issue comes from trivia attachment. Roslyn generally associates trivia on the same line with the preceding token and trivia on subsequent lines with the following token. citeturn253643search0 ReScribe should not infer documentation ownership merely from `LeadingTrivia` membership. It should require that a documentation trivia block is the documentation associated with the declaration under Roslyn’s declaration/symbol model and record the declaration identity and source version before editing.

## Competitive and research landscape

The closest precedents divide into two families: syntax-aware .NET transformations, which give strong localization but do not solve prose generation, and LLM patch systems, which optimize model reliability by narrowing the edit interface.

| Tool or published approach | Mechanism | Evidence | Limitations / preservation properties | Relevance to ReScribe |
|---|---|---|---|---|
| **Roslyn structured documentation trivia** | XML doc comments are structured `SyntaxTrivia`; `DocumentationCommentTriviaSyntax.Content` exposes XML syntax while the complete syntax tree retains original trivia and malformed-source recovery. | Microsoft’s syntax-model documentation and Roslyn source/API docs. citeturn253643search0turn253643search1turn253643search2turn196636search3 | Full-fidelity parsing does not guarantee a transformation is minimal. Recovery trees for malformed XML may contain diagnostics, missing constructs, or skipped text. | Best foundation for declaration ownership, XML-node localization, diagnostic detection, and preservation checks. |
| **Roslyn `SyntaxEditor` / `DocumentEditor`** | Accumulates targeted node operations against an original tree; supports replacement, insertion, removal and tracking. | Official API documentation, current API surface. citeturn741396search4turn741396search5 | Parent/child edit ordering matters; replacing a node can still recreate more text than desired. No built-in guarantee that non-owned source bytes remain identical. | Suitable deterministic executor for well-formed doc-comment nodes, provided ReScribe independently verifies the resulting diff. |
| **Roslyn Formatter / `dotnet format`** | Formats whitespace globally, over spans, or over annotated syntax; uses workspace/EditorConfig formatting options. | Official formatter and `dotnet format` documentation; `dotnet format` is part of the SDK tooling. citeturn741396search0turn741396search1turn558384search2turn558384search5 | Formatting is intentionally allowed to rewrite whitespace. Elastic trivia is specifically non-preserving under formatting. citeturn741396search3 | Good as an optional constructor cleanup step, poor as the primary preservation mechanism. ReScribe should not equate “formatter-scoped” with “unchanged outside docs.” |
| **C# compiler XML-doc validation** | Checks well-formedness, `cref`, parameter names and other recognized documentation constructs when documentation processing is enabled; malformed XML can yield CS1570. | C# language/reference documentation and compiler source. citeturn741396search6turn741396search7turn741396search9turn196636search4 | Compiler validation answers whether documentation is acceptable to C#, not whether it is concise, non-redundant, or semantically accurate. | Ideal deterministic postcondition. Do not ask a model to decide whether XML is syntactically valid when the compiler already can. |
| **StyleCopAnalyzers documentation rules** | Static analyzers detect missing, empty, mismatched, duplicated and stylistically malformed documentation. SA1625, for example, addresses duplicated XML documentation entries. | StyleCopAnalyzers rule catalog and rule documentation. citeturn558384search1turn558384search0 | Rules are primarily syntactic/style policies; they do not determine whether two differently worded exception descriptions are semantically redundant or whether prose is useful to an agent. | Useful competitor/baseline for `check`; demonstrates that deterministic checks should own anything mechanically decidable. |
| **Aider `diff`, `udiff`, architect/editor** | Models return whole files or search/replace-like hunks; architect mode separates reasoning from an editor model. Aider’s custom unified-diff application treats hunks approximately as search/replace rather than trusting line offsets. | Aider documentation/source. citeturn975013search0turn975013search5 | Still asks a model to reproduce exact surrounding text; matching heuristics deliberately accept some variation. Preservation is practical rather than formally scoped to AST ownership. | Strong evidence for separating semantic planning from mechanical editing; ReScribe can go further by replacing fuzzy patch application with Roslyn-owned targets. |
| **Exact search/replace editors in SWE-agent / Agentless-family tooling** | `old_str` must match exactly and uniquely; ambiguous or missing matches reject the edit. The SWE-agent implementation counts occurrences and fails rather than guessing. citeturn793639search5turn793639search6 | Open-source implementation. Agentless uses localization, repair and validation rather than unconstrained autonomous editing. citeturn793639academia7turn793639search0 | String identity is safer than line-number patches but has no semantic notion of declaration ownership and can be brittle after concurrent edits. | Best simple alternative if Roslyn structural mutation proves too complex. Exactly-once matching is worth retaining as a secondary guard even in a Roslyn design. |
| **Coeditor, ICLR 2024** | Fine-tuned code editor predicts line diffs using repository context selected with static analysis. | On its reported single-round benchmark, exact-match rose from 34.7 to 60.4 versus compared baselines. citeturn975013search4turn975013search8 | Python/edit-history task differs substantially from documentation maintenance; exact-match accuracy is a model metric, not a source-preservation guarantee. | Supports using structural context and edit-centric representations rather than whole-file regeneration. |
| **SWE-agent, 2024** | Gives the model a purpose-built agent-computer interface for navigation, editing and execution rather than only asking it to emit a patch. | Authors reported 12.5% pass@1 on SWE-bench and 87.7% on HumanEvalFix in the 2024 paper. citeturn975013search3 | Benchmarks cover general software repair, where model autonomy is more valuable than in narrow XML-doc maintenance. | Main lesson is interface design: a constrained operation vocabulary can materially affect model behavior. |
| **Agentless, 2024** | Hierarchical localization → multiple candidate repairs → syntax/test filtering and reranking; avoids a fully autonomous agent loop. | The paper reports 32.0% on its SWE-bench Lite evaluation and emphasizes low-cost, interpretable repair. citeturn793639academia7 | Results concern arbitrary bug fixing and depend on benchmark methodology; they do not directly measure documentation preservation. | Particularly relevant architecture: deterministic localization and validation can surround stochastic generation. |
| **BlockDiff / FuncDiff / AdaEdit, 2026** | Uses syntactically coherent block/function replacement formats and allows the model to choose between structured diffs and full generation. | The April 2026 paper reports comparable accuracy to full-code generation with more than 30% latency/cost reduction on its evaluated long-code editing tasks. citeturn975013academia9 | Results concern learned code editing and do not establish guarantees for source trivia; the approach deliberately permits much larger edit units than ReScribe needs. | Reinforces a V1 principle: choose an edit unit aligned with syntactic structure, not arbitrary diff hunks. For ReScribe that unit should usually be an XML documentation element or its prose content. |

A recurring pattern across these systems is that **models become easier to supervise when patch expression is simpler and the harness rejects uncertainty instead of resolving it heuristically**. Aider explicitly supports multiple edit formats because model reliability varies with representation; SWE-agent’s exact-replace tool rejects zero- or multiple-match edits; Agentless separates localization from patch generation and filtering. citeturn975013search0turn793639search6turn793639academia7

ReScribe has a material advantage over all three: unlike general code-editing tools, it can determine the legal edit region before invoking the model.

## Edit granularity, ownership, and preservation

For V1, an edit should have an explicit ownership tuple such as:

`(document version/hash, declaration identity, documentation-trivia span, element identity, original element hash)`

The declaration identity should come from Roslyn syntax/symbol information rather than a line number. The documentation span should be captured from the current parsed tree. The element identity can be semantic where possible—e.g. `exception` plus normalized `cref`, `param` plus `name`, the single `summary`, or an ordinal only when no meaningful key exists. The original element hash makes an update compare-and-swap-like: if another process changed that XML after analysis, `update` refuses to apply the stale proposal.

This is my design inference, not a documented Roslyn pattern. Roslyn supplies syntax spans, nodes, symbols and source text; the composite ownership protocol would be ReScribe’s own safety layer. It is motivated by the same principle as exact unique search/replace, where the editor refuses to guess when its precondition no longer holds. citeturn793639search6

The preferred edit unit should be **the smallest complete XML construct whose semantic meaning the model is changing**. Removing one duplicate `<exception>` should remove that element and the exterior doc-comment trivia necessary to avoid a blank `///` line. Rewriting a summary sentence should generally replace only the summary’s text-bearing content. ReScribe should not replace an entire documentation block simply because the model returned a better summary.

Inline markup needs special treatment. `<see>`, `<paramref>`, `<typeparamref>`, `<c>`, and similar constructs carry meaning that is partly structural; the compiler checks `cref` references and recognized parameter relationships. citeturn741396search7turn741396search10 Instead of serializing such a summary to plain text and hoping the model recreates tags correctly, ReScribe can expose them as immutable placeholders:

`Opens {REF0} and reads from {PARAM0}.`

with an accompanying mapping such as `{REF0} = <see cref="Stream"/>`. The model may rearrange or remove placeholders only under an explicit operation contract; the deterministic layer restores the original nodes. This placeholder scheme is a proposed ReScribe mechanism, not Roslyn functionality. It sharply reduces accidental changes to `cref` spelling, tag style, custom attributes, and existing inline whitespace.

“Untouched content” should mean **byte-for-byte untouched**, not AST-equivalent. That distinction matters for documentation tools because developers notice comment wrapping, blank lines, alignment and line endings even when the compiler does not. The safest verification is to build the accepted edit spans against the original `SourceText`, apply replacements, and prove that the new text consists exactly of unchanged original slices plus the approved replacement slices. This is stronger than reparsing both versions and comparing trees.

Executable-token preservation should then be a second, independent check. Reparse both versions with identical parse options and compare every non-documentation C# token’s raw kind and source text in order. However, tokens alone are insufficient because C# preprocessor directives are structured trivia and can change which tokens are active; therefore compare all non-documentation directives/trivia that can alter compilation as well. Roslyn documents both directives and documentation comments as trivia, so an implementation that simply discards all trivia during equivalence checking would miss this class of change. citeturn253643search0turn196636search1

A useful V1 acceptance sequence is: validate ownership and stale hashes; apply only approved spans; reparse with `DocumentationMode.Diagnose`; reject new syntax/XML diagnostics in edited documentation; prove unchanged bytes outside owned spans; prove non-documentation tokens and compilation-affecting trivia are unchanged; optionally compile the affected project if available; run ReScribe’s analysis again and require no further edit.

That last condition is idempotence. It is especially valuable for an unattended documentation maintainer because stylistic oscillation is a common stochastic failure mode: one pass shortens a sentence, the next expands it, or two equivalent XML forms alternate. `update(update(x)) == update(x)` should be a release criterion on the fixture corpus, not merely an aspiration.

## Edge-case walkthrough: duplicate exceptions, ignored remarks, references, and broken XML

Consider a method whose documentation is conceptually:

```csharp
/// <summary>
/// Opens <see cref="Stream"/> for <paramref name="path"/>.
/// </summary>
/// <remarks>
/// Legacy operational note that ReScribe is configured to ignore.
/// </remarks>
/// <exception cref="IOException">
/// Thrown when the file cannot be opened.
/// </exception>
/// <exception cref="IOException">
/// Thrown if opening the file fails.
/// </exception>
public Stream Open(string path) { ... }
```

C# explicitly supports `<exception cref="member">…</exception>`, and the compiler checks the exception reference. citeturn741396search10 StyleCop’s documentation family also demonstrates that duplicate documentation is deterministically detectable in at least some forms: SA1625 is “ElementDocumentationMustNotBeDuplicated.” citeturn558384search1

ReScribe should first make a deterministic observation: there are two sibling exception elements with the same resolved or normalized `cref`. Whether they are *semantically redundant* may need the model; whether they are two distinct XML nodes adjacent to an ignored `<remarks>` does not.

The model should receive only the two exception descriptions plus enough declaration context to judge their equivalence. It should not receive edit authority over the `<remarks>` or the inline `<see>` / `<paramref>` nodes. A suitable result is a typed decision such as “merge duplicate exception entries for this `cref`; retain description A” or “replace descriptions with canonical prose X.” The editor then removes one `XmlElementSyntax` and its associated exterior-line trivia, leaving the remarks and summary source slices untouched.

This is preferable to asking the model for a replacement block. With a block rewrite, it can easily drop `<remarks>`, turn `<see cref="Stream"/>` into the literal word “Stream,” normalize indentation, or modify text that ReScribe’s policy says is ignored. A deterministic node/span edit makes those outcomes structurally impossible if the ownership checks are correctly implemented.

Now suppose the summary is:

```csharp
/// <summary>Wraps <see cref="Stream"/> with a buffered reader.</summary>
```

and ReScribe wants more concise prose. If the model receives raw XML, even a good rewrite may change the `cref` spelling, convert the empty element to paired tags, or omit it. Those may be valid XML yet violate the preservation goal. C#’s `cref` has compiler-recognized semantics and is intended to support code-element references. citeturn741396search7 For V1, preserve inline nodes by identity unless a finding specifically targets that reference. Model-visible placeholders make that policy explicit.

Finally consider malformed XML:

```csharp
/// <summary>Opens <see cref="Stream"/>.
/// <remarks>Do not modify this text.</remarks>
/// <exception cref="IOException">Opening failed.</exception>
public Stream Open(string path) { ... }
```

The missing `</summary>` yields malformed documentation; Roslyn can retain a recoverable syntax representation and mark diagnostics, while the compiler can emit CS1570. citeturn196636search2turn741396search6 This is where a structural editor becomes dangerous: the recovered parent/child relationships may not correspond to what the author intended. Roslyn’s broader syntax model explicitly uses missing tokens and skipped text to recover from malformed input. citeturn196636search3

The recommended V1 behavior is therefore **report but do not automatically perform semantic documentation cleanup inside a malformed documentation block**. `check` should say that the desired ReScribe cleanup is blocked by malformed XML and surface the compiler/Roslyn diagnostic. `update` should leave that block unchanged unless ReScribe has a separate, narrowly specified deterministic repair for the exact malformed pattern.

This conservatism is consistent with Roslyn’s own documentation compiler: if XML parsing fails for a symbol, it can stop further processing for that symbol rather than guessing. citeturn196636search4 It is also operationally preferable to “LLM, fix the XML and the duplicate exception at once,” because that turns an easily auditable maintenance tool into an implicit XML-repair agent.

A later version could support deterministic repairs such as inserting an unambiguous missing closing tag when Roslyn identifies a single zero-width missing token and the resulting documentation passes all invariants. That behavior would need empirical validation; Roslyn does not document that every XML diagnostic admits a uniquely safe source repair.

## Division of labor and failure semantics

The deterministic side should own everything that can be stated as an invariant. It discovers declarations, associates doc trivia with declarations, classifies XML nodes, resolves or validates `cref` where practical, identifies exact duplicates, records ignored elements, constructs model context, verifies the model’s requested operation is within policy, applies text/tree edits, reparses, performs token/trivia and byte-preservation checks, and tests idempotence.

The model should own judgments that require language understanding: whether two exception descriptions express the same condition, whether prose merely restates the signature, which sentence is the clearer concise version, and whether a piece of documentation adds information useful to developers or coding agents. It should not be asked to determine XML well-formedness, find the correct source span, preserve indentation, or decide whether it is safe to overwrite a stale file.

The model response should be data, not a patch. For example:

```json
{
  "target": "exception:System.IO.IOException",
  "operation": "merge",
  "keep": "first",
  "replacementText": "Thrown when the file cannot be opened."
}
```

The exact schema is an implementation choice, but three properties matter: the model cannot nominate arbitrary files or source ranges; operations refer only to IDs emitted by the deterministic analyzer; and the editor can reject an operation without trying to “repair” the model response.

Safe failure should be asymmetric. `check` can emit a finding with states such as *actionable*, *ambiguous*, *malformed XML*, or *stale/unavailable semantic context*. `update` should edit only actionable findings whose ownership preconditions still hold. If a unique target cannot be re-established, if ignored content would have to move, if a proposed inline-reference mutation is outside policy, if XML diagnostics worsen, if source outside the authorized spans changes, or if the second pass is non-idempotent, the correct behavior is **no write** plus a diagnostic identifying which invariant failed.

This is stricter than general coding agents, but ReScribe’s product promise makes strictness an advantage. A tool intended for routine low-supervision use should optimize the false-positive edit rate before maximizing fix coverage.

## V1 recommendation, alternative, and decisive experiment

The recommended V1 is a **Roslyn-owned structured-edit pipeline with model-produced semantic operations**.

Use `CSharpSyntaxTree`/workspace parsing with documentation diagnostics enabled. Associate each candidate block with its declaration and capture source-version/hash information. For well-formed comments, enumerate only the XML elements ReScribe policy owns. Preserve all ignored elements and inline reference nodes by default. Feed the model a compact representation of target prose, immutable placeholders for inline XML, and relevant signature/body facts. Require a small typed result. Convert that result into minimal source replacements—prefer complete XML-element spans rather than whole documentation blocks—and avoid whole-document formatting. Reparse and reject unless the allowed-diff, XML-diagnostic, executable-token/directive, untouched-byte, and idempotence checks all pass.

The strongest alternative is **exact unique search/replace over documentation-only source slices**, borrowing the edit contract used by SWE-agent-style editors: the model supplies old and new text, and the editor applies it only when the old text appears exactly once. The published/open implementation of SWE-agent’s editor explicitly rejects zero or multiple matches rather than guessing. citeturn793639search5turn793639search6 This alternative is attractive because it is much simpler to build and reason about than XML-node reconstruction; combined with a strict allowed-span check, it can already offer good safety.

I would not make it the primary V1 design because string patches push two unnecessary burdens back onto the model: reproducing the source accurately and deciding how much surrounding XML to include. A Roslyn-aware analyzer already knows both. The alternative becomes more competitive if real Roslyn XML-tree edits prove to produce unexpectedly large or unstable textual diffs, particularly around `///` exterior trivia and malformed/recovered XML.

The smallest experiment capable of changing the recommendation is a **three-way edit-engine trial on a deliberately hostile fixture corpus**. Create roughly 100–200 real or synthetic documentation cases covering duplicate exceptions, interleaved ignored elements, inline `see`/`paramref` nodes, attributes and entities, one-line and multiline tags, CRLF/LF, unusual indentation, custom XML tags, directives near declarations, partial declarations, and several malformed-XML classes. Run the same model decisions through: whole-comment replacement, exact unique search/replace, and Roslyn-owned element/span editing.

Measure four outcomes independently: semantic task success; bytes modified outside the intended XML element; preservation of all non-documentation tokens/directives and ignored source slices; and second-run idempotence. Do **not** collapse them into one aggregate score. A single unintended executable or ignored-content change is qualitatively worse than a missed documentation cleanup.

The recommendation should change to exact search/replace if that simpler engine achieves indistinguishable task success and a zero-violation preservation record while the structured Roslyn editor shows recurring exterior-trivia or serialization churn. Conversely, if search/replace has even a modest rate of ambiguity, stale-match rejection, inline-markup loss, or oversized diffs while the structured editor stays byte-local, the Roslyn-first design is strongly confirmed.

The research evidence does not establish a published guarantee that Roslyn node replacement will preserve every surrounding byte, nor that formatter span boundaries are a hard textual isolation boundary; those should be treated as **undocumented behavior until ReScribe’s own tests prove otherwise**. What *is* documented is enough to support a safer design: structured documentation trivia, full-fidelity syntax representation, detectable diagnostics, targeted editing APIs, explicit formatter scope, and compiler-level XML validation. citeturn253643search1turn196636search3turn741396search4turn741396search0turn741396search6 The V1 should build its preservation guarantee on ReScribe’s own explicit diff and idempotence checks rather than assuming those guarantees from Roslyn.