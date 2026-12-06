using System.Text.Json.Nodes;

namespace Spike14.CommentQuality;

public static class Prompts
{
    public static readonly string[] RubricDimensions =
    [
        "no_impl_leakage",
        "no_filler",
        "evidence_grounded",
        "testable_contract",
        "csharp_xml_conventions"
    ];

    public const string RubricText = """
        ReScribe V1 Documentation Quality Rubric (5 binary PASS/FAIL dimensions):
        1. no_impl_leakage (Observable Behavior Only & Refactor Stability):
           Describe WHAT the member accomplishes, returns, mutates, throws, or triggers externally — NEVER HOW it is implemented.
           FORBIDDEN: internal data structures (HashSet, Dictionary, Queue, List, array/buffer), loops/LINQ/control-flow mechanics, private helper names, internal fields (_cache, _sync, _cells), internal caching/memoization, ConfigureAwait.
           A clean behavior-preserving refactor must leave every sentence accurate.
        2. no_filler (Non-Redundant Concision):
           Every sentence and tag must add contract value not already obvious from names/types.
           FORBIDDEN: hollow signature restatements ("Gets the user.", "The items.", "Initializes a new instance of..."), boilerplate ("A task representing the asynchronous operation.", "This method is responsible for..."), or repeating the exact same facts in summary and param/returns.
           Keep <summary> concise (typically 1-2 crisp sentences).
        3. evidence_grounded (Evidence-Grounded Accuracy):
           Every behavioral claim must be strictly backed by the visible code and visible callee docs.
           ZERO factual errors and ZERO invented guarantees (do NOT claim thread-safety, retries, database/file persistence, sorting, or exceptions unless explicitly evidenced in visible code).
           For opaque/undocumented injected interfaces, describe only what is visibly delegated without guessing hidden behavior.
        4. testable_contract (Black-Box Contract & Testability):
           Concrete enough for a caller or coding agent to use and write black-box unit tests WITHOUT reading the body:
           state key preconditions, inclusive vs. exclusive bounds, null/empty/zero/miss semantics, return invariants (order, dedup, rounding mode, clamping), observable state changes/side effects, and explicitly thrown exception types.
           Avoid vague hand-waving ("Processes the input", "Handles timeout").
        5. csharp_xml_conventions (C# Member-Kind & XML Conventions):
           Valid XML fragments only (NO markdown backticks; use <paramref name="..."/>, <typeparamref name="..."/>, <see cref="..."/>, <see langword="null"/>/<see langword="true"/>/<see langword="false"/>, <c>...</c>).
           Match exact <param> and <typeparam> names.
           Emit <returns> ONLY for non-void methods returning a value (including Task<T>, where <returns> describes the resulting T).
           NEVER emit <returns> on void, bare Task/ValueTask, properties, indexers, or constructors.
           Use third-person singular indicative for methods ("Returns...", "Deletes...").
        """;

    public const string ContrastingExamples = """
        Contrasting Good vs. Bad Examples:

        Example 1 (Data-processing with helper & HashSet):
        BAD:
        <summary>Iterates over <paramref name="rawTags"/>, calls CleanOne, stores unique items in a HashSet, and uses LINQ OrderBy.</summary>
        GOOD:
        <summary>Returns trimmed, lowercase, case-insensitively deduplicated tags in ascending ordinal order, ignoring null or whitespace-only entries. Throws <see cref="ArgumentNullException"/> if <paramref name="rawTags"/> is <see langword="null"/>.</summary>

        Example 2 (Opaque async Task dispatcher):
        BAD:
        <summary>Validates and reliably persists the audit entry with retries.</summary>
        <returns>A task representing the asynchronous operation.</returns>
        GOOD:
        <summary>Forwards <paramref name="entry"/> to the configured audit sink and increments <see cref="DispatchedCount"/> upon completion. Throws <see cref="ArgumentNullException"/> if <paramref name="entry"/> is <see langword="null"/>.</summary>
        (returns = null because bare Task has no result value)

        Example 3 (Boundary method):
        BAD:
        <summary>Extracts a slice from `items`.</summary>
        <param name="items">The items.</param>
        <param name="start">The start.</param>
        <param name="end">The end.</param>
        GOOD:
        <summary>Returns a new list containing the elements from <paramref name="start"/> through <paramref name="end"/> inclusive without modifying <paramref name="items"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="items"/> is <see langword="null"/>, or <see cref="ArgumentOutOfRangeException"/> if <paramref name="start"/> is negative, <paramref name="end"/> is less than <paramref name="start"/>, or <paramref name="end"/> is not less than the item count.</summary>
        """;

    // =========================================================================
    // Pipeline A: Single-Pass Rubric + Contrasting Examples
    // =========================================================================
    public static string PipelineASystem => $"""
        You are ReScribe, a precision C# XML documentation generator for developers and coding agents.
        Generate concise, trustworthy XML documentation for the single target C# member in the provided context.

        {RubricText}

        {ContrastingExamples}

        Return strictly valid JSON matching the schema. Do NOT include outer <summary>/<param>/<returns> tags inside field strings (only inner text and inline XML tags like <paramref name="x"/>, <see cref="T"/>, <see langword="null"/>, <c>0</c>). Escape any literal < or > or & in prose as &lt;, &gt;, &amp;.
        """;

    public static string BuildMemberPrompt(EvalCase c) => $"""
        Target member: {c.MemberName}
        Member kind: {c.Kind}
        Required <typeparam> names: {(c.ExpectedTypeParams.Length == 0 ? "(none — return empty array)" : string.Join(", ", c.ExpectedTypeParams))}
        Required <param> names: {(c.ExpectedParams.Length == 0 ? "(none — return empty array)" : string.Join(", ", c.ExpectedParams))}
        <returns> rule: {(c.RequiresReturns ? "REQUIRED (describe the returned value; for Task<T> describe T)" : "FORBIDDEN (must be null)")}

        C# Context:
        ```csharp
        {c.ContextSnippet}
        ```
        """;

    // =========================================================================
    // Pipeline B: Two-Step Effect Extraction (IR -> Prose)
    // =========================================================================
    public static string PipelineBStep1System => """
        You are a behavioral contract extractor for C# code.
        Extract ONLY the externally observable behavioral contract of the target C# member as structured JSON.
        Rules:
        - Capture: primary observable effect, preconditions and exact inclusive/exclusive bounds, parameter semantics, return/empty/null/default semantics, observable state mutations & external calls, explicitly thrown exception types, and any opaque/unverifiable delegated behaviors.
        - STRICTLY OMIT internal implementation mechanics: do NOT mention internal data structures (HashSet, Dictionary, Queue, List, arrays/buffers), loops, LINQ, private helper names, internal fields, internal caching/memoization, or ConfigureAwait.
        - STRICTLY GROUNDED: never invent guarantees (no guessed thread-safety, retries, persistence, or exceptions not evidenced in visible code or callee docs).
        """;

    public static string PipelineBStep2System => $"""
        You are ReScribe, a precision C# XML documentation writer.
        Draft concise, high-density C# XML documentation for the target member using ONLY its signature and the extracted behavioral contract JSON below.

        {RubricText}

        {ContrastingExamples}

        Synthesize the extracted facts into crisp, non-repetitive prose — do NOT mechanically repeat every JSON item across both <summary> and <param>/<returns>.
        Return strictly valid JSON matching the schema. Do NOT include outer <summary>/<param>/<returns> tags inside field strings; escape literal <, >, & in prose.
        """;

    public static string BuildPipelineBStep2User(EvalCase c, string extractedJson) => $"""
        Target member: {c.MemberName}
        Member kind: {c.Kind}
        Required <typeparam> names: {(c.ExpectedTypeParams.Length == 0 ? "(none — return empty array)" : string.Join(", ", c.ExpectedTypeParams))}
        Required <param> names: {(c.ExpectedParams.Length == 0 ? "(none — return empty array)" : string.Join(", ", c.ExpectedParams))}
        <returns> rule: {(c.RequiresReturns ? "REQUIRED (describe the returned value; for Task<T> describe T)" : "FORBIDDEN (must be null)")}

        Member signature (no body):
        ```csharp
        {c.SignatureStubForBlackBoxTest.Replace("{{XML_DOC}}", "").Trim()}
        ```

        Extracted behavioral contract (ground truth from Step 1):
        ```json
        {extractedJson}
        ```
        """;

    // =========================================================================
    // Pipeline C: Cheap Per-Dimension Judge (Batched & Single-Dimension) + Regen
    // =========================================================================
    public static string JudgeBatchedSystem => $"""
        You are a strict, calibrated binary quality judge for C# XML documentation comments.
        Evaluate the candidate XML documentation against the visible C# context on ALL 5 rubric dimensions independently.

        {RubricText}

        Calibration rules (CRITICAL):
        - PASS is the expected verdict unless a concrete, unambiguous failure trigger fires. Do NOT nitpick phrasing preferences or invent flaws in already-good docs.
        - Do NOT reward length or penalize concise accurate summaries.
        - FAIL `no_impl_leakage` ONLY if the doc mentions internal mechanics (data structures, private helpers, internal fields/caches, loops/LINQ, ConfigureAwait) that a clean refactor could change.
        - FAIL `no_filler` ONLY if there is clear signature-restatement filler, boilerplate ("Initializes a new instance...", "A task representing..."), or wasteful redundancy.
        - FAIL `evidence_grounded` ONLY if the doc states something false or invents a guarantee not supported by visible code/callee docs.
        - FAIL `testable_contract` ONLY if the doc is vague hand-waving OR omits a material visible behavioral rule (inclusive/exclusive bound, null/empty/default outcome, rounding/clamping rule, key side effect, or explicitly thrown exception) that a black-box test needs.
        - FAIL `csharp_xml_conventions` ONLY if XML tags, param/typeparam names, <returns> applicability, or C# doc conventions (e.g. markdown backticks, <returns> on bare Task/property/indexer/ctor) are violated.
        - For each dimension return pass (true/false) and a crisp 1-sentence critique (empty string if pass=true).
        """;

    public static string BuildJudgeUser(EvalCase c, string candidateXml) => $"""
        Target member: {c.MemberName} (Kind: {c.Kind})
        Expected <typeparam>: {(c.ExpectedTypeParams.Length == 0 ? "(none)" : string.Join(", ", c.ExpectedTypeParams))}
        Expected <param>: {(c.ExpectedParams.Length == 0 ? "(none)" : string.Join(", ", c.ExpectedParams))}
        <returns> required: {c.RequiresReturns}, forbidden: {c.ForbidsReturns}

        Visible C# Context:
        ```csharp
        {c.ContextSnippet}
        ```

        Candidate XML Documentation:
        ```csharp
        {candidateXml}
        ```
        """;

    public static string JudgeSingleDimensionSystem(string dimension)
    {
        var spec = dimension switch
        {
            "no_impl_leakage" => "no_impl_leakage: PASS if the doc describes ONLY externally observable behavior and would survive a clean refactor. FAIL ONLY if it mentions internal data structures (HashSet, Dictionary, Queue, List, array/buffer), loops/LINQ, private helper names, internal fields/caches, or ConfigureAwait.",
            "no_filler" => "no_filler: PASS if every sentence and tag adds non-obvious contract information concisely. FAIL ONLY if it contains hollow signature restatements ('The items.', 'Gets the X.'), boilerplate ('Initializes a new instance...', 'A task representing...'), or clear wasteful repetition.",
            "evidence_grounded" => "evidence_grounded: PASS if every claim is strictly supported by visible code and visible callee docs. FAIL ONLY if a claim is factually wrong or invents an unsupported guarantee (thread-safety, retries, persistence, sorting, exceptions).",
            "testable_contract" => "testable_contract: PASS if a coding agent could call and write black-box unit tests from the signature + doc alone. FAIL ONLY if it is vague hand-waving OR omits a material visible boundary, null/empty/default behavior, rounding/clamping rule, state mutation/side effect, or explicitly thrown exception.",
            "csharp_xml_conventions" => "csharp_xml_conventions: PASS if XML markup, exact param/typeparam names, C# voice, and Problem 8 <returns> rules (NO <returns> on void, bare Task/ValueTask, properties, indexers, constructors; NO markdown backticks) are followed. FAIL ONLY on a concrete violation.",
            _ => throw new ArgumentOutOfRangeException(nameof(dimension))
        };

        return $"""
            You are a calibrated binary quality evaluator checking one rubric dimension of a C# XML documentation comment.
            Dimension to evaluate:
            {spec}

            Calibration guidance:
            - Default to pass=true unless a concrete violation is present. Do not nitpick phrasing preferences.
            - Do not reward unnecessary verbosity.
            - Return JSON with pass (boolean) and critique (one short sentence when pass is false, empty string when pass is true).
            """;
    }

    public static string RegenSystem => $"""
        You are ReScribe refining a draft C# XML documentation comment to fix ONLY the specific failed quality checks reported below.

        {RubricText}

        CRITICAL ANTI-BLOAT & ANTI-HALLUCINATION GUARDRAILS:
        - Fix ONLY the failed checks; preserve accurate, concise wording from the draft wherever possible.
        - Do NOT pad or lengthen the comment unnecessarily to "look thorough". Keep it crisp and dense.
        - NEVER invent guarantees, exceptions, or behaviors not explicitly present in the visible C# context just to appease a critique. If a critique asks for something not evidenced in the code, ignore that part of the critique.
        - Return strictly valid JSON matching the schema (no outer tags inside field strings; escape literal <, >, & in prose).
        """;

    public static string BuildRegenUser(EvalCase c, string currentXml, string[] deterministicErrors, DimensionVerdict[] failedVerdicts)
    {
        var issues = new List<string>();
        foreach (var err in deterministicErrors)
            issues.Add($"- [deterministic_xml] {err}");
        foreach (var v in failedVerdicts)
            issues.Add($"- [{v.Dimension}] {v.Critique}");

        return $"""
            {BuildMemberPrompt(c)}

            Current Draft XML Documentation:
            ```csharp
            {currentXml}
            ```

            Failed Checks to Fix:
            {string.Join("\n", issues)}
            """;
    }

    // =========================================================================
    // Frontier Oracle Evaluator (Problem 2 Claim Scoring)
    // =========================================================================
    public static string ClaimEvalSystem => """
        You are an objective evaluation oracle scoring generated C# XML documentation against an independently authored behavioral claim list and a forbidden implementation-detail list.

        Scoring rules:
        1. claim_scores: For EACH ground-truth atomic claim in the list, set covered=true ONLY if a careful developer or coding agent reading the XML documentation alone (without seeing the body) would know that behavioral rule. Paraphrasing is fine; vague hints that omit the actual boundary/exception/rule do NOT count as covered.
        2. incorrect_or_invented_claims: List every statement in the XML doc that is factually false against the visible C# code OR invents a guarantee not evidenced in the visible code/callee docs (e.g., claiming thread-safety, retries, persistence, or exceptions that do not exist). Empty array if none.
        3. unnecessary_or_impl_detail_claims: List every phrase in the XML doc that leaks internal implementation mechanics (internal data structures, private helper names, internal caching, loops/LINQ, internal fields, ConfigureAwait) OR adds hollow boilerplate filler ("A task representing the asynchronous operation", "Initializes a new instance of..."). Empty array if none.
        Be strict, consistent, and objective.
        """;

    public static string BuildClaimEvalUser(EvalCase c, string candidateXml) => $"""
        Target member: {c.MemberName} (Kind: {c.Kind})

        Visible C# Code Context:
        ```csharp
        {c.ContextSnippet}
        ```

        Ground-Truth Atomic Behavioral Claims (score each one in exact order):
        {string.Join("\n", c.AtomicClaims.Select((cl, i) => $"{i + 1}. {cl}"))}

        Known Internal Implementation Details That Must NOT Leak:
        {string.Join(", ", c.ForbiddenImplDetails)}

        Candidate XML Documentation to Score:
        ```csharp
        {candidateXml}
        ```
        """;

    // =========================================================================
    // Downstream Black-Box Test Generator (NO IMPLEMENTATION BODY!)
    // =========================================================================
    public static string BlackBoxTestGenSystem => """
        You are a senior .NET QA engineer writing black-box C# unit tests from an API signature and its XML documentation ONLY.
        You do NOT have access to the implementation body.

        Write a concise, self-contained C# method body (statements only, no surrounding class/method declaration) that exercises the documented contract — including happy paths, documented boundaries, inclusive/exclusive edges, null/empty/zero handling, rounding/clamping, state transitions, and documented exceptions.
        Rules:
        - Every assertion MUST be strictly justified by the signature and XML documentation. Do NOT assert undocumented implementation guesses!
        - Throw `new Exception("reason")` whenever an assertion fails.
        - All target types are in namespace `EvalSubject` (already imported via `using EvalSubject;`).
        - You may define small helper fake classes INSIDE the provided `helper_types` field if interfaces like `IOrderStore`, `IEventBus`, `IClock`, `IAuditSink`, `IRetryExecutor`, `ILeaseRepository` are required by the constructor. Make helper types and their inspected members `public` or `internal`.
        - When calling generic methods with `null` arguments, always specify explicit type arguments (e.g. `BatchPartitioner.GroupTopByKey<string, char>(null!, ...)`).
        - Standard namespaces already imported: `System`, `System.Collections.Generic`, `System.Linq`, `System.Threading`, `System.Threading.Tasks`, `EvalSubject`.
        - Keep the test deterministic, synchronous at the outer level (use `.GetAwaiter().GetResult()` for async calls), and fast.
        """;

    // =========================================================================
    // Pipeline D: Single-Pass Contract-First Structured JSON (IR prefix + XML)
    // =========================================================================
    public static string PipelineDSystem => $"""
        You are ReScribe, a precision C# XML documentation generator for developers and coding agents.
        In ONE pass, first list the externally observable behavioral facts of the target C# member in the leading scratchpad fields (preconditions_and_bounds, return_and_empty_semantics, state_mutations_and_side_effects, observable_exceptions), strictly omitting internal implementation mechanics and never inventing unsupported guarantees.
        Then immediately synthesize those facts into concise, high-density C# XML documentation in summary, type_params, params, and returns.

        {RubricText}

        {ContrastingExamples}

        Synthesize crisply — do NOT mechanically duplicate every fact across both summary and param/returns, and keep summary concise (1-2 crisp sentences covering all material bounds, null/empty/default semantics, side effects, and thrown exception types).
        Return strictly valid JSON matching the schema. Do NOT include outer <summary>/<param>/<returns> tags inside field strings; escape literal <, >, & in prose.
        """;

    public static JsonNode ContractFirstXmlDocSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "preconditions_and_bounds": { "type": "array", "items": { "type": "string" } },
            "return_and_empty_semantics": { "type": ["string", "null"] },
            "state_mutations_and_side_effects": { "type": "array", "items": { "type": "string" } },
            "observable_exceptions": { "type": "array", "items": { "type": "string" } },
            "summary": { "type": "string" },
            "type_params": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"],
                "additionalProperties": false
              }
            },
            "params": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"],
                "additionalProperties": false
              }
            },
            "returns": { "type": ["string", "null"] }
          },
          "required": [
            "preconditions_and_bounds",
            "return_and_empty_semantics",
            "state_mutations_and_side_effects",
            "observable_exceptions",
            "summary",
            "type_params",
            "params",
            "returns"
          ],
          "additionalProperties": false
        }
        """)!;

    public static string BuildBlackBoxTestGenUser(EvalCase c, string candidateXml) => $"""
        Write black-box C# test assertions for `{c.MemberName}` based ONLY on this documented API surface:

        ```csharp
        namespace EvalSubject;

        {c.SignatureStubForBlackBoxTest.Replace("{{XML_DOC}}", candidateXml)}
        ```
        """;

    // =========================================================================
    // JSON Schemas (flat, portable, additionalProperties: false per Problem 9)
    // =========================================================================
    public static JsonNode XmlDocDraftSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "summary": { "type": "string" },
            "type_params": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"],
                "additionalProperties": false
              }
            },
            "params": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"],
                "additionalProperties": false
              }
            },
            "returns": { "type": ["string", "null"] }
          },
          "required": ["summary", "type_params", "params", "returns"],
          "additionalProperties": false
        }
        """)!;

    public static JsonNode ExtractedContractSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "primary_effect": { "type": "string" },
            "preconditions_and_bounds": { "type": "array", "items": { "type": "string" } },
            "parameter_semantics": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"],
                "additionalProperties": false
              }
            },
            "type_parameter_semantics": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "name": { "type": "string" },
                  "description": { "type": "string" }
                },
                "required": ["name", "description"],
                "additionalProperties": false
              }
            },
            "return_semantics": { "type": ["string", "null"] },
            "state_mutations_and_side_effects": { "type": "array", "items": { "type": "string" } },
            "observable_exceptions": { "type": "array", "items": { "type": "string" } },
            "opaque_or_unverifiable": { "type": "array", "items": { "type": "string" } }
          },
          "required": [
            "primary_effect",
            "preconditions_and_bounds",
            "parameter_semantics",
            "type_parameter_semantics",
            "return_semantics",
            "state_mutations_and_side_effects",
            "observable_exceptions",
            "opaque_or_unverifiable"
          ],
          "additionalProperties": false
        }
        """)!;

    public static JsonNode BatchedJudgeSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "verdicts": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "dimension": {
                    "type": "string",
                    "enum": [
                      "no_impl_leakage",
                      "no_filler",
                      "evidence_grounded",
                      "testable_contract",
                      "csharp_xml_conventions"
                    ]
                  },
                  "pass": { "type": "boolean" },
                  "critique": { "type": "string" }
                },
                "required": ["dimension", "pass", "critique"],
                "additionalProperties": false
              }
            }
          },
          "required": ["verdicts"],
          "additionalProperties": false
        }
        """)!;

    public static JsonNode SingleDimensionJudgeSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "pass": { "type": "boolean" },
            "critique": { "type": "string" }
          },
          "required": ["pass", "critique"],
          "additionalProperties": false
        }
        """)!;

    public static JsonNode ClaimEvalSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "claim_scores": {
              "type": "array",
              "items": {
                "type": "object",
                "properties": {
                  "claim": { "type": "string" },
                  "covered": { "type": "boolean" },
                  "note": { "type": "string" }
                },
                "required": ["claim", "covered", "note"],
                "additionalProperties": false
              }
            },
            "incorrect_or_invented_claims": { "type": "array", "items": { "type": "string" } },
            "unnecessary_or_impl_detail_claims": { "type": "array", "items": { "type": "string" } }
          },
          "required": ["claim_scores", "incorrect_or_invented_claims", "unnecessary_or_impl_detail_claims"],
          "additionalProperties": false
        }
        """)!;

    public static JsonNode BlackBoxTestCodeSchema => JsonNode.Parse("""
        {
          "type": "object",
          "properties": {
            "helper_types": { "type": "string" },
            "test_body": { "type": "string" }
          },
          "required": ["helper_types", "test_body"],
          "additionalProperties": false
        }
        """)!;
}
