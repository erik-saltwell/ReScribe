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

/// <summary>
/// Configures an update run, specifying whether unsafe operations are allowed, whether results are written to disk, the maximum concurrency, optional input caching, affirmation storage and pruning, and progress reporting. Omitted arguments use the default values shown in each parameter's description.
/// </summary>
/// <param name="AllowUnsafe">
/// <see langword="true"/> to permit unsafe operations during the run; defaults to <see langword="false"/>.
/// </param>
/// <param name="WriteToDisk">
/// <see langword="true"/> to write run output to disk; defaults to <see langword="true"/>.
/// </param>
/// <param name="Concurrency">The concurrency level for the run; defaults to <c>6</c>.</param>
/// <param name="CacheInputs">
/// Optional <see cref="CacheKeyInputs"/> used to build cache keys; defaults to <see langword="null"/>.
/// </param>
/// <param name="Affirmations">
/// Optional <see cref="AffirmationsStore"/> used by the run; defaults to <see langword="null"/>.
/// </param>
/// <param name="PruneDeadAffirmations">
/// <see langword="true"/> to remove affirmations that are no longer applicable; defaults to <see langword="false"/>.
/// </param>
/// <param name="Progress">
/// Optional <see cref="IProgressReporter"/> that receives progress updates; defaults to <see langword="null"/>.
/// </param>
public sealed record UpdateRunOptions(
    bool AllowUnsafe = false,
    bool WriteToDisk = true,
    int Concurrency = 6,
    CacheKeyInputs? CacheInputs = null,
    AffirmationsStore? Affirmations = null,
    bool PruneDeadAffirmations = false,
    IProgressReporter? Progress = null);

/// <summary>
/// Represents the result of an update run, pairing the <see cref="RunReport"/> for the run with the updated file contents as a read-only mapping from string keys to string values.
/// </summary>
/// <param name="Report">The report describing the outcome of the update run.</param>
/// <param name="UpdatedFileContents">The updated file contents, keyed by string identifier.</param>
public sealed record UpdateRunResult(
    RunReport Report,
    IReadOnlyDictionary<string, string> UpdatedFileContents);

/// <summary>
/// Orchestrates the end-to-end update workflow that analyzes target members wave by wave in dependency order, applies approved documentation edits to a working solution, verifies the resulting text, and optionally writes modified files to disk. Callers obtain results through <see cref="RunAsync"/> or <see cref="RunOnSolutionAsync"/>, which return an <see cref="UpdateRunResult"/> containing the run report and updated file contents.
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

    /// <summary>
    /// Creates an update runner that uses each supplied collaborator, or a default instance of it when the argument is <see langword="null"/>.
    /// </summary>
    /// <param name="memberCollector">
    /// The collector used to locate target members, or <see langword="null"/> to use a default <see cref="ReScribe.Core.Roslyn.MemberCollector"/>.
    /// </param>
    /// <param name="graphBuilder">
    /// The builder used to construct dependency graphs, or <see langword="null"/> to use a default <see cref="ReScribe.Core.Context.DependencyGraphBuilder"/>.
    /// </param>
    /// <param name="packetBuilder">
    /// The builder used to construct context packets, or <see langword="null"/> to use a default <see cref="ReScribe.Core.Context.ContextPacketBuilder"/>.
    /// </param>
    /// <param name="deterministicPlanner">
    /// The planner used to produce deterministic edit plans, or <see langword="null"/> to use a default <see cref="ReScribe.Core.Pipeline.DeterministicEditPlanner"/>.
    /// </param>
    /// <param name="splicer">
    /// The splicer used to apply XML documentation edits, or <see langword="null"/> to use a default <see cref="ReScribe.Core.Editing.XmlSpanSplicer"/>.
    /// </param>
    /// <param name="verificationGate">
    /// The gate used to verify edits after they are applied, or <see langword="null"/> to use a default <see cref="ReScribe.Core.Editing.PostEditVerificationGate"/>.
    /// </param>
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

    /// <summary>
    /// Runs the documentation update pipeline over the target documents of <paramref name="workspace"/>, resolving per-file configuration through <paramref name="configResolver"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="workspace"/> or <paramref name="configResolver"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="workspace">The loaded workspace whose solution and target documents are updated.</param>
    /// <param name="configResolver">Resolves the documentation configuration for each target file path.</param>
    /// <param name="semanticAnalyzer">
    /// The analyzer used to propose member documentation edits, or <see langword="null"/> to use the pipeline default.
    /// </param>
    /// <param name="cacheStore">
    /// The cache store for analysis results and generated documentation tracking, or <see langword="null"/> to skip cache recording.
    /// </param>
    /// <param name="options">The run options, or <see langword="null"/> to use default options.</param>
    /// <param name="cancellationToken">The token used to cancel the run.</param>
    /// <returns>The run report and the final text of each successfully updated file, keyed by file path.</returns>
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

    /// <summary>
    /// Runs the XML documentation update pipeline over <paramref name="targetDocuments"/> in dependency-ordered waves, applying verified edits to the working solution and committing surviving files to disk when <see cref="UpdateRunOptions.WriteToDisk"/> is enabled. Throws <see cref="ArgumentNullException"/> if <paramref name="initialSolution"/>, <paramref name="targetDocuments"/>, or <paramref name="resolveFileConfig"/> is <see langword="null"/>. Cancellation during the analysis loop is reported as an operational error, and no files are written.
    /// </summary>
    /// <param name="initialSolution">
    /// The solution containing the target documents. Target documents not present in this solution are skipped.
    /// </param>
    /// <param name="targetDocuments">
    /// The files to update, each identified by file path, document ID, and project ID.
    /// </param>
    /// <param name="resolveFileConfig">Resolves the configuration for a file, given its file path.</param>
    /// <param name="semanticAnalyzer">
    /// The analyzer used to propose documentation edits for members, or <see langword="null"/> to use the default behavior of the pipeline.
    /// </param>
    /// <param name="cacheStore">
    /// The cache store used for analysis results and tracking generated documentation, or <see langword="null"/> to skip cache recording.
    /// </param>
    /// <param name="options">The run options, or <see langword="null"/> to use default options.</param>
    /// <param name="cancellationToken">The token used to cancel the run.</param>
    /// <returns>
    /// An <see cref="UpdateRunResult"/> containing the run report and the final text of each successfully updated file, keyed by file path.
    /// </returns>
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

        // Initial member collection, compilation map, and semantic model map in a single parallel pass.
        var (initialMembers, currentCompilations, initialModelCache) = await CollectMembersAndModelsAsync(
            workingSolution,
            targetDocuments,
            resolveFileConfig,
            cancellationToken).ConfigureAwait(false);

        var wavePlan = _graphBuilder.BuildWaves(
            initialMembers,
            tree => initialModelCache[tree],
            cancellationToken);

        var currentByKey = initialMembers
            .GroupBy(m => (m.DocId, m.FilePath))
            .ToDictionary(g => g.Key, g => g.First());
        var targetDocById = targetDocuments.ToDictionary(t => t.DocumentId);
        var freshDocs = new HashSet<DocumentId>(targetDocuments.Select(t => t.DocumentId));
        var freshCompilations = new HashSet<ProjectId>(currentCompilations.Keys);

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
        var workerParallelism = opts.Concurrency <= 1
            ? 1
            : Math.Max(opts.Concurrency, Environment.ProcessorCount);

        // Execute topological waves sequentially so Wave k+1 observes Wave k's updated callee XML docs!
        try
        {
            reporter.ReportStage($"Analyzing {totalPlannedMembers} member(s) across {wavePlan.Waves.Count} dependency wave(s)...");
            foreach (var wave in wavePlan.Waves)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Refresh ONLY stale documents needed by this wave — skipping entirely if prior wave made 0 edits!
                var staleWaveDocs = wave
                    .Where(m => !failedFiles.Contains(m.FilePath) && !freshDocs.Contains(m.DocumentId))
                    .Select(m => m.DocumentId)
                    .Distinct()
                    .Where(targetDocById.ContainsKey)
                    .Select(id => targetDocById[id])
                    .ToList();

                if (staleWaveDocs.Count > 0)
                {
                    var (refreshedMembers, refreshedCompilations, _) = await CollectMembersAndModelsAsync(
                        workingSolution,
                        staleWaveDocs,
                        resolveFileConfig,
                        cancellationToken,
                        existingFreshCompilations: freshCompilations.Count > 0 ? currentCompilations : null).ConfigureAwait(false);

                    foreach (var (pid, comp) in refreshedCompilations)
                    {
                        currentCompilations[pid] = comp;
                        freshCompilations.Add(pid);
                    }

                    foreach (var rm in refreshedMembers)
                    {
                        currentByKey[(rm.DocId, rm.FilePath)] = rm;
                    }

                    foreach (var d in staleWaveDocs)
                    {
                        freshDocs.Add(d.DocumentId);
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
                        MaxDegreeOfParallelism = workerParallelism,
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

                // Splice & verify Wave k's approved edits in parallel across files, then apply to workingSolution in deterministic order.
                var spliceTargets = new List<(string FilePath, DocumentId DocId, Microsoft.CodeAnalysis.Text.SourceText PreWaveText, CSharpParseOptions ParseOpts, List<(TargetMember Member, IReadOnlyList<ApprovedSpanEdit> Edits)> MemberEdits)>();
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

                    spliceTargets.Add((filePath, docId, preWaveText, parseOpts, memberEditList));
                }

                if (spliceTargets.Count > 0)
                {
                    var spliceResults = new (SplicePlanResult? Plan, OperationalError? Error)[spliceTargets.Count];

                    void RunSplice(int idx)
                    {
                        var target = spliceTargets[idx];
                        try
                        {
                            var splicePlan = _splicer.ApplyEdits(target.PreWaveText, target.MemberEdits);
                            if (splicePlan.AppliedChanges.Count == 0)
                            {
                                return;
                            }

                            _verificationGate.VerifyOrThrow(
                                target.FilePath,
                                target.PreWaveText,
                                splicePlan.UpdatedText,
                                target.ParseOpts,
                                splicePlan.AppliedChanges,
                                splicePlan.ProtectedSpans);

                            spliceResults[idx] = (splicePlan, null);
                        }
                        catch (PostEditVerificationException ex)
                        {
                            spliceResults[idx] = (null, ex.ToOperationalError());
                        }
                    }

                    if (spliceTargets.Count == 1)
                    {
                        RunSplice(0);
                    }
                    else
                    {
                        Parallel.For(0, spliceTargets.Count, new ParallelOptions { CancellationToken = cancellationToken }, RunSplice);
                    }

                    for (var i = 0; i < spliceTargets.Count; i++)
                    {
                        var target = spliceTargets[i];
                        var (plan, err) = spliceResults[i];
                        if (err is not null)
                        {
                            failedFiles.Add(target.FilePath);
                            allErrors.Add(err);
                            continue;
                        }

                        if (plan is not null)
                        {
                            workingSolution = workingSolution.WithDocumentText(target.DocId, plan.UpdatedText);
                            freshDocs.Clear();
                            freshCompilations.Clear();
                            modifiedFiles.Add(target.FilePath);
                            allAppliedEdits.AddRange(plan.AppliedEdits);
                        }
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
            // Verify original-disk vs. final text in parallel across modified files, then atomically write survivors.
            var finalTargets = new List<(string FilePath, Microsoft.CodeAnalysis.Text.SourceText OrigText, Microsoft.CodeAnalysis.Text.SourceText FinalText, CSharpParseOptions ParseOpts)>();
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

                finalTargets.Add((filePath, origText, finalText, parseOpts));
            }

            if (finalTargets.Count > 0)
            {
                var gateResults = new PostEditGateResult[finalTargets.Count];

                void RunFinalGate(int idx)
                {
                    var t = finalTargets[idx];
                    var endToEndDiffChanges = t.FinalText.GetTextChanges(t.OrigText).ToList();
                    gateResults[idx] = _verificationGate.Verify(t.OrigText, t.FinalText, t.ParseOpts, endToEndDiffChanges);
                }

                if (finalTargets.Count == 1)
                {
                    RunFinalGate(0);
                }
                else
                {
                    Parallel.For(0, finalTargets.Count, new ParallelOptions { CancellationToken = cancellationToken }, RunFinalGate);
                }

                for (var i = 0; i < finalTargets.Count; i++)
                {
                    var t = finalTargets[i];
                    var gate = gateResults[i];
                    if (!gate.Passed)
                    {
                        failedFiles.Add(t.FilePath);
                        allErrors.Add(new PostEditVerificationException(t.FilePath, gate.Errors).ToOperationalError());
                        continue;
                    }

                    var finalContent = t.FinalText.ToString();
                    updatedFileContents[t.FilePath] = finalContent;

                    if (opts.WriteToDisk)
                    {
                        await AtomicFileWriter.WriteAtomicAsync(t.FilePath, finalContent, cancellationToken: cancellationToken)
                            .ConfigureAwait(false);
                    }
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

            // Record post-edit doc hashes in SQLite for future `stats` manual-edit detection,
            // and seed clean analysis cache entries for safely updated members with no findings so
            // subsequent `update`/`check`/`rescribe-review` runs do not immediately re-analyze them.
            if (cacheStore is not null && updatedFileContents.Count > 0)
            {
                var updatedDocs = targetDocuments
                    .Where(t => updatedFileContents.ContainsKey(t.FilePath))
                    .ToList();
                var (finalMembers, finalCompilations, finalModels) = await CollectMembersAndModelsAsync(
                    workingSolution,
                    updatedDocs,
                    resolveFileConfig,
                    cancellationToken).ConfigureAwait(false);

                var membersWithFindings = new HashSet<string>(
                    allFindings.Select(f => f.Member),
                    StringComparer.Ordinal);
                var cleanAnalysisJson = System.Text.Json.JsonSerializer.Serialize(
                    new AnalyzeDocResponse([], []),
                    ResponseSchemas.SerializerOptions);

                foreach (var fm in finalMembers)
                {
                    if (!trackedWrittenDocs.TryGetValue(fm.DocId, out var tracked))
                    {
                        continue;
                    }

                    var writtenDocHash = XmlDocCanonicalizer.ComputeDeclarationHash(fm.DeclarationNode);
                    await cacheStore.TrackGeneratedDocAsync(fm.DocId, tracked.CodeHash, writtenDocHash, cancellationToken)
                        .ConfigureAwait(false);

                    if (membersWithFindings.Contains(fm.DocId) ||
                        fm.HasMalformedXml ||
                        fm.HasIncludeDirective ||
                        fm.ManagedElements.Count == 0)
                    {
                        continue;
                    }

                    var fmDoc = workingSolution.GetDocument(fm.DocumentId);
                    var fmTree = fm.DeclarationNode.SyntaxTree;
                    if (fmDoc is null ||
                        !finalCompilations.TryGetValue(fmDoc.Project.Id, out var fmComp) ||
                        !finalModels.TryGetValue(fmTree, out var fmModel))
                    {
                        continue;
                    }

                    var fmParseOpts = (CSharpParseOptions)fmTree.Options;
                    var postPacket = _packetBuilder.Build(fm, fmModel, fmComp, cancellationToken: cancellationToken);
                    var postHashes = HashBuilder.ComputeHashes(fm, postPacket, fmParseOpts, cacheInputs);

                    var expiredReason = opts.Affirmations?.GetExpiredAffirmationReason(
                        fm.DocId,
                        postHashes.AffirmationCodeHash);
                    if (!string.IsNullOrWhiteSpace(expiredReason))
                    {
                        postPacket = _packetBuilder.Build(
                            fm,
                            fmModel,
                            fmComp,
                            expiredAffirmationReason: expiredReason,
                            cancellationToken: cancellationToken);
                        postHashes = HashBuilder.ComputeHashes(
                            fm,
                            postPacket,
                            fmParseOpts,
                            cacheInputs with { ExpiredAffirmationReason = expiredReason });
                    }

                    await cacheStore.PutCachedAnalysisAsync(
                        postHashes.LlmCacheKey,
                        fm.DocId,
                        cleanAnalysisJson,
                        cancellationToken).ConfigureAwait(false);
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
        var (members, _, _) = await CollectMembersAndModelsAsync(
            solution,
            targetDocuments,
            resolveFileConfig,
            cancellationToken).ConfigureAwait(false);
        return members;
    }

    private async Task<(List<TargetMember> Members, Dictionary<ProjectId, Compilation> Compilations, Dictionary<SyntaxTree, SemanticModel> Models)>
        CollectMembersAndModelsAsync(
            Solution solution,
            IReadOnlyList<(string FilePath, DocumentId DocumentId, ProjectId ProjectId)> targetDocuments,
            Func<string, ResolvedFileConfig> resolveFileConfig,
            CancellationToken cancellationToken,
            Dictionary<ProjectId, Compilation>? existingFreshCompilations = null)
    {
        var compCache = existingFreshCompilations is not null
            ? new Dictionary<ProjectId, Compilation>(existingFreshCompilations)
            : new Dictionary<ProjectId, Compilation>();
        var distinctProjectIds = targetDocuments
            .Select(t => t.ProjectId)
            .Distinct()
            .Where(pid => !compCache.ContainsKey(pid))
            .ToList();
        var compResults = await Task.WhenAll(distinctProjectIds.Select(async projId =>
        {
            var proj = solution.GetProject(projId);
            var comp = proj is not null
                ? await proj.GetCompilationAsync(cancellationToken).ConfigureAwait(false)
                : null;
            return (projId, comp);
        })).ConfigureAwait(false);

        foreach (var (projId, comp) in compResults)
        {
            if (comp is not null)
            {
                compCache[projId] = comp;
            }
        }

        // Resolve syntax trees, semantic models, and per-file configs first.
        var workItems = new List<(string FilePath, DocumentId DocId, SyntaxTree Tree, SemanticModel Model, Compilation Comp, ResolvedFileConfig Config)>(targetDocuments.Count);
        var modelCache = new Dictionary<SyntaxTree, SemanticModel>(targetDocuments.Count);

        foreach (var (filePath, docId, projId) in targetDocuments)
        {
            var doc = solution.GetDocument(docId);
            if (doc is null || !compCache.TryGetValue(projId, out var comp))
            {
                continue;
            }

            var tree = await doc.GetSyntaxTreeAsync(cancellationToken).ConfigureAwait(false);
            if (tree is null)
            {
                continue;
            }

            if (!modelCache.TryGetValue(tree, out var model))
            {
                model = comp.GetSemanticModel(tree);
                modelCache[tree] = model;
            }

            var cfg = resolveFileConfig(filePath);
            workItems.Add((filePath, docId, tree, model, comp, cfg));
        }

        if (workItems.Count == 0)
        {
            return ([], compCache, modelCache);
        }

        if (workItems.Count == 1)
        {
            var w = workItems[0];
            var single = _memberCollector.CollectFromDocument(w.DocId, w.FilePath, w.Tree, w.Model, w.Comp, w.Config, cancellationToken);
            return (single.ToList(), compCache, modelCache);
        }

        var perDocMembers = new IReadOnlyList<TargetMember>[workItems.Count];
        Parallel.For(
            0,
            workItems.Count,
            new ParallelOptions { CancellationToken = cancellationToken },
            i =>
            {
                var w = workItems[i];
                perDocMembers[i] = _memberCollector.CollectFromDocument(w.DocId, w.FilePath, w.Tree, w.Model, w.Comp, w.Config, cancellationToken);
            });

        var total = 0;
        for (var i = 0; i < perDocMembers.Length; i++)
        {
            total += perDocMembers[i].Count;
        }

        var results = new List<TargetMember>(total);
        for (var i = 0; i < perDocMembers.Length; i++)
        {
            results.AddRange(perDocMembers[i]);
        }

        return (results, compCache, modelCache);
    }

    private sealed record WaveMemberOutcome(
        TargetMember Member,
        IReadOnlyList<ApprovedSpanEdit> ApprovedEdits,
        IReadOnlyList<FindingItem> Findings,
        bool FromCache,
        string? AffirmationCodeHash,
        OperationalError? Error);
}
