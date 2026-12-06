using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Models;

namespace ReScribe.Core.Editing;

public enum DocEditOperation
{
    AddSection,
    UpdateSection,
    RemoveSection,
    InsertInheritDoc
}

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

public sealed record PostEditGateResult(
    bool Passed,
    bool UntouchedSpansByteIdentical,
    bool ExecutableTokensAndDirectivesIdentical,
    bool ZeroNewDiagnostics,
    IReadOnlyList<string> Errors);

public sealed record SplicePlanResult(
    SourceText OriginalText,
    SourceText UpdatedText,
    IReadOnlyList<TextChange> AppliedChanges,
    IReadOnlyList<TextSpan> ProtectedSpans,
    IReadOnlyList<AppliedEdit> AppliedEdits);

public sealed class PostEditVerificationException : Exception
{
    public PostEditVerificationException(string filePath, IReadOnlyList<string> gateErrors)
        : base($"Post-edit verification gate failed for '{filePath}': {string.Join("; ", gateErrors)}")
    {
        FilePath = filePath;
        GateErrors = gateErrors;
    }

    public string DiagnosticId => DiagnosticCatalog.PostEditVerificationFailure.Id;

    public string FilePath { get; }

    public IReadOnlyList<string> GateErrors { get; }

    public OperationalError ToOperationalError() =>
        new(DiagnosticId, FilePath, Member: null, Message: Message);
}
