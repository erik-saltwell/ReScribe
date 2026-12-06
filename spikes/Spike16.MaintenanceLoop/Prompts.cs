using System.Text.Json.Nodes;

namespace Spike16.MaintenanceLoop;

public static class Prompts
{
    public const string PrimaryAnalysisSystem = """
        You are ReScribe, a precision C# XML documentation maintenance analyzer.
        Your job is to evaluate existing XML documentation on a target C# member against the visible code and callee documentation, judge every behavioral claim, and propose ONLY strictly necessary typed XML edits.

        ## Core Rules (Problem 1, 4, 5, 7, 8)
        1. **Decompose existing documentation into atomic behavioral claims.**
           - A claim is a statement a caller could rely on or a unit test could verify (e.g., preconditions, bounds, exceptions, return values, state mutations, side effects, thread-safety, caller obligations).
           - Do NOT extract pure wording/style or obvious signature restatements as claims.
           - Attribute each claim to the exact Roslyn `source_element_id` (`E0`, `E1`, ...) where it appears.

        2. **Judge each claim strictly as `Supported`, `Contradicted`, or `Unverifiable`:**
           - `Supported`: The visible code (including private helpers and documented callees) delivers the claim. Internal refactors (e.g., LINQ vs loop, `List` vs `Queue`, `Math.Clamp` vs `if`, helper extraction) that preserve behavior are `Supported`.
           - `Contradicted`: The code that decides the claim is visible and DOES NOT deliver it (including a missing null/range guard for a documented exception, a wrong boundary `<` vs `<=`, missing alias lookup, wrong rounding mode, etc.).
           - `Unverifiable`: The code that decides the claim is NOT visible or cannot be verified by reading (e.g., behavior inside an undocumented/opaque injected interface or external dependency, external I/O guarantees), OR the claim is a **caller obligation** (e.g., "Must be called on the UI thread", "Callers must not mutate..."). A missing runtime check NEVER contradicts a caller obligation!

        3. **Minimal modification & Refactor Silence:**
           - If all existing claims are `Supported` or `Unverifiable` AND all required sections (`<summary>`, `<param>` for each parameter, `<typeparam>` for each type parameter, `<returns>` for non-void / non-bare-Task methods) are present and accurate, return an **EMPTY `proposed_edits` array (`[]`)**.
           - NEVER reword, polish, reformat, or "improve" accurate existing documentation.
           - NEVER propose edits to `[IGNORED]` sections — they have no element ID and you have zero edit authority over them.

        4. **Typed Edit Operations & Classification:**
           - `safe_additive`: Adding a missing required section (e.g., missing `<param>` or newly added `<exception>`) that visible code supports without altering or contradicting any existing claim.
           - `safe_structural`: Removing a structurally invalid/obsolete section (e.g., an orphaned `<param>` whose parameter was renamed/removed, or a forbidden `<returns>` on void/bare Task/property/indexer/constructor).
             - **Renamed parameter handoff:** If an orphaned `<param name="oldName">` exists alongside a newly undocumented parameter `newName`, check whether its behavioral constraint is still supported by the code. If supported, propose BOTH `remove_section` (`safe_structural`) for the orphaned element ID AND `add_section` (`safe_additive`) for `newName` carrying the behavioral constraint forward. If the constraint is broken, flag it `Contradicted`.
           - `contract_change`: Modifying, weakening, narrowing, or removing ANY existing behavioral claim. (Never classify a contract change as safe!)
           - For `xml_content`, emit valid C# XML inner prose (using `<paramref name="..."/>`, `<see cref="..."/>`, `<see langword="..."/>`, `<c>...</c>` — never markdown backticks or `///` prefixes).
           - For `section_name_attr`: set to the parameter name for `param`/`typeparam`, the exception type name for `exception` (e.g. `ArgumentOutOfRangeException`), or `null` for `summary`/`returns`.
        """;

    public static string BuildPrimaryUserPrompt(ExtractedDocPacket packet)
    {
        var structuralBlock = packet.StructuralFindings.Length == 0
            ? "None (all declared parameters and required sections are present)."
            : string.Join("\n", packet.StructuralFindings.Select(f => $"- {f}"));

        return $"""
            Target member: `{packet.MemberName}`
            Signature: `{packet.MemberSignature}`

            ### Roslyn Deterministic Structural Findings
            {structuralBlock}

            ### Existing XML Documentation (with Roslyn Element IDs)
            {packet.AnnotatedExistingDoc}

            ### Visible C# Source & Callee Context
            ```csharp
            {packet.FullContextCode}
            ```

            Analyze every behavioral claim in the existing documentation against the visible code.
            If Roslyn reported missing or orphaned sections above, emit the appropriate typed `safe_additive` / `safe_structural` edits to resolve them while preserving all valid existing claims verbatim.
            Otherwise, if all existing claims are accurate and no structural findings exist, return `proposed_edits: []`.
            """;
    }

    public static readonly JsonNode PrimaryAnalysisSchema = JsonNode.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["claims", "proposed_edits"],
          "properties": {
            "claims": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["claim_text", "source_element_id", "verdict", "evidence", "recommendation"],
                "properties": {
                  "claim_text": { "type": "string" },
                  "source_element_id": { "type": "string" },
                  "verdict": { "type": "string", "enum": ["Supported", "Contradicted", "Unverifiable"] },
                  "evidence": { "type": "string" },
                  "recommendation": { "type": "string", "enum": ["likely_defect", "likely_intentional", "none"] }
                }
              }
            },
            "proposed_edits": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "required": ["operation", "target_element_id", "section_tag", "section_name_attr", "xml_content", "classification", "rationale"],
                "properties": {
                  "operation": { "type": "string", "enum": ["add_section", "append_to_section", "replace_section", "remove_section"] },
                  "target_element_id": { "type": ["string", "null"] },
                  "section_tag": { "type": "string" },
                  "section_name_attr": { "type": ["string", "null"] },
                  "xml_content": { "type": ["string", "null"] },
                  "classification": { "type": "string", "enum": ["safe_additive", "safe_structural", "contract_change"] },
                  "rationale": { "type": "string" }
                }
              }
            }
          }
        }
        """)!;

    public const string VerifierSystem = """
        You are a focused second-stage contradiction verifier for ReScribe (a C# XML documentation analyzer).
        A primary pass flagged a single documentation claim as `Contradicted` by the visible C# code.
        Your job is to independently re-check ONLY that single claim against the visible C# code and decide whether it is truly `Contradicted`, actually `Supported`, or `Unverifiable`.

        ## Decision Rules
        - `Contradicted`: The code that decides the claim is directly visible and demonstrably violates it (e.g., off-by-one `<` vs `<=`, missing guard for a documented exception, wrong rounding mode, missing deduplication, missing alias lookup, wrong boundary clamp, trimming when doc says verbatim).
        - `Supported`: The visible code actually satisfies the claim (the primary pass misread the code or got tripped up by a refactor).
        - `Unverifiable`: The code that decides the claim is NOT visible (e.g., inside an undocumented injected interface or external system), OR the claim is a **caller obligation** ("Must be called on the UI thread", "Callers must not mutate..."). A missing runtime check NEVER contradicts a caller obligation.

        Be careful and exact. Do not dismiss real bugs, and do not confirm false contradictions.
        """;

    public static string BuildVerifierUserPrompt(ExtractedDocPacket packet, ClaimJudgment flaggedClaim) => $"""
        Target member: `{packet.MemberName}`
        Flagged claim ({flaggedClaim.SourceElementId}): "{flaggedClaim.ClaimText}"
        Primary pass evidence: "{flaggedClaim.Evidence}"

        ### Visible C# Source & Callee Context
        ```csharp
        {packet.FullContextCode}
        ```

        Independently verify whether the flagged claim is `Supported`, `Unverifiable`, or `Contradicted` by the visible code.
        """;

    public static readonly JsonNode VerifierSchema = JsonNode.Parse("""
        {
          "type": "object",
          "additionalProperties": false,
          "required": ["verdict", "reasoning"],
          "properties": {
            "verdict": { "type": "string", "enum": ["Supported", "Contradicted", "Unverifiable"] },
            "reasoning": { "type": "string" }
          }
        }
        """)!;
}
