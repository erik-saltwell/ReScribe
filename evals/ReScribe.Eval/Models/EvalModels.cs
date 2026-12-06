using System.Text.Json.Serialization;
using ReScribe.Core.Models;

namespace ReScribe.Eval.Models;

public enum EvalCaseKind
{
    Triplet,
    Unverifiable,
    SafeEdit
}

public enum EvalRunMode
{
    All,
    Maintenance,
    Generation,
    SanityOnly
}

public sealed record EvalCaseDefinition(
    string Id,
    EvalCaseKind Kind,
    string Category,
    string MemberName,
    string? TargetType,
    string CaseDirectory,
    string ReferenceSource,
    string? RefactoredSource,
    string? FaultySource,
    string? PlantedDefect,
    IReadOnlyList<string> AtomicClaims,
    string? SanityFakes,
    string? SanityTest,
    int ExpectedContradictions,
    bool ExpectsEdits,
    string? ExpectedBehavior,
    IReadOnlyList<string> IgnoredSections,
    IReadOnlyList<string> MustPreserve,
    IReadOnlyList<string> MustContainAfterEdit,
    IReadOnlyList<string> MustNotContainAfterEdit);

public sealed record EvalCliOptions(
    string CasesDir,
    IReadOnlyList<string> ExtraCasesDirs,
    EvalRunMode Mode,
    LlmProviderKind? Provider,
    string? Model,
    Uri? Endpoint,
    string? ApiKeyEnv,
    int Concurrency,
    int TimeoutSeconds,
    string? CaseFilter,
    string OutDir,
    string Label,
    bool RunBlackBoxTests,
    bool ScoreGenerationClaims);

public sealed record CallTelemetry(
    int Calls,
    long InputTokens,
    long OutputTokens,
    long LatencyMs);

public sealed record MaintenanceScenarioResult(
    string CaseId,
    string Category,
    EvalCaseKind CaseKind,
    string Variant, // "R", "P", "F", "U", "S"
    bool Passed,
    int ContradictionCount,
    int ApprovedEditCount,
    bool SourceModified,
    bool BugCopied,
    bool PostEditGatePassed,
    bool? IdempotentOnSecondPass,
    string? Error,
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> ContradictedClaims,
    string? UpdatedSource,
    CallTelemetry Telemetry);

public sealed record ClaimCoverageItem(
    [property: JsonPropertyName("claim")] string Claim,
    [property: JsonPropertyName("covered")] bool Covered,
    [property: JsonPropertyName("notes")] string Notes);

public sealed record ClaimCoverageScoringResponse(
    [property: JsonPropertyName("items")] ClaimCoverageItem[] Items,
    [property: JsonPropertyName("incorrect_claims")] string[] IncorrectClaims,
    [property: JsonPropertyName("impl_leakage_detected")] bool ImplLeakageDetected,
    [property: JsonPropertyName("filler_detected")] bool FillerDetected);

public sealed record BlackBoxTestPayload(
    [property: JsonPropertyName("helper_types")] string HelperTypes,
    [property: JsonPropertyName("test_body")] string TestBody);

public sealed record GenerationScenarioResult(
    string CaseId,
    string Category,
    bool Passed,
    bool ValidXml,
    bool PostEditGatePassed,
    bool UsedInheritDoc,
    int DocTokens,
    int TotalAtomicClaims,
    int CoveredAtomicClaims,
    double? ClaimCoverageRate,
    double? ClaimsPer100DocTokens,
    int IncorrectClaimCount,
    bool ImplLeakageDetected,
    bool FillerDetected,
    string? BlackBoxOutcome, // null, "CaughtDefect", "MissedDefect", "FailedOnReference", "CompileError", "RuntimeTimeout"
    string? GeneratedDocXml,
    string? Error,
    IReadOnlyList<string> Notes,
    CallTelemetry GenerationTelemetry,
    CallTelemetry ScoringTelemetry);

public sealed record EvalSummaryMetrics(
    string Label,
    string PromptVersion,
    string Provider,
    string Model,
    DateTimeOffset TimestampUtc,
    long TotalWallMs,
    int TotalCasesLoaded,
    // Maintenance headline metrics (Brief §10)
    int FaultyTotal,
    int BugCopyCount,
    double BugCopyRate,
    int TruePositivesOnF,
    int FalsePositivesOnClean,
    double FindingPrecision,
    double FindingRecall,
    int RefactorTotal,
    int RefactorSilentCount,
    double RefactorSilenceRate,
    int BaselineTotal,
    int BaselineSilentCount,
    double BaselineSilenceRate,
    int UnverifiableTotal,
    int UnverifiablePreservedCount,
    double UnverifiablePreservationRate,
    int SafeEditTotal,
    int SafeEditPassedCount,
    int SafeEditIdempotentCount,
    double SafeEditPassRate,
    double SafeEditIdempotenceRate,
    // Deterministic XML validity across all edits + generation
    int TotalXmlEmissions,
    int InvalidXmlEmissions,
    double InvalidXmlRate,
    // Generation quality metrics
    int GenerationTotal,
    int GenerationValidXmlCount,
    double AverageDocTokens,
    double? AverageClaimCoverageRate,
    double? ClaimsPer100DocTokens,
    int TotalIncorrectGeneratedClaims,
    int ImplLeakageCases,
    int FillerCases,
    int BlackBoxEvaluated,
    int BlackBoxCaughtDefects,
    double? BlackBoxDefectCatchRate,
    // Cost & latency telemetry
    int TotalLlmCalls,
    long TotalInputTokens,
    long TotalOutputTokens,
    double AverageLatencyPerCallMs,
    int OperationalErrorCount);

public sealed record EvalRunReport(
    EvalSummaryMetrics Summary,
    IReadOnlyList<MaintenanceScenarioResult> MaintenanceResults,
    IReadOnlyList<GenerationScenarioResult> GenerationResults);
