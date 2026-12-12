namespace ReScribe.Core.Models;

/// <summary>
/// Immutable carrier of the prompt context assembled for a single target member, including its identity, canonical code and existing XML, the rendered prompt payload, dependency entries, and whether the context was truncated to fit the budget.
/// </summary>
/// <param name="MemberDocId">The documentation ID of the target member the context describes.</param>
/// <param name="CanonicalTargetCode">
/// The canonical source code of the target member used as the context basis.
/// </param>
/// <param name="CanonicalExistingXml">
/// The canonical XML documentation already present for the target member.
/// </param>
/// <param name="PromptPayload">The rendered context text intended for inclusion in a prompt.</param>
/// <param name="SortedDependencyEntries">
/// The dependency entries associated with the target member, exposed as supplied.
/// </param>
/// <param name="WasTruncatedForBudget">
/// Indicates whether context content was omitted to satisfy the prompt budget.
/// </param>
public sealed record ContextPacket(
    string MemberDocId,
    string CanonicalTargetCode,
    string CanonicalExistingXml,
    string PromptPayload,
    IReadOnlyList<string> SortedDependencyEntries,
    bool WasTruncatedForBudget);

/// <summary>
/// Pairs the hash identifying a member's affirmation code with the cache key used for its LLM-generated documentation results.
/// </summary>
/// <param name="AffirmationCodeHash">The hash of the member's affirmation code.</param>
/// <param name="LlmCacheKey">The cache key used to look up LLM documentation results for the member.</param>
public sealed record MemberHashes(
    string AffirmationCodeHash,
    string LlmCacheKey);
