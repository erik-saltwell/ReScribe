namespace ReScribe.Core.Models;

public sealed record ContextPacket(
    string MemberDocId,
    string CanonicalTargetCode,
    string CanonicalExistingXml,
    string PromptPayload,
    IReadOnlyList<string> SortedDependencyEntries,
    bool WasTruncatedForBudget);

public sealed record MemberHashes(
    string AffirmationCodeHash,
    string LlmCacheKey);
