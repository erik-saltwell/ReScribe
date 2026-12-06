namespace ReScribe.Core.Models;

public enum FindingKind
{
    ContractConflict,
    Structural,
    Policy
}

public enum ReviewRecommendation
{
    LikelyIntentionalChange,
    LikelyDefect,
    Uncertain
}

public enum AppliedEditAction
{
    Added,
    Updated,
    Removed,
    InheritDoc
}

public enum AppliedEditCategory
{
    Safe,
    Unsafe
}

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

public sealed record AppliedEdit(
    string File,
    string Member,
    string Section,
    AppliedEditAction Action,
    AppliedEditCategory Category);

public sealed record OperationalError(
    string DiagnosticId,
    string? File,
    string? Member,
    string Message);

public sealed record RunSummary(
    int FilesChecked,
    int MembersAnalyzed,
    int CacheHits,
    int AppliedSafe,
    int AppliedUnsafe,
    int ReviewRequired,
    int FindingsTotal,
    int ErrorsTotal);

public sealed record RunReport(
    int SchemaVersion,
    string Command,
    bool Complete,
    RunSummary Summary,
    IReadOnlyList<FindingItem> Findings,
    IReadOnlyList<AppliedEdit> Applied,
    IReadOnlyList<OperationalError> Errors)
{
    public const int CurrentSchemaVersion = 1;

    /// <summary>
    /// Computes the CLI exit code with strict precedence: 2 (operational failure) always wins over 1
    /// (documentation findings) and is never suppressed by <paramref name="exitZero"/>.
    /// </summary>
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
