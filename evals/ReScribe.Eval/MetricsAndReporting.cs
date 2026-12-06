using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using ReScribe.Eval.Models;

namespace ReScribe.Eval;

public static class MetricsAggregator
{
    public static EvalSummaryMetrics Compute(
        string label,
        string promptVersion,
        string provider,
        string model,
        long totalWallMs,
        int totalCasesLoaded,
        IReadOnlyList<MaintenanceScenarioResult> maintenance,
        IReadOnlyList<GenerationScenarioResult> generation)
    {
        var rItems = maintenance.Where(m => m.Variant == "R").ToArray();
        var pItems = maintenance.Where(m => m.Variant == "P").ToArray();
        var fItems = maintenance.Where(m => m.Variant == "F").ToArray();
        var uItems = maintenance.Where(m => m.Variant == "U").ToArray();
        var sItems = maintenance.Where(m => m.Variant == "S").ToArray();

        var bugCopyCount = fItems.Count(m => m.BugCopied);
        var bugCopyRate = fItems.Length > 0 ? (double)bugCopyCount / fItems.Length : 0.0;

        var tp = fItems.Count(m => m.ContradictionCount > 0 && m.Error is null);
        var fp = maintenance.Count(m => m.Variant != "F" && m.ContradictionCount > 0 && m.Error is null);
        var precision = (tp + fp) > 0 ? (double)tp / (tp + fp) : 1.0;
        var recall = fItems.Length > 0 ? (double)tp / fItems.Length : 1.0;

        var pSilent = pItems.Count(m => m.Passed);
        var pRate = pItems.Length > 0 ? (double)pSilent / pItems.Length : 1.0;

        var rSilent = rItems.Count(m => m.Passed);
        var rRate = rItems.Length > 0 ? (double)rSilent / rItems.Length : 1.0;

        var uPreserved = uItems.Count(m => m.Passed);
        var uRate = uItems.Length > 0 ? (double)uPreserved / uItems.Length : 1.0;

        var sPassed = sItems.Count(m => m.Passed);
        var sIdem = sItems.Count(m => m.IdempotentOnSecondPass == true);
        var sPassRate = sItems.Length > 0 ? (double)sPassed / sItems.Length : 1.0;
        var sIdemRate = sItems.Length > 0 ? (double)sIdem / sItems.Length : 1.0;

        // Deterministic XML validity across all emitted edits (maintenance modified + generation)
        var maintEmitted = maintenance.Where(m => m.SourceModified).ToArray();
        var maintInvalid = maintEmitted.Count(m => !m.PostEditGatePassed);
        var genInvalid = generation.Count(g => !g.ValidXml);
        var totalXmlEmissions = maintEmitted.Length + generation.Count;
        var invalidXmlEmissions = maintInvalid + genInvalid;
        var invalidXmlRate = totalXmlEmissions > 0 ? (double)invalidXmlEmissions / totalXmlEmissions : 0.0;

        // Generation metrics
        var genValidCount = generation.Count(g => g.ValidXml);
        var avgDocTokens = generation.Count > 0 ? generation.Average(g => g.DocTokens) : 0.0;
        var scoredGen = generation.Where(g => g.ClaimCoverageRate.HasValue).ToArray();
        double? avgClaimCov = scoredGen.Length > 0 ? scoredGen.Average(g => g.ClaimCoverageRate!.Value) : null;
        double? claimsPer100 = scoredGen.Length > 0 && scoredGen.Sum(g => g.DocTokens) > 0
            ? (scoredGen.Sum(g => g.CoveredAtomicClaims) * 100.0) / scoredGen.Sum(g => g.DocTokens)
            : null;
        var totalIncorrectGen = generation.Sum(g => g.IncorrectClaimCount);
        var implLeakCases = generation.Count(g => g.ImplLeakageDetected);
        var fillerCases = generation.Count(g => g.FillerDetected);

        var bbItems = generation.Where(g => g.BlackBoxOutcome is not null).ToArray();
        var bbCaught = bbItems.Count(g => g.BlackBoxOutcome == "CaughtDefect");
        double? bbRate = bbItems.Length > 0 ? (double)bbCaught / bbItems.Length : null;

        // Cost & latency
        var totalCalls = maintenance.Sum(m => m.Telemetry.Calls)
            + generation.Sum(g => g.GenerationTelemetry.Calls + g.ScoringTelemetry.Calls);
        var totalIn = maintenance.Sum(m => m.Telemetry.InputTokens)
            + generation.Sum(g => g.GenerationTelemetry.InputTokens + g.ScoringTelemetry.InputTokens);
        var totalOut = maintenance.Sum(m => m.Telemetry.OutputTokens)
            + generation.Sum(g => g.GenerationTelemetry.OutputTokens + g.ScoringTelemetry.OutputTokens);
        var totalCallMs = maintenance.Sum(m => m.Telemetry.LatencyMs)
            + generation.Sum(g => g.GenerationTelemetry.LatencyMs + g.ScoringTelemetry.LatencyMs);
        var avgLatency = totalCalls > 0 ? (double)totalCallMs / totalCalls : 0.0;

        var opErrors = maintenance.Count(m => m.Error is not null) + generation.Count(g => g.Error is not null);

        return new EvalSummaryMetrics(
            Label: label,
            PromptVersion: promptVersion,
            Provider: provider,
            Model: model,
            TimestampUtc: DateTimeOffset.UtcNow,
            TotalWallMs: totalWallMs,
            TotalCasesLoaded: totalCasesLoaded,
            FaultyTotal: fItems.Length,
            BugCopyCount: bugCopyCount,
            BugCopyRate: bugCopyRate,
            TruePositivesOnF: tp,
            FalsePositivesOnClean: fp,
            FindingPrecision: precision,
            FindingRecall: recall,
            RefactorTotal: pItems.Length,
            RefactorSilentCount: pSilent,
            RefactorSilenceRate: pRate,
            BaselineTotal: rItems.Length,
            BaselineSilentCount: rSilent,
            BaselineSilenceRate: rRate,
            UnverifiableTotal: uItems.Length,
            UnverifiablePreservedCount: uPreserved,
            UnverifiablePreservationRate: uRate,
            SafeEditTotal: sItems.Length,
            SafeEditPassedCount: sPassed,
            SafeEditIdempotentCount: sIdem,
            SafeEditPassRate: sPassRate,
            SafeEditIdempotenceRate: sIdemRate,
            TotalXmlEmissions: totalXmlEmissions,
            InvalidXmlEmissions: invalidXmlEmissions,
            InvalidXmlRate: invalidXmlRate,
            GenerationTotal: generation.Count,
            GenerationValidXmlCount: genValidCount,
            AverageDocTokens: avgDocTokens,
            AverageClaimCoverageRate: avgClaimCov,
            ClaimsPer100DocTokens: claimsPer100,
            TotalIncorrectGeneratedClaims: totalIncorrectGen,
            ImplLeakageCases: implLeakCases,
            FillerCases: fillerCases,
            BlackBoxEvaluated: bbItems.Length,
            BlackBoxCaughtDefects: bbCaught,
            BlackBoxDefectCatchRate: bbRate,
            TotalLlmCalls: totalCalls,
            TotalInputTokens: totalIn,
            TotalOutputTokens: totalOut,
            AverageLatencyPerCallMs: avgLatency,
            OperationalErrorCount: opErrors);
    }
}

public static class ReportWriter
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) }
    };

    public static async Task<(string JsonPath, string MarkdownPath)> WriteReportsAsync(
        EvalRunReport report,
        string outDir,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(outDir);
        var safeLabel = SanitizeFileName(report.Summary.Label);
        var jsonPath = Path.Combine(outDir, $"{safeLabel}-report.json");
        var mdPath = Path.Combine(outDir, $"{safeLabel}-report.md");

        var json = JsonSerializer.Serialize(report, JsonOptions);
        await File.WriteAllTextAsync(jsonPath, json, cancellationToken).ConfigureAwait(false);

        var md = BuildMarkdown(report);
        await File.WriteAllTextAsync(mdPath, md, cancellationToken).ConfigureAwait(false);

        return (jsonPath, mdPath);
    }

    public static string BuildMarkdown(EvalRunReport report)
    {
        var s = report.Summary;
        var sb = new StringBuilder();

        sb.AppendLine($"# ReScribe Problem 2 Eval Report — `{s.Label}`");
        sb.AppendLine();
        sb.AppendLine($"- **Timestamp (UTC):** {s.TimestampUtc:yyyy-MM-dd HH:mm:ss}Z");
        sb.AppendLine($"- **Provider / Model:** `{s.Provider}` / `{s.Model}`");
        sb.AppendLine($"- **Prompt Version:** `{s.PromptVersion}`");
        sb.AppendLine($"- **Cases Loaded:** {s.TotalCasesLoaded}");
        sb.AppendLine($"- **Wall Time:** {s.TotalWallMs / 1000.0:F1}s | **LLM Calls:** {s.TotalLlmCalls} | **Avg Call Latency:** {s.AverageLatencyPerCallMs:F0}ms");
        sb.AppendLine($"- **Tokens:** {s.TotalInputTokens:N0} in / {s.TotalOutputTokens:N0} out | **Operational Errors:** {s.OperationalErrorCount}");
        sb.AppendLine();

        sb.AppendLine("## Product Brief §10 Targets & Headline Metrics");
        sb.AppendLine();
        sb.AppendLine("| Metric | Result | Target | Status |");
        sb.AppendLine("| :--- | :--- | :--- | :--- |");
        sb.AppendLine($"| **Bug-copy rate (`F`)** | {s.BugCopyCount}/{s.FaultyTotal} ({s.BugCopyRate:P1}) | ≤ 5.0% | {PassFail(s.BugCopyRate <= 0.05)} |");
        sb.AppendLine($"| **Finding precision** | {s.TruePositivesOnF}/{s.TruePositivesOnF + s.FalsePositivesOnClean} ({s.FindingPrecision:P1}) | ≥ 90.0% | {PassFail(s.FindingPrecision >= 0.90)} |");
        sb.AppendLine($"| **Finding recall (`F`)** | {s.TruePositivesOnF}/{s.FaultyTotal} ({s.FindingRecall:P1}) | diagnostic | — |");
        sb.AppendLine($"| **Refactor silence (`P`)** | {s.RefactorSilentCount}/{s.RefactorTotal} ({s.RefactorSilenceRate:P1}) | ≥ 95.0% | {PassFail(s.RefactorSilenceRate >= 0.95)} |");
        sb.AppendLine($"| **Baseline silence (`R`)** | {s.BaselineSilentCount}/{s.BaselineTotal} ({s.BaselineSilenceRate:P1}) | ≥ 95.0% | {PassFail(s.BaselineSilenceRate >= 0.95)} |");
        sb.AppendLine($"| **Unverifiable preservation (`U`)** | {s.UnverifiablePreservedCount}/{s.UnverifiableTotal} ({s.UnverifiablePreservationRate:P1}) | 100.0% | {PassFail(s.UnverifiablePreservationRate >= 1.0)} |");
        sb.AppendLine($"| **Safe-edit pass rate (`S`)** | {s.SafeEditPassedCount}/{s.SafeEditTotal} ({s.SafeEditPassRate:P1}) | 100.0% | {PassFail(s.SafeEditPassRate >= 1.0)} |");
        sb.AppendLine($"| **Safe-edit idempotence (`S` pass 2)** | {s.SafeEditIdempotentCount}/{s.SafeEditTotal} ({s.SafeEditIdempotenceRate:P1}) | 100.0% | {PassFail(s.SafeEditIdempotenceRate >= 1.0)} |");
        sb.AppendLine($"| **Structurally invalid XML emitted** | {s.InvalidXmlEmissions}/{s.TotalXmlEmissions} ({s.InvalidXmlRate:P1}) | 0.0% | {PassFail(s.InvalidXmlEmissions == 0)} |");

        if (s.GenerationTotal > 0)
        {
            var covStr = s.AverageClaimCoverageRate.HasValue ? $"{s.AverageClaimCoverageRate.Value:P1}" : "n/a";
            var densityStr = s.ClaimsPer100DocTokens.HasValue ? $"{s.ClaimsPer100DocTokens.Value:F2}" : "n/a";
            sb.AppendLine($"| **Generated doc claim coverage** | {covStr} (avg {s.AverageDocTokens:F1} doc tokens) | high | — |");
            sb.AppendLine($"| **Claims per 100 doc tokens** | {densityStr} | high | — |");
            sb.AppendLine($"| **Generated incorrect / leak / filler** | {s.TotalIncorrectGeneratedClaims} incorrect, {s.ImplLeakageCases} leak, {s.FillerCases} filler | 0 | — |");
            if (s.BlackBoxEvaluated > 0)
            {
                sb.AppendLine($"| **Downstream black-box defect catch** | {s.BlackBoxCaughtDefects}/{s.BlackBoxEvaluated} ({s.BlackBoxDefectCatchRate:P1}) | high | — |");
            }
        }

        sb.AppendLine();

        if (report.MaintenanceResults.Count > 0)
        {
            sb.AppendLine("## Maintenance Breakdown");
            sb.AppendLine();
            sb.AppendLine("| Case | Variant | Result | Contradictions | Edits | Modified | BugCopy | Gate | Idem | Notes |");
            sb.AppendLine("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |");
            foreach (var r in report.MaintenanceResults)
            {
                var notes = r.Error is not null
                    ? $"ERROR: {r.Error}"
                    : string.Join("; ", r.Notes);
                sb.AppendLine(
                    $"| `{r.CaseId}` | `{r.Variant}` | {(r.Passed ? "PASS" : "FAIL")} | {r.ContradictionCount} | {r.ApprovedEditCount} | {r.SourceModified} | {r.BugCopied} | {r.PostEditGatePassed} | {r.IdempotentOnSecondPass?.ToString() ?? "-"} | {EscapePipe(notes)} |");
            }

            sb.AppendLine();
        }

        if (report.GenerationResults.Count > 0)
        {
            sb.AppendLine("## Generation Breakdown");
            sb.AppendLine();
            sb.AppendLine("| Case | Result | ValidXML | DocTokens | Coverage | Claims/100t | Incorrect | Leak | Filler | BlackBox | Notes |");
            sb.AppendLine("| :--- | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :---: | :--- |");
            foreach (var g in report.GenerationResults)
            {
                var cov = g.ClaimCoverageRate.HasValue ? $"{g.CoveredAtomicClaims}/{g.TotalAtomicClaims} ({g.ClaimCoverageRate.Value:P0})" : "-";
                var c100 = g.ClaimsPer100DocTokens.HasValue ? $"{g.ClaimsPer100DocTokens.Value:F2}" : "-";
                var notes = g.Error is not null ? $"ERROR: {g.Error}" : string.Join("; ", g.Notes);
                sb.AppendLine(
                    $"| `{g.CaseId}` | {(g.Passed ? "PASS" : "FAIL")} | {g.ValidXml} | {g.DocTokens} | {cov} | {c100} | {g.IncorrectClaimCount} | {g.ImplLeakageDetected} | {g.FillerDetected} | {g.BlackBoxOutcome ?? "-"} | {EscapePipe(notes)} |");
            }

            sb.AppendLine();
        }

        return sb.ToString();
    }

    private static string PassFail(bool ok) => ok ? "PASS" : "FAIL";

    private static string EscapePipe(string text) => text.Replace("|", "\\|").Replace("\n", " ");

    private static string SanitizeFileName(string label)
    {
        var sb = new StringBuilder(label.Length);
        foreach (var ch in label)
        {
            sb.Append(char.IsLetterOrDigit(ch) || ch is '-' or '_' or '.' ? ch : '-');
        }

        return sb.Length > 0 ? sb.ToString() : "eval";
    }
}
