namespace ReScribe.Core.Models;

/// <summary>
/// Identifies the category of a documentation quality finding: <see cref="ContractConflict"/> for documentation that contradicts the member's visible behavior, <see cref="Structural"/> for missing or malformed XML documentation elements, and <see cref="Policy"/> for violations of configured documentation rules.
/// </summary>
public enum FindingKind
{
    /// <summary>
    /// Identifies a finding kind reporting that a member's documentation contract conflicts with another contract statement for that member.
    /// </summary>
    ContractConflict,
    /// <summary>
    /// Identifies a finding that reports a structural mismatch between the documentation and the member's code, such as missing, extra, or misnamed documentation sections.
    /// </summary>
    Structural,
    /// <summary>
    /// Identifies a finding raised by policy evaluation of documentation against required ReScribe rules, as opposed to structural or schema-level validation findings.
    /// </summary>
    Policy
}

/// <summary>
/// Classifies a review outcome as <see cref="LikelyIntentionalChange"/>, <see cref="LikelyDefect"/>, or <see cref="Uncertain"/>, indicating whether an observed code change is likely deliberate or likely a defect.
/// </summary>
public enum ReviewRecommendation
{
    /// <summary>
    /// Indicates that the reviewed change appears to be deliberate and should be retained rather than reverted or treated as a defect.
    /// </summary>
    LikelyIntentionalChange,
    /// <summary>
    /// Indicates that the review recommendation identifies the reviewed documentation as likely describing a defect in the member's code rather than a documentation-only issue.
    /// </summary>
    LikelyDefect,
    /// <summary>
    /// Indicates that the review outcome is inconclusive and requires further human assessment before the member is accepted or rejected.
    /// </summary>
    Uncertain
}

/// <summary>
/// Identifies the kind of change applied to an XML documentation element: <c>Added</c> when a new element is inserted, <c>Updated</c> when an existing element is replaced, <c>Removed</c> when an existing element is deleted, and <c>InheritDoc</c> when the element is written as an inheritdoc reference.
/// </summary>
public enum AppliedEditAction
{
    /// <summary>Indicates that the edit action inserted new content into the target member or document.</summary>
    Added,
    /// <summary>Indicates that the edit action updated an existing member's documentation in place.</summary>
    Updated,
    /// <summary>Indicates that the applied edit removed the target member or element from the document.</summary>
    Removed,
    /// <summary>
    /// Identifies an applied edit action that writes an <c>inheritdoc</c> reference in place of explicit member documentation.
    /// </summary>
    InheritDoc
}

/// <summary>
/// Classifies an applied edit as <see cref="Safe"/> or <see cref="Unsafe"/> to indicate whether the edit is considered safe to apply without further review.
/// </summary>
public enum AppliedEditCategory
{
    /// <summary>
    /// Indicates an applied edit that is classified as safe, meaning it does not alter the observable behavior of the member.
    /// </summary>
    Safe,
    /// <summary>
    /// Identifies an applied edit that changes observable behavior or contract semantics and therefore requires review before it is accepted.
    /// </summary>
    Unsafe
}

/// <summary>
/// Represents a single review finding emitted for a documented C# member, carrying its diagnostic identity, source location, and optional claim, evidence, and recommendation details.
/// </summary>
/// <param name="DiagnosticId">The identifier of the diagnostic that produced this finding.</param>
/// <param name="FindingId">
/// An optional identifier that uniquely identifies this finding, or <see langword="null"/> if none is assigned.
/// </param>
/// <param name="Kind">The category of the finding.</param>
/// <param name="File">The source file path where the finding applies.</param>
/// <param name="Line">The line number of the finding location in <paramref name="File"/>.</param>
/// <param name="Column">The column number of the finding location in <paramref name="File"/>.</param>
/// <param name="Member">The name of the member to which the finding applies.</param>
/// <param name="Section">
/// The documentation section to which the finding relates, or <see langword="null"/> if not section-specific.
/// </param>
/// <param name="Message">The human-readable description of the finding.</param>
/// <param name="Claim">
/// The documentation claim being evaluated, or <see langword="null"/> if not applicable.
/// </param>
/// <param name="ObservedBehavior">
/// The behavior observed in the code that relates to the finding, or <see langword="null"/> if not provided.
/// </param>
/// <param name="Evidence">Supporting evidence for the finding, or <see langword="null"/> if not provided.</param>
/// <param name="Recommendation">
/// The recommended review action for the finding, or <see langword="null"/> if none is provided.
/// </param>
public sealed record FindingItem(
    string DiagnosticId,
    string? FindingId,
    FindingKind Kind,
    string File,
    int Line,
    int Column,
    string Member,
    string? Section,
    string Message,
    string? Claim = null,
    string? ObservedBehavior = null,
    string? Evidence = null,
    ReviewRecommendation? Recommendation = null);

/// <summary>
/// Represents a single edit applied to a member's documentation section, identifying the target file, member, and section along with the applied action and its category.
/// </summary>
/// <param name="File">The path of the file in which the edit was applied.</param>
/// <param name="Member">The identifier of the documented member that was edited.</param>
/// <param name="Section">The name of the documentation section that was edited.</param>
/// <param name="Action">The <see cref="AppliedEditAction"/> describing the kind of change applied.</param>
/// <param name="Category">The <see cref="AppliedEditCategory"/> classifying the edit.</param>
public sealed record AppliedEdit(
    string File,
    string Member,
    string Section,
    AppliedEditAction Action,
    AppliedEditCategory Category);

/// <summary>
/// Represents an operational error identified by a diagnostic code and described by a message, optionally associated with a source file and member.
/// </summary>
/// <param name="DiagnosticId">The diagnostic code that identifies the category of the error.</param>
/// <param name="File">
/// The source file path associated with the error, or <see langword="null"/> if no file is associated.
/// </param>
/// <param name="Member">
/// The name of the member associated with the error, or <see langword="null"/> if no member is associated.
/// </param>
/// <param name="Message">The human-readable description of the error.</param>
public sealed record OperationalError(
    string DiagnosticId,
    string? File,
    string? Member,
    string Message);

/// <summary>Immutable summary of the counts reported for a single analysis run.</summary>
/// <param name="FilesChecked">Number of files checked during the run.</param>
/// <param name="MembersAnalyzed">Number of members analyzed during the run.</param>
/// <param name="CacheHits">Number of members whose analysis was served from cache.</param>
/// <param name="AppliedSafe">Number of safe changes applied.</param>
/// <param name="AppliedUnsafe">Number of unsafe changes applied.</param>
/// <param name="ReviewRequired">Number of items flagged for manual review.</param>
/// <param name="FindingsTotal">Total number of findings reported.</param>
/// <param name="ErrorsTotal">Total number of errors reported.</param>
public sealed record RunSummary(
    int FilesChecked,
    int MembersAnalyzed,
    int CacheHits,
    int AppliedSafe,
    int AppliedUnsafe,
    int ReviewRequired,
    int FindingsTotal,
    int ErrorsTotal);

/// <summary>
/// Represents the outcome of a run, including its command, completion status, aggregate totals, and the findings, applied edits, and operational errors it produced. <see cref="ComputeExitCode"/> derives an exit code from this data.
/// </summary>
/// <param name="SchemaVersion">
/// The version of the report schema. Reports produced by this version use <see cref="CurrentSchemaVersion"/>.
/// </param>
/// <param name="Command">The name of the command that produced the report.</param>
/// <param name="Complete">
/// Whether the run finished. A value of <see langword="false"/> causes <see cref="ComputeExitCode"/> to return 2.
/// </param>
/// <param name="Summary">
/// Aggregate totals for the run, including the <c>ErrorsTotal</c> and <c>FindingsTotal</c> values that <see cref="ComputeExitCode"/> checks.
/// </param>
/// <param name="Findings">
/// The findings reported by the run. A non-empty list causes <see cref="ComputeExitCode"/> to return a nonzero exit code when no errors are present.
/// </param>
/// <param name="Applied">The edits applied during the run.</param>
/// <param name="Errors">
/// The operational errors encountered during the run. Any entry causes <see cref="ComputeExitCode"/> to return 2.
/// </param>
public sealed record RunReport(
    int SchemaVersion,
    string Command,
    bool Complete,
    RunSummary Summary,
    IReadOnlyList<FindingItem> Findings,
    IReadOnlyList<AppliedEdit> Applied,
    IReadOnlyList<OperationalError> Errors)
{
    /// <summary>
    /// Specifies the schema version number that <see cref="RunReport"/> instances are written with, currently <c>1</c>.
    /// </summary>
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Returns the process exit code for this run: <c>2</c> if the run is incomplete or has operational errors, <c>1</c> if it has findings and <paramref name="exitZero"/> is <see langword="false"/>, and <c>0</c> otherwise.
    /// </summary>
    /// <param name="exitZero">
    /// <see langword="true"/> to return <c>0</c> instead of <c>1</c> when the run has findings but no operational errors or incompleteness.
    /// </param>
    /// <returns>The exit code: <c>0</c>, <c>1</c>, or <c>2</c>.</returns>
    public int ComputeExitCode(bool exitZero = false)
    {
        if (!Complete || Errors.Count > 0 || Summary.ErrorsTotal > 0)
        {
            return 2;
        }

        if (Findings.Count > 0 || Summary.FindingsTotal > 0)
        {
            return exitZero ? 0 : 1;
        }

        return 0;
    }
}
