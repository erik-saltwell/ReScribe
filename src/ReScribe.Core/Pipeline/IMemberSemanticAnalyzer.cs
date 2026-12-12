using ReScribe.Core.Editing;
using ReScribe.Core.Models;

namespace ReScribe.Core.Pipeline;

/// <summary>
/// Represents the outcome of semantic analysis for a single member, combining the approved span edits and findings with a flag indicating whether the result was retrieved from a cache.
/// </summary>
/// <param name="ApprovedEdits">The span edits approved for application to the member's documentation.</param>
/// <param name="Findings">The findings reported during semantic analysis of the member.</param>
/// <param name="FromCache">
/// <see langword="true"/> if the result was retrieved from a cache; otherwise, <see langword="false"/>.
/// </param>
/// <param name="SatisfiedMissingSections">
/// The documentation sections satisfied by this analysis that were previously missing, or <see langword="null"/> when omitted.
/// </param>
public sealed record MemberSemanticResult(
    IReadOnlyList<ApprovedSpanEdit> ApprovedEdits,
    IReadOnlyList<FindingItem> Findings,
    bool FromCache,
    IReadOnlySet<DocSection>? SatisfiedMissingSections = null);

/// <summary>
/// Defines a contract for analyzing a target member's semantics from its context packet, member hashes, and an unsafe-allowance flag, producing a <see cref="MemberSemanticResult"/> asynchronously.
/// </summary>
public interface IMemberSemanticAnalyzer
{
    /// <summary>
    /// Analyzes <paramref name="member"/> semantically using the context in <paramref name="packet"/> and the hashes in <paramref name="hashes"/>, and returns the resulting <see cref="MemberSemanticResult"/>.
    /// </summary>
    /// <param name="member">The target member to analyze.</param>
    /// <param name="packet">The context packet supplying the context for the analysis.</param>
    /// <param name="hashes">The hashes identifying the member's current state.</param>
    /// <param name="allowUnsafe">
    /// <see langword="true"/> to permit analysis of unsafe members; otherwise <see langword="false"/>.
    /// </param>
    /// <param name="cancellationToken">A token to cancel the analysis.</param>
    /// <returns>The <see cref="MemberSemanticResult"/> produced for <paramref name="member"/>.</returns>
    Task<MemberSemanticResult> AnalyzeAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        bool allowUnsafe,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// A no-op <see cref="IMemberSemanticAnalyzer"/> that ignores its inputs and always returns a completed task containing an empty <see cref="MemberSemanticResult"/> with no findings and <c>FromCache</c> set to <see langword="false"/>. Use <see cref="Instance"/> to obtain the shared instance.
/// </summary>
public sealed class NoOpMemberSemanticAnalyzer : IMemberSemanticAnalyzer
{
    /// <summary>
    /// Gets a shared singleton instance of <see cref="NoOpMemberSemanticAnalyzer"/> that performs no semantic analysis.
    /// </summary>
    public static NoOpMemberSemanticAnalyzer Instance { get; } = new();

    /// <summary>
    /// Performs no semantic analysis and ignores all inputs, reporting no approved span edits and no findings, with <see cref="MemberSemanticResult.FromCache"/> set to <see langword="false"/>.
    /// </summary>
    /// <param name="member">The target member to analyze. Not inspected.</param>
    /// <param name="packet">The context packet supplied for analysis. Not inspected.</param>
    /// <param name="hashes">The hashes identifying the member's current documentation state. Not inspected.</param>
    /// <param name="allowUnsafe">Whether unsafe edits may be approved. Ignored because no edits are produced.</param>
    /// <param name="cancellationToken">
    /// The token that would cancel the analysis. Not observed; the returned task never faults or cancels because of it.
    /// </param>
    /// <returns>
    /// A completed result with empty approved edits, empty findings, and the FromCache flag set to false.
    /// </returns>
    public Task<MemberSemanticResult> AnalyzeAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        bool allowUnsafe,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new MemberSemanticResult([], [], FromCache: false));
}
