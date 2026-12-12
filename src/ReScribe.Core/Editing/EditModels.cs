using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Models;

namespace ReScribe.Core.Editing;

/// <summary>
/// Identifies the kind of change applied to an XML documentation block: adding a section, updating a section, removing a section, or inserting an inheritdoc element.
/// </summary>
public enum DocEditOperation
{
    /// <summary>
    /// Specifies a documentation edit operation that adds a new XML documentation section to the target member.
    /// </summary>
    AddSection,
    /// <summary>
    /// Identifies the edit operation that replaces the content of an existing documentation section on the target member.
    /// </summary>
    UpdateSection,
    /// <summary>
    /// Identifies a request to remove the documentation section with the tag named by the containing operation's kind, indicating that the target member's existing XML documentation section should be deleted.
    /// </summary>
    RemoveSection,
    /// <summary>
    /// Indicates that the target member's documentation should be replaced with an <c>&lt;inheritdoc/&gt;</c> element so that its contract is inherited from a base member or implemented interface member.
    /// </summary>
    InsertInheritDoc
}

/// <summary>
/// Represents a documentation edit approved for application to a single member, identifying the target member, the <see cref="DocEditOperation"/> to perform, and the optional section, target name, element ID, span, and XML content to apply.
/// </summary>
/// <param name="MemberDocId">The documentation ID of the member the edit applies to.</param>
/// <param name="Operation">The <see cref="DocEditOperation"/> to perform on the target.</param>
/// <param name="Section">
/// The <see cref="DocSection"/> the edit applies to, or <see langword="null"/> if no section is specified.
/// </param>
/// <param name="TargetName">
/// The name of the target element or parameter the edit applies to, or <see langword="null"/> if not specified.
/// </param>
/// <param name="TargetElementId">
/// The identifier of the target element the edit applies to, or <see langword="null"/> if not specified.
/// </param>
/// <param name="ExplicitTargetSpan">
/// The <see cref="TextSpan"/> explicitly identifying the text to edit, or <see langword="null"/> if no explicit span is provided.
/// </param>
/// <param name="XmlContent">
/// The XML content associated with the edit, or <see langword="null"/> if the edit carries no content.
/// </param>
/// <param name="Category">
/// The <see cref="AppliedEditCategory"/> classifying the edit. Defaults to <c>Safe</c>.
/// </param>
/// <param name="Reason">
/// An optional explanation for the edit, or <see langword="null"/> if none is provided.
/// </param>
public sealed record ApprovedSpanEdit(
    string MemberDocId,
    DocEditOperation Operation,
    DocSection? Section,
    string? TargetName = null,
    string? TargetElementId = null,
    TextSpan? ExplicitTargetSpan = null,
    string? XmlContent = null,
    AppliedEditCategory Category = AppliedEditCategory.Safe,
    string? Reason = null);

/// <summary>
/// Represents the outcome of a post-edit validation gate, reporting whether the edit passed and the individual checks that were applied to the edited source.
/// </summary>
/// <param name="Passed">
/// <see langword="true"/> if the edit satisfied all gate checks; otherwise, <see langword="false"/>.
/// </param>
/// <param name="UntouchedSpansByteIdentical">
/// <see langword="true"/> if the source spans outside the edited regions are unchanged; otherwise, <see langword="false"/>.
/// </param>
/// <param name="ExecutableTokensAndDirectivesIdentical">
/// <see langword="true"/> if the executable tokens and directives are preserved by the edit; otherwise, <see langword="false"/>.
/// </param>
/// <param name="ZeroNewDiagnostics">
/// <see langword="true"/> if the edit introduced no new diagnostics; otherwise, <see langword="false"/>.
/// </param>
/// <param name="Errors">The error messages describing each failed gate check.</param>
public sealed record PostEditGateResult(
    bool Passed,
    bool UntouchedSpansByteIdentical,
    bool ExecutableTokensAndDirectivesIdentical,
    bool ZeroNewDiagnostics,
    IReadOnlyList<string> Errors);

/// <summary>
/// Represents the outcome of a splice plan, pairing the original and updated <see cref="SourceText"/> with the <see cref="TextChange"/> values applied, the <see cref="TextSpan"/> ranges recorded as protected, and the <see cref="AppliedEdit"/> entries applied.
/// </summary>
/// <param name="OriginalText">The source text before the splice plan was applied.</param>
/// <param name="UpdatedText">The source text produced by the splice plan.</param>
/// <param name="AppliedChanges">The text changes that were applied as part of the splice plan.</param>
/// <param name="ProtectedSpans">The text spans recorded as protected by the splice plan.</param>
/// <param name="AppliedEdits">The edits that were applied as part of the splice plan.</param>
public sealed record SplicePlanResult(
    SourceText OriginalText,
    SourceText UpdatedText,
    IReadOnlyList<TextChange> AppliedChanges,
    IReadOnlyList<TextSpan> ProtectedSpans,
    IReadOnlyList<AppliedEdit> AppliedEdits);

/// <summary>
/// Exception thrown when a post-edit verification gate fails for a file. The message combines <paramref name="filePath"/> with the gate errors joined by semicolons, <see cref="FilePath"/> and <see cref="GateErrors"/> expose the failing file and the individual errors, and <see cref="ToOperationalError"/> converts the exception into an operational error carrying <see cref="DiagnosticId"/>.
/// </summary>
public sealed class PostEditVerificationException : Exception
{
    /// <summary>
    /// Creates an exception that reports a failed post-edit verification for <paramref name="filePath"/>, with <paramref name="gateErrors"/> joined into the message by semicolons and exposed through <see cref="GateErrors"/>.
    /// </summary>
    /// <param name="filePath">
    /// The path of the file whose post-edit verification failed. Exposed through <see cref="FilePath"/> and included in the message.
    /// </param>
    /// <param name="gateErrors">
    /// The verification gate error messages that caused the failure. Concatenated with <c>; </c> separators in the exception message and exposed through <see cref="GateErrors"/>.
    /// </param>
    public PostEditVerificationException(string filePath, IReadOnlyList<string> gateErrors)
        : base($"Post-edit verification gate failed for '{filePath}': {string.Join("; ", gateErrors)}")
    {
        FilePath = filePath;
        GateErrors = gateErrors;
    }

    /// <summary>
    /// Gets the identifier of the diagnostic descriptor for the post-edit verification gate failure, which is <c>RS9004</c>.
    /// </summary>
    public string DiagnosticId => DiagnosticCatalog.PostEditVerificationFailure.Id;

    /// <summary>Gets the path of the file whose post-edit verification failed.</summary>
    public string FilePath { get; }

    /// <summary>Gets the verification gate error messages that caused the post-edit verification to fail.</summary>
    public IReadOnlyList<string> GateErrors { get; }

    /// <summary>
    /// Converts this exception into an <see cref="OperationalError"/> that carries <see cref="DiagnosticId"/>, <see cref="FilePath"/>, and <see cref="System.Exception.Message"/>, with no member name associated.
    /// </summary>
    /// <returns>
    /// An <see cref="OperationalError"/> whose file path is <see cref="FilePath"/> and whose member is <see langword="null"/>.
    /// </returns>
    public OperationalError ToOperationalError() =>
        new(DiagnosticId, FilePath, Member: null, Message: Message);
}
