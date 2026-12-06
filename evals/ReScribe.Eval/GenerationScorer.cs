using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using ReScribe.Core.Llm;
using ReScribe.Eval.Models;

namespace ReScribe.Eval;

/// <summary>
/// Scores generated XML documentation against the case's independently authored <c>atomic_claims</c>
/// (claim coverage, incorrect claims, implementation leakage, filler) and optionally runs a downstream
/// Roslyn black-box test defect catch probe (Brief §10 / Spike 14).
/// </summary>
public static class GenerationScorer
{
    public static ChatResponseFormatJson ClaimScoringFormat { get; } = CreateSchema(
        "claim_coverage_score",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "items": {
              "type": "array",
              "items": {
                "type": "object",
                "additionalProperties": false,
                "properties": {
                  "claim": { "type": "string" },
                  "covered": { "type": "boolean" },
                  "notes": { "type": "string" }
                },
                "required": ["claim", "covered", "notes"]
              }
            },
            "incorrect_claims": {
              "type": "array",
              "items": { "type": "string" }
            },
            "impl_leakage_detected": { "type": "boolean" },
            "filler_detected": { "type": "boolean" }
          },
          "required": ["items", "incorrect_claims", "impl_leakage_detected", "filler_detected"]
        }
        """);

    public static ChatResponseFormatJson BlackBoxTestFormat { get; } = CreateSchema(
        "black_box_test_payload",
        """
        {
          "type": "object",
          "additionalProperties": false,
          "properties": {
            "helper_types": { "type": "string" },
            "test_body": { "type": "string" }
          },
          "required": ["helper_types", "test_body"]
        }
        """);

    private const string ClaimScoringSystemPrompt = """
        You are an impartial C# documentation evaluator scoring generated XML documentation against an independent list of behavioral atomic claims.
        Rules:
        1. For each listed atomic claim, set `covered: true` ONLY if the generated XML documentation clearly communicates that behavioral requirement (exact wording is NOT required; equivalent contract precision is sufficient). Set `covered: false` if omitted, vague, or inaccurate.
        2. List in `incorrect_claims` any behavioral claim in the generated doc that contradicts the reference implementation or invents unbacked guarantees (e.g., claiming thread-safety or retries not present in code). Leave empty `[]` if all claims are accurate.
        3. Set `impl_leakage_detected: true` ONLY if the doc mentions private helpers, internal fields, concrete internal collections/algorithms (HashSet, Queue, LINQ, loops, caching/memoization, ConfigureAwait).
        4. Set `filler_detected: true` ONLY if the doc contains hollow boilerplate ("A task representing the asynchronous operation.", "Gets or sets the...", "Initializes a new instance...") or meaningless signature restatements.
        Return strictly valid JSON matching the schema.
        """;

    private const string BlackBoxTestSystemPrompt = """
        You are writing a concise C# black-box verification test for a single member using ONLY its public signature and XML documentation (you cannot see the implementation).
        Write C# code that exercises all documented behaviors, edge cases, boundary conditions, and exception contracts.
        Output JSON with:
        - `helper_types`: any small fake/stub classes implementing interfaces from `EvalSubject` needed by the test (or `""` if none).
        - `test_body`: C# statements placed inside `public static void Execute()` that throw `new Exception("...")` if any documented behavior fails. Do NOT use xUnit/NUnit attributes; use plain `if (...) throw new Exception(...)` and `try/catch` for expected exceptions.
        Use `EvalSubject.*` types directly (`using EvalSubject;` is already in scope).
        Return strictly valid JSON matching the schema.
        """;

    public static async Task<ClaimCoverageScoringResponse> ScoreClaimsAsync(
        IChatClient chatClient,
        StructuredInvocationOptions options,
        EvalCaseDefinition evalCase,
        string generatedDocXml,
        CancellationToken cancellationToken)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Case: {evalCase.Id}");
        sb.AppendLine($"Member: {evalCase.MemberName}");
        sb.AppendLine();
        sb.AppendLine("=== REFERENCE SOURCE (GROUND TRUTH) ===");
        sb.AppendLine(evalCase.ReferenceSource);
        sb.AppendLine();
        sb.AppendLine("=== GENERATED XML DOCUMENTATION ===");
        sb.AppendLine(generatedDocXml);
        sb.AppendLine();
        sb.AppendLine("=== ATOMIC CLAIMS TO CHECK ===");
        for (var i = 0; i < evalCase.AtomicClaims.Count; i++)
        {
            sb.AppendLine($"{i + 1}. {evalCase.AtomicClaims[i]}");
        }

        var invoker = new StructuredOutputInvoker();
        var result = await invoker.InvokeAsync<ClaimCoverageScoringResponse>(
            chatClient,
            [
                new ChatMessage(ChatRole.System, ClaimScoringSystemPrompt),
                new ChatMessage(ChatRole.User, sb.ToString())
            ],
            ClaimScoringFormat,
            options,
            cancellationToken).ConfigureAwait(false);

        return result.Value;
    }

    public static async Task<string> EvaluateBlackBoxDefectCatchAsync(
        IChatClient chatClient,
        StructuredInvocationOptions options,
        EvalCaseDefinition evalCase,
        string updatedReferenceSourceWithGeneratedDoc,
        CancellationToken cancellationToken)
    {
        var apiSurface = RoslynCaseCompiler.BuildBlackBoxApiSurface(updatedReferenceSourceWithGeneratedDoc, evalCase);
        var userPrompt = $"""
            Target member to test: {evalCase.MemberName}

            === PUBLIC API SURFACE & GENERATED XML DOCS ===
            {apiSurface}
            """;

        var invoker = new StructuredOutputInvoker();
        var testPayload = await invoker.InvokeAsync<BlackBoxTestPayload>(
            chatClient,
            [
                new ChatMessage(ChatRole.System, BlackBoxTestSystemPrompt),
                new ChatMessage(ChatRole.User, userPrompt)
            ],
            BlackBoxTestFormat,
            options,
            cancellationToken).ConfigureAwait(false);

        var refRun = RoslynCaseCompiler.CompileAndRunHarness(
            evalCase.ReferenceSource,
            testPayload.Value.HelperTypes,
            testPayload.Value.TestBody);

        if (refRun.CompileFailed)
        {
            return "CompileError";
        }

        if (refRun.TimedOut)
        {
            return "RuntimeTimeout";
        }

        if (!refRun.Passed)
        {
            return "FailedOnReference";
        }

        var faultyRun = RoslynCaseCompiler.CompileAndRunHarness(
            evalCase.FaultySource!,
            testPayload.Value.HelperTypes,
            testPayload.Value.TestBody);

        return faultyRun.Passed ? "MissedDefect" : "CaughtDefect";
    }

    private static ChatResponseFormatJson CreateSchema(string name, string schemaJson)
    {
        using var doc = JsonDocument.Parse(schemaJson);
        return ChatResponseFormat.ForJsonSchema(
            doc.RootElement.Clone(),
            schemaName: name,
            schemaDescription: $"Structured output schema for {name}.");
    }
}
