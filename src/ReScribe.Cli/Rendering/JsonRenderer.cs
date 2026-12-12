using System.Text.Json;
using System.Text.Json.Serialization;
using ReScribe.Core.Config;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Represents aggregate counts for a completed analysis run, serialized with snake_case JSON property names.
/// </summary>
/// <param name="FilesChecked">The number of source files examined during the run.</param>
/// <param name="MembersAnalyzed">The number of members analyzed during the run.</param>
/// <param name="CacheHits">The number of members whose results were served from the analysis cache.</param>
/// <param name="AppliedSafe">The number of safe fixes applied during the run.</param>
/// <param name="AppliedUnsafe">The number of unsafe fixes applied during the run.</param>
/// <param name="ReviewRequired">The number of items flagged as requiring human review.</param>
/// <param name="FindingsTotal">The total number of findings reported during the run.</param>
/// <param name="ErrorsTotal">The total number of errors encountered during the run.</param>
public sealed record JsonRunSummaryDto(
    [property: JsonPropertyName("files_checked")] int FilesChecked,
    [property: JsonPropertyName("members_analyzed")] int MembersAnalyzed,
    [property: JsonPropertyName("cache_hits")] int CacheHits,
    [property: JsonPropertyName("applied_safe")] int AppliedSafe,
    [property: JsonPropertyName("applied_unsafe")] int AppliedUnsafe,
    [property: JsonPropertyName("review_required")] int ReviewRequired,
    [property: JsonPropertyName("findings_total")] int FindingsTotal,
    [property: JsonPropertyName("errors_total")] int ErrorsTotal);

/// <summary>
/// Represents a single finding in JSON output, with each property serialized under a snake_case name such as <c>diagnostic_id</c> or <c>observed_behavior</c>. Optional text properties are <see langword="null"/> when not applicable.
/// </summary>
/// <param name="DiagnosticId">
/// Identifier of the diagnostic that produced the finding, serialized as <c>diagnostic_id</c>.
/// </param>
/// <param name="FindingId">
/// Optional identifier of the finding, serialized as <c>finding_id</c>, or <see langword="null"/> when none is assigned.
/// </param>
/// <param name="Kind">Kind label of the finding, serialized as <c>kind</c>.</param>
/// <param name="File">Path of the source file in which the finding applies, serialized as <c>file</c>.</param>
/// <param name="Line">
/// Line number of the finding within <paramref name="File"/>, serialized as <c>line</c>.
/// </param>
/// <param name="Column">
/// Column number of the finding within <paramref name="File"/>, serialized as <c>column</c>.
/// </param>
/// <param name="Member">
/// Documentation ID or name of the member to which the finding applies, serialized as <c>member</c>.
/// </param>
/// <param name="Section">
/// Optional XML documentation section associated with the finding, serialized as <c>section</c>, or <see langword="null"/> when not applicable.
/// </param>
/// <param name="Message">Human-readable message describing the finding, serialized as <c>message</c>.</param>
/// <param name="Claim">
/// Optional documentation claim that the finding evaluates, serialized as <c>claim</c>, or <see langword="null"/> when absent.
/// </param>
/// <param name="ObservedBehavior">
/// Optional description of the behavior observed in code for the finding, serialized as <c>observed_behavior</c>, or <see langword="null"/> when absent.
/// </param>
/// <param name="Evidence">
/// Optional supporting evidence for the finding, serialized as <c>evidence</c>, or <see langword="null"/> when absent.
/// </param>
/// <param name="Recommendation">
/// Optional suggested remediation for the finding, serialized as <c>recommendation</c>, or <see langword="null"/> when absent.
/// </param>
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

/// <summary>
/// Represents a single applied edit to a member's documentation section in JSON output, identifying the target file, member, section, action, and category.
/// </summary>
/// <param name="File">The path of the file containing the edited member.</param>
/// <param name="Member">The identifier of the documented member that was edited.</param>
/// <param name="Section">The name of the XML documentation section that was modified.</param>
/// <param name="Action">The kind of change applied to the section.</param>
/// <param name="Category">The classification of the applied edit.</param>
public sealed record JsonAppliedEditDto(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("member")] string Member,
    [property: JsonPropertyName("section")] string Section,
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("category")] string Category);

/// <summary>
/// Represents an operational error entry for JSON output, carrying the diagnostic identifier, the optional source file and member, and the error message.
/// </summary>
/// <param name="DiagnosticId">The diagnostic identifier, serialized as <c>diagnostic_id</c>.</param>
/// <param name="File">
/// The source file associated with the error, or <see langword="null"/> when none applies; serialized as <c>file</c>.
/// </param>
/// <param name="Member">
/// The member associated with the error, or <see langword="null"/> when none applies; serialized as <c>member</c>.
/// </param>
/// <param name="Message">The error message, serialized as <c>message</c>.</param>
public sealed record JsonOperationalErrorDto(
    [property: JsonPropertyName("diagnostic_id")] string DiagnosticId,
    [property: JsonPropertyName("file")] string? File,
    [property: JsonPropertyName("member")] string? Member,
    [property: JsonPropertyName("message")] string Message);

/// <summary>
/// Represents the top-level JSON envelope for a run report, containing the schema version, command name, completion state, run summary, and the findings, applied edits, and operational errors collected during the run.
/// </summary>
/// <param name="SchemaVersion">
/// The version of the JSON report schema, serialized as <c>schema_version</c>.
/// </param>
/// <param name="Command">The name of the command that produced the report, serialized as <c>command</c>.</param>
/// <param name="Complete"><see langword="true"/> if the run finished, serialized as <c>complete</c>.</param>
/// <param name="Summary">The aggregate run summary, serialized as <c>summary</c>.</param>
/// <param name="Findings">The findings reported by the run, serialized as <c>findings</c>.</param>
/// <param name="Applied">The edits applied during the run, serialized as <c>applied</c>.</param>
/// <param name="Errors">The operational errors recorded during the run, serialized as <c>errors</c>.</param>
public sealed record JsonRunReportEnvelopeDto(
    [property: JsonPropertyName("schema_version")] int SchemaVersion,
    [property: JsonPropertyName("command")] string Command,
    [property: JsonPropertyName("complete")] bool Complete,
    [property: JsonPropertyName("summary")] JsonRunSummaryDto Summary,
    [property: JsonPropertyName("findings")] JsonFindingDto[] Findings,
    [property: JsonPropertyName("applied")] JsonAppliedEditDto[] Applied,
    [property: JsonPropertyName("errors")] JsonOperationalErrorDto[] Errors);

/// <summary>
/// Immutable JSON-serializable snapshot of ReScribe cache and review statistics, with each property serialized under a snake_case name for the CLI's JSON stats output.
/// </summary>
/// <param name="SchemaVersion">Version of the JSON stats schema, serialized as <c>schema_version</c>.</param>
/// <param name="CacheDir">
/// Path of the cache directory the statistics were gathered from, serialized as <c>cache_dir</c>.
/// </param>
/// <param name="CacheExists">
/// Indicates whether the cache directory existed when the statistics were gathered, serialized as <c>cache_exists</c>.
/// </param>
/// <param name="TotalRuns">Number of recorded runs, serialized as <c>total_runs</c>.</param>
/// <param name="MembersEvaluated">
/// Number of members evaluated across recorded runs, serialized as <c>members_evaluated</c>.
/// </param>
/// <param name="CacheHits">Number of cache hits recorded, serialized as <c>cache_hits</c>.</param>
/// <param name="CacheHitRate">
/// Cache hit rate reported for the statistics, serialized as <c>cache_hit_rate</c>.
/// </param>
/// <param name="TotalReviewItems">
/// Total number of review items recorded, serialized as <c>total_review_items</c>.
/// </param>
/// <param name="AvgReviewItemsPerRun">
/// Average number of review items per run, serialized as <c>avg_review_items_per_run</c>.
/// </param>
/// <param name="AffirmationsAccepted">
/// Number of accepted affirmations, serialized as <c>affirmations_accepted</c>.
/// </param>
/// <param name="GeneratedDocsTracked">
/// Number of generated documentation entries being tracked, serialized as <c>generated_docs_tracked</c>.
/// </param>
/// <param name="ManuallyEditedWithoutCodeChange">
/// Number of generated documentation entries manually edited without a corresponding code change, serialized as <c>manually_edited_without_code_change</c>.
/// </param>
/// <param name="ManualEditRate">
/// Manual edit rate reported for the statistics, serialized as <c>manual_edit_rate</c>.
/// </param>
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

/// <summary>
/// Source-generated <see cref="System.Text.Json.Serialization.JsonSerializerContext"/> that provides serialization metadata for <see cref="JsonRunReportEnvelopeDto"/> and <see cref="JsonStatsReportDto"/> with indented output and no ignored properties by default.
/// </summary>
[JsonSourceGenerationOptions(
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(JsonRunReportEnvelopeDto))]
[JsonSerializable(typeof(JsonStatsReportDto))]
public partial class RescribeJsonContext : JsonSerializerContext;

/// <summary>
/// Renders run reports, operational errors, and statistics as JSON documents written to a <see cref="System.IO.TextWriter"/>, one serialized document per line. Directory-dependent file paths are shown relative to the supplied working directory when one is provided.
/// </summary>
public static class JsonRenderer
{
    /// <summary>
    /// Serializes <paramref name="report"/> to a single-line JSON document using the run report envelope schema and writes it, followed by a line terminator, to <paramref name="stdout"/>. File paths in findings, applied edits, and errors are rendered relative to <paramref name="workingDirectory"/> when it is provided.
    /// </summary>
    /// <param name="stdout">The text writer that receives the serialized JSON document.</param>
    /// <param name="report">The run report to serialize.</param>
    /// <param name="workingDirectory">
    /// The optional root directory used to format file paths, or <see langword="null"/> to emit paths unchanged.
    /// </param>
    public static void RenderRunReport(TextWriter stdout, RunReport report, string? workingDirectory)
    {
        var dto = ToDto(report, workingDirectory);
        var json = JsonSerializer.Serialize(dto, RescribeJsonContext.Default.JsonRunReportEnvelopeDto);
        stdout.WriteLine(json);
    }

    /// <summary>
    /// Writes a run report to <paramref name="stdout"/> as a JSON document describing a failed, incomplete run for <paramref name="commandName"/> whose only content is <paramref name="error"/>.
    /// </summary>
    /// <param name="stdout">The text writer that receives the serialized JSON document.</param>
    /// <param name="commandName">The name of the command that failed, recorded in the report's command field.</param>
    /// <param name="error">The operational error reported as the sole entry in the report's errors list.</param>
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

    /// <summary>
    /// Writes a JSON document describing the cache and review statistics in <paramref name="result"/> to <paramref name="stdout"/> as a single line. The cache directory is shown relative to <paramref name="workingDirectory"/> when one is provided, and rates are rounded to four fractional digits.
    /// </summary>
    /// <param name="stdout">The writer that receives the serialized JSON followed by a line terminator.</param>
    /// <param name="result">
    /// The stats run result whose cache directory, cache existence flag, and usage statistics are serialized.
    /// </param>
    /// <param name="workingDirectory">
    /// The directory used to format the cache directory path, or <see langword="null"/> to emit the cache directory unchanged.
    /// </param>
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
