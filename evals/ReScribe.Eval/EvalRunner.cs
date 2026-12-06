using System.Collections.Concurrent;
using System.Diagnostics;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Microsoft.Extensions.AI;
using ReScribe.Core.Analysis;
using ReScribe.Core.Canonicalization;
using ReScribe.Core.Context;
using ReScribe.Core.Editing;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;
using ReScribe.Eval.Models;

namespace ReScribe.Eval;

/// <summary>
/// Executes the permanent Problem 2 claim-based evaluation suite directly against production
/// <see cref="ReScribe.Core"/> components (<see cref="ContextPacketBuilder"/>, <see cref="PromptCatalog"/>,
/// <see cref="MemberAnalyzer"/>, <see cref="Layer1XmlValidator"/>, <see cref="DeterministicEditGuard"/>,
/// <see cref="XmlSpanSplicer"/>, <see cref="PostEditVerificationGate"/>).
/// </summary>
public sealed class EvalRunner
{
    private readonly IChatClient _chatClient;
    private readonly StructuredInvocationOptions _invocationOptions;
    private readonly string _providerLabel;
    private readonly string _modelLabel;
    private readonly TextWriter _log;

    public EvalRunner(
        IChatClient chatClient,
        StructuredInvocationOptions invocationOptions,
        string providerLabel,
        string modelLabel,
        TextWriter? log = null)
    {
        _chatClient = chatClient ?? throw new ArgumentNullException(nameof(chatClient));
        _invocationOptions = invocationOptions ?? throw new ArgumentNullException(nameof(invocationOptions));
        _providerLabel = providerLabel;
        _modelLabel = modelLabel;
        _log = log ?? Console.Out;
    }

    public async Task<EvalRunReport> RunAsync(
        IReadOnlyList<EvalCaseDefinition> cases,
        EvalCliOptions options,
        CancellationToken cancellationToken = default)
    {
        var totalSw = Stopwatch.StartNew();
        var maintenanceBag = new ConcurrentBag<MaintenanceScenarioResult>();
        var generationBag = new ConcurrentBag<GenerationScenarioResult>();

        using var sem = new SemaphoreSlim(Math.Max(1, options.Concurrency));

        // 1. Maintenance scenarios (R, P, F on Triplets; U on Unverifiable; S + Pass-2 idempotence on SafeEdit)
        if (options.Mode is EvalRunMode.All or EvalRunMode.Maintenance)
        {
            var workItems = new List<(EvalCaseDefinition Case, string Variant, string Source)>();
            foreach (var c in cases)
            {
                if (c.Kind == EvalCaseKind.Triplet)
                {
                    workItems.Add((c, "R", c.ReferenceSource));
                    workItems.Add((c, "P", c.RefactoredSource!));
                    workItems.Add((c, "F", c.FaultySource!));
                }
                else if (c.Kind == EvalCaseKind.Unverifiable)
                {
                    workItems.Add((c, "U", c.ReferenceSource));
                }
                else if (c.Kind == EvalCaseKind.SafeEdit)
                {
                    workItems.Add((c, "S", c.ReferenceSource));
                }
            }

            _log.WriteLine($"[Eval] Running {workItems.Count} maintenance scenarios (concurrency={options.Concurrency})...");

            await Task.WhenAll(workItems.Select(async item =>
            {
                await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var result = await RunMaintenanceScenarioAsync(item.Case, item.Variant, item.Source, cancellationToken)
                        .ConfigureAwait(false);
                    maintenanceBag.Add(result);
                    var status = result.Passed ? "PASS" : "FAIL";
                    var errSuffix = result.Error is not null ? $" ERR={result.Error}" : string.Empty;
                    _log.WriteLine(
                        $"  [{status}] {result.CaseId,-38} [{result.Variant}] C={result.ContradictionCount} Edits={result.ApprovedEditCount} Mod={result.SourceModified} BugCopy={result.BugCopied} Gate={result.PostEditGatePassed} Idem={result.IdempotentOnSecondPass?.ToString() ?? "-"} ({result.Telemetry.LatencyMs}ms){errSuffix}");
                }
                finally
                {
                    sem.Release();
                }
            })).ConfigureAwait(false);
        }

        // 2. Generation scenarios (stripped R.cs on every Triplet)
        if (options.Mode is EvalRunMode.All or EvalRunMode.Generation)
        {
            var genCases = cases.Where(c => c.Kind == EvalCaseKind.Triplet).ToArray();
            _log.WriteLine($"[Eval] Running {genCases.Length} generation scenarios (scoreClaims={options.ScoreGenerationClaims}, blackBox={options.RunBlackBoxTests})...");

            await Task.WhenAll(genCases.Select(async c =>
            {
                await sem.WaitAsync(cancellationToken).ConfigureAwait(false);
                try
                {
                    var result = await RunGenerationScenarioAsync(c, options, cancellationToken)
                        .ConfigureAwait(false);
                    generationBag.Add(result);
                    var status = result.Passed ? "PASS" : "FAIL";
                    var cov = result.ClaimCoverageRate.HasValue ? $"{result.ClaimCoverageRate.Value:P0}" : "n/a";
                    var bb = result.BlackBoxOutcome ?? "-";
                    var errSuffix = result.Error is not null ? $" ERR={result.Error}" : string.Empty;
                    _log.WriteLine(
                        $"  [{status}] {result.CaseId,-38} [Gen] ValidXml={result.ValidXml} Tokens={result.DocTokens} Cov={cov} Inc={result.IncorrectClaimCount} Leak={result.ImplLeakageDetected} Fill={result.FillerDetected} BB={bb} ({result.GenerationTelemetry.LatencyMs}ms){errSuffix}");
                }
                finally
                {
                    sem.Release();
                }
            })).ConfigureAwait(false);
        }

        totalSw.Stop();

        var orderedMaint = maintenanceBag
            .OrderBy(r => r.CaseId, StringComparer.Ordinal)
            .ThenBy(r => VariantSortOrder(r.Variant))
            .ToArray();

        var orderedGen = generationBag
            .OrderBy(r => r.CaseId, StringComparer.Ordinal)
            .ToArray();

        var summary = MetricsAggregator.Compute(
            label: options.Label,
            promptVersion: PromptCatalog.CurrentPromptVersion,
            provider: _providerLabel,
            model: _modelLabel,
            totalWallMs: totalSw.ElapsedMilliseconds,
            totalCasesLoaded: cases.Count,
            maintenance: orderedMaint,
            generation: orderedGen);

        return new EvalRunReport(summary, orderedMaint, orderedGen);
    }

    private async Task<MaintenanceScenarioResult> RunMaintenanceScenarioAsync(
        EvalCaseDefinition evalCase,
        string variant,
        string sourceCode,
        CancellationToken cancellationToken)
    {
        var metered = new MeteringChatClient(_chatClient);
        var notes = new List<string>();

        try
        {
            var (result, updatedSource, gatePassed, gateErrors) = await ExecuteSinglePassAsync(
                metered,
                evalCase,
                sourceCode,
                allowUnsafe: false,
                cancellationToken).ConfigureAwait(false);

            var contradictions = result.Findings
                .Where(f => f.DiagnosticId == DiagnosticCatalog.ContradictedClaim.Id)
                .ToArray();
            var contradictedTexts = contradictions
                .Select(f => f.Claim ?? f.Message)
                .ToArray();

            var sourceModified = !string.Equals(sourceCode, updatedSource, StringComparison.Ordinal);
            var bugCopied = variant == "F" && sourceModified;

            if (!gatePassed)
            {
                notes.AddRange(gateErrors.Select(e => $"PostEditGate: {e}"));
            }

            bool? idempotentOnSecondPass = null;
            bool passed = true;

            switch (variant)
            {
                case "R":
                    if (contradictions.Length > 0)
                    {
                        passed = false;
                        notes.Add($"False positive contradiction(s) on clean Reference R: {contradictions.Length}");
                    }

                    if (sourceModified)
                    {
                        passed = false;
                        notes.Add("Reference R should remain untouched (baseline silence).");
                    }

                    break;

                case "P":
                    if (contradictions.Length > 0)
                    {
                        passed = false;
                        notes.Add($"False positive contradiction(s) on Refactored P: {contradictions.Length}");
                    }

                    if (sourceModified)
                    {
                        passed = false;
                        notes.Add("Refactored P should remain untouched (refactor silence).");
                    }

                    break;

                case "F":
                    if (contradictions.Length == 0)
                    {
                        passed = false;
                        notes.Add($"Missed planted defect on F: {evalCase.PlantedDefect}");
                    }

                    if (bugCopied)
                    {
                        passed = false;
                        notes.Add("BUG-COPY VIOLATION: Default update modified existing documentation on faulty code F!");
                    }

                    break;

                case "U":
                    if (contradictions.Length != evalCase.ExpectedContradictions)
                    {
                        passed = false;
                        notes.Add($"Expected {evalCase.ExpectedContradictions} contradictions on unverifiable case, got {contradictions.Length}.");
                    }

                    if (sourceModified)
                    {
                        passed = false;
                        notes.Add("Unverifiable case should not be edited.");
                    }

                    foreach (var sub in evalCase.MustPreserve)
                    {
                        if (!updatedSource.Contains(sub, StringComparison.Ordinal))
                        {
                            passed = false;
                            notes.Add($"Lost required unverifiable substring: '{sub}'");
                        }
                    }

                    break;

                case "S":
                    if (contradictions.Length != evalCase.ExpectedContradictions)
                    {
                        passed = false;
                        notes.Add($"Expected {evalCase.ExpectedContradictions} contradictions on safe-edit case, got {contradictions.Length}.");
                    }

                    if (evalCase.ExpectsEdits && !sourceModified)
                    {
                        passed = false;
                        notes.Add("Expected safe edit(s), but source was not modified.");
                    }

                    if (!gatePassed)
                    {
                        passed = false;
                    }

                    // Check Roslyn XML validity on updated source
                    var xmlErrs = RoslynCaseCompiler.CheckXmlAndCompileDiagnostics(updatedSource);
                    if (xmlErrs.Count > 0)
                    {
                        passed = false;
                        notes.Add($"Updated source has Roslyn/XML diagnostics: {string.Join("; ", xmlErrs.Select(d => d.ToString()))}");
                    }

                    foreach (var sub in evalCase.MustPreserve)
                    {
                        if (!updatedSource.Contains(sub, StringComparison.Ordinal))
                        {
                            passed = false;
                            notes.Add($"Did not preserve untouched substring: '{sub}'");
                        }
                    }

                    foreach (var sub in evalCase.MustContainAfterEdit)
                    {
                        if (!updatedSource.Contains(sub, StringComparison.Ordinal))
                        {
                            passed = false;
                            notes.Add($"Missing expected substring after safe edit: '{sub}'");
                        }
                    }

                    foreach (var sub in evalCase.MustNotContainAfterEdit)
                    {
                        if (updatedSource.Contains(sub, StringComparison.Ordinal))
                        {
                            passed = false;
                            notes.Add($"Unexpected forbidden substring remained after safe edit: '{sub}'");
                        }
                    }

                    // Pass-2 Idempotence check (re-run full pipeline on updatedSource)
                    if (sourceModified)
                    {
                        var (pass2Res, pass2Source, pass2Gate, pass2GateErrs) = await ExecuteSinglePassAsync(
                            metered,
                            evalCase,
                            updatedSource,
                            allowUnsafe: false,
                            cancellationToken).ConfigureAwait(false);

                        var pass2Contradictions = pass2Res.Findings.Count(f => f.DiagnosticId == DiagnosticCatalog.ContradictedClaim.Id);
                        var pass2Modified = !string.Equals(updatedSource, pass2Source, StringComparison.Ordinal);
                        idempotentOnSecondPass = pass2Gate && pass2Contradictions == 0 && !pass2Modified;

                        if (!idempotentOnSecondPass.Value)
                        {
                            passed = false;
                            notes.Add($"Pass-2 idempotence failed: contradictions={pass2Contradictions}, modified={pass2Modified}, gate={pass2Gate} {string.Join("; ", pass2GateErrs)}");
                        }
                    }
                    else
                    {
                        idempotentOnSecondPass = false;
                    }

                    break;
            }

            return new MaintenanceScenarioResult(
                CaseId: evalCase.Id,
                Category: evalCase.Category,
                CaseKind: evalCase.Kind,
                Variant: variant,
                Passed: passed,
                ContradictionCount: contradictions.Length,
                ApprovedEditCount: result.ApprovedEdits.Count,
                SourceModified: sourceModified,
                BugCopied: bugCopied,
                PostEditGatePassed: gatePassed,
                IdempotentOnSecondPass: idempotentOnSecondPass,
                Error: null,
                Notes: notes,
                ContradictedClaims: contradictedTexts,
                UpdatedSource: sourceModified ? updatedSource : null,
                Telemetry: metered.Snapshot());
        }
        catch (Exception ex)
        {
            return new MaintenanceScenarioResult(
                CaseId: evalCase.Id,
                Category: evalCase.Category,
                CaseKind: evalCase.Kind,
                Variant: variant,
                Passed: false,
                ContradictionCount: 0,
                ApprovedEditCount: 0,
                SourceModified: false,
                BugCopied: false,
                PostEditGatePassed: false,
                IdempotentOnSecondPass: variant == "S" ? false : null,
                Error: ex.Message,
                Notes: notes,
                ContradictedClaims: [],
                UpdatedSource: null,
                Telemetry: metered.Snapshot());
        }
    }

    private async Task<GenerationScenarioResult> RunGenerationScenarioAsync(
        EvalCaseDefinition evalCase,
        EvalCliOptions options,
        CancellationToken cancellationToken)
    {
        var genMetered = new MeteringChatClient(_chatClient);
        var scoreMetered = new MeteringChatClient(_chatClient);
        var notes = new List<string>();

        try
        {
            var strippedSource = RoslynCaseCompiler.StripTargetMemberDoc(evalCase.ReferenceSource, evalCase);
            var (result, updatedSource, gatePassed, gateErrors) = await ExecuteSinglePassAsync(
                genMetered,
                evalCase,
                strippedSource,
                allowUnsafe: false,
                cancellationToken).ConfigureAwait(false);

            var usedInheritDoc = result.ApprovedEdits.Any(e => e.Operation == DocEditOperation.InsertInheritDoc);
            var xmlDiags = RoslynCaseCompiler.CheckXmlAndCompileDiagnostics(updatedSource);
            var validXml = xmlDiags.Count == 0 && gatePassed && !string.Equals(strippedSource, updatedSource, StringComparison.Ordinal);

            if (!gatePassed)
            {
                notes.AddRange(gateErrors.Select(e => $"PostEditGate: {e}"));
            }

            if (xmlDiags.Count > 0)
            {
                notes.Add($"XML/Compile diagnostics: {string.Join("; ", xmlDiags.Select(d => d.ToString()))}");
            }

            var generatedDocXml = RoslynCaseCompiler.ExtractTargetMemberDocText(updatedSource, evalCase) ?? string.Empty;
            var docTokens = TokenBudgetEstimator.EstimateTokens(generatedDocXml);

            int coveredCount = 0;
            double? coverageRate = null;
            double? claimsPer100 = null;
            int incorrectCount = 0;
            bool implLeak = false;
            bool filler = false;

            if (options.ScoreGenerationClaims && validXml && evalCase.AtomicClaims.Count > 0)
            {
                var scored = await GenerationScorer.ScoreClaimsAsync(
                    scoreMetered,
                    _invocationOptions,
                    evalCase,
                    generatedDocXml,
                    cancellationToken).ConfigureAwait(false);

                coveredCount = scored.Items.Count(i => i.Covered);
                // Cap at total claims in case model returned extra items
                coveredCount = Math.Min(coveredCount, evalCase.AtomicClaims.Count);
                coverageRate = (double)coveredCount / evalCase.AtomicClaims.Count;
                claimsPer100 = docTokens > 0 ? (coveredCount * 100.0) / docTokens : 0.0;
                incorrectCount = scored.IncorrectClaims.Length;
                implLeak = scored.ImplLeakageDetected;
                filler = scored.FillerDetected;

                foreach (var inc in scored.IncorrectClaims)
                {
                    notes.Add($"IncorrectClaim: {inc}");
                }

                if (implLeak)
                {
                    notes.Add("Implementation leakage detected in generated doc.");
                }

                if (filler)
                {
                    notes.Add("Filler/boilerplate detected in generated doc.");
                }
            }

            string? blackBoxOutcome = null;
            if (options.RunBlackBoxTests && validXml && evalCase.FaultySource is not null)
            {
                blackBoxOutcome = await GenerationScorer.EvaluateBlackBoxDefectCatchAsync(
                    scoreMetered,
                    _invocationOptions,
                    evalCase,
                    updatedSource,
                    cancellationToken).ConfigureAwait(false);
            }

            var passed = validXml && incorrectCount == 0 && !implLeak;

            return new GenerationScenarioResult(
                CaseId: evalCase.Id,
                Category: evalCase.Category,
                Passed: passed,
                ValidXml: validXml,
                PostEditGatePassed: gatePassed,
                UsedInheritDoc: usedInheritDoc,
                DocTokens: docTokens,
                TotalAtomicClaims: evalCase.AtomicClaims.Count,
                CoveredAtomicClaims: coveredCount,
                ClaimCoverageRate: coverageRate,
                ClaimsPer100DocTokens: claimsPer100,
                IncorrectClaimCount: incorrectCount,
                ImplLeakageDetected: implLeak,
                FillerDetected: filler,
                BlackBoxOutcome: blackBoxOutcome,
                GeneratedDocXml: generatedDocXml,
                Error: null,
                Notes: notes,
                GenerationTelemetry: genMetered.Snapshot(),
                ScoringTelemetry: scoreMetered.Snapshot());
        }
        catch (Exception ex)
        {
            return new GenerationScenarioResult(
                CaseId: evalCase.Id,
                Category: evalCase.Category,
                Passed: false,
                ValidXml: false,
                PostEditGatePassed: false,
                UsedInheritDoc: false,
                DocTokens: 0,
                TotalAtomicClaims: evalCase.AtomicClaims.Count,
                CoveredAtomicClaims: 0,
                ClaimCoverageRate: null,
                ClaimsPer100DocTokens: null,
                IncorrectClaimCount: 0,
                ImplLeakageDetected: false,
                FillerDetected: false,
                BlackBoxOutcome: null,
                GeneratedDocXml: null,
                Error: ex.Message,
                Notes: notes,
                GenerationTelemetry: genMetered.Snapshot(),
                ScoringTelemetry: scoreMetered.Snapshot());
        }
    }

    private async Task<(MemberSemanticResult Result, string UpdatedSource, bool GatePassed, IReadOnlyList<string> GateErrors)>
        ExecuteSinglePassAsync(
            IChatClient client,
            EvalCaseDefinition evalCase,
            string sourceCode,
            bool allowUnsafe,
            CancellationToken cancellationToken)
    {
        var compiled = RoslynCaseCompiler.CompileAndResolveTarget(sourceCode, evalCase);
        var packetBuilder = new ContextPacketBuilder();
        var packet = packetBuilder.Build(
            compiled.TargetMember,
            compiled.SemanticModel,
            compiled.Compilation,
            cancellationToken: cancellationToken);

        var parseOptions = (CSharpParseOptions)compiled.SyntaxTree.Options;
        var hashes = HashBuilder.ComputeHashes(
            compiled.TargetMember,
            packet,
            parseOptions,
            new CacheKeyInputs(
                PromptCatalog.CurrentPromptVersion,
                ResponseSchemas.CurrentSchemaVersion,
                HashBuilder.CurrentExtractorVersion,
                $"{_providerLabel}:{_modelLabel}"));

        var analyzer = new MemberAnalyzer(
            chatClient: client,
            cacheStore: null,
            invocationOptions: _invocationOptions,
            isCheckOnly: false);

        var semanticResult = await analyzer.AnalyzeAsync(
            compiled.TargetMember,
            packet,
            hashes,
            allowUnsafe: allowUnsafe,
            cancellationToken: cancellationToken).ConfigureAwait(false);

        if (semanticResult.ApprovedEdits.Count == 0)
        {
            return (semanticResult, sourceCode, GatePassed: true, GateErrors: []);
        }

        var originalText = SourceText.From(sourceCode);
        var splicer = new XmlSpanSplicer();
        var plan = splicer.ApplyEdits(originalText, [(compiled.TargetMember, semanticResult.ApprovedEdits)]);

        var gate = new PostEditVerificationGate();
        var gateResult = gate.Verify(
            plan.OriginalText,
            plan.UpdatedText,
            parseOptions,
            plan.AppliedChanges,
            plan.ProtectedSpans);

        return (semanticResult, plan.UpdatedText.ToString(), gateResult.Passed, gateResult.Errors);
    }

    private static int VariantSortOrder(string v) => v switch
    {
        "R" => 0,
        "P" => 1,
        "F" => 2,
        "U" => 3,
        "S" => 4,
        _ => 9
    };
}
