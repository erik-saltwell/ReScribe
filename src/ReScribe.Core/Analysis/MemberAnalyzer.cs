using System.Text.Json;
using Microsoft.Extensions.AI;
using ReScribe.Core.Affirmations;
using ReScribe.Core.Caching;
using ReScribe.Core.Editing;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;

namespace ReScribe.Core.Analysis;

/// <summary>
/// Analyzes a member's XML documentation semantics by routing it to LLM-backed analysis for documented members or LLM-backed generation for undocumented members, returning proposed edits and findings. Undocumented members are only processed when a missing required section is reported and the analyzer is not in check-only mode; responses are reused from the cache store when available.
/// </summary>
public sealed class MemberAnalyzer : IMemberSemanticAnalyzer
{
    private readonly IChatClient _chatClient;
    private readonly SqliteCacheStore? _cacheStore;
    private readonly StructuredInvocationOptions _invocationOptions;
    private readonly bool _isCheckOnly;
    private readonly StructuredOutputInvoker _invoker;
    private readonly Layer1XmlValidator _validator;
    private readonly DeterministicEditGuard _editGuard;
    private readonly HashSet<string> _runFindingIds;
    private readonly AffirmationsStore? _affirmationsStore;
    private readonly SemaphoreSlim? _llmConcurrencyGate;

    /// <summary>
    /// Creates a member analyzer that sends structured LLM requests through <paramref name="chatClient"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="chatClient"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="chatClient">
    /// The chat client used to send analysis requests. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="cacheStore">
    /// The cache store used to reuse analysis results, or <see langword="null"/> to disable caching.
    /// </param>
    /// <param name="invocationOptions">
    /// The model, retry, timeout, and backoff settings for structured invocations, or <see langword="null"/> to use default settings.
    /// </param>
    /// <param name="isCheckOnly">
    /// <see langword="true"/> to run the analyzer in check-only mode; otherwise, <see langword="false"/>.
    /// </param>
    /// <param name="invoker">
    /// The invoker used to execute structured output requests, or <see langword="null"/> to use a default invoker.
    /// </param>
    /// <param name="validator">
    /// The validator used to check Layer 1 XML output, or <see langword="null"/> to use a default validator.
    /// </param>
    /// <param name="editGuard">
    /// The guard used to validate deterministic edits, or <see langword="null"/> to use a default guard.
    /// </param>
    /// <param name="runFindingIds">
    /// The set of finding identifiers recorded during the run, or <see langword="null"/> to start with an empty set.
    /// </param>
    /// <param name="affirmationsStore">
    /// The store used to read and record affirmations, or <see langword="null"/> to disable affirmations.
    /// </param>
    /// <param name="llmConcurrencyGate">
    /// The semaphore that limits concurrent LLM requests, or <see langword="null"/> to apply no concurrency limit.
    /// </param>
    public MemberAnalyzer(
        IChatClient chatClient,
        SqliteCacheStore? cacheStore = null,
        StructuredInvocationOptions? invocationOptions = null,
        bool isCheckOnly = false,
        StructuredOutputInvoker? invoker = null,
        Layer1XmlValidator? validator = null,
        DeterministicEditGuard? editGuard = null,
        HashSet<string>? runFindingIds = null,
        AffirmationsStore? affirmationsStore = null,
        SemaphoreSlim? llmConcurrencyGate = null)
    {
        _chatClient = chatClient ?? throw new ArgumentNullException(nameof(chatClient));
        _cacheStore = cacheStore;
        _invocationOptions = invocationOptions ?? new StructuredInvocationOptions();
        _isCheckOnly = isCheckOnly;
        _invoker = invoker ?? new StructuredOutputInvoker();
        _validator = validator ?? new Layer1XmlValidator();
        _editGuard = editGuard ?? new DeterministicEditGuard();
        _runFindingIds = runFindingIds ?? new HashSet<string>(StringComparer.Ordinal);
        _affirmationsStore = affirmationsStore;
        _llmConcurrencyGate = llmConcurrencyGate;
    }

    /// <summary>
    /// Analyzes <paramref name="member"/> and returns its approved span edits and findings. Throws <see cref="ArgumentNullException"/> if <paramref name="member"/>, <paramref name="packet"/>, or <paramref name="hashes"/> is <see langword="null"/>. Members with malformed XML or an include directive, undocumented members in check-only mode, and undocumented members without a missing-required-section finding produce an empty result. Members with existing managed documentation are verified, and undocumented members with missing required sections are sent to documentation generation.
    /// </summary>
    /// <param name="member">The target member to analyze.</param>
    /// <param name="packet">The context packet supplied to analysis for the member.</param>
    /// <param name="hashes">The hashes used to key cached analysis results and affirmation matching.</param>
    /// <param name="allowUnsafe">
    /// Permits unsafe edits to be approved. Applies only to members with existing managed documentation and is not used for undocumented members.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel cache and LLM operations.</param>
    /// <returns>
    /// The <see cref="ReScribe.Core.Pipeline.MemberSemanticResult"/> containing the approved span edits, findings, and whether the result was retrieved from cache.
    /// </returns>
    public async Task<MemberSemanticResult> AnalyzeAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        bool allowUnsafe,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(member);
        ArgumentNullException.ThrowIfNull(packet);
        ArgumentNullException.ThrowIfNull(hashes);

        if (member.HasMalformedXml || member.HasIncludeDirective)
        {
            return new MemberSemanticResult([], [], FromCache: false);
        }

        // Mode A: Existing managed XML documentation -> claim verification & minimal maintenance.
        if (member.ManagedElements.Count > 0)
        {
            return await AnalyzeExistingDocAsync(member, packet, hashes, allowUnsafe, cancellationToken)
                .ConfigureAwait(false);
        }

        // Mode B: Undocumented member.
        // In `check` mode, missing required sections are already reported deterministically as RS2001 (0 LLM calls).
        if (_isCheckOnly)
        {
            return new MemberSemanticResult([], [], FromCache: false);
        }

        var hasMissingRequired = member.StructuralFindings.Any(f =>
            f.Kind == StructuralFindingKind.MissingRequiredSection);
        if (!hasMissingRequired)
        {
            return new MemberSemanticResult([], [], FromCache: false);
        }

        return await GenerateMissingDocAsync(member, packet, hashes, cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task<MemberSemanticResult> GenerateMissingDocAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        CancellationToken cancellationToken)
    {
        GenerateDocResponse? response = null;
        var fromCache = false;

        if (_cacheStore is not null)
        {
            var cachedJson = await _cacheStore.TryGetCachedAnalysisAsync(hashes.LlmCacheKey, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(cachedJson))
            {
                response = JsonSerializer.Deserialize<GenerateDocResponse>(cachedJson, ResponseSchemas.SerializerOptions);
                fromCache = response is not null;
            }
        }

        if (response is null)
        {
            if (_llmConcurrencyGate is not null)
            {
                await _llmConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            string finalJson;
            try
            {
                var messages = new List<ChatMessage>
                {
                    new(ChatRole.System, PromptCatalog.GenerateDocSystemPrompt),
                    new(ChatRole.User, PromptCatalog.BuildGenerateUserPrompt(member, packet))
                };

                var attempt1 = await _invoker.InvokeAsync<GenerateDocResponse>(
                    _chatClient,
                    messages,
                    ResponseSchemas.GenerateDocResponseFormat,
                    _invocationOptions,
                    cancellationToken).ConfigureAwait(false);

                var validation = _validator.ValidateGenerateResponse(member, attempt1.Value);

                if (validation.IsValid)
                {
                    response = attempt1.Value;
                    finalJson = attempt1.RawJson;
                }
                else
                {
                    // Max 1 targeted Layer-1 retry feeding back exact deterministic errors (Functional Spec §8.4).
                    messages.Add(new ChatMessage(ChatRole.Assistant, attempt1.RawJson));
                    messages.Add(new ChatMessage(ChatRole.User, PromptCatalog.BuildTargetedValidationRetryPrompt(validation.Errors)));

                    var attempt2 = await _invoker.InvokeAsync<GenerateDocResponse>(
                        _chatClient,
                        messages,
                        ResponseSchemas.GenerateDocResponseFormat,
                        _invocationOptions,
                        cancellationToken).ConfigureAwait(false);

                    var validation2 = _validator.ValidateGenerateResponse(member, attempt2.Value);
                    if (!validation2.IsValid)
                    {
                        throw new LlmFailureException(
                            $"Layer-1 XML validation failed after targeted retry for '{member.DocId}': {string.Join("; ", validation2.Errors)}",
                            isTransient: false);
                    }

                    response = attempt2.Value;
                    finalJson = attempt2.RawJson;
                }
            }
            finally
            {
                _llmConcurrencyGate?.Release();
            }

            if (_cacheStore is not null)
            {
                await _cacheStore.PutCachedAnalysisAsync(hashes.LlmCacheKey, member.DocId, finalJson, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        var edits = new List<ApprovedSpanEdit>();
        var satisfied = new HashSet<DocSection>();

        if (response.UseInheritDoc)
        {
            edits.Add(new ApprovedSpanEdit(
                MemberDocId: member.DocId,
                Operation: DocEditOperation.InsertInheritDoc,
                Section: null,
                Category: AppliedEditCategory.Safe,
                Reason: "Generated <inheritdoc/> for single resolvable inheritance target."));

            foreach (var sec in DocSectionMatrix.AllSections)
            {
                satisfied.Add(sec);
            }
        }
        else
        {
            foreach (var sec in response.Sections)
            {
                if (!DocSectionMatrix.TryParseSelector(sec.Tag, out var docSection))
                {
                    continue;
                }

                edits.Add(new ApprovedSpanEdit(
                    MemberDocId: member.DocId,
                    Operation: DocEditOperation.AddSection,
                    Section: docSection,
                    TargetName: sec.Name,
                    XmlContent: sec.Content,
                    Category: AppliedEditCategory.Safe,
                    Reason: $"Generated missing <{sec.Tag}> section."));

                satisfied.Add(docSection);
            }
        }

        return new MemberSemanticResult(edits, [], fromCache, satisfied);
    }

    private async Task<MemberSemanticResult> AnalyzeExistingDocAsync(
        TargetMember member,
        ContextPacket packet,
        MemberHashes hashes,
        bool allowUnsafe,
        CancellationToken cancellationToken)
    {
        AnalyzeDocResponse? analysis = null;
        var fromCache = false;

        if (_cacheStore is not null)
        {
            var cachedJson = await _cacheStore.TryGetCachedAnalysisAsync(hashes.LlmCacheKey, cancellationToken)
                .ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(cachedJson))
            {
                analysis = JsonSerializer.Deserialize<AnalyzeDocResponse>(cachedJson, ResponseSchemas.SerializerOptions);
                fromCache = analysis is not null;
            }
        }

        if (analysis is null)
        {
            if (_llmConcurrencyGate is not null)
            {
                await _llmConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
            }

            string finalJson;
            try
            {
                var messages = new List<ChatMessage>
                {
                    new(ChatRole.System, PromptCatalog.AnalyzeDocSystemPrompt),
                    new(ChatRole.User, PromptCatalog.BuildAnalyzeUserPrompt(member, packet))
                };

                var attempt1 = await _invoker.InvokeAsync<AnalyzeDocResponse>(
                    _chatClient,
                    messages,
                    ResponseSchemas.AnalyzeDocResponseFormat,
                    _invocationOptions,
                    cancellationToken).ConfigureAwait(false);

                var validation = _validator.ValidateAnalyzeResponse(member, attempt1.Value);

                if (validation.IsValid)
                {
                    analysis = attempt1.Value;
                    finalJson = attempt1.RawJson;
                }
                else
                {
                    // Max 1 targeted Layer-1 retry feeding back exact deterministic errors.
                    messages.Add(new ChatMessage(ChatRole.Assistant, attempt1.RawJson));
                    messages.Add(new ChatMessage(ChatRole.User, PromptCatalog.BuildTargetedValidationRetryPrompt(validation.Errors)));

                    var attempt2 = await _invoker.InvokeAsync<AnalyzeDocResponse>(
                        _chatClient,
                        messages,
                        ResponseSchemas.AnalyzeDocResponseFormat,
                        _invocationOptions,
                        cancellationToken).ConfigureAwait(false);

                    var validation2 = _validator.ValidateAnalyzeResponse(member, attempt2.Value);
                    if (!validation2.IsValid)
                    {
                        throw new LlmFailureException(
                            $"Layer-1 XML validation failed after targeted retry for '{member.DocId}': {string.Join("; ", validation2.Errors)}",
                            isTransient: false);
                    }

                    analysis = attempt2.Value;
                    finalJson = attempt2.RawJson;
                }
            }
            finally
            {
                _llmConcurrencyGate?.Release();
            }

            if (_cacheStore is not null)
            {
                await _cacheStore.PutCachedAnalysisAsync(hashes.LlmCacheKey, member.DocId, finalJson, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        // Suppress claims covered by a valid committed affirmation (member + normalizedClaim + code_hash)
        // without altering the raw cached LLM analysis JSON.
        var effectiveAnalysis = ApplyValidAffirmations(member.DocId, hashes.AffirmationCodeHash, analysis);

        EditGuardEvaluation guarded;
        lock (_runFindingIds)
        {
            guarded = _editGuard.Evaluate(
                member,
                effectiveAnalysis,
                allowUnsafe,
                _isCheckOnly,
                _runFindingIds);
        }

        // Persist RS1001 pending findings incrementally so `rescribe accept <finding_id>` resolves immediately.
        if (_cacheStore is not null && guarded.Findings.Count > 0)
        {
            var pendingRecords = guarded.Findings
                .Where(f => f.FindingId is not null && f.Claim is not null)
                .Select(f => new PendingFindingRecord(
                    f.FindingId!,
                    member.DocId,
                    f.Claim!,
                    hashes.AffirmationCodeHash,
                    member.FilePath))
                .ToList();

            if (pendingRecords.Count > 0)
            {
                await _cacheStore.UpsertPendingFindingsAsync(pendingRecords, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return new MemberSemanticResult(guarded.ApprovedEdits, guarded.Findings, fromCache);
    }

    private AnalyzeDocResponse ApplyValidAffirmations(
        string memberDocId,
        string affirmationCodeHash,
        AnalyzeDocResponse analysis)
    {
        if (_affirmationsStore is null || !_affirmationsStore.HasAnyForMember(memberDocId))
        {
            return analysis;
        }

        var affirmedElementIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var adjustedClaims = new List<AnalyzedClaim>(analysis.Claims.Count);
        var anyAffirmed = false;

        foreach (var claim in analysis.Claims)
        {
            if (string.Equals(claim.Judgment, "Contradicted", StringComparison.OrdinalIgnoreCase) &&
                _affirmationsStore.IsAffirmed(memberDocId, claim.ClaimText, affirmationCodeHash))
            {
                anyAffirmed = true;
                affirmedElementIds.Add(claim.ElementId);
                adjustedClaims.Add(claim with
                {
                    Judgment = "Supported",
                    ObservedBehavior = null,
                    Recommendation = null
                });
            }
            else
            {
                adjustedClaims.Add(claim);
            }
        }

        if (!anyAffirmed)
        {
            return analysis;
        }

        // Also drop contract_change edits targeting affirmed elements so `--allow-unsafe` never overwrites affirmed claims.
        var stillContradictedIds = adjustedClaims
            .Where(c => string.Equals(c.Judgment, "Contradicted", StringComparison.OrdinalIgnoreCase))
            .Select(c => c.ElementId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var adjustedEdits = analysis.ProposedEdits
            .Where(e => !(string.Equals(e.Classification, "contract_change", StringComparison.OrdinalIgnoreCase) &&
                          !string.IsNullOrWhiteSpace(e.TargetElementId) &&
                          affirmedElementIds.Contains(e.TargetElementId) &&
                          !stillContradictedIds.Contains(e.TargetElementId)))
            .ToList();

        return new AnalyzeDocResponse(adjustedClaims, adjustedEdits);
    }
}
