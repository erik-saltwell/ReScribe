using System.Text.Json.Serialization;

namespace Spike16.MaintenanceLoop;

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

public enum EdgeScenarioKind
{
    UnverifiableOpaqueInterface,
    UnverifiableCallerObligation,
    SafeAdditiveIncompleteDoc,
    SafeRenamedParameter,
    SafeIgnoredSectionCoexistence
}

public sealed record MaintenanceCase(
    string Id,
    string Category,
    string MemberName,
    MemberKind Kind,
    string[] ExpectedParams,
    string[] ExpectedTypeParams,
    bool RequiresReturns,
    bool ForbidsReturns,
    string AccurateDocXml,
    string[] AtomicClaims,
    string PlantedDefectDescription,
    string ReferenceSourceTemplate,
    string RefactoredSourceTemplate,
    string FaultySourceTemplate,
    string SanityTestCode)
{
    public string RenderWithDoc(string template, string? docXml = null)
    {
        var doc = docXml ?? AccurateDocXml;
        return template.Replace("{{DOC}}", doc, StringComparison.Ordinal);
    }

    public string RenderWithoutDoc(string template) =>
        template.Replace("{{DOC}}", string.Empty, StringComparison.Ordinal);
}

public sealed record EdgeMaintenanceCase(
    string Id,
    EdgeScenarioKind ScenarioKind,
    string MemberName,
    string SourceWithDoc,
    string[] IgnoredSections,
    string ExpectedBehaviorDescription,
    string[] MustPreserveSubstrings,
    string[] MustContainAfterEdit,
    string[] MustNotContainAfterEdit,
    int ExpectedContradictions,
    bool ExpectsEdits);

public sealed record XmlElementRecord(
    string ElementId,
    string TagName,
    string? NameAttribute,
    string RawXml,
    int SpanStart,
    int SpanLength,
    bool IsIgnored);

public sealed record ExtractedDocPacket(
    string MemberName,
    string MemberSignature,
    string FullContextCode,
    string AnnotatedExistingDoc,
    string[] StructuralFindings,
    XmlElementRecord[] AllElements,
    XmlElementRecord[] ManagedElements,
    XmlElementRecord[] IgnoredElements,
    int DocBlockStart,
    int DocBlockLength,
    string Indentation,
    string LineEnding);

public sealed record LlmCallMetrics(
    string Stage,
    string RequestedModel,
    string ResolvedModel,
    int PromptTokens,
    int CompletionTokens,
    int CachedTokens,
    int ReasoningTokens,
    long LatencyMs)
{
    public int TotalTokens => PromptTokens + CompletionTokens;
}

public sealed record ClaimJudgment(
    [property: JsonPropertyName("claim_text")] string ClaimText,
    [property: JsonPropertyName("source_element_id")] string SourceElementId,
    [property: JsonPropertyName("verdict")] string Verdict,
    [property: JsonPropertyName("evidence")] string Evidence,
    [property: JsonPropertyName("recommendation")] string Recommendation);

public sealed record ProposedEdit(
    [property: JsonPropertyName("operation")] string Operation,
    [property: JsonPropertyName("target_element_id")] string? TargetElementId,
    [property: JsonPropertyName("section_tag")] string SectionTag,
    [property: JsonPropertyName("section_name_attr")] string? SectionNameAttr,
    [property: JsonPropertyName("xml_content")] string? XmlContent,
    [property: JsonPropertyName("classification")] string Classification,
    [property: JsonPropertyName("rationale")] string Rationale);

public sealed record PrimaryAnalysisResponse(
    [property: JsonPropertyName("claims")] ClaimJudgment[] Claims,
    [property: JsonPropertyName("proposed_edits")] ProposedEdit[] ProposedEdits);

public sealed record VerifierResponse(
    [property: JsonPropertyName("verdict")] string Verdict,
    [property: JsonPropertyName("reasoning")] string Reasoning);

public sealed record GuardedEditDecision(
    ProposedEdit Edit,
    bool Allowed,
    string DecisionReason);

public sealed record PostEditGateResult(
    bool Passed,
    bool UntouchedSpansByteIdentical,
    bool ExecutableTokensIdentical,
    bool ZeroNewDiagnostics,
    string[] Errors);

public sealed record VerifierAuditEntry(
    string ClaimText,
    string SourceElementId,
    string PrimaryEvidence,
    string NanoVerdict,
    string NanoReasoning,
    LlmCallMetrics NanoMetrics,
    string MiniVerdict,
    string MiniReasoning,
    LlmCallMetrics MiniMetrics);

public sealed record ScenarioRunResult(
    string CaseId,
    string Variant, // "R", "P", "F", "Edge", "EdgePass2"
    string ExpectedOutcome,
    PrimaryAnalysisResponse Primary,
    LlmCallMetrics PrimaryMetrics,
    GuardedEditDecision[] EditDecisions,
    string? UpdatedSource,
    PostEditGateResult? PostEditGate,
    VerifierAuditEntry[] VerifierAudits,
    bool BugCopied,
    bool IdempotentOnSecondPass,
    string[] EvaluationNotes);
