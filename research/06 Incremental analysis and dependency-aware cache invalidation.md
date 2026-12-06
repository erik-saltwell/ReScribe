# ReScribe V1 Incrementality and LLM Cache Design

## Decision frame

ReScribe has a different optimization target from a compiler. A compiler primarily asks whether machine-code or metadata outputs changed; ReScribe asks whether the **documentation-relevant meaning of a C# declaration changed enough to require another LLM judgment or rewrite**. That distinction is decisive. .NET reference assemblies deliberately omit method implementations and private members, and the .NET project system notes that even documentation-only changes do not change a reference-assembly timestamp. That is excellent compile avoidance, but it is too weak a notion of “contract” for a documentation maintainer whose job may include describing behavior, exceptions, nullability, side effects, and existing XML comments. citeturn549774search0turn549774search2

The strongest V1 pattern is therefore not “make ReScribe into an incremental compiler.” It is: **recompute cheap, deterministic Roslyn-derived context on every run; cache only the expensive LLM result by an exact content hash of the complete effective model input.** Dependency information should be used to construct that input, but V1 should not depend on a persisted dependency graph being correct in order to decide whether a cached LLM answer is valid. This resembles the separation in modern build systems between relatively cheap dependency discovery and expensive action execution, and it avoids the hardest class of incremental-build bugs: missing a newly introduced or rebound dependency. Bazel explicitly warns that unregistered reads cause incorrect incremental builds, while Gradle similarly requires every property that can affect a task output to be registered as an input. citeturn389418search0turn321260search7

A useful abstraction is a **documentation target**—normally a method, constructor, property, type, or other declaration for which ReScribe might report or update XML documentation. For each target, ReScribe deterministically builds a canonical “analysis packet” from the current Roslyn compilation. If its hash matches a stored packet and the model/configuration identity also matches, ReScribe may reuse the stored LLM result. If the packet changes, the LLM must run. This gives member-level granularity without requiring member-level incremental compilation machinery.

This recommendation is an inference from the systems below, not a result reported by any one source. Sources were checked through December 3, 2026.

## Survey and competitive analysis

| Tool / approach | Dependency discovery | Fingerprint / equality | Granularity | Invalidation cost | Evidence and limitations | Relevance to ReScribe |
|---|---|---|---|---|---|---|
| **MSBuild incremental targets** | Build author declares `Inputs` and `Outputs`; mappings can be one-to-one or many-to-one. | Primarily filesystem timestamps for target up-to-date checking. MSBuild only considers the current input list; changes to the list from a prior build are not automatically remembered as invalidating history. | Target, or individual mapped item for partial incremental builds. | Cheap, but coarse when many inputs feed one output. Missing an input declaration can produce stale results. | Microsoft documents timestamp comparison and partial incremental builds. citeturn321260search3turn321260search4 | **Lesson:** declared-input systems are simple but fragile. ReScribe should not make correctness depend on users declaring every semantic dependency. |
| **.NET reference assemblies / project compile avoidance** | Project references provide the dependency graph; compiler emits a metadata-only assembly representing externally relevant declarations. | Equality is effectively the reference-assembly content/timestamp: implementation-only changes need not propagate. | Project/API surface. | Very low downstream cost when implementation changes leave the public API unchanged. | Reference assemblies contain the minimum metadata needed to represent the API and omit implementations; the .NET project system states that body, private-member, and documentation changes can leave the reference assembly unchanged. citeturn549774search0turn549774search2turn549774search3 | **Strong analogy for “early cutoff,” but insufficient contract.** ReScribe needs a richer documentation contract than CLR/API compatibility. |
| **Roslyn incremental generators** | Generator authors compose input providers for syntax, metadata references, parse options, additional files, analyzer config, etc. `SyntaxProvider` narrows syntax; semantic transforms may then inspect symbols. | Pipeline values are compared, by default with .NET equality or a supplied `WithComparer`; equal transformed values stop downstream recomputation. | Pipeline element / transformed value. | Fine-grained when models are value-equatable; poor equality choices can defeat caching. | Roslyn’s design explicitly says performance depends on caching outputs between pipeline steps and that equal values can short-circuit the pipeline. Parse-option providers change when language version or preprocessor symbols change. citeturn389418search6turn389418search7turn389418search8turn279588search3 | **Closest .NET precedent.** Build small immutable “documentation contract” values and compare those, rather than entire compilations or syntax trees. |
| **Roslyn diagnostic analysis** | Standard analyzers run against immutable solution snapshots. Current Roslyn design includes a special optimization for a single changed member when an analyzer supports span-based semantic analysis. | Snapshot/version plus cached diagnostics and member spans. | Document and, in the optimized path, a single member. | Falls back to whole-document analysis when the safe incremental conditions are not met. | Roslyn’s current design document describes snapshot-based correctness first, then an `IncrementalMemberEditAnalyzer` optimization that reanalyzes only one modified member under constrained conditions. citeturn549774search5 | **Important V1 precedent:** correctness against a current immutable snapshot should dominate clever invalidation. Optimize only when equivalence can be proven. |
| **Gradle incremental Java compilation and compile avoidance** | Dependencies are extracted from bytecode type references or compiler-plugin symbol analysis. | Task inputs use content fingerprints; compile classpaths are normalized to ABI signatures. Gradle can reuse a prior file fingerprint when `lastModified` and size are unchanged. | Task plus affected classes. | Can recompile only affected classes and avoid downstream compilation for ABI-compatible dependency changes; source-retention annotations and some resource/processor cases force broader recompilation. | Current Gradle docs describe dependency analysis, ABI-based compile avoidance, content hashes, and known fallbacks. The current DSL page is Gradle 9.9.3. citeturn743275search0turn743275search1turn743275search2turn743275search6 | **Excellent model for two levels:** detect a local change, then propagate only if a summarized contract changes. ReScribe’s contract must be richer than a Java ABI. |
| **Bazel / Skyframe** | SkyFunctions dynamically request other SkyValues, thereby recording actual dependencies; build actions additionally have declared inputs. | SkyValues are immutable; action keys include action metadata, and remote caching maps action hashes to results/CAS objects. Skyframe supports “change pruning”: recompute an invalidated node, then stop propagation if its value is unchanged. | Skyframe node and execution action. | Invalidation follows the reverse transitive closure of changed inputs; dynamic graphs buy precision but require graph maintenance and correct registration of every read. | Bazel documents exact dependency tracking, bottom-up invalidation, change pruning, and the correctness failure caused by undeclared reads. citeturn389418search0turn389418search1turn321260search5turn321260search6 | **Best conceptual model for ReScribe V2:** callee change → recompute callee contract → stop if contract digest is unchanged. Too much machinery to make mandatory for V1. |
| **Buck2 dep files** | A command initially receives declared inputs, then emits a dep file recording the subset it actually used. | Reuse is allowed if the changed inputs were not in the command’s recorded used-input set. | Action, refined by actual used files/classes. | Avoids rerunning actions invalidated only by unused declared inputs; depends on a trustworthy prior dep file. | Buck2 explicitly uses dep files to skip C++ recompilation when an unused header changes and Java recompilation when an unused class changes. citeturn389418search5turn389418search4 | **Useful hybrid:** ReScribe can record symbols actually consulted while constructing a target packet, but V1 should rediscover them cheaply rather than trusting an old dep set blindly. |
| **rustc red-green and Salsa** | Query execution records a DAG of queries actually read. | rustc persists stable 128-bit fingerprints of query results. If dependencies are unchanged, reuse directly; if a dependency changed, rerun the query and compare the new output fingerprint. Salsa uses the same “backdating” idea when a recomputed result is equal. | Memoized query invocation. | Very fine-grained; recomputation propagates only until an output is shown to be unchanged. Persistent dependency metadata adds complexity and storage. | rustc’s development guide documents the red-green algorithm, ordered query dependencies and stable fingerprints; Salsa documents revision tracking and backdating. citeturn116800search1turn116800search2turn116800search3 | **The ideal long-term architecture:** documentation-contract queries with early cutoff. V1 can steal the equality principle without implementing a persistent query engine. |
| **LangChain exact/semantic LLM caches and GPTCache** | Exact caches use a prompt/model key; semantic caches embed prompts and retrieve nearby vectors. LangChain’s Redis semantic cache scopes hits by `llm_string`; GPTCache is an open-source semantic response cache. | Exact key equality versus vector-distance thresholds. | Whole model request/response. | Exact caching is cheap and conservative; semantic caching saves more calls but can serve a response for a non-identical request. | LangChain documents prompt plus model-configuration scoping and distance thresholds; GPTCache’s 2023 paper describes semantic response reuse. citeturn237570search0turn237570search4turn237570search9turn439969search3 | **Exact caching fits V1. Semantic caching does not:** a tiny source-code difference can be documentation-critical even when prompts are embedding-near. |
| **vCache verified semantic caching, ICLR 2026** | Semantic nearest-neighbor candidates, with learned per-entry thresholds rather than one fixed threshold. | Similarity plus an online calibrated acceptance criterion intended to bound error. | Whole request/response. | More cache hits than conservative static thresholds, but adds calibration machinery and accepts a nonzero error model. | vCache reports up to 12.5× higher hit rate and 26× lower error than evaluated static/fine-tuned embedding baselines while meeting configured error bounds. Those are the authors’ reported benchmark results, not ReScribe results. citeturn445612search0turn445612search7 | **Not suitable for a default documentation-maintenance correctness boundary.** It is evidence that semantic reuse requires much more than “cosine similarity > threshold.” |
| **OpenAI prompt caching** | Provider reuses an identical rendered prompt prefix on compatible model requests. | Exact prefix identity at an eligible cache boundary; it stores model KV state, not a prior generated answer. Current GPT-5.6+ APIs expose explicit/implicit breakpoints and TTL controls. | Prompt prefix. | Reduces prefill cost/latency but still runs output generation; therefore it does not reduce ReScribe’s logical model-call count. | OpenAI states that prompt caching stores KV tensors, requires matching rendered prefixes, and does not make identical requests produce identical outputs. Current docs also note model/tool/settings changes can affect the reusable prefix. citeturn851814search0turn851814search1 | **Complementary optimization only.** Arrange stable instructions first, but do not confuse provider prompt caching with ReScribe’s result cache. |

The broader theoretical result behind several of these systems is the “early cutoff” pattern formalized in *Build Systems à la Carte* (Mokhov, Mitchell, Peyton Jones, ICFP 2018): after an upstream input changes, recompute an intermediate result; if that result is equal to its previous value, downstream work can stop. The paper’s concrete example is a source change that still produces the same object file, so linking need not run. citeturn116800search0turn116800search7

For ReScribe, the analogous intermediate result is not an object file or ABI. It is a **documentation contract**.

Semantic result caching deserves particular caution. The 2026 vCache work begins from the observation that a static similarity threshold gives no formal correctness guarantee, and a very recent November 30, 2026 study reports that loose semantic-cache thresholds returned wrong responses for 11–34% of requests on the benchmarks it examined. Those numbers should not be generalized to source documentation, but they reinforce the architectural point: semantic similarity is not a valid substitute for exact cache identity in a tool expected to run routinely with little supervision. citeturn445612search0turn445612academia8

## Change propagation and the unchanged caller

Consider:

```csharp
/// <summary>Loads the display name.</summary>
string GetDisplayName(int id)
{
    return repository.GetUser(id).Name;
}
```

Suppose the caller’s text is unchanged, but `repository.GetUser` changes from a contract equivalent to:

```csharp
User GetUser(int id)
```

to one whose behavior is documentation-relevant—for example, it may now return `null`, acquire a nullable return annotation, or begin throwing a documented exception in an ordinary case.

A file-content cache keyed only by `GetDisplayName`’s source text would incorrectly hit. A .NET-reference-assembly-style key would catch some signature changes such as metadata-visible nullability changes, but not all documentation-relevant behavioral changes, because reference assemblies intentionally omit method implementations. citeturn549774search0

**Recommended inference:** build a ReScribe-specific contract for every symbol whose behavior is actually incorporated into a target’s documentation analysis. A contract might contain normalized signature/attributes, nullability, generic constraints, return/parameter semantics, inferred/documented exceptions, and other facts that ReScribe deliberately exposes to the model. Roslyn’s `IOperation` API represents the abstract semantics of C# expressions and statements, and its control-flow graph API exposes basic blocks and branches, so ReScribe can obtain semantic rather than purely textual dependency information without writing a C# parser itself. citeturn279588search0turn279588search1

The propagation rule should be:

`callee source changed → recompute callee documentation contract → compare contract digest → invalidate dependent caller packet only if the digest changed`.

That is the ReScribe analogue of Bazel change pruning, Gradle ABI avoidance, and rustc/Salsa red-green backdating. citeturn389418search0turn743275search0turn116800search1turn116800search3

This matters for implementation-only edits. If `GetUser` is refactored internally but its documentation contract is unchanged, `GetDisplayName` should not need a new model call. If `GetUser` begins throwing `UserNotFoundException` and ReScribe’s contract extractor considers propagated exceptions documentation-relevant, the contract digest changes and the caller packet must change even though the caller’s body did not.

There is one subtle correctness problem with persisting only the *old* call graph: an unchanged caller can bind differently after another declaration or reference changes. Adding an overload, changing generic constraints, changing conditional compilation, or changing an assembly reference can alter semantic binding without changing the caller’s text. This is why V1 should **rediscover the current semantics from Roslyn before doing the expensive-cache lookup**, rather than assuming that an old edge `caller → callee` is still exhaustive. Bazel’s design makes the same general point: unregistered inputs lead to incorrect incrementality. citeturn389418search0

The requested change cases then fall out cleanly:

| Change | Should the cached LLM result survive? | V1 rationale |
|---|---|---|
| Caller implementation changes | **No**, unless canonical packet reconstruction proves the effective packet is identical. | The behavior being documented may have changed. |
| Callee body changes, ReScribe contract unchanged | **Yes.** | Early cutoff at the callee contract. |
| Callee documentation-relevant contract changes | **No.** | The caller’s effective semantic context changed. |
| Existing XML documentation changes | **No if that XML text is model input; otherwise the model cache may survive and only deterministic comparison/update logic reruns.** | Cache validity must follow actual dataflow, not file type. |
| Ordinary `//` or `/* */` comment changes | **Only if those comments are included in the analysis packet.** | Comments excluded from model input cannot affect model output. |
| Conditional symbols / language version change | **Conservatively no.** | Roslyn parse options include defined preprocessor symbols, and the incremental-generator API treats parse-option changes as changed input. citeturn279588search2turn279588search3 |
| Model changes | **No.** | Different weights/configuration may produce a different result. |
| Prompt template changes | **No.** | It is executable policy for the LLM. |
| Per-file policy changes for this target | **No.** | Effective requirements changed. |
| Policy changes affecting another file only | **Yes.** | Hash the *effective target policy*, not the entire global policy file. |
| Unrelated source file changes that do not alter target semantics or dependency contracts | **Yes.** | Member-level packet identity is preserved. |

The comments row exposes an important V1 product decision. If ReScribe’s model is asked “is the current XML comment adequate?” then the current XML comment must be in the cache key, and every doc edit legitimately causes a new LLM call. If instead ReScribe asks the model to produce a code-derived documentation result independent of the current XML text, then `check` can compare that cached result with the edited comment without another model call. The latter has better cache behavior but may over-constrain harmless paraphrases unless the deterministic comparison layer is carefully designed. That trade-off is ReScribe-specific and is not resolved by compiler literature.

## Cache validity rule

The V1 cache should be an **exact, content-addressed result cache at documentation-target granularity**.

Define a canonical packet `P(t)` for target `t`:

```text
P(t) =
  packet-schema-version
  + target-stable-identity
  + canonical target semantic facts
  + canonical current-documentation input, if the LLM sees it
  + ordered/sorted dependency contract facts
  + relevant parse/compilation options
  + effective per-target policy
  + rendered prompt/instruction version
  + tool / structured-output schema
  + ReScribe extractor/analyzer version
```

Define model identity `M` as:

```text
provider
+ requested model identifier
+ pinned snapshot/version when the provider exposes one
+ generation/reasoning parameters that can affect output
```

Then:

```text
CacheKey(t) = H(
    "rescribe-llm-result-v1"
    || CanonicalSerialize(P(t))
    || CanonicalSerialize(M)
)
```

and the validity rule is:

> **A cached LLM result is valid iff the current target produces byte-identical canonical packet bytes and byte-identical model/configuration identity bytes under the same ReScribe cache schema.**

This is deliberately stronger than “the source file is unchanged,” “the target body is unchanged,” or “the prompt looks semantically similar.”

A cryptographic content hash makes lookup cheap, but the hash is not what establishes correctness; completeness of the canonical packet does. Gradle’s documentation captures the same principle for build inputs: omit a property that affects output and an up-to-date check can incorrectly succeed; include irrelevant properties and you merely create unnecessary misses. citeturn321260search7

The packet should use **semantic normalization only where ReScribe can defend it**. For example, dependency contracts should be sorted by stable symbol identity so nondeterministic collection order does not cause misses. Conversely, do not strip a nullable annotation, attribute, active preprocessor branch, or policy setting merely because it appears textually minor. Roslyn incremental generators similarly rely on meaningful value equality, and the cookbook warns that poor equality—for example reference equality on collections—can destroy incrementality. citeturn389418search7turn389418search8

For conditional compilation, the safest V1 choice is to include the relevant `CSharpParseOptions` fingerprint—language version, defined symbols, source kind, documentation mode and other semantics-affecting options—or include an equivalent ReScribe-owned normalized representation. Roslyn exposes preprocessor symbols and documentation mode in parse options and treats parse-option changes as a first-class incremental input. citeturn279588search2turn279588search4

For model identity, there is an unavoidable undocumented/provider-sensitive edge. A provider may let a mutable alias continue to use the same model string while silently changing the implementation behind it. No local hash can detect a model change the provider does not expose. **Inference:** ReScribe should prefer pinned model snapshots where available and expose an explicit `modelEpoch`/cache-namespace escape hatch for aliases. This should be documented as a cache-consistency boundary, not hidden as an implementation detail.

Provider-side prompt caching should be enabled opportunistically but excluded from the validity argument. OpenAI’s current documentation states that prompt caching reuses KV tensors for matching prefixes but still generates a fresh output; even identical model requests are not guaranteed to yield identical responses. citeturn851814search0turn851814search1 ReScribe’s result cache, by contrast, deliberately reuses a prior result and therefore must have stricter application-level identity.

Semantic result caching should be out of scope for V1. GPTCache and LangChain show that semantic caches are operationally straightforward, but vCache shows that correctness under similarity matching is itself a research problem requiring calibration. citeturn439969search3turn237570search0turn445612search0 For source documentation, a one-token change such as `T` → `T?`, `false` → `true`, or a changed exception type can be semantically tiny to an embedding and decisive to a documentation contract.

## Differential workload for correctness and savings

The right test is not merely “did the cache hit?” It is **incremental analysis versus a clean analysis of the same repository revision**.

Use a small multi-project C# fixture plus at least a few real repositories. The fixture should contain overloaded calls, inheritance/interface dispatch, nullable annotations, generics, `async`, exceptions, project references, generated code boundaries, XML comments, `.editorconfig`/ReScribe per-file policy, and `#if` branches. Each revision in an edit trace is analyzed twice:

```text
Clean:
    discard ReScribe cache
    analyze repository revision R
    record diagnostics / proposed edits / model requests

Incremental:
    retain cache from R-1
    analyze identical repository revision R
    record diagnostics / proposed edits / cache hits / model requests
```

The edit trace should deliberately cover: a caller-body edit; a callee implementation-only refactor; a callee signature/nullability change; a callee behavioral-contract change such as a new propagated exception; an unrelated file edit; an XML-doc edit; an ordinary comment edit; a `#define` or project `DefineConstants` change; a prompt-version change; a pinned-model change; an effective per-file-policy change; a policy edit affecting a different file; and a project-reference API change. Roslyn’s parse-option APIs and incremental-generator input model make conditional symbols a particularly important regression case. citeturn279588search3turn279588search4

Two test modes are necessary because LLM generation is not inherently deterministic. OpenAI explicitly states that even an identical request with prompt caching can produce a new, different output. citeturn851814search0

**Cache-mechanics mode** should replace the real model with a deterministic test model whose output is a pure function of the canonical request bytes. Then incremental and clean output must be byte-for-byte identical. Any difference is an actual dependency/key/invalidation bug.

**Live-model mode** should use the production structured-output schema and a pinned model where possible. Run clean and incremental analyses on the same revisions, but also run a second clean baseline occasionally. If clean-vs-clean varies, that is model variance rather than an incremental-cache defect. Compare normalized structured findings and final proposed XML edits, and separately record exact textual differences.

The primary correctness metrics should be zero false cache hits in deterministic mode; zero incremental/clean semantic-result divergences attributable to cache reuse; and complete mutation coverage for every field included in the validity rule. The primary efficiency metric is:

```text
model calls avoided =
  1 - incremental_model_calls / clean_model_calls
```

For a repository with `N` documentation targets where an edit genuinely affects only `k` target packets, the ideal exact-cache result is `N - k` calls avoided; the avoided fraction is `1 - k/N`. That is a design expectation, not an empirical claim.

Also record packet-construction time, Roslyn semantic-analysis time, cache-lookup time, serialized cache size, mean dependency-contract fan-out, and the number of invalidated targets whose recomputed contract ultimately proved unchanged. The last metric estimates how much a future red-green graph could save beyond V1.

A particularly revealing sequence is:

```text
R0: clean repository
R1: change only callee implementation, contract unchanged
R2: change callee contract, caller body unchanged
R3: edit caller XML comment
R4: toggle FEATURE_X so a different invocation becomes active
R5: change prompt version
R6: change per-file policy only for another file
```

Expected V1 behavior is: R1 reuses the caller’s result after current semantic context is reconstructed and the callee contract remains equal; R2 misses for the caller; R3 misses only if current XML documentation is part of the model request; R4 misses for affected targets; R5 misses globally for the prompt’s scope; and R6 keeps the caller hit if its effective policy is unchanged.

The most important adversarial test is **dependency rebinding without caller-text change**. Introduce a new overload or reference change that causes the same invocation syntax to bind to a different symbol. The old dependency graph will not necessarily mention the new symbol; reconstruction from the current Roslyn compilation must nevertheless produce a different packet. Passing that test validates the main reason for rebuilding semantic context before cache lookup.

## Recommended V1 and the alternative

**Recommended V1: exact per-target LLM result caching over freshly reconstructed Roslyn semantic packets, with documentation-contract summaries used for dependencies and early cutoff.** Persist the LLM result and its canonical request hash. On every `check` or `update`, load the current solution/compilation, reconstruct the packet for relevant documentation targets, hash it, and call the model only on misses. Use stable model snapshots where possible, version the prompt and extractor explicitly, and hash the effective per-target policy rather than whole configuration files.

This architecture takes the most valuable property from Roslyn incremental generators, Gradle compile avoidance, Skyframe and rustc—**reuse based on meaningful output equivalence**—without taking on their most expensive implementation burden in V1: a persistent, correctness-critical dependency/query graph. Roslyn’s current diagnostic architecture is especially supportive of that sequencing: its documented design prioritizes correct results for an immutable snapshot and layers specialized incremental member analysis on top. citeturn549774search5

It also aligns with ReScribe’s economics. The LLM call is likely to be orders of magnitude more expensive in latency and monetary cost than walking a Roslyn operation tree or rebuilding a small canonical packet. That relative-cost statement should be measured in ReScribe rather than assumed, but it makes “cache the expensive boundary first” the appropriate V1 hypothesis.

The **strongest alternative** is a persistent red-green query engine modeled on rustc/Salsa or Skyframe: nodes for source facts, symbol binding, documentation contracts, target packets, and model results; dynamic dependency edges discovered during evaluation; stable fingerprints for every node; recomputation of dirty nodes with early cutoff when a new fingerprint equals the old one. This could avoid even Roslyn-side extraction for large unchanged regions and would propagate a callee change only until the first unchanged documentation contract. rustc demonstrates the core pattern with saved query DAGs and stable fingerprints; Skyframe demonstrates reverse-dependency invalidation plus change pruning. citeturn116800search1turn116800search2turn389418search0

Its drawback is correctness surface area. ReScribe would need reliable node identities across processes, dynamic-dependency updates, project/reference/configuration edges, cycle handling, cache-schema migration, and rules for semantic rebinding. That is substantial machinery for a V1 whose dominant expense is probably the model call.

The small experiment that could reverse the recommendation is a **three-repository edit-trace benchmark** with roughly 100–200 scripted revisions per repository. Implement only two prototypes: the recommended “reconstruct packet + exact result cache,” and a minimal persisted dependency-contract graph that skips packet reconstruction for proven-green targets. Run both against the clean differential oracle above. If the simple design already avoids most clean-model calls while Roslyn/packet reconstruction remains a small fraction of wall time, the graph is not justified. If, however, semantic reconstruction becomes a material share of runtime on large solutions, or broad packet inputs cause frequent unnecessary misses that a red-green contract graph can prune safely, the persistent query-engine design becomes the better foundation.

The experiment should be allowed to change the V1 decision only on **measured incremental correctness plus end-to-end cost**, not on cache-hit percentage alone. Build-system history repeatedly shows why: the fastest incremental computation is worthless when an undeclared dependency returns stale output, while overly conservative invalidation is correct but merely slower. Bazel states the former explicitly, and Gradle’s input-fingerprinting guidance states the corresponding rule from the task-cache side. citeturn389418search0turn321260search7