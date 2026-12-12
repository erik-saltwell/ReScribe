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
/// Runs the structural and semantic documentation check over a loaded workspace, returning a <see cref="RunReport"/> with the collected findings, operational errors, and run summary. Structural findings are always reported, while semantic analysis runs only when <paramref name="chatClientFactory"/> is supplied and cancellation is reported as an incomplete run rather than thrown. Throws <see cref="ArgumentNullException"/> if <paramref name="workspace"/> or <paramref name="configResolver"/> is <see langword="null"/>.
/// </summary>
public sealed class CheckRunner
{
    private readonly MemberCollector _memberCollector;
    private readonly ContextPacketBuilder _packetBuilder;

    /// <summary>
    /// Creates a check runner that uses <paramref name="memberCollector"/> to collect target members and <paramref name="packetBuilder"/> to build context packets. When an argument is <see langword="null"/>, a default instance is created for it.
    /// </summary>
    /// <param name="memberCollector">
    /// The member collector to use, or <see langword="null"/> to use a default <see cref="MemberCollector"/> instance.
    /// </param>
    /// <param name="packetBuilder">
    /// The context packet builder to use, or <see langword="null"/> to use a default <see cref="ContextPacketBuilder"/> instance.
    /// </param>
    public CheckRunner(
        MemberCollector? memberCollector = null,
        ContextPacketBuilder? packetBuilder = null)
    {
        _memberCollector = memberCollector ?? new MemberCollector();
        _packetBuilder = packetBuilder ?? new ContextPacketBuilder();
    }

    /// <summary>
    /// Collects structural findings from <paramref name="workspace"/> and, when <paramref name="chatClientFactory"/> is supplied, runs semantic claim analysis on members with managed existing documentation. Throws <see cref="ArgumentNullException"/> if <paramref name="workspace"/> or <paramref name="configResolver"/> is <see langword="null"/>. Cancellation does not propagate as an exception; it is reported as an operational error and the report is marked incomplete.
    /// </summary>
    /// <param name="workspace">The loaded workspace whose members and target documents are checked.</param>
    /// <param name="configResolver">
    /// The resolver supplying project and LLM settings used for collection and semantic analysis.
    /// </param>
    /// <param name="chatClientFactory">
    /// Factory invoked once to create the chat client for semantic analysis. When <see langword="null"/>, semantic analysis is skipped.
    /// </param>
    /// <param name="cacheStore">
    /// Optional cache store used for manual-edit checks and usage run recording. When <see langword="null"/>, neither occurs.
    /// </param>
    /// <param name="affirmationsStore">
    /// Optional store whose expired affirmation reasons are added to the analysis context of affected members.
    /// </param>
    /// <param name="progress">
    /// Optional progress reporter notified of stages and member completion. When <see langword="null"/>, progress is not reported.
    /// </param>
    /// <param name="cancellationToken">
    /// Token that cancels collection and analysis. Cancellation yields a report with <c>Complete</c> set to <see langword="false"/>.
    /// </param>
    /// <returns>
    /// A run report containing findings sorted by file, line, column, diagnostic ID, and message, operational errors sorted by file, member, and diagnostic ID, and summary counts. <c>Complete</c> is <see langword="false"/> when the run was cancelled or any operational error occurred.
    /// </returns>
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
