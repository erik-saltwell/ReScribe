using ReScribe.Cli.Rendering;
using ReScribe.Core.Config;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;

namespace ReScribe.Cli.Commands;

/// <summary>
/// Renders run reports, operational errors, and usage statistics to a <see cref="System.IO.TextWriter"/> in the output format selected by the caller. Run reports are written as JSON, in full detail, or in concise form, and statistics are written as JSON or as human-readable text.
/// </summary>
public static class ReportRenderer
{
    /// <summary>
    /// Renders <paramref name="report"/> to <paramref name="stdout"/> in the layout selected by <paramref name="format"/>: JSON for <see cref="OutputFormat.Json"/>, the full human-readable layout for <see cref="OutputFormat.Full"/>, and the concise layout for any other value.
    /// </summary>
    /// <param name="stdout">The writer that receives the rendered output.</param>
    /// <param name="report">The run report to render.</param>
    /// <param name="format">The output format that selects the renderer.</param>
    /// <param name="workingDirectory">The root directory used to format file paths relative to the workspace.</param>
    /// <param name="quiet">
    /// When <see langword="true"/>, suppresses the trailing run summary line in the full and concise layouts; ignored for JSON output.
    /// </param>
    /// <param name="color">
    /// The formatter used to apply ANSI decoration in the full and concise layouts; when <see langword="null"/>, a formatter with color disabled is used.
    /// </param>
    public static void Render(
        TextWriter stdout,
        RunReport report,
        OutputFormat format,
        string workingDirectory,
        bool quiet,
        ColorFormatter? color = null)
    {
        var effectiveColor = color ?? new ColorFormatter(false);

        switch (format)
        {
            case OutputFormat.Json:
                JsonRenderer.RenderRunReport(stdout, report, workingDirectory);
                break;

            case OutputFormat.Full:
                FullRenderer.Render(stdout, report, workingDirectory, quiet, effectiveColor);
                break;

            default:
                ConciseRenderer.Render(stdout, report, workingDirectory, quiet, effectiveColor);
                break;
        }
    }

    /// <summary>
    /// Writes a JSON report to <paramref name="stdout"/> for a failed, incomplete run of <paramref name="commandName"/>, with <paramref name="error"/> as the sole entry in the report's errors list.
    /// </summary>
    /// <param name="stdout">The text writer that receives the serialized JSON document.</param>
    /// <param name="commandName">The name of the command that failed, recorded in the report's command field.</param>
    /// <param name="error">The operational error reported in the report's errors list.</param>
    public static void RenderOperationalErrorJson(TextWriter stdout, string commandName, OperationalError error) =>
        JsonRenderer.RenderOperationalError(stdout, commandName, error);

    /// <summary>
    /// Writes a human-readable usage statistics report for <paramref name="result"/> to <paramref name="stdout"/> when <paramref name="format"/> is not <see cref="ReScribe.Core.Models.OutputFormat.Json"/>, delegating to the JSON renderer otherwise. Cache hit and manual edit rates are written as percentages, and the cache directory is shown relative to <paramref name="workingDirectory"/> with a note when it did not exist before the run.
    /// </summary>
    /// <param name="stdout">The writer that receives the rendered report, one line per statistic.</param>
    /// <param name="result">
    /// The stats run result providing the cache directory, cache existence flag, and usage statistics snapshot.
    /// </param>
    /// <param name="format">
    /// The output format; <see cref="ReScribe.Core.Models.OutputFormat.Json"/> selects JSON output, and any other value selects the plain-text report.
    /// </param>
    /// <param name="workingDirectory">The directory used to format the cache directory path for display.</param>
    /// <param name="color">
    /// The formatter used to bold the report title, or <see langword="null"/> to write the title without ANSI color codes.
    /// </param>
    public static void RenderStats(
        TextWriter stdout,
        StatsRunResult result,
        OutputFormat format,
        string workingDirectory,
        ColorFormatter? color = null)
    {
        if (format == OutputFormat.Json)
        {
            JsonRenderer.RenderStats(stdout, result, workingDirectory);
            return;
        }

        var effectiveColor = color ?? new ColorFormatter(false);
        var displayCache = ConfigParsingHelpers.FormatDisplayPath(result.CacheDirectory, workingDirectory);
        var s = result.Stats;

        stdout.WriteLine(effectiveColor.Bold("ReScribe Local Usage Statistics"));
        stdout.WriteLine($"Cache directory:           {displayCache}{(result.CacheExisted ? string.Empty : " (not created yet)")}");
        stdout.WriteLine($"Total runs:                {s.TotalRuns}");
        stdout.WriteLine($"Members evaluated:         {s.MembersEvaluated}");
        stdout.WriteLine($"Cache hits:                {s.CacheHits} ({s.CacheHitRate:P1})");
        stdout.WriteLine($"Review items surfaced:     {s.TotalReviewItems} ({s.AvgReviewItemsPerRun:F2}/run)");
        stdout.WriteLine($"Affirmations accepted:     {s.AffirmationsAccepted}");
        stdout.WriteLine($"Generated docs tracked:    {s.GeneratedDocsTracked}");
        stdout.WriteLine($"Manual edits (same code):  {s.ManuallyEditedWithoutCodeChange} ({s.ManualEditRate:P1})");
    }
}
