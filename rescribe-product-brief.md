# ReScribe — Product Brief

## 1. Product overview

ReScribe is an open-source developer tool that uses large language models (LLMs) to generate and maintain C# XML documentation comments as code evolves.

Its purpose is to eliminate routine documentation maintenance from the developer's workload while providing coding agents with concise, trustworthy descriptions of intended behavior. These descriptions should help agents understand and use code, and derive meaningful unit tests without inspecting its implementation.

ReScribe is designed to become a reliable, largely unattended part of an AI-assisted .NET development toolchain.

## 2. Problem statement

Writing and maintaining useful code documentation takes time away from development. As code changes, comments become incomplete, inaccurate, or obsolete, reducing their value and undermining trust.

AI-assisted development increases the value of good documentation. Coding agents need to understand the purpose and behavioral contracts of existing code. Reading implementations consumes context and may expose irrelevant details or cause agents to treat implementation decisions as requirements.

This is particularly problematic when generating unit tests. An agent that derives its expectations from an implementation may reproduce its mistakes rather than detect them. A concise description of intended behavior provides a better basis for implementation-independent testing, provided that the documentation does not simply encode the same mistakes.

The two primary problems ReScribe addresses are:

- **Documentation effort:** The recurring burden of writing and maintaining code documentation.
- **AI coding effectiveness:** The need for useful behavioral contracts that help coding agents understand, use, and test code without unnecessary implementation inspection.

Improved documentation accuracy, coverage, consistency, and freshness support these objectives.

## 3. Target audience and positioning

ReScribe is first and foremost a personal productivity tool for its creator, an AI-assisted .NET developer. His development workflow and demonstrated needs drive product priorities.

Other AI-assisted .NET developers are the natural secondary audience. Traditional developers, teams, and library authors may also benefit, but their hypothetical needs should not unnecessarily expand the scope.

ReScribe will be distributed as open source. Broad adoption, commercialization, and user acquisition are not product objectives. Familiar conventions and reasonable configurability are valuable insofar as they improve usability without compromising focus.

Both developers and coding agents are first-class users. A conventional, scriptable CLI should serve both without requiring dedicated agent integrations in V1.

## 4. Value proposition

Developers should be able to concentrate on writing code while ReScribe takes responsibility for routine documentation maintenance. Coding agents should be able to consume the resulting documentation as a concise semantic interface to the codebase.

The desired experience is delegated maintenance, not merely assisted comment writing. Developers define their documentation standards and retain control, but should rarely need to write, review, or correct individual comments.

ReScribe should integrate with existing development workflows rather than introduce another recurring obligation.

## 5. Documentation quality principles

ReScribe should optimize for useful, stable behavioral contracts rather than exhaustive descriptions of implementation.

- **Intended behavior over implementation:** Describe what a member is intended to accomplish, not the mechanics used to accomplish it.
- **Highest useful level of abstraction:** Include enough detail to understand, use, and test a member, but avoid incidental implementation details.
- **Minimum sufficient detail:** Include only information that materially improves understanding or communicates a meaningful contract. Avoid redundant restatements of signatures.
- **Accuracy and evidence:** Ground assertions in available evidence. Do not invent guarantees, constraints, side effects, or edge-case behavior.
- **Stability:** Implementation changes that preserve the behavioral contract should not normally require documentation changes.
- **Testability:** Communicate relevant input expectations, outputs, and behavioral guarantees sufficiently to support meaningful black-box testing.
- **Information density:** Favor clear, concise language that is useful to humans and economical for coding-agent context windows.
- **Minimal modification:** Preserve accurate, useful existing documentation rather than rewriting it unnecessarily.

Completeness is subordinate to usefulness. ReScribe should not document every behavior it can infer, particularly when doing so would increase maintenance burden or encourage tests to encode incidental or incorrect behavior.

The agreed V1 operational quality rubric—distilling these principles into five binary pass/fail dimensions with concrete C# examples and runtime-versus-offline validation rules—is maintained in [research/spike-14-quality-rubric.md](research/spike-14-quality-rubric.md).

## 6. Trust, intent, and uncertainty

The implementation is evidence of intended behavior, not automatically its authoritative definition. ReScribe should consider existing documentation, member names and signatures, surrounding code, and other relevant context when determining a behavioral contract.

When credible evidence suggests a conflict between intended behavior and implementation, ReScribe should preserve the credible contract and report the discrepancy rather than silently redefine the contract to match the code.

ReScribe should be conservative when changing existing behavioral assertions. If meaningful uncertainty cannot be resolved, it should preserve the existing assertion and report the uncertainty. When generating missing documentation, it may use higher-level descriptions supported by available evidence instead of asserting uncertain details.

Routine operation should not require human review. Exceptional conflicts and uncertainty may require developer attention. Analysis failures must not be presented as successful verification.

Behavioral contracts change through human decisions, not through ReScribe's inference. ReScribe applies safe documentation changes unattended, such as documenting new members or adding content no existing claim covers. Rewriting or removing an existing behavioral claim is a contract change: ReScribe reports it with evidence and a recommendation, and applies it only after developer review or explicit opt-in. Review should be rare, quick, and possible through a coding agent. A developer can record that a reported conflict is a false positive so that it is not raised again while the relevant code and documentation remain unchanged.

ReScribe cannot guarantee that inferred documentation reflects unexpressed developer intent. Tests generated from documentation inferred from the same implementation are not fully independent specifications, even if the test-writing agent never reads the implementation. The product should reduce this risk rather than claim to eliminate it.

## 7. Primary user workflows

| Workflow | Desired outcome |
| --- | --- |
| During development | A developer or coding agent generates or refreshes documentation for recently written or changed code. |
| Before unit test generation | A coding agent derives behavioral expectations and meaningful tests from signatures and documentation without reading member implementations. |
| Pre-commit and pre-push | Existing hook managers invoke ReScribe to apply safe documentation updates for the appropriate files. Commits stop only when a contract change needs review. |
| Reviewing contract changes | A developer, usually through a coding agent, works through the changes ReScribe could not safely apply, deciding for each whether the code or the documentation is right. |
| Continuous integration | Automated checks verify compliance with the project's documentation standards. |
| Existing codebase onboarding | A developer establishes useful documentation across an existing project with missing or stale comments. |

## 8. V1 scope

V1 should deliver a complete, usable C# XML documentation maintenance workflow.

### In scope

- Generate missing documentation, identify stale documentation, and correct documentation where appropriate.
- Analyze relevant code and semantic context beyond the immediate member when needed.
- Infer intended behavioral contracts and report meaningful conflicts between intent and implementation.
- Provide separate non-modifying `check` and source-modifying `update` commands, with configurable file and member scope and support for unattended use. `update` applies safe changes unattended and reports contract changes for review.
- Provide a coding-agent review skill that guides a developer through changes requiring review. All analysis logic remains in the CLI and its machine-readable report.
- Support configurable section policies (`required`, `optional`, `remove`, and `ignore`), sensible defaults, TOML configuration, and file-specific EditorConfig configuration.
- Support incremental analysis and caching to avoid unnecessary LLM requests.
- Support configurable LLM providers and models, including local and cloud-hosted models, without requiring a particular subscription.
- Provide useful diagnostics, machine-readable output, meaningful exit codes, and compatibility with existing Git hook managers and CI systems.
- Distribute as a .NET developer tool using familiar .NET conventions.

The accompanying ReScribe CLI Specification defines detailed command behavior, section support, configuration precedence, and other interface requirements. This brief does not replace that specification or resolve its outstanding details.

### Deferred or out of scope

- Dedicated Visual Studio or VS Code extensions, MCP servers, and agent-specific integrations other than the review skill are deferred.
- Languages other than C# are outside V1.
- Unit test generation and execution, general-purpose code quality analysis, source implementation fixes, and maintenance of README files or external documentation are outside the product's current remit.
- Git staging and index management are delegated to external tools.

ReScribe enables unit test generation; it does not generate tests itself.

## 9. Operational principles

ReScribe should prioritize operational concerns in the following order:

1. Avoid unnecessary work, particularly repeated LLM analysis of unchanged code and documentation.
2. Maintain documentation quality and trustworthiness.
3. Minimize developer waiting and workflow friction.
4. Minimize LLM usage and cost.

Initial generation across a codebase may take significantly longer than routine incremental maintenance. Routine execution should be fast enough to remain enabled in normal developer workflows.

Users must explicitly configure an external provider before source code is sent to it. Provider selection should remain flexible, and additional providers should be straightforward to support without unnecessary custom integration work.

## 10. Success criteria

V1 succeeds when ReScribe becomes a trusted, unremarkable part of its creator's normal development toolchain.

| Dimension | Success criterion |
| --- | --- |
| Developer effort | Manual XML documentation writing and maintenance are rarely necessary. |
| Supervision | Generated or updated documentation rarely needs review or correction. |
| AI coding effectiveness | Coding agents can understand and use members from their signatures and documentation without unnecessary implementation inspection. |
| Unit testing | Coding agents can derive meaningful black-box unit tests from signatures and documentation alone. |
| Documentation quality | Comments are accurate, concise, useful, and focused on intended behavior. |
| Stability | Contract-preserving implementation changes rarely cause documentation changes. |
| Workflow friction | Routine execution is fast enough that ReScribe remains enabled in Git hooks. |
| Trust | Credible developer intent is not silently overwritten, and meaningful uncertainty or conflicts are surfaced. |
| Cost | Routine LLM costs remain negligible or acceptable to the developer. |

These are qualitative acceptance outcomes. Adoption metrics such as downloads or GitHub stars are not primary success criteria.

Documentation quality is measured during development with a claim-based evaluation suite (`evals/ReScribe.Eval/`, excluded from `dotnet test` and supporting `--extra-cases-dir PATH` for private real-world regression cases), which is delivered before prompt tuning begins. Each case pairs an independently written list of behavioral claims with three versions of the code: a correct implementation, a version with one planted defect, and a behavior-preserving refactor. The suite measures:

- **Bug-copy rate (headline measure):** how often `update` rewrites a correct contract to describe a defect.
- **Finding precision and recall** for behavioral conflicts.
- **Stability:** no findings or edits on refactors.
- **Generated documentation quality:** claim coverage, incorrect claims, and unnecessary detail, normalized by length.

Lexical similarity metrics such as BLEU are not used as quality evidence. Failures found in real use are added to the suite. Targets:

- bug-copy rate of at most 5%
- behavioral-finding precision of at least 90%
- no change on at least 95% of refactors
- no structurally invalid XML

These targets guide development; they are not release gates.

Real use is also measured: ReScribe records, locally in SQLite (inspectable via `rescribe stats`), how many items need review and how often generated documentation is later edited by hand.

## 11. Product boundaries and remaining decisions

This brief establishes product intent and V1 scope, not technical architecture. ReScribe is licensed under the MIT License ([LICENSE](LICENSE)). Agreed V1 technical and interface decisions are documented in [cli-specification.md](cli-specification.md) and [research/hard_problems.md](research/hard_problems.md).

Future scope should be driven by demonstrated value to the primary development workflow. ReScribe should favor focused capabilities, established developer-tool conventions, and minimal ongoing maintenance of both documentation and the tool itself.
