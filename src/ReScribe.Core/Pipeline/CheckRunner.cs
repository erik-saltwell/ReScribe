using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.Extensions.AI;
using ReScribe.Core.Affirmations;
using ReScribe.Core.Analysis;
using ReScribe.Core.Caching;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Config;
using ReScribe.Core.Context;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Pipeline;

/// <summary>
/// Executes read-only `rescribe check` (Functional Spec §2.1):
/// 1. Collects in-scope members and deterministic `RS2xxx` findings.
/// 2. If any member has managed existing XML docs requiring semantic claim checking, resolves
///    the configured <see cref="IChatClient"/> (failing fast with `RS9001` if unconfigured)
///    and evaluates cache-miss members in parallel up to `[llm].concurrency`.
/// 3. Honors committed affirmations (`.rescribe/affirmations.toml`) and feeds expired affirmation
///    reasons into context packets when code changes.
/// 4. Never modifies any source file; flushes valid partial report (`complete: false`, `RS9003`) on cancellation.
/// </summary>
public sealed class CheckRunner
{
    private readonly MemberCollector _memberCollector;
    private readonly ContextPacketBuilder _packetBuilder;

    public CheckRunner(
        MemberCollector? memberCollector = null,
        ContextPacketBuilder? packetBuilder = null)
    {
        _memberCollector = memberCollector ?? new MemberCollector();
        _packetBuilder = packetBuilder ?? new ContextPacketBuilder();
    }

    public async Task<RunReport> RunAsync(
        LoadedWorkspace workspace,
        ConfigResolver configResolver,
        Func<IChatClient>? chatClientFactory = null,
        SqliteCacheStore? cacheStore = null,
        AffirmationsStore? affirmationsStore = null,
        IProgressReporter? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(configResolver);

        var reporter = progress ?? NullProgressReporter.Instance;
        var findings = new ConcurrentBag<FindingItem>();
        var errors = new ConcurrentBag<OperationalError>();
        var cacheHits = 0;
        var completedSemantic = 0;
        var cancelled = false;
        IReadOnlyList<TargetMember> members = [];

        try
        {
            reporter.ReportStage("Inspecting syntax and structural XML rules...");
            members = _memberCollector.CollectFromWorkspace(workspace, configResolver, cancellationToken);

            // 1. Always collect deterministic RS2xxx structural/policy findings.
            foreach (var member in members)
            {
                foreach (var sf in member.StructuralFindings)
                {
                    var kind = sf.Kind is StructuralFindingKind.MissingRequiredSection or StructuralFindingKind.ProhibitedSectionPresent
                        ? FindingKind.Policy
                        : FindingKind.Structural;

                    findings.Add(new FindingItem(
                        DiagnosticId: sf.DiagnosticId,
                        FindingId: null,
                        Kind: kind,
                        File: member.FilePath,
                        Line: sf.Location.Start.Line + 1,
                        Column: sf.Location.Start.Character + 1,
                        Member: member.DocId,
                        Section: sf.Section is { } sec ? DocSectionMatrix.ToSelectorName(sec) : null,
                        Message: sf.Message));
                }
            }

            // 2. Semantic claim analysis for members carrying managed existing documentation.
            var semanticTargets = members
                .Where(m => !m.HasMalformedXml && !m.HasIncludeDirective && m.ManagedElements.Count > 0)
                .ToList();

            if (semanticTargets.Count > 0 && chatClientFactory is not null)
            {
                var chatClient = chatClientFactory();
                var llmCfg = configResolver.ProjectConfig.Llm;
                var invocationOpts = new StructuredInvocationOptions(
                    ModelId: llmCfg.Model.Value,
                    MaxTransientRetries: llmCfg.MaxRetries.Value,
                    RequestTimeout: TimeSpan.FromSeconds(llmCfg.TimeoutSeconds.Value));
                var baseCacheInputs = new CacheKeyInputs(
                    PromptCatalog.CurrentPromptVersion,
                    ResponseSchemas.CurrentSchemaVersion,
                    HashBuilder.CurrentExtractorVersion,
                    ChatClientFactory.BuildModelIdentity(llmCfg));

                var llmConcurrency = Math.Max(1, llmCfg.Concurrency.Value);
                using var llmGate = new SemaphoreSlim(llmConcurrency, llmConcurrency);

                var analyzer = new MemberAnalyzer(
                    chatClient,
                    cacheStore,
                    invocationOpts,
                    isCheckOnly: true,
                    affirmationsStore: affirmationsStore,
                    llmConcurrencyGate: llmGate);

                var docMap = workspace.TargetDocuments.ToDictionary(d => d.Document.Id);
                var workerParallelism = Math.Max(llmConcurrency, Environment.ProcessorCount);

                await Parallel.ForEachAsync(
                    semanticTargets,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = workerParallelism,
                        CancellationToken = cancellationToken
                    },
                    async (member, ct) =>
                    {
                        try
                        {
                            var targetDoc = docMap[member.DocumentId];
                            var parseOpts = (CSharpParseOptions)targetDoc.SyntaxTree.Options;
                            var packet = _packetBuilder.Build(
                                member,
                                targetDoc.SemanticModel,
                                targetDoc.Compilation,
                                cancellationToken: ct);
                            var hashes = HashBuilder.ComputeHashes(member, packet, parseOpts, baseCacheInputs);

                            // If an affirmation for this member expired because code changed, inject its reason into context.
                            var expiredReason = affirmationsStore?.GetExpiredAffirmationReason(
                                member.DocId,
                                hashes.AffirmationCodeHash);
                            if (!string.IsNullOrWhiteSpace(expiredReason))
                            {
                                packet = _packetBuilder.Build(
                                    member,
                                    targetDoc.SemanticModel,
                                    targetDoc.Compilation,
                                    expiredAffirmationReason: expiredReason,
                                    cancellationToken: ct);
                                hashes = HashBuilder.ComputeHashes(
                                    member,
                                    packet,
                                    parseOpts,
                                    baseCacheInputs with { ExpiredAffirmationReason = expiredReason });
                            }

                            if (cacheStore is not null)
                            {
                                var currentDocHash = XmlDocCanonicalizer.ComputeDeclarationHash(member.DeclarationNode);
                                await cacheStore.CheckAndRecordManualEditAsync(
                                    member.DocId,
                                    hashes.AffirmationCodeHash,
                                    currentDocHash,
                                    ct).ConfigureAwait(false);
                            }

                            var outcome = await analyzer.AnalyzeAsync(member, packet, hashes, allowUnsafe: false, ct)
                                .ConfigureAwait(false);

                            if (outcome.FromCache)
                            {
                                Interlocked.Increment(ref cacheHits);
                            }

                            foreach (var f in outcome.Findings)
                            {
                                findings.Add(f);
                            }

                            var done = Interlocked.Increment(ref completedSemantic);
                            reporter.ReportMemberProgress(done, semanticTargets.Count, member.DocId, outcome.FromCache);
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (LlmFailureException ex)
                        {
                            errors.Add(ex.ToOperationalError(member.FilePath, member.DocId));
                        }
                        catch (Exception ex)
                        {
                            errors.Add(new OperationalError(
                                DiagnosticCatalog.AnalysisOrProviderFailure.Id,
                                member.FilePath,
                                member.DocId,
                                ex.Message));
                        }
                    }).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            errors.Add(new OperationalError(
                DiagnosticCatalog.AnalysisOrProviderFailure.Id,
                File: null,
                Member: null,
                Message: "Operation cancelled before analysis completed."));
        }
        finally
        {
            reporter.Finish();
        }

        var sortedFindings = findings.ToList();
        sortedFindings.Sort((a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(a.File, b.File);
            if (cmp != 0) return cmp;
            cmp = a.Line.CompareTo(b.Line);
            if (cmp != 0) return cmp;
            cmp = a.Column.CompareTo(b.Column);
            if (cmp != 0) return cmp;
            cmp = StringComparer.Ordinal.Compare(a.DiagnosticId, b.DiagnosticId);
            if (cmp != 0) return cmp;
            return StringComparer.Ordinal.Compare(a.Message, b.Message);
        });

        var sortedErrors = errors
            .OrderBy(e => e.File, StringComparer.Ordinal)
            .ThenBy(e => e.Member, StringComparer.Ordinal)
            .ThenBy(e => e.DiagnosticId, StringComparer.Ordinal)
            .ToList();

        var reviewCount = sortedFindings.Count(f => f.Kind == FindingKind.ContractConflict);
        var complete = !cancelled && sortedErrors.Count == 0;

        if (cacheStore is not null)
        {
            await cacheStore.RecordUsageRunAsync(
                new UsageRunRecord(
                    Command: "check",
                    FilesChecked: workspace.TargetDocuments.Count,
                    MembersAnalyzed: members.Count,
                    CacheHits: cacheHits,
                    ReviewItems: reviewCount,
                    Completed: complete),
                CancellationToken.None).ConfigureAwait(false);
        }

        var summary = new RunSummary(
            FilesChecked: workspace.TargetDocuments.Count,
            MembersAnalyzed: members.Count,
            CacheHits: cacheHits,
            AppliedSafe: 0,
            AppliedUnsafe: 0,
            ReviewRequired: reviewCount,
            FindingsTotal: sortedFindings.Count,
            ErrorsTotal: sortedErrors.Count);

        return new RunReport(
            SchemaVersion: RunReport.CurrentSchemaVersion,
            Command: "check",
            Complete: complete,
            Summary: summary,
            Findings: sortedFindings,
            Applied: [],
            Errors: sortedErrors);
    }
}
