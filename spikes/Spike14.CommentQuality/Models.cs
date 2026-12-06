using System.Text.Json.Serialization;

namespace Spike14.CommentQuality;

public enum MemberKind
{
    Method,
    GenericMethod,
    AsyncTaskMethod,
    AsyncTaskResultMethod,
    ExplicitInterfaceMethod,
    Property,
    Indexer,
    Constructor
}

public sealed record EvalCase(
    string Id,
    string Category,
    string MemberName,
    MemberKind Kind,
    string[] ExpectedParams,
    string[] ExpectedTypeParams,
    bool RequiresReturns,
    bool ForbidsReturns,
    string ContextSnippet,
    string SignatureStubForBlackBoxTest,
    string[] AtomicClaims,
    string[] ForbiddenImplDetails,
    string PlantedDefectDescription,
    string ReferenceAssemblySource,
    string FaultyAssemblySource,
    string SanityTestCode);

public sealed record ParamDoc(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("description")] string Description);

public sealed record XmlDocDraft(
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("type_params")] ParamDoc[] TypeParams,
    [property: JsonPropertyName("params")] ParamDoc[] Params,
    [property: JsonPropertyName("returns")] string? Returns);

public sealed record ContractFirstXmlDocDraft(
    [property: JsonPropertyName("preconditions_and_bounds")] string[] PreconditionsAndBounds,
    [property: JsonPropertyName("return_and_empty_semantics")] string? ReturnAndEmptySemantics,
    [property: JsonPropertyName("state_mutations_and_side_effects")] string[] StateMutationsAndSideEffects,
    [property: JsonPropertyName("observable_exceptions")] string[] ObservableExceptions,
    [property: JsonPropertyName("summary")] string Summary,
    [property: JsonPropertyName("type_params")] ParamDoc[] TypeParams,
    [property: JsonPropertyName("params")] ParamDoc[] Params,
    [property: JsonPropertyName("returns")] string? Returns)
{
    public XmlDocDraft ToXmlDocDraft() => new(Summary, TypeParams, Params, Returns);
}

public sealed record ExtractedContract(
    [property: JsonPropertyName("primary_effect")] string PrimaryEffect,
    [property: JsonPropertyName("preconditions_and_bounds")] string[] PreconditionsAndBounds,
    [property: JsonPropertyName("parameter_semantics")] ParamDoc[] ParameterSemantics,
    [property: JsonPropertyName("type_parameter_semantics")] ParamDoc[] TypeParameterSemantics,
    [property: JsonPropertyName("return_semantics")] string? ReturnSemantics,
    [property: JsonPropertyName("state_mutations_and_side_effects")] string[] StateMutationsAndSideEffects,
    [property: JsonPropertyName("observable_exceptions")] string[] ObservableExceptions,
    [property: JsonPropertyName("opaque_or_unverifiable")] string[] OpaqueOrUnverifiable);

public sealed record DimensionVerdict(
    [property: JsonPropertyName("dimension")] string Dimension,
    [property: JsonPropertyName("pass")] bool Pass,
    [property: JsonPropertyName("critique")] string Critique);

public sealed record BatchedJudgeResponse(
    [property: JsonPropertyName("verdicts")] DimensionVerdict[] Verdicts);

public sealed record SingleDimensionJudgeResponse(
    [property: JsonPropertyName("pass")] bool Pass,
    [property: JsonPropertyName("critique")] string Critique);

public sealed record LlmCallMetrics(
    string Stage,
    string Model,
    int PromptTokens,
    int CompletionTokens,
    int CachedTokens,
    int ReasoningTokens,
    long LatencyMs);

public sealed record DeterministicValidationResult(
    bool IsValid,
    string[] Errors);

public sealed record RegenStep(
    int Attempt,
    string DraftXml,
    int DocWordCount,
    int ApproxDocTokens,
    DeterministicValidationResult Validation,
    DimensionVerdict[] JudgeVerdicts,
    LlmCallMetrics JudgeCall,
    LlmCallMetrics? RegenCall);

public sealed record PipelineResult(
    string CaseId,
    string PipelineName,
    XmlDocDraft FinalDraft,
    string FinalXml,
    int DocWordCount,
    int ApproxDocTokens,
    DeterministicValidationResult Validation,
    List<LlmCallMetrics> Calls,
    List<RegenStep> RegenHistory,
    ExtractedContract? ExtractedIr = null);

public sealed record ClaimScoreItem(
    [property: JsonPropertyName("claim")] string Claim,
    [property: JsonPropertyName("covered")] bool Covered,
    [property: JsonPropertyName("note")] string Note);

public sealed record ClaimEvalResponse(
    [property: JsonPropertyName("claim_scores")] ClaimScoreItem[] ClaimScores,
    [property: JsonPropertyName("incorrect_or_invented_claims")] string[] IncorrectOrInventedClaims,
    [property: JsonPropertyName("unnecessary_or_impl_detail_claims")] string[] UnnecessaryOrImplDetailClaims);

public sealed record OracleEvaluation(
    string CaseId,
    string PipelineName,
    ClaimEvalResponse ClaimEval,
    DimensionVerdict[] OracleRubricVerdicts,
    int CoveredCount,
    int TotalClaims,
    double CoverageRate,
    double CoveragePer100Tokens,
    int IncorrectCount,
    int ImplLeakCount);

public enum BlackBoxOutcome
{
    CaughtDefect,
    MissedDefect,
    FailedOnReference,
    CompileError,
    RuntimeTimeout
}

public sealed record BlackBoxTestResult(
    string CaseId,
    string PipelineName,
    BlackBoxOutcome Outcome,
    bool PassedReference,
    bool PassedFaulty,
    string GeneratedTestCode,
    string Diagnostic);

public sealed record ParallelJudgeComparison(
    string CaseId,
    DimensionVerdict[] BatchedVerdicts,
    DimensionVerdict[] ParallelVerdicts,
    DimensionVerdict[] OracleVerdicts,
    LlmCallMetrics BatchedCall,
    LlmCallMetrics[] ParallelCalls,
    long ParallelWallMs);
