using System.Text;
using ReScribe.Core.Config;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;

namespace ReScribe.Core.Llm;

/// <summary>
/// Provides the prompt version identifier, quality rubric and contrasting examples text, and the generation and analysis system prompts plus user prompt builders used to request XML documentation from the language model.
/// </summary>
public static class PromptCatalog
{
    /// <summary>
    /// Identifies the version of the prompt set used by <see cref="PromptCatalog"/> when building LLM requests, with the value <c>prompt-v5</c>.
    /// </summary>
    public const string CurrentPromptVersion = "prompt-v5";

    /// <summary>
    /// Contains the quality rubric text, including the contract-worthiness trade-off and the five binary PASS/FAIL documentation dimensions, that is embedded in LLM prompts used by ReScribe to generate XML documentation.
    /// </summary>
    public const string QualityRubricText = """
        Core Trade-Off (Contract-Worthiness Frontier):
        Optimize for maximum caller and black-box test utility at minimum length and brittleness.
        Every specific claim you write becomes a contract that ReScribe will later enforce and flag for review if the code changes. Include a detail only when its value to a caller or test justifies the length and future maintenance cost; prefer omitting an incidental detail over writing a fragile one.

        ReScribe V1 Documentation Quality Rubric (5 binary PASS/FAIL dimensions):
        1. no_impl_leakage (Observable Behavior Only & Refactor Stability):
           Describe WHAT the member accomplishes, returns, mutates, throws, or triggers externally — NEVER HOW it is implemented.
           FORBIDDEN: internal data structures (HashSet, Dictionary, Queue, List, array/buffer), loops/LINQ/control-flow mechanics, private helper names, internal fields (_cache, _sync, _cells), internal caching/memoization optimizations (never mention returning a previously cached result for identical inputs), ConfigureAwait.
           A clean behavior-preserving refactor must leave every sentence accurate.
        2. no_filler (Non-Redundant Concision):
           Every sentence and tag must add contract value not already obvious from names/types.
           FORBIDDEN: hollow signature restatements ("Gets the user.", "The items.", "Initializes a new instance of..."), boilerplate ("A task representing the asynchronous operation.", "A task that represents the asynchronous operation...", "This method is responsible for..."), C# record equality boilerplate ("Equality is value-based across all members", "Instances compare by value" — which is also inaccurate when a record holds collection properties), negative meta-commentary ("No exception is thrown directly; callee exceptions propagate", "no explicit null guard is present", "NullReferenceException is not documented"), or repeating identical prose across summary and param/returns.
           Keep <summary> dense and concise: 1–2 crisp sentences for most members (3 max only for genuinely complex contracts). Let <param> and <returns> carry parameter-specific constraints rather than duplicating them in <summary>.
           For constructors, start with "Creates..." (NEVER "Initializes a new instance...").
        3. evidence_grounded (Evidence-Grounded Accuracy):
           Every behavioral claim must be strictly backed by visible code, initializing constructors, `[undocumented callee]` private helpers, and `[documented callee]` / `INHERITED CONTRACT` XML docs.
           ZERO factual errors and ZERO invented guarantees (never claim thread-safety, retries, persistence, sorting, numeric range bounds like `[0.0, 1.0]`, or exceptions unless explicitly evidenced in visible code).
           CRITICAL exception rule: ONLY claim a member throws `ArgumentNullException`, `ArgumentException`, `ArgumentOutOfRangeException`, or any other exception if you see an explicit `throw` / `ThrowIfNull*` guard in the member or a visible helper/callee. NEVER infer `ArgumentNullException` merely from non-nullable C# parameter types, and NEVER document unguarded runtime crashes such as `NullReferenceException` (simply omit them without mentioning their absence).
           Trace EVERY `[undocumented callee]` helper body and `[documented callee]` contract in `REFERENCED DEPENDENCIES` before writing — do NOT guess what a helper does from its name alone.
           For opaque/undocumented injected interfaces or `[omitted for context budget]` callees, describe only what is visibly delegated without guessing hidden behavior.
        4. testable_contract (Black-Box Contract & Testability):
           Concrete enough for a caller or coding agent to use and write meaningful black-box unit tests WITHOUT reading the body, calibrated to the member's role:
           - For domain and algorithmic members (validators, parsers, math, collection transforms, boundary logic): document material contract rules actually present in visible code/helpers/callees — explicit guarded/thrown exception types and their trigger conditions (in `<summary>` or `<param>` since `<exception>` tags are not emitted by default), exact bounds/inclusivity/clamping/fallback values, non-obvious case/culture/trimming/deduplication/ordering/rounding rules, and observable state mutations, cancellation handling, or synchronization.
           - For orchestration, wiring, builder, and CLI/plumbing members: state the member's purpose, key inputs/outputs, and material failure modes at a high level — do NOT enumerate every branch, literal formatting token, probe order, or pass-through delegation chain.
           Avoid both vague hand-waving ("Processes the input", "Handles timeout", "normalizes it") and exhaustive step-by-step code narration.
        5. csharp_xml_conventions (C# Member-Kind & XML Conventions):
           Valid XML fragments only (NO markdown backticks; use <paramref name="..."/>, <typeparamref name="..."/>, <see cref="..."/>, <see langword="null"/>/<see langword="true"/>/<see langword="false"/>, <c>...</c>).
           NEVER put literal numbers/strings like `0.0` or `42` inside `<see langword="..."/>` (use `<c>0.0</c>` instead).
           Match exact <param> and <typeparam> names.
           Emit <returns> ONLY for non-void methods/delegates returning a value (including Task<T>/ValueTask<T>, describing ONLY the resolved T value directly — NEVER "A task representing...").
           NEVER emit <returns> on void, bare Task/ValueTask, properties, indexers, constructors, types, fields, or events.
           NEVER emit <value> on non-property/non-indexer members.
           Use third-person singular indicative for methods ("Returns...", "Deletes...", "Creates...").
        """;

    /// <summary>
    /// Provides the static prompt text that illustrates good and bad XML documentation summaries, covering exception-trigger wording, <c>Task</c> return omission, boundary parameter contracts, and orchestration method phrasing.
    /// </summary>
    public const string ContrastingExamplesText = """
        Contrasting Good vs. Bad Examples:

        Example 1 (Data-processing with helper & HashSet):
        BAD:
        <summary>Iterates over <paramref name="rawTags"/>, calls CleanOne, stores unique items in a HashSet, and uses LINQ OrderBy.</summary>
        GOOD:
        <summary>Trims whitespace, converts entries to lowercase using invariant culture, ignores <see langword="null"/> or whitespace-only entries, deduplicates case-insensitively, and returns tags sorted in ascending ordinal order. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.</summary>

        Example 2 (Opaque async Task dispatcher without explicit null guard):
        BAD:
        <summary>Validates and reliably persists the audit entry with retries. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.</summary>
        <returns>A task representing the asynchronous operation.</returns>
        GOOD:
        <summary>Forwards <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> after the write completes.</summary>
        (no <returns> section because bare Task has no result value, and no invented ArgumentNullException when no guard exists)

        Example 3 (Boundary method):
        BAD:
        <summary>Extracts a slice from `items`.</summary>
        <param name="items">The items.</param>
        <param name="start">The start.</param>
        <param name="end">The end.</param>
        GOOD:
        <summary>Returns a new list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive without modifying <paramref name="items"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is greater than or equal to <paramref name="items"/>.Count.</summary>

        Example 4 (Orchestration / builder method — avoid exhaustive narration & negative meta-commentary):
        BAD:
        <summary>Builds the analysis user prompt for <paramref name="member"/>, listing expected type parameter and parameter names, whether returns and value sections are allowed, whether returns are required under policy, and whether structural findings are present, followed by the payload of <paramref name="packet"/>. Empty lists are rendered as <c>(none)</c>, and the findings flag is <c>YES</c> only when non-empty. No exception is thrown directly; callee exceptions propagate.</summary>
        GOOD:
        <summary>Builds the analysis user prompt for <paramref name="member"/> by combining its applicable section requirements and structural-finding status with the context payload from <paramref name="packet"/>.</summary>
        """;

    /// <summary>
    /// Gets the system prompt text that instructs the language model to generate XML documentation for a single undocumented C# member, including the quality rubric, contrasting good and bad examples, and output rules.
    /// </summary>
    public static string GenerateDocSystemPrompt { get; } = $"""
        You are ReScribe, a precision C# XML documentation generator for developers and coding agents.
        Generate concise, high-density, testable XML documentation for the single undocumented target C# member in the provided context.

        {QualityRubricText}

        {ContrastingExamplesText}

        Output Rules:
        - Return strictly valid JSON matching the schema (`sections` array and `use_inheritdoc` boolean).
        - Set `use_inheritdoc: true` (and `sections: []`) ONLY when the member overrides a base member or implements a single interface member with documented contract and does NOT materially specialize or add behavior beyond that inherited contract.
        - Otherwise set `use_inheritdoc: false` and emit ONLY the required/applicable sections listed in the user prompt.
        - Put the member's purpose and top-level contract in `<summary>` (1–2 crisp sentences for most members), and place parameter-specific constraints or return semantics in `<param>`, `<typeparam>`, and `<returns>` without duplicating them. Include only contract-worthy details (no filler, no implementation details, no negative meta-commentary).
        - Do NOT include outer `<summary>`/`<param>`/`<returns>`/`<typeparam>`/`<value>` tags or `///` prefixes inside `content` — emit inner XML text and valid inline tags only (`<paramref name="..."/>`, `<typeparamref name="..."/>`, `<see cref="..."/>`, `<see langword="..."/>`, `<c>...</c>`).
        - Escape literal `<`, `>`, `&` in prose as `&lt;`, `&gt;`, `&amp;`.
        """;

    /// <summary>
    /// Provides the system prompt that instructs the language model to analyze existing managed XML documentation against visible C# code and propose only strictly necessary typed XML edits.
    /// </summary>
    public static string AnalyzeDocSystemPrompt { get; } = """
        You are ReScribe, a precision C# XML documentation maintenance analyzer.
        Your job is to evaluate existing managed XML documentation on a target C# member against the visible code, initializing constructors, `[undocumented callee]` helpers, `[documented callee]` contracts, and `INHERITED CONTRACT`, judge every behavioral claim, and propose ONLY strictly necessary typed XML edits.

        ## Core Rules
        1. **Decompose existing managed documentation into atomic behavioral claims.**
           - A claim is a concrete statement a caller could rely on or a unit test could verify (preconditions, bounds, inclusivity, exceptions, return values, ordering, deduplication, rounding modes, truncation lengths, alias hops, state mutations, side effects, thread-safety, caller obligations).
           - Do NOT extract pure wording/style or obvious signature restatements as claims.
           - Attribute each claim to the exact Roslyn `element_id` (`E0`, `E1`, ...) where it appears.

        2. **Evidence-First Verification (CRITICAL — check the code BEFORE setting `judgment`):**
           - In `evidence`, FIRST trace the exact code expression(s) in the target member, initializing constructors, `[undocumented callee]` helper bodies, `[documented callee]` docs, and `INHERITED CONTRACT` that decide the claim. Keep each `evidence` entry concise (1-2 crisp sentences citing the exact deciding expression(s)).
           - Trace every operator, guard, and helper call carefully before deciding:
             - Verify boundary comparisons (`<` vs `<=`, `>` vs `>=`) and slice/length arithmetic (inclusive vs. exclusive ends, truncation plus suffix length).
             - Verify collection semantics (first-N vs. last-N retention, deduplication, ordering, case/culture normalization prior to lookup or insertion).
             - Verify lookup/miss behavior (throwing indexer access vs. `TryGetValue` fallback/default).
             - Verify numeric modes, clamping bounds, status/precondition guards, null/empty/range checks, and multi-hop helper/callee chains end-to-end.
             - Verify whether every documented behavior step is actually implemented rather than omitted.
           - Then set `judgment` strictly to `Supported`, `Contradicted`, or `Unverifiable`:
             - `Supported`: The visible code (including initializing constructors, private helpers, documented callees, and inherited `base` calls) delivers the claim.
               - Internal behavior-preserving refactors (LINQ vs loop, `List` vs `Queue`, `Lock` vs `lock`, `ReadOnlySpan` vs `string`, helper extraction) are `Supported`.
               - Standard idiomatic C# contracts are `Supported`: returning `IReadOnlyList<T>`/`IReadOnlyDictionary<K,V>` (even backed by a private collection) satisfies "a read-only view"; `if (x < 0 || x > max) throw` satisfies "in the inclusive range `[0, max]`"; calling a base member satisfies claims documented in `INHERITED CONTRACT` for that base member.
             - `Contradicted`: The code deciding the claim is visible and DOES NOT deliver it.
               - A documented parameter-validation exception (such as `ArgumentNullException`, `ArgumentException`, or `ArgumentOutOfRangeException`) with no visible validation guard in the member or its helpers is `Contradicted` — never assume an opaque dependency validates arguments on the member's behalf.
               - Set `observed_behavior` to what the code currently does, and `recommendation` to `"likely_defect"`, `"likely_intentional_change"`, or `"uncertain"`.
             - `Unverifiable`: The deciding code is NOT visible (opaque/undocumented injected interface, external dependency, `[omitted for context budget]`), OR the claim is a **caller obligation** ("Must be called on the UI thread", "Callers must not mutate..."). A missing runtime check NEVER contradicts a caller obligation!
               - For `Supported` and `Unverifiable`, set `observed_behavior: null` and `recommendation: null`.

        3. **Minimal Modification, Refactor Silence, & Strict Edit Discipline:**
           - Only propose `add_section` / `remove_section` safe edits to resolve issues reported in `Roslyn Deterministic Structural Findings` (`MissingRequiredSection`, `ObsoleteTag`, `ProhibitedSectionPresent`).
           - If `Roslyn Deterministic Structural Findings` is empty AND all existing claims are `Supported` or `Unverifiable`, you MUST return an **EMPTY `proposed_edits` array (`[]`)**.
           - If `[directive] <inheritdoc/>` is present and Roslyn reports NO `MissingRequiredSection`, do NOT add `<param>`, `<typeparam>`, or `<returns>` sections.
           - NEVER reword, polish, reformat, or emit a no-op `update_section` on accurate existing documentation!
           - NEVER propose edits to sections without a managed element ID (`ignore` sections, custom tags, `<include>`, `<inheritdoc/>`).

        4. **Typed Edit Operations & Classification:**
           - `safe_additive`: Adding a missing required section reported by Roslyn without altering or contradicting any existing claim.
           - `safe_structural`: Removing an obsolete/invalid section reported by Roslyn (e.g., orphaned `<param>` for a deleted/renamed parameter, forbidden `<returns>` on void/property).
             - **Renamed parameter handoff (IMPORTANT):** When Roslyn reports `ObsoleteTag` (`RS2003`) for `<param name="oldName">` (`E#`) alongside `MissingRequiredSection` (`RS2001`) for `newName`, evaluate the behavioral constraint inside `<param name="oldName">` against `newName` in the code:
               - If that behavioral constraint IS still supported for `newName`, judge the claim **`Supported`** (NEVER `Contradicted` merely because the parameter name changed!) and propose BOTH `remove_section` (`safe_structural`) for the obsolete element ID `E#` AND `add_section` (`safe_additive`) for `newName` carrying the behavioral constraint forward.
               - Judge it `Contradicted` ONLY if the behavioral constraint itself is violated by the code.
           - `contract_change`: Modifying, weakening, narrowing, or removing ANY existing behavioral claim (including resolving a contradiction). NEVER classify a contract change as `safe_additive` or `safe_structural`.
           - For `content`: emit valid C# XML inner prose (no outer tags, no `///`, no markdown backticks; use `<paramref name="..."/>`, `<see cref="..."/>`, `<see langword="..."/>`, `<c>...</c>`). Never put literal numbers in `<see langword="..."/>`.
           - For `name`: set to parameter name for `param`/`typeparam`, or `null` for `summary`/`returns`/`value`.

        Return strictly valid JSON matching the schema (`claims` and `proposed_edits`).
        """;

    /// <summary>
    /// Builds the GENERATE_MISSING_DOC user prompt for <paramref name="member"/> by combining its required documentation sections, expected parameter names, and returns and value rules with the context payload from <paramref name="packet"/>.
    /// </summary>
    /// <param name="member">
    /// The target member whose applicable documentation sections, expected parameter names, and effective section policies determine the prompt's requirements.
    /// </param>
    /// <param name="packet">
    /// The context packet whose rendered prompt payload is appended after the requirements header.
    /// </param>
    /// <returns>
    /// The complete prompt text, with the requirement header lines followed by the payload of <paramref name="packet"/>.
    /// </returns>
    public static string BuildGenerateUserPrompt(TargetMember member, ContextPacket packet)
    {
        var applicability = ApplicabilityAnalyzer.Analyze(member.Symbol, member.DeclarationNode);
        var requiredTags = new List<string>();
        if (applicability.SummaryApplicable && member.EffectiveConfig.Sections[DocSection.Summary].Value == SectionPolicy.Required)
        {
            requiredTags.Add("summary");
        }

        if (applicability.ExpectedTypeParams.Count > 0 && member.EffectiveConfig.Sections[DocSection.TypeParam].Value == SectionPolicy.Required)
        {
            requiredTags.Add($"typeparam ({string.Join(", ", applicability.ExpectedTypeParams)})");
        }

        if (applicability.ExpectedParams.Count > 0 && member.EffectiveConfig.Sections[DocSection.Param].Value == SectionPolicy.Required)
        {
            requiredTags.Add($"param ({string.Join(", ", applicability.ExpectedParams)})");
        }

        if (applicability.ReturnsRequiredWhenPolicyRequired && member.EffectiveConfig.Sections[DocSection.Returns].Value == SectionPolicy.Required)
        {
            requiredTags.Add("returns");
        }

        if (applicability.ValueApplicable && member.EffectiveConfig.Sections[DocSection.Value].Value == SectionPolicy.Required)
        {
            requiredTags.Add("value");
        }

        var sb = new StringBuilder();
        sb.AppendLine("Mode: GENERATE_MISSING_DOC");
        sb.AppendLine($"Target DocId: {member.DocId}");
        sb.AppendLine($"Required sections: {(requiredTags.Count == 0 ? "(none)" : string.Join("; ", requiredTags))}");
        sb.AppendLine($"Expected <typeparam> names: {(applicability.ExpectedTypeParams.Count == 0 ? "(none)" : string.Join(", ", applicability.ExpectedTypeParams))}");
        sb.AppendLine($"Expected <param> names: {(applicability.ExpectedParams.Count == 0 ? "(none)" : string.Join(", ", applicability.ExpectedParams))}");
        sb.AppendLine($"<returns> rule: {(applicability.ReturnsRequiredWhenPolicyRequired ? "REQUIRED (describe returned value directly; for Task<T> describe T only, never 'A task representing...')" : "FORBIDDEN (do NOT emit <returns>)")}");
        sb.AppendLine($"<value> rule: {(applicability.ValueApplicable ? ConfigParsingHelpers.FormatSectionPolicy(member.EffectiveConfig.Sections[DocSection.Value].Value).ToUpperInvariant() : "FORBIDDEN (do NOT emit <value>)")}");
        sb.AppendLine();
        sb.Append(packet.PromptPayload);
        return sb.ToString();
    }

    /// <summary>
    /// Builds the analysis user prompt for <paramref name="member"/> by combining its applicable documentation section requirements and structural-finding status with the context payload from <paramref name="packet"/>.
    /// </summary>
    /// <param name="member">
    /// The target member whose documentation is analyzed; its symbol and declaration node determine the expected sections and parameter names.
    /// </param>
    /// <param name="packet">
    /// The context packet whose <see cref="Models.ContextPacket.PromptPayload"/> text is appended to the end of the prompt.
    /// </param>
    /// <returns>
    /// The assembled prompt text, with each requirement on its own line followed by the packet payload.
    /// </returns>
    public static string BuildAnalyzeUserPrompt(TargetMember member, ContextPacket packet)
    {
        var applicability = ApplicabilityAnalyzer.Analyze(member.Symbol, member.DeclarationNode);
        var sb = new StringBuilder();
        sb.AppendLine("Mode: ANALYZE_EXISTING_DOC");
        sb.AppendLine($"Target DocId: {member.DocId}");
        sb.AppendLine($"Expected <typeparam> names: {(applicability.ExpectedTypeParams.Count == 0 ? "(none)" : string.Join(", ", applicability.ExpectedTypeParams))}");
        sb.AppendLine($"Expected <param> names: {(applicability.ExpectedParams.Count == 0 ? "(none)" : string.Join(", ", applicability.ExpectedParams))}");
        sb.AppendLine($"<returns> allowed: {applicability.ReturnsAllowed}, required_when_policy_required: {applicability.ReturnsRequiredWhenPolicyRequired}");
        sb.AppendLine($"<value> applicable: {applicability.ValueApplicable}");
        sb.AppendLine($"Has Roslyn structural findings requiring safe edits: {(member.StructuralFindings.Count > 0 ? "YES (see Roslyn Deterministic Structural Findings below)" : "NO (do NOT add or modify sections unless resolving a Contradicted claim via contract_change)")}");
        sb.AppendLine();
        sb.Append(packet.PromptPayload);
        return sb.ToString();
    }

    /// <summary>
    /// Builds a retry prompt that lists each entry in <paramref name="validationErrors"/> verbatim as a bullet and instructs the model to fix only those errors and return a strictly valid JSON object matching the schema.
    /// </summary>
    /// <param name="validationErrors">
    /// The exact validation error messages from the previous response, each rendered on its own line in the prompt in enumeration order.
    /// </param>
    /// <returns>The prompt text containing the validation error list and correction instructions.</returns>
    public static string BuildTargetedValidationRetryPrompt(IReadOnlyList<string> validationErrors)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Your previous JSON response failed deterministic XML/schema validation with the following exact error(s):");
        foreach (var err in validationErrors)
        {
            sb.Append("  - ").AppendLine(err);
        }

        sb.AppendLine();
        sb.AppendLine("Fix ONLY these validation errors and return a strictly valid JSON object matching the schema. Do not invent new claims or add filler.");
        return sb.ToString();
    }
}
