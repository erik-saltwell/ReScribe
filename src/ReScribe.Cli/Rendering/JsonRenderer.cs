using System.Text.Json;
using System.Text.Json.Serialization;
using ReScribe.Core.Config;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;

namespace ReScribe.Cli.Rendering;

public sealed record JsonRunSummaryDto(
    [property: JsonPropertyName("files_checked")] int FilesChecked,
    [property: JsonPropertyName("members_analyzed")] int MembersAnalyzed,
    [property: JsonPropertyName("cache_hits")] int CacheHits,
    [property: JsonPropertyName("applied_safe")] int AppliedSafe,
    [property: JsonPropertyName("applied_unsafe")] int AppliedUnsafe,
    [property: JsonPropertyName("review_required")] int ReviewRequired,
    [property: JsonPropertyName("findings_total")] int FindingsTotal,
    [property: JsonPropertyName("errors_total")] int ErrorsTotal);

public sealed record JsonFindingDto(
    [property: JsonPropertyName("diagnostic_id")] string DiagnosticId,
    [property: JsonPropertyName("finding_id")] string? FindingId,
    [property: JsonPropertyName("kind")] string Kind,
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("line")] int Line,
    [property: JsonPropertyName("column")] int Column,
    [property: JsonPropertyName("member")] string Member,
    [property: JsonPropertyName("section")] string? Section,
    [property: JsonPropertyName("message")] string Message,
    [property: JsonPropertyName("claim")] string? Claim,
    [property: JsonPropertyName("observed_behavior")] string? ObservedBehavior,
    [property: JsonPropertyName("evidence")] string? Evidence,
    [property: JsonPropertyName("recommendation")] string? Recommendation);

public sealed record JsonAppliedEditDto(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("member")] string Member,
    [property: JsonPropertyName("section")] string Section,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("category")] string Category);

public sealed record JsonOperationalErrorDto(
    [property: JsonPropertyName("diagnostic_id")] string DiagnosticId,
    [property: JsonPropertyName("file")] string? File,
    [property: JsonPropertyName("member")] string? Member,
    [property: JsonPropertyName("message")] string Message);

public sealed record JsonRunReportEnvelopeDto(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("command")] string Command,
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("summary")] JsonRunSummaryDto Summary,
    [property: JsonPropertyName("findings")] JsonFindingDto[] Findings,
    [property: JsonPropertyName("applied")] JsonAppliedEditDto[] Applied,
    [property: JsonPropertyName("errors")] JsonOperationalErrorDto[] Errors);

public sealed record JsonStatsReportDto(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("cache_dir")] string CacheDir,
    [property: JsonPropertyName("cache_exists")] bool CacheExists,
    [property: JsonPropertyName("total_runs")] long TotalRuns,
    [property: JsonPropertyName("members_evaluated")] long MembersEvaluated,
    [property: JsonPropertyName("cache_hits")] long CacheHits,
    [property: JsonPropertyName("cache_hit_rate")] double CacheHitRate,
    [property: JsonPropertyName("total_review_items")] long TotalReviewItems,
    [property: JsonPropertyName("avg_review_items_per_run")] double AvgReviewItemsPerRun,
    [property: JsonPropertyName("affirmations_accepted")] long AffirmationsAccepted,
    [property: JsonPropertyName("generated_docs_tracked")] long GeneratedDocsTracked,
    [property: JsonPropertyName("manually_edited_without_code_change")] long ManuallyEditedWithoutCodeChange,
    [property: JsonPropertyName("manual_edit_rate")] double ManualEditRate);

[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(JsonRunReportEnvelopeDto))]
[JsonSerializable(typeof(JsonStatsReportDto))]
public partial class RescribeJsonContext : JsonSerializerContext;

/// <summary>
/// Source-generated `schema_version: 1` JSON renderer emitting strictly to stdout with zero reflection.
/// </summary>
public static class JsonRenderer
{
    public static void RenderRunReport(TextWriter stdout, RunReport report, string? workingDirectory)
    {
        var dto = ToDto(report, workingDirectory);
        var json = JsonSerializer.Serialize(dto, RescribeJsonContext.Default.JsonRunReportEnvelopeDto);
        stdout.WriteLine(json);
    }

    public static void RenderOperationalError(TextWriter stdout, string commandName, OperationalError error)
    {
        var report = new RunReport(
            SchemaVersion: RunReport.CurrentSchemaVersion,
            Command: commandName,
            Complete: false,
            Summary: new RunSummary(0, 0, 0, 0, 0, 0, 0, 1),
            Findings: [],
            Applied: [],
            Errors: [error]);

        RenderRunReport(stdout, report, workingDirectory: null);
    }

    public static void RenderStats(TextWriter stdout, StatsRunResult result, string? workingDirectory)
    {
        var displayCache = workingDirectory is not null
            ? ConfigParsingHelpers.FormatDisplayPath(result.CacheDirectory, workingDirectory)
            : result.CacheDirectory;

        var s = result.Stats;
        var dto = new JsonStatsReportDto(
            SchemaVersion: RunReport.CurrentSchemaVersion,
            CacheDir: displayCache,
            CacheExists: result.CacheExisted,
            TotalRuns: s.TotalRuns,
            MembersEvaluated: s.MembersEvaluated,
            CacheHits: s.CacheHits,
            CacheHitRate: Math.Round(s.CacheHitRate, 4),
            TotalReviewItems: s.TotalReviewItems,
            AvgReviewItemsPerRun: Math.Round(s.AvgReviewItemsPerRun, 4),
            AffirmationsAccepted: s.AffirmationsAccepted,
            GeneratedDocsTracked: s.GeneratedDocsTracked,
            ManuallyEditedWithoutCodeChange: s.ManuallyEditedWithoutCodeChange,
            ManualEditRate: Math.Round(s.ManualEditRate, 4));

        var json = JsonSerializer.Serialize(dto, RescribeJsonContext.Default.JsonStatsReportDto);
        stdout.WriteLine(json);
    }

    private static JsonRunReportEnvelopeDto ToDto(RunReport report, string? workingDirectory)
    {
        var summary = new JsonRunSummaryDto(
            report.Summary.FilesChecked,
            report.Summary.MembersAnalyzed,
            report.Summary.CacheHits,
            report.Summary.AppliedSafe,
            report.Summary.AppliedUnsafe,
            report.Summary.ReviewRequired,
            report.Summary.FindingsTotal,
            report.Summary.ErrorsTotal);

        var findings = report.Findings.Select(f => new JsonFindingDto(
            DiagnosticId: f.DiagnosticId,
            FindingId: f.FindingId,
            Kind: f.Kind switch
            {
                FindingKind.ContractConflict => "contract_conflict",
                FindingKind.Policy => "policy",
                _ => "structural"
            },
            File: workingDirectory is not null
                ? ConfigParsingHelpers.FormatDisplayPath(f.File, workingDirectory)
                : f.File,
            Line: f.Line,
            Column: f.Column,
            Member: f.Member,
            Section: f.Section,
            Message: f.Message,
            Claim: f.Claim,
            ObservedBehavior: f.ObservedBehavior,
            Evidence: f.Evidence,
            Recommendation: f.Recommendation switch
            {
                ReviewRecommendation.LikelyIntentionalChange => "likely_intentional_change",
                ReviewRecommendation.LikelyDefect => "likely_defect",
                ReviewRecommendation.Uncertain => "uncertain",
                _ => null
            })).ToArray();

        var applied = report.Applied.Select(a => new JsonAppliedEditDto(
            File: workingDirectory is not null
                ? ConfigParsingHelpers.FormatDisplayPath(a.File, workingDirectory)
                : a.File,
            Member: a.Member,
            Section: a.Section,
            Action: a.Action.ToString().ToLowerInvariant(),
            Category: a.Category.ToString().ToLowerInvariant())).ToArray();

        var errors = report.Errors.Select(e => new JsonOperationalErrorDto(
            DiagnosticId: e.DiagnosticId,
            File: e.File is not null && workingDirectory is not null
                ? ConfigParsingHelpers.FormatDisplayPath(e.File, workingDirectory)
                : e.File,
            Member: e.Member,
            Message: e.Message)).ToArray();

        return new JsonRunReportEnvelopeDto(
            SchemaVersion: report.SchemaVersion,
            Command: report.Command,
            Complete: report.Complete,
            Summary: summary,
            Findings: findings,
            Applied: applied,
            Errors: errors);
    }
}
