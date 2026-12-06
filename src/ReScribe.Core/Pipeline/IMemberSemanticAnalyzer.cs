using ReScribe.Core.Editing;
using ReScribe.Core.Models;

namespace ReScribe.Core.Pipeline;

public sealed record MemberSemanticResult(
    IReadOnlyList<ApprovedSpanEdit> ApprovedEdits,
    IReadOnlyList<FindingItem> Findings,
    bool FromCache,
    IReadOnlySet<DocSection>? SatisfiedMissingSections = null);

public interface IMemberSemanticAnalyzer
{
    Task<MemberSemanticResult> AnalyzeAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        bool allowUnsafe,
        CancellationToken cancellationToken = default);
}

public sealed class NoOpMemberSemanticAnalyzer : IMemberSemanticAnalyzer
{
    public static NoOpMemberSemanticAnalyzer Instance { get; } = new();

    public Task<MemberSemanticResult> AnalyzeAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        bool allowUnsafe,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(new MemberSemanticResult([], [], FromCache: false));
}
