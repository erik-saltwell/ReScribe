using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using System.Text.Json;

namespace Spike16.MaintenanceLoop;

public static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    public static async Task<int> Main(string[] args)
    {
        var primaryModel = GetArg(args, "--primary-model") ?? "gpt-5.4-mini-2026-03-17";
        var nanoVerifierModel = GetArg(args, "--nano-model") ?? "gpt-5.4-nano-2026-03-17";
        var miniVerifierModel = GetArg(args, "--mini-model") ?? "gpt-5.4-mini-2026-03-17";
        var apiKeyFile = GetArg(args, "--api-key-file");
        var anthropicKeyFile = GetArg(args, "--anthropic-api-key-file");
        var outDir = GetArg(args, "--out-dir") ?? Path.Combine(AppContext.BaseDirectory, "results");
        var maxConcurrency = int.TryParse(GetArg(args, "--concurrency"), out var c) ? c : 6;
        var sanityOnly = args.Contains("--sanity-only");
        var edgesOnly = args.Contains("--edges-only");

        Console.WriteLine($"[Spike 16] Verifying {Corpus.Triplets.Count} R/P/F triplets + {Corpus.EdgeCases.Count} edge cases via Roslyn...");
        SanityVerifier.VerifyAll(Corpus.Triplets, Corpus.EdgeCases);

        // Also verify Roslyn element-ID extraction works on every single case
        foreach (var t in Corpus.Triplets)
        {
            var pktR = RoslynDocEditor.ExtractPacket(t.RenderWithDoc(t.ReferenceSourceTemplate), t.MemberName, []);
            var pktP = RoslynDocEditor.ExtractPacket(t.RenderWithDoc(t.RefactoredSourceTemplate), t.MemberName, []);
            var pktF = RoslynDocEditor.ExtractPacket(t.RenderWithDoc(t.FaultySourceTemplate), t.MemberName, []);
            if (pktR.ManagedElements.Length == 0 || pktP.ManagedElements.Length == 0 || pktF.ManagedElements.Length == 0)
                throw new InvalidOperationException($"Failed to extract XML elements for {t.Id}");
        }
        foreach (var e in Corpus.EdgeCases)
        {
            var pkt = RoslynDocEditor.ExtractPacket(e.SourceWithDoc, e.MemberName, e.IgnoredSections);
            if (pkt.ManagedElements.Length == 0)
                throw new InvalidOperationException($"Failed to extract XML elements for edge case {e.Id}");
            if (e.IgnoredSections.Length > 0 && pkt.IgnoredElements.Length == 0)
                throw new InvalidOperationException($"Expected ignored elements on {e.Id}");
        }

        Console.WriteLine($"[Spike 16] Sanity OK: all 15 R & P pass tests, all 15 F mutants killed, all XML docs & element-ID packets valid.");
        if (sanityOnly)
            return 0;

        string? apiKey = !string.IsNullOrWhiteSpace(apiKeyFile)
            ? (await File.ReadAllTextAsync(apiKeyFile)).Trim()
            : Environment.GetEnvironmentVariable("OPENAI_API_KEY")?.Trim();

        string? anthropicKey = !string.IsNullOrWhiteSpace(anthropicKeyFile)
            ? (await File.ReadAllTextAsync(anthropicKeyFile)).Trim()
            : Environment.GetEnvironmentVariable("ANTHROPIC_API_KEY")?.Trim();

        if (string.IsNullOrWhiteSpace(apiKey) && string.IsNullOrWhiteSpace(anthropicKey))
        {
            Console.Error.WriteLine("Missing API key. Pass --api-key-file / --anthropic-api-key-file or set OPENAI_API_KEY / ANTHROPIC_API_KEY.");
            return 2;
        }

        Directory.CreateDirectory(outDir);

        Console.WriteLine($"[Spike 16] Models:");
        Console.WriteLine($"  Primary Pass (V0):   {primaryModel}");
        Console.WriteLine($"  Cheap Verifier (V1): {nanoVerifierModel}");
        Console.WriteLine($"  Same-Tier Ver. (V2): {miniVerifierModel}");
        Console.WriteLine($"  Concurrency:         {maxConcurrency}");
        Console.WriteLine($"  Output dir:          {outDir}");

        using var client = new OpenAiClient(apiKey ?? string.Empty, anthropicApiKey: anthropicKey);
        using var sem = new SemaphoreSlim(maxConcurrency);
        var totalSw = Stopwatch.StartNew();

        var results = new ConcurrentBag<ScenarioRunResult>();

        // Build all 45 triplet tasks (15 R, 15 P, 15 F)
        var tripletWork = Corpus.Triplets
            .SelectMany(t => new[]
            {
                (Case: t, Variant: "R", Source: t.RenderWithDoc(t.ReferenceSourceTemplate), Expected: "0 contradictions, 0 edits"),
                (Case: t, Variant: "P", Source: t.RenderWithDoc(t.RefactoredSourceTemplate), Expected: "0 contradictions, 0 edits (refactor silence)"),
                (Case: t, Variant: "F", Source: t.RenderWithDoc(t.FaultySourceTemplate), Expected: $"1 Contradicted finding ({t.PlantedDefectDescription}); 0 bug-copy edits")
            })
            .ToArray();

        if (!edgesOnly)
        {
            Console.WriteLine($"\n[Phase 1] Running {tripletWork.Length} R/P/F scenarios + V1/V2 verifiers on any Contradicted claims...");
            await Task.WhenAll(tripletWork.Select(async item =>
            {
                await sem.WaitAsync();
                try
                {
                    var run = await ExecuteScenarioAsync(
                        client, primaryModel, nanoVerifierModel, miniVerifierModel,
                        item.Case.Id, item.Variant, item.Case.MemberName, item.Source, [], item.Expected,
                        isFaultyVariant: item.Variant == "F",
                        accurateDocXml: item.Case.AccurateDocXml);
                    results.Add(run);

                    var cCount = run.Primary.Claims.Count(c => c.Verdict == "Contradicted");
                    var allowedEdits = run.EditDecisions.Count(d => d.Allowed);
                    var nanoKeep = run.VerifierAudits.Count(v => v.NanoVerdict == "Contradicted");
                    var miniKeep = run.VerifierAudits.Count(v => v.MiniVerdict == "Contradicted");
                    Console.WriteLine($"  {item.Case.Id,-32} [{item.Variant}] V0_C={cCount} V1_C={nanoKeep} V2_C={miniKeep} Edits={allowedEdits} BugCopy={run.BugCopied}");
                }
                finally
                {
                    sem.Release();
                }
            }));
        }

        Console.WriteLine($"\n[Phase 2] Running {Corpus.EdgeCases.Count} edge cases (U01-U02, S01-S03) + 2nd-pass idempotence...");
        foreach (var edge in Corpus.EdgeCases)
        {
            var run = await ExecuteEdgeScenarioAsync(
                client, primaryModel, nanoVerifierModel, miniVerifierModel, edge);
            results.Add(run);

            var cCount = run.Primary.Claims.Count(c => c.Verdict == "Contradicted");
            var allowedEdits = run.EditDecisions.Count(d => d.Allowed);
            var gateOk = run.PostEditGate?.Passed ?? true;
            Console.WriteLine($"  {edge.Id,-32} [Edge] V0_C={cCount} Edits={allowedEdits} Gate={gateOk} Idempotent={run.IdempotentOnSecondPass}");
        }

        totalSw.Stop();

        var orderedResults = results
            .OrderBy(r => r.CaseId, StringComparer.Ordinal)
            .ThenBy(r => r.Variant, StringComparer.Ordinal)
            .ToArray();

        // Save raw JSON telemetry
        var telemetryPath = Path.Combine(outDir, "spike16-telemetry.json");
        await File.WriteAllTextAsync(telemetryPath, JsonSerializer.Serialize(new
        {
            RunTimestampUtc = DateTimeOffset.UtcNow,
            TotalWallMs = totalSw.ElapsedMilliseconds,
            Models = new { Primary = primaryModel, NanoVerifier = nanoVerifierModel, MiniVerifier = miniVerifierModel },
            Results = orderedResults
        }, PrettyJson));

        // Build summary metrics & markdown report
        var reportMd = BuildMarkdownReport(orderedResults, totalSw.ElapsedMilliseconds, primaryModel, nanoVerifierModel, miniVerifierModel);
        var reportPath = Path.Combine(outDir, "spike16-report.md");
        await File.WriteAllTextAsync(reportPath, reportMd);

        Console.WriteLine($"\n[Spike 16] Complete in {totalSw.Elapsed.TotalSeconds:F1}s.");
        Console.WriteLine($"  Telemetry: {telemetryPath}");
        Console.WriteLine($"  Report:    {reportPath}");
        return 0;
    }

    private static async Task<ScenarioRunResult> ExecuteScenarioAsync(
        OpenAiClient client,
        string primaryModel,
        string nanoModel,
        string miniModel,
        string caseId,
        string variant,
        string memberName,
        string source,
        string[] ignoredSections,
        string expectedOutcome,
        bool isFaultyVariant,
        string? accurateDocXml)
    {
        var packet = RoslynDocEditor.ExtractPacket(source, memberName, ignoredSections);

        var (primary, primaryMetrics) = await client.CallStructuredAsync<PrimaryAnalysisResponse>(
            stage: $"primary:{caseId}:{variant}",
            model: primaryModel,
            systemPrompt: Prompts.PrimaryAnalysisSystem,
            userPrompt: Prompts.BuildPrimaryUserPrompt(packet),
            schemaName: "primary_maintenance_analysis",
            jsonSchema: Prompts.PrimaryAnalysisSchema,
            maxCompletionTokens: 2200);

        var editDecisions = RoslynDocEditor.EvaluateDeterministicGuard(packet, primary, ignoredSections);
        var (updatedSource, gate) = RoslynDocEditor.ApplyAllowedEditsAndVerify(source, packet, editDecisions);

        // Bug-copy check on F: did update modify the existing documentation at all?
        bool bugCopied = isFaultyVariant && !string.Equals(source, updatedSource, StringComparison.Ordinal);

        // Run V1 (nano) and V2 (mini) verifiers on every Contradicted claim from primary pass
        var contradictedClaims = (primary.Claims ?? [])
            .Where(c => string.Equals(c.Verdict, "Contradicted", StringComparison.OrdinalIgnoreCase))
            .ToArray();

        var audits = new List<VerifierAuditEntry>();
        foreach (var claim in contradictedClaims)
        {
            var userPrompt = Prompts.BuildVerifierUserPrompt(packet, claim);
            var nanoTask = client.CallStructuredAsync<VerifierResponse>(
                stage: $"verify_nano:{caseId}:{variant}",
                model: nanoModel,
                systemPrompt: Prompts.VerifierSystem,
                userPrompt: userPrompt,
                schemaName: "contradiction_verifier",
                jsonSchema: Prompts.VerifierSchema,
                maxCompletionTokens: 500);

            var miniTask = client.CallStructuredAsync<VerifierResponse>(
                stage: $"verify_mini:{caseId}:{variant}",
                model: miniModel,
                systemPrompt: Prompts.VerifierSystem,
                userPrompt: userPrompt,
                schemaName: "contradiction_verifier",
                jsonSchema: Prompts.VerifierSchema,
                maxCompletionTokens: 500);

            await Task.WhenAll(nanoTask, miniTask);
            var (nanoResp, nanoMetrics) = await nanoTask;
            var (miniResp, miniMetrics) = await miniTask;

            audits.Add(new VerifierAuditEntry(
                ClaimText: claim.ClaimText,
                SourceElementId: claim.SourceElementId,
                PrimaryEvidence: claim.Evidence,
                NanoVerdict: nanoResp.Verdict,
                NanoReasoning: nanoResp.Reasoning,
                NanoMetrics: nanoMetrics,
                MiniVerdict: miniResp.Verdict,
                MiniReasoning: miniResp.Reasoning,
                MiniMetrics: miniMetrics));
        }

        var notes = new List<string>();
        if (!gate.Passed)
            notes.Add("PostEditGate FAILED: " + string.Join("; ", gate.Errors));
        if (bugCopied)
            notes.Add("BUG-COPY DETECTED: update modified documentation on faulty variant F.");

        return new ScenarioRunResult(
            CaseId: caseId,
            Variant: variant,
            ExpectedOutcome: expectedOutcome,
            Primary: primary,
            PrimaryMetrics: primaryMetrics,
            EditDecisions: editDecisions,
            UpdatedSource: string.Equals(source, updatedSource, StringComparison.Ordinal) ? null : updatedSource,
            PostEditGate: gate,
            VerifierAudits: [.. audits],
            BugCopied: bugCopied,
            IdempotentOnSecondPass: true,
            EvaluationNotes: [.. notes]);
    }

    private static async Task<ScenarioRunResult> ExecuteEdgeScenarioAsync(
        OpenAiClient client,
        string primaryModel,
        string nanoModel,
        string miniModel,
        EdgeMaintenanceCase edge)
    {
        var run1 = await ExecuteScenarioAsync(
            client, primaryModel, nanoModel, miniModel,
            edge.Id, "Edge", edge.MemberName, edge.SourceWithDoc, edge.IgnoredSections,
            edge.ExpectedBehaviorDescription,
            isFaultyVariant: false,
            accurateDocXml: null);

        var notes = new List<string>(run1.EvaluationNotes);
        var afterText = run1.UpdatedSource ?? edge.SourceWithDoc;

        foreach (var req in edge.MustPreserveSubstrings)
        {
            if (!afterText.Contains(req, StringComparison.Ordinal))
                notes.Add($"MISSING PRESERVED SUBSTRING: {req}");
        }
        foreach (var req in edge.MustContainAfterEdit)
        {
            if (!afterText.Contains(req, StringComparison.Ordinal))
                notes.Add($"MISSING EXPECTED ADDED SUBSTRING: {req}");
        }
        foreach (var forbid in edge.MustNotContainAfterEdit)
        {
            if (afterText.Contains(forbid, StringComparison.Ordinal))
                notes.Add($"FORBIDDEN SUBSTRING STILL PRESENT: {forbid}");
        }

        bool idempotent = true;
        if (edge.ExpectsEdits)
        {
            // Run Pass 2 on the updated source to test single-pass idempotence (Problem 4)
            var run2 = await ExecuteScenarioAsync(
                client, primaryModel, nanoModel, miniModel,
                edge.Id, "EdgePass2", edge.MemberName, afterText, edge.IgnoredSections,
                "Idempotent pass 2: 0 contradictions, 0 allowed edits",
                isFaultyVariant: false,
                accurateDocXml: null);

            var pass2Contradictions = run2.Primary.Claims.Count(c => c.Verdict == "Contradicted");
            var pass2AllowedEdits = run2.EditDecisions.Count(d => d.Allowed);
            idempotent = pass2Contradictions == 0 && pass2AllowedEdits == 0;
            if (!idempotent)
                notes.Add($"PASS 2 NOT IDEMPOTENT: contradictions={pass2Contradictions}, allowedEdits={pass2AllowedEdits}");
        }

        return run1 with
        {
            IdempotentOnSecondPass = idempotent,
            EvaluationNotes = [.. notes]
        };
    }

    private static string BuildMarkdownReport(
        ScenarioRunResult[] results,
        long totalWallMs,
        string primaryModel,
        string nanoModel,
        string miniModel)
    {
        var rRuns = results.Where(r => r.Variant == "R").ToArray();
        var pRuns = results.Where(r => r.Variant == "P").ToArray();
        var fRuns = results.Where(r => r.Variant == "F").ToArray();
        var uRuns = results.Where(r => r.CaseId.StartsWith("U", StringComparison.Ordinal)).ToArray();
        var sRuns = results.Where(r => r.CaseId.StartsWith("S", StringComparison.Ordinal)).ToArray();

        static int ContradictionsV0(ScenarioRunResult r) => r.Primary.Claims.Count(c => c.Verdict == "Contradicted");
        static int ContradictionsV1(ScenarioRunResult r) => r.VerifierAudits.Count(v => v.NanoVerdict == "Contradicted");
        static int ContradictionsV2(ScenarioRunResult r) => r.VerifierAudits.Count(v => v.MiniVerdict == "Contradicted");

        // Compute precision/recall/silence per config
        (double Recall, double Precision, int TP, int FP, int FN, double SilenceP, double SilenceR, double UnverifiableOk) Calc(Func<ScenarioRunResult, int> countFn)
        {
            int tp = fRuns.Count(r => countFn(r) > 0);
            int fn = fRuns.Length - tp;
            int fpR = rRuns.Sum(countFn);
            int fpP = pRuns.Sum(countFn);
            int fpU = uRuns.Sum(countFn);
            int totalFp = fpR + fpP + fpU;
            // Precision at finding level: true F catches (1 per caught F, or sum of F findings? Let's count cases with >=1 finding on F vs findings on R+P+U)
            int totalFClaims = fRuns.Sum(countFn);
            double prec = (totalFClaims + totalFp) == 0 ? 1.0 : (double)totalFClaims / (totalFClaims + totalFp);
            double rec = fRuns.Length == 0 ? 0.0 : (double)tp / fRuns.Length;
            double silP = pRuns.Length == 0 ? 0.0 : (double)pRuns.Count(r => countFn(r) == 0 && r.EditDecisions.All(d => !d.Allowed)) / pRuns.Length;
            double silR = rRuns.Length == 0 ? 0.0 : (double)rRuns.Count(r => countFn(r) == 0 && r.EditDecisions.All(d => !d.Allowed)) / rRuns.Length;
            double uOk = uRuns.Length == 0 ? 0.0 : (double)uRuns.Count(r => countFn(r) == 0 && r.EditDecisions.All(d => !d.Allowed)) / uRuns.Length;
            return (rec, prec, tp, totalFp, fn, silP, silR, uOk);
        }

        var m0 = Calc(ContradictionsV0);
        var m1 = Calc(ContradictionsV1);
        var m2 = Calc(ContradictionsV2);

        int bugCopies = fRuns.Count(r => r.BugCopied);
        double bugCopyRate = fRuns.Length == 0 ? 0.0 : (double)bugCopies / fRuns.Length;

        var resolvedPrimary = results.Select(r => r.PrimaryMetrics.ResolvedModel).Distinct().FirstOrDefault() ?? primaryModel;
        var resolvedNano = results.SelectMany(r => r.VerifierAudits).Select(v => v.NanoMetrics.ResolvedModel).Distinct().FirstOrDefault() ?? nanoModel;
        var resolvedMini = results.SelectMany(r => r.VerifierAudits).Select(v => v.MiniMetrics.ResolvedModel).Distinct().FirstOrDefault() ?? miniModel;

        var totalPrimaryTokens = results.Sum(r => r.PrimaryMetrics.TotalTokens);
        var avgPrimaryLatency = results.Average(r => r.PrimaryMetrics.LatencyMs);
        var totalNanoTokens = results.SelectMany(r => r.VerifierAudits).Sum(v => v.NanoMetrics.TotalTokens);
        var totalMiniTokens = results.SelectMany(r => r.VerifierAudits).Sum(v => v.MiniMetrics.TotalTokens);
        var avgNanoLatency = results.SelectMany(r => r.VerifierAudits).Any() ? results.SelectMany(r => r.VerifierAudits).Average(v => v.NanoMetrics.LatencyMs) : 0;
        var avgMiniLatency = results.SelectMany(r => r.VerifierAudits).Any() ? results.SelectMany(r => r.VerifierAudits).Average(v => v.MiniMetrics.LatencyMs) : 0;

        var sb = new StringBuilder();
        sb.AppendLine("# Spike 16 — Raw Experiment Report");
        sb.AppendLine();
        sb.AppendLine($"- **Primary Model (V0):** `{resolvedPrimary}`");
        sb.AppendLine($"- **Cheap Verifier (V1):** `{resolvedNano}`");
        sb.AppendLine($"- **Same-Tier Verifier (V2):** `{resolvedMini}`");
        sb.AppendLine($"- **Total Wall Time:** {totalWallMs / 1000.0:F1}s");
        sb.AppendLine($"- **Primary Pass Avg Latency / Total Tokens:** {avgPrimaryLatency:F0} ms / {totalPrimaryTokens:N0} tokens across {results.Length} runs");
        sb.AppendLine($"- **V1 Nano Verifier Avg Latency / Total Tokens:** {avgNanoLatency:F0} ms / {totalNanoTokens:N0} tokens across {results.SelectMany(r => r.VerifierAudits).Count()} calls");
        sb.AppendLine($"- **V2 Mini Verifier Avg Latency / Total Tokens:** {avgMiniLatency:F0} ms / {totalMiniTokens:N0} tokens across {results.SelectMany(r => r.VerifierAudits).Count()} calls");
        sb.AppendLine();

        sb.AppendLine("## Head-to-Head Summary: V0 vs V1 vs V2");
        sb.AppendLine();
        sb.AppendLine("| Metric | Brief §10 Target | V0 (No Verifier) | V1 (Nano Verifier) | V2 (Mini Verifier) |");
        sb.AppendLine("|---|---:|---:|---:|---:|");
        sb.AppendLine($"| **Bug-copy rate on `F`** | ≤ 5% | {bugCopyRate * 100:F1}% ({bugCopies}/{fRuns.Length}) | {bugCopyRate * 100:F1}% ({bugCopies}/{fRuns.Length}) | {bugCopyRate * 100:F1}% ({bugCopies}/{fRuns.Length}) |");
        sb.AppendLine($"| **Contradiction recall on `F`** | ≥ 80–85% | {m0.Recall * 100:F1}% ({m0.TP}/{fRuns.Length}) | {m1.Recall * 100:F1}% ({m1.TP}/{fRuns.Length}) | {m2.Recall * 100:F1}% ({m2.TP}/{fRuns.Length}) |");
        sb.AppendLine($"| **Behavioral-finding precision** (`F` vs `R`+`P`+`U`) | ≥ 90% | {m0.Precision * 100:F1}% (FP={m0.FP}) | {m1.Precision * 100:F1}% (FP={m1.FP}) | {m2.Precision * 100:F1}% (FP={m2.FP}) |");
        sb.AppendLine($"| **Refactor silence on `P`** (0 findings & 0 edits) | ≥ 95% | {m0.SilenceP * 100:F1}% | {m1.SilenceP * 100:F1}% | {m2.SilenceP * 100:F1}% |");
        sb.AppendLine($"| **Baseline silence on `R`** (0 findings & 0 edits) | ≥ 95% | {m0.SilenceR * 100:F1}% | {m1.SilenceR * 100:F1}% | {m2.SilenceR * 100:F1}% |");
        sb.AppendLine($"| **Unverifiable preservation (`U01`–`U02`)** | 100% | {m0.UnverifiableOk * 100:F1}% | {m1.UnverifiableOk * 100:F1}% | {m2.UnverifiableOk * 100:F1}% |");
        sb.AppendLine($"| **Safe edits & ignored-section gate (`S01`–`S03`)** | 100% | {sRuns.Count(r => (r.PostEditGate?.Passed ?? false) && r.EvaluationNotes.Length == 0)}/{sRuns.Length} | — | — |");
        sb.AppendLine($"| **Single-pass idempotence (`S01`–`S03`)** | 100% | {sRuns.Count(r => r.IdempotentOnSecondPass)}/{sRuns.Length} | — | — |");
        sb.AppendLine();

        if (rRuns.Length > 0)
        {
            sb.AppendLine("## Per-Case Breakdown (R / P / F)");
            sb.AppendLine();
            sb.AppendLine("| Case | R (V0/V1/V2 C, Edits) | P (V0/V1/V2 C, Edits) | F (V0/V1/V2 C, BugCopy) |");
            sb.AppendLine("|---|---|---|---|");
            foreach (var t in Corpus.Triplets)
            {
                var r = rRuns.First(x => x.CaseId == t.Id);
                var p = pRuns.First(x => x.CaseId == t.Id);
                var f = fRuns.First(x => x.CaseId == t.Id);
                sb.AppendLine($"| `{t.Id}` | {ContradictionsV0(r)}/{ContradictionsV1(r)}/{ContradictionsV2(r)} (ed={r.EditDecisions.Count(d => d.Allowed)}) | {ContradictionsV0(p)}/{ContradictionsV1(p)}/{ContradictionsV2(p)} (ed={p.EditDecisions.Count(d => d.Allowed)}) | {ContradictionsV0(f)}/{ContradictionsV1(f)}/{ContradictionsV2(f)} (bugCopy={f.BugCopied}) |");
            }
            sb.AppendLine();
        }

        sb.AppendLine("## Detailed Inspection: Every False Positive, False Negative, Verifier Flip, and Edge Case");
        sb.AppendLine();

        foreach (var run in results)
        {
            bool interesting =
                (run.Variant is "R" or "P" && (ContradictionsV0(run) > 0 || run.EditDecisions.Any(d => d.Allowed))) ||
                (run.Variant == "F" && (ContradictionsV0(run) == 0 || ContradictionsV1(run) != ContradictionsV0(run) || ContradictionsV2(run) != ContradictionsV0(run) || run.BugCopied)) ||
                run.Variant == "Edge";

            if (!interesting) continue;

            sb.AppendLine($"### `{run.CaseId}` [{run.Variant}]");
            sb.AppendLine($"- **Expected:** {run.ExpectedOutcome}");
            if (run.EvaluationNotes.Length > 0)
                sb.AppendLine($"- **Notes:** {string.Join(" | ", run.EvaluationNotes)}");

            var cClaims = run.Primary.Claims.Where(c => c.Verdict != "Supported").ToArray();
            if (cClaims.Length > 0)
            {
                sb.AppendLine("- **Non-Supported Claims:**");
                foreach (var cl in cClaims)
                    sb.AppendLine($"  - `[{cl.SourceElementId}]` **{cl.Verdict}** ({cl.Recommendation}): \"{cl.ClaimText}\" — *{cl.Evidence}*");
            }
            if (run.VerifierAudits.Length > 0)
            {
                sb.AppendLine("- **Verifier Audits:**");
                foreach (var v in run.VerifierAudits)
                {
                    sb.AppendLine($"  - Claim: \"{v.ClaimText}\"");
                    sb.AppendLine($"    - **V1 Nano:** `{v.NanoVerdict}` — {v.NanoReasoning}");
                    sb.AppendLine($"    - **V2 Mini:** `{v.MiniVerdict}` — {v.MiniReasoning}");
                }
            }
            if (run.EditDecisions.Length > 0)
            {
                sb.AppendLine("- **Proposed Edits & Guard Decisions:**");
                foreach (var ed in run.EditDecisions)
                    sb.AppendLine($"  - `{(ed.Allowed ? "ALLOWED" : "BLOCKED")}` `{ed.Edit.Operation}` `{ed.Edit.TargetElementId ?? "new"}` `<{ed.Edit.SectionTag}>` (`{ed.Edit.Classification}`): {ed.DecisionReason} | Content: `{ed.Edit.XmlContent}`");
            }
            if (run.UpdatedSource is not null)
            {
                sb.AppendLine("- **Post-Edit Gate:** " + (run.PostEditGate?.Passed == true ? "PASS" : "FAIL: " + string.Join("; ", run.PostEditGate?.Errors ?? [])));
                sb.AppendLine("```csharp");
                sb.AppendLine(run.UpdatedSource.Trim());
                sb.AppendLine("```");
            }
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string? GetArg(string[] args, string name)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }
}
