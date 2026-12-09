using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using ReScribe.Core.Affirmations;
using ReScribe.Core.Caching;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Config;
using ReScribe.Core.Context;
using ReScribe.Core.Editing;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Roslyn;
using ReScribe.Core.Workspace;

namespace ReScribe.Core.Pipeline;

public sealed record UpdateRunOptions(
    bool AllowUnsafe = false,
    bool WriteToDisk = true,
    int Concurrency = 6,
    CacheKeyInputs? CacheInputs = null,
    AffirmationsStore? Affirmations = null,
    bool PruneDeadAffirmations = false,
    IProgressReporter? Progress = null);

public sealed record UpdateRunResult(
    RunReport Report,
    IReadOnlyDictionary<string, string> UpdatedFileContents);

/// <summary>
/// Executes bottom-up wave-based documentation maintenance (Architecture §4.8):
/// - Processes Tarjan SCC waves sequentially (callees in Wave k before callers in Wave k+1),
///   parallelizing independent members within each wave up to configured concurrency.
/// - Applies Wave k's verified edits to an in-memory working Roslyn <see cref="Solution"/> so Wave k+1
///   immediately observes newly written callee documentation within a single pass.
/// - Holds all disk writes until after waves complete, enforcing file-level atomicity (any operational
///   error or `RS9004` gate failure aborts writes for that file cleanly) and atomic temp+move replacement.
/// </summary>
public sealed class UpdateRunner
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly MemberCollector _memberCollector;
    private readonly DependencyGraphBuilder _graphBuilder;
    private readonly ContextPacketBuilder _packetBuilder;
    private readonly DeterministicEditPlanner _deterministicPlanner;
    private readonly XmlSpanSplicer _splicer;
    private readonly PostEditVerificationGate _verificationGate;

    public UpdateRunner(
        MemberCollector? memberCollector = null,
        DependencyGraphBuilder? graphBuilder = null,
        ContextPacketBuilder? packetBuilder = null,
        DeterministicEditPlanner? deterministicPlanner = null,
        XmlSpanSplicer? splicer = null,
        PostEditVerificationGate? verificationGate = null)
    {
        _memberCollector = memberCollector ?? new MemberCollector();
        _graphBuilder = graphBuilder ?? new DependencyGraphBuilder();
        _packetBuilder = packetBuilder ?? new ContextPacketBuilder();
        _deterministicPlanner = deterministicPlanner ?? new DeterministicEditPlanner();
        _splicer = splicer ?? new XmlSpanSplicer();
        _verificationGate = verificationGate ?? new PostEditVerificationGate();
    }

    public Task<UpdateRunResult> RunAsync(
        LoadedWorkspace workspace,
        ConfigResolver configResolver,
        IMemberSemanticAnalyzer? semanticAnalyzer = null,
        SqliteCacheStore? cacheStore = null,
        UpdateRunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(configResolver);

        var targetDocIds = workspace.TargetDocuments
            .Select(d => (d.FilePath, d.Document.Id, d.Project.Id))
            .ToList();

        return RunOnSolutionAsync(
            workspace.Solution,
            targetDocIds,
            filePath => configResolver.ResolveForFile(filePath),
            semanticAnalyzer,
            cacheStore,
            options,
            cancellationToken);
    }

    public async Task<UpdateRunResult> RunOnSolutionAsync(
        Solution initialSolution,
        IReadOnlyList<(string FilePath, DocumentId DocumentId, ProjectId ProjectId)> targetDocuments,
        Func<string, ResolvedFileConfig> resolveFileConfig,
        IMemberSemanticAnalyzer? semanticAnalyzer = null,
        SqliteCacheStore? cacheStore = null,
        UpdateRunOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(initialSolution);
        ArgumentNullException.ThrowIfNull(targetDocuments);
        ArgumentNullException.ThrowIfNull(resolveFileConfig);

        var opts = options ?? new UpdateRunOptions();
        var cacheInputs = opts.CacheInputs ?? new CacheKeyInputs(
            PromptCatalog.CurrentPromptVersion,
            ResponseSchemas.CurrentSchemaVersion,
            HashBuilder.CurrentExtractorVersion,
            "deterministic");

        var workingSolution = initialSolution;
        var originalTextsByFile = new Dictionary<string, SourceText>(PathComparer);
        var docIdByFile = new Dictionary<string, DocumentId>(PathComparer);
        var parseOptsByFile = new Dictionary<string, CSharpParseOptions>(PathComparer);

        foreach (var (filePath, docId, _) in targetDocuments)
        {
            var doc = workingSolution.GetDocument(docId);
            if (doc is null)
            {
                continue;
            }

            originalTextsByFile[filePath] = await doc.GetTextAsync(cancellationToken).ConfigureAwait(false);
            docIdByFile[filePath] = docId;

            if (doc.Project.ParseOptions is CSharpParseOptions csharpOpts)
            {
                parseOptsByFile[filePath] = csharpOpts;
            }
        }

        // Initial member collection & bottom-up Tarjan SCC wave plan.
        var initialMembers = await CollectMembersFromSolutionAsync(
            workingSolution,
            targetDocuments,
            resolveFileConfig,
            cancellationToken).ConfigureAwait(false);

        var initialModelCache = await BuildSemanticModelCacheAsync(
            workingSolution,
            targetDocuments,
            cancellationToken).ConfigureAwait(false);

        var wavePlan = _graphBuilder.BuildWaves(
            initialMembers,
            tree => initialModelCache[tree],
            cancellationToken);

        var reporter = opts.Progress ?? NullProgressReporter.Instance;
        var failedFiles = new HashSet<string>(PathComparer);
        var modifiedFiles = new HashSet<string>(PathComparer);
        var allAppliedEdits = new List<AppliedEdit>();
        var allFindings = new List<FindingItem>();
        var allErrors = new List<OperationalError>();
        var trackedWrittenDocs = new Dictionary<string, (string CodeHash, string DocHash)>(StringComparer.Ordinal);
        var totalMembersAnalyzed = 0;
        var totalCacheHits = 0;
        var totalPlannedMembers = wavePlan.Waves.Sum(w => w.Count);
        var completedProgressCount = 0;
        var cancelled = false;

        // Execute topological waves sequentially so Wave k+1 observes Wave k's updated callee XML docs!
        try
        {
            reporter.ReportStage($"Analyzing {totalPlannedMembers} member(s) across {wavePlan.Waves.Count} dependency wave(s)...");
            foreach (var wave in wavePlan.Waves)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Refresh members and compilations against the current in-memory workingSolution.
                var currentMembers = await CollectMembersFromSolutionAsync(
                    workingSolution,
                    targetDocuments,
                    resolveFileConfig,
                    cancellationToken).ConfigureAwait(false);

                var currentByKey = currentMembers
                    .GroupBy(m => (m.DocId, m.FilePath))
                    .ToDictionary(g => g.Key, g => g.First());

                var currentCompilations = new Dictionary<ProjectId, Compilation>();
                foreach (var projId in targetDocuments.Select(t => t.ProjectId).Distinct())
                {
                    var proj = workingSolution.GetProject(projId);
                    if (proj is not null)
                    {
                        var comp = await proj.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                        if (comp is not null)
                        {
                            currentCompilations[projId] = comp;
                        }
                    }
                }

                var waveWork = new List<TargetMember>(wave.Count);
                foreach (var planned in wave)
                {
                    if (failedFiles.Contains(planned.FilePath))
                    {
                        continue;
                    }

                    if (currentByKey.TryGetValue((planned.DocId, planned.FilePath), out var refreshed))
                    {
                        waveWork.Add(refreshed);
                    }
                }

                var waveOutcomes = new ConcurrentBag<WaveMemberOutcome>();

                await Parallel.ForEachAsync(
                    waveWork,
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Max(1, opts.Concurrency),
                        CancellationToken = cancellationToken
                    },
                    async (member, ct) =>
                    {
                        var outcome = await ProcessSingleMemberAsync(
                            member,
                            workingSolution,
                            currentCompilations,
                            semanticAnalyzer,
                            cacheStore,
                            opts.Affirmations,
                            cacheInputs,
                            opts.AllowUnsafe,
                            ct).ConfigureAwait(false);
                        waveOutcomes.Add(outcome);
                        var done = Interlocked.Increment(ref completedProgressCount);
                        reporter.ReportMemberProgress(done, totalPlannedMembers, member.DocId, outcome.FromCache);
                    }).ConfigureAwait(false);

                // Process wave outcomes deterministically by (FilePath, DocId).
                var orderedOutcomes = waveOutcomes
                    .OrderBy(o => o.Member.FilePath, StringComparer.Ordinal)
                    .ThenBy(o => o.Member.DocId, StringComparer.Ordinal)
                    .ToList();

                var waveEditsByFile = new Dictionary<string, List<(TargetMember Member, IReadOnlyList<ApprovedSpanEdit> Edits)>>(PathComparer);

                foreach (var outcome in orderedOutcomes)
                {
                    totalMembersAnalyzed++;
                    if (outcome.FromCache)
                    {
                        totalCacheHits++;
                    }

                    if (outcome.Error is not null)
                    {
                        failedFiles.Add(outcome.Member.FilePath);
                        allErrors.Add(outcome.Error);
                        continue;
                    }

                    allFindings.AddRange(outcome.Findings);

                    if (outcome.ApprovedEdits.Count > 0 && !failedFiles.Contains(outcome.Member.FilePath))
                    {
                        if (!waveEditsByFile.TryGetValue(outcome.Member.FilePath, out var list))
                        {
                            list = [];
                            waveEditsByFile[outcome.Member.FilePath] = list;
                        }

                        list.Add((outcome.Member, outcome.ApprovedEdits));
                        if (outcome.AffirmationCodeHash is not null)
                        {
                            trackedWrittenDocs[outcome.Member.DocId] = (outcome.AffirmationCodeHash, string.Empty);
                        }
                    }
                }

                // Splice Wave k's approved edits into workingSolution (verified by 3-part gate per splice!).
                foreach (var (filePath, memberEditList) in waveEditsByFile.OrderBy(kv => kv.Key, StringComparer.Ordinal))
                {
                    if (failedFiles.Contains(filePath))
                    {
                        continue;
                    }

                    var docId = docIdByFile[filePath];
                    var doc = workingSolution.GetDocument(docId);
                    if (doc is null)
                    {
                        continue;
                    }

                    var preWaveText = await doc.GetTextAsync(cancellationToken).ConfigureAwait(false);
                    var parseOpts = parseOptsByFile.TryGetValue(filePath, out var po)
                        ? po
                        : new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);

                    try
                    {
                        var splicePlan = _splicer.ApplyEdits(preWaveText, memberEditList);
                        if (splicePlan.AppliedChanges.Count == 0)
                        {
                            continue;
                        }

                        _verificationGate.VerifyOrThrow(
                            filePath,
                            preWaveText,
                            splicePlan.UpdatedText,
                            parseOpts,
                            splicePlan.AppliedChanges,
                            splicePlan.ProtectedSpans);

                        workingSolution = workingSolution.WithDocumentText(docId, splicePlan.UpdatedText);
                        modifiedFiles.Add(filePath);
                        allAppliedEdits.AddRange(splicePlan.AppliedEdits);
                    }
                    catch (PostEditVerificationException ex)
                    {
                        failedFiles.Add(filePath);
                        allErrors.Add(ex.ToOperationalError());
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
            allErrors.Add(new OperationalError(
                DiagnosticCatalog.AnalysisOrProviderFailure.Id,
                File: null,
                Member: null,
                Message: "Operation cancelled before update completed."));
        }
        finally
        {
            reporter.Finish();
        }

        // Finalize: verify original-disk vs. final text and atomically commit surviving modified files.
        // Never write partial files to disk when cancelled mid-run (already-analyzed members stay cached in SQLite).
        var updatedFileContents = new Dictionary<string, string>(PathComparer);
        var committedAppliedEdits = new List<AppliedEdit>();

        if (!cancelled)
        {
            foreach (var filePath in modifiedFiles.OrderBy(f => f, StringComparer.Ordinal))
            {
                if (failedFiles.Contains(filePath))
                {
                    continue;
                }

                var docId = docIdByFile[filePath];
                var finalDoc = workingSolution.GetDocument(docId);
                if (finalDoc is null)
                {
                    continue;
                }

                var origText = originalTextsByFile[filePath];
                var finalText = await finalDoc.GetTextAsync(cancellationToken).ConfigureAwait(false);
                var parseOpts = parseOptsByFile.TryGetValue(filePath, out var po)
                    ? po
                    : new CSharpParseOptions(LanguageVersion.Preview, DocumentationMode.Diagnose);

                // End-to-end Invariant 2 (tokens & directives) + Invariant 3 (zero new diagnostics) check
                // directly from original disk text to final text!
                var endToEndDiffChanges = finalText.GetTextChanges(origText).ToList();
                var gate = _verificationGate.Verify(origText, finalText, parseOpts, endToEndDiffChanges);
                if (!gate.Passed)
                {
                    failedFiles.Add(filePath);
                    allErrors.Add(new PostEditVerificationException(filePath, gate.Errors).ToOperationalError());
                    continue;
                }

                var finalContent = finalText.ToString();
                updatedFileContents[filePath] = finalContent;

                if (opts.WriteToDisk)
                {
                    await AtomicFileWriter.WriteAtomicAsync(filePath, finalContent, cancellationToken: cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // Only report applied edits for files that were NOT aborted due to error/RS9004.
            foreach (var applied in allAppliedEdits)
            {
                if (!failedFiles.Contains(applied.File))
                {
                    committedAppliedEdits.Add(applied);
                }
            }

            // Record post-edit doc hashes in SQLite for future `stats` manual-edit detection.
            if (cacheStore is not null && updatedFileContents.Count > 0)
            {
                var finalMembers = await CollectMembersFromSolutionAsync(
                    workingSolution,
                    targetDocuments.Where(t => updatedFileContents.ContainsKey(t.FilePath)).ToList(),
                    resolveFileConfig,
                    cancellationToken).ConfigureAwait(false);

                foreach (var fm in finalMembers)
                {
                    if (trackedWrittenDocs.TryGetValue(fm.DocId, out var tracked))
                    {
                        var writtenDocHash = XmlDocCanonicalizer.ComputeDeclarationHash(fm.DeclarationNode);
                        await cacheStore.TrackGeneratedDocAsync(fm.DocId, tracked.CodeHash, writtenDocHash, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
            }

            // Prune dead-member affirmations from `.rescribe/affirmations.toml` when updating full workspace cleanly.
            if (opts.PruneDeadAffirmations &&
                allErrors.Count == 0 &&
                opts.Affirmations is { ExistsOnDisk: true } affirmations &&
                affirmations.Entries.Count > 0)
            {
                var liveCompilations = new List<Compilation>();
                foreach (var proj in workingSolution.Projects)
                {
                    var comp = await proj.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                    if (comp is not null)
                    {
                        liveCompilations.Add(comp);
                    }
                }

                if (liveCompilations.Count > 0)
                {
                    var pruned = affirmations.PruneDeadMembers(docId =>
                        liveCompilations.Any(c => DocumentationCommentId.GetFirstSymbolForDeclarationId(docId, c) is not null));
                    if (pruned > 0 && opts.WriteToDisk)
                    {
                        await affirmations.SaveAsync(cancellationToken).ConfigureAwait(false);
                    }
                }
            }
        }

        // Sort findings deterministically.
        allFindings.Sort((a, b) =>
        {
            var cmp = StringComparer.Ordinal.Compare(a.File, b.File);
            if (cmp != 0) return cmp;
            cmp = a.Line.CompareTo(b.Line);
            if (cmp != 0) return cmp;
            cmp = a.Column.CompareTo(b.Column);
            if (cmp != 0) return cmp;
            return StringComparer.Ordinal.Compare(a.DiagnosticId, b.DiagnosticId);
        });

        var appliedSafe = committedAppliedEdits.Count(e => e.Category == AppliedEditCategory.Safe);
        var appliedUnsafe = committedAppliedEdits.Count(e => e.Category == AppliedEditCategory.Unsafe);
        var reviewRequired = allFindings.Count(f => f.Kind == FindingKind.ContractConflict);

        var summary = new RunSummary(
            FilesChecked: targetDocuments.Count,
            MembersAnalyzed: totalMembersAnalyzed,
            CacheHits: totalCacheHits,
            AppliedSafe: appliedSafe,
            AppliedUnsafe: appliedUnsafe,
            ReviewRequired: reviewRequired,
            FindingsTotal: allFindings.Count,
            ErrorsTotal: allErrors.Count);

        var report = new RunReport(
            SchemaVersion: RunReport.CurrentSchemaVersion,
            Command: "update",
            Complete: !cancelled && allErrors.Count == 0,
            Summary: summary,
            Findings: allFindings,
            Applied: committedAppliedEdits,
            Errors: allErrors);

        return new UpdateRunResult(report, updatedFileContents);
    }

    private async Task<WaveMemberOutcome> ProcessSingleMemberAsync(
        TargetMember member,
        Solution workingSolution,
        Dictionary<ProjectId, Compilation> compilations,
        IMemberSemanticAnalyzer? semanticAnalyzer,
        SqliteCacheStore? cacheStore,
        AffirmationsStore? affirmationsStore,
        CacheKeyInputs cacheInputs,
        bool allowUnsafe,
        CancellationToken cancellationToken)
    {
        try
        {
            var doc = workingSolution.GetDocument(member.DocumentId);
            if (doc is null || !compilations.TryGetValue(doc.Project.Id, out var compilation))
            {
                return new WaveMemberOutcome(member, [], [], FromCache: false, null, null);
            }

            var detPlan = _deterministicPlanner.Plan(member, compilation);
            var approvedEdits = new List<ApprovedSpanEdit>(detPlan.Edits);
            var findings = new List<FindingItem>();
            var fromCache = false;
            string? codeHash = null;

            var resolvedMissingSections = new HashSet<DocSection>();

            if (!detPlan.FullyHandledDeterministically && semanticAnalyzer is not null)
            {
                var tree = member.DeclarationNode.SyntaxTree;
                var model = compilation.GetSemanticModel(tree);
                var parseOpts = (CSharpParseOptions)tree.Options;
                var packet = _packetBuilder.Build(member, model, compilation, cancellationToken: cancellationToken);
                var hashes = HashBuilder.ComputeHashes(member, packet, parseOpts, cacheInputs);

                var expiredReason = affirmationsStore?.GetExpiredAffirmationReason(
                    member.DocId,
                    hashes.AffirmationCodeHash);
                if (!string.IsNullOrWhiteSpace(expiredReason))
                {
                    packet = _packetBuilder.Build(
                        member,
                        model,
                        compilation,
                        expiredAffirmationReason: expiredReason,
                        cancellationToken: cancellationToken);
                    hashes = HashBuilder.ComputeHashes(
                        member,
                        packet,
                        parseOpts,
                        cacheInputs with { ExpiredAffirmationReason = expiredReason });
                }

                codeHash = hashes.AffirmationCodeHash;

                if (cacheStore is not null)
                {
                    var currentDocHash = XmlDocCanonicalizer.ComputeDeclarationHash(member.DeclarationNode);
                    await cacheStore.CheckAndRecordManualEditAsync(
                        member.DocId,
                        hashes.AffirmationCodeHash,
                        currentDocHash,
                        cancellationToken).ConfigureAwait(false);
                }

                var semResult = await semanticAnalyzer.AnalyzeAsync(member, packet, hashes, allowUnsafe, cancellationToken)
                    .ConfigureAwait(false);

                fromCache = semResult.FromCache;
                approvedEdits.AddRange(semResult.ApprovedEdits);
                findings.AddRange(semResult.Findings);

                if (semResult.SatisfiedMissingSections is not null)
                {
                    foreach (var sec in semResult.SatisfiedMissingSections)
                    {
                        resolvedMissingSections.Add(sec);
                    }
                }
                else
                {
                    // Any AddSection / InsertInheritDoc approved edit satisfies the corresponding missing section.
                    foreach (var edit in semResult.ApprovedEdits)
                    {
                        if (edit.Operation == DocEditOperation.InsertInheritDoc)
                        {
                            foreach (var s in DocSectionMatrix.AllSections)
                            {
                                resolvedMissingSections.Add(s);
                            }
                        }
                        else if (edit.Operation == DocEditOperation.AddSection && edit.Section is { } sec)
                        {
                            resolvedMissingSections.Add(sec);
                        }
                    }
                }
            }

            // Emit any remaining unresolved deterministic structural/policy findings (e.g. RS2004-RS2007,
            // or unfixed RS2001 when running without an LLM semantic analyzer).
            foreach (var sf in member.StructuralFindings)
            {
                if (detPlan.ResolvedFindings.Contains(sf))
                {
                    continue;
                }

                if (sf.Kind == StructuralFindingKind.MissingRequiredSection &&
                    sf.Section is { } sec &&
                    resolvedMissingSections.Contains(sec))
                {
                    // Check if specific param/typeparam was added when TargetName is set.
                    if (sf.TargetName is null ||
                        approvedEdits.Any(e =>
                            e.Operation == DocEditOperation.InsertInheritDoc ||
                            (e.Operation == DocEditOperation.AddSection &&
                             e.Section == sec &&
                             string.Equals(e.TargetName, sf.TargetName, StringComparison.Ordinal))))
                    {
                        continue;
                    }
                }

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
                    Section: sf.Section is { } s ? DocSectionMatrix.ToSelectorName(s) : null,
                    Message: sf.Message));
            }

            return new WaveMemberOutcome(member, approvedEdits, findings, fromCache, codeHash, Error: null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (ConfigurationException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return new WaveMemberOutcome(
                member,
                [],
                [],
                FromCache: false,
                null,
                new OperationalError(
                    DiagnosticCatalog.AnalysisOrProviderFailure.Id,
                    member.FilePath,
                    member.DocId,
                    ex.Message));
        }
    }

    private async Task<List<TargetMember>> CollectMembersFromSolutionAsync(
        Solution solution,
        IReadOnlyList<(string FilePath, DocumentId DocumentId, ProjectId ProjectId)> targetDocuments,
        Func<string, ResolvedFileConfig> resolveFileConfig,
        CancellationToken cancellationToken)
    {
        var compCache = new Dictionary<ProjectId, Compilation>();
        var results = new List<TargetMember>();

        foreach (var (filePath, docId, projId) in targetDocuments)
        {
            var doc = solution.GetDocument(docId);
            if (doc is null)
            {
                continue;
            }

            if (!compCache.TryGetValue(projId, out var comp))
            {
                comp = await doc.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                if (comp is null)
                {
                    continue;
                }

                compCache[projId] = comp;
            }

            var tree = await doc.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
            if (tree is null)
            {
                continue;
            }

            var model = comp.GetSemanticModel(tree);
            var cfg = resolveFileConfig(filePath);
            var members = _memberCollector.CollectFromDocument(docId, filePath, tree, model, comp, cfg, cancellationToken);
            results.AddRange(members);
        }

        return results;
    }

    private static async Task<Dictionary<SyntaxTree, SemanticModel>> BuildSemanticModelCacheAsync(
        Solution solution,
        IReadOnlyList<(string FilePath, DocumentId DocumentId, ProjectId ProjectId)> targetDocuments,
        CancellationToken cancellationToken)
    {
        var compCache = new Dictionary<ProjectId, Compilation>();
        var modelCache = new Dictionary<SyntaxTree, SemanticModel>();

        foreach (var (_, docId, projId) in targetDocuments)
        {
            var doc = solution.GetDocument(docId);
            if (doc is null)
            {
                continue;
            }

            if (!compCache.TryGetValue(projId, out var comp))
            {
                comp = await doc.Project.GetCompilationAsync(cancellationToken).ConfigureAwait(false);
                if (comp is null)
                {
                    continue;
                }

                compCache[projId] = comp;
            }

            var tree = await doc.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
            if (tree is not null && !modelCache.ContainsKey(tree))
            {
                modelCache[tree] = comp.GetSemanticModel(tree);
            }
        }

        return modelCache;
    }

    private sealed record WaveMemberOutcome(
        TargetMember Member,
        IReadOnlyList<ApprovedSpanEdit> ApprovedEdits,
        IReadOnlyList<FindingItem> Findings,
        bool FromCache,
        string? AffirmationCodeHash,
        OperationalError? Error);
}
