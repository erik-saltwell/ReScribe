using ReScribe.Cli.Rendering;
using ReScribe.Core.Config;
using ReScribe.Core.Models;
using ReScribe.Core.Pipeline;

namespace ReScribe.Cli.Commands;

public static class ReportRenderer
{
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

    public static void RenderOperationalErrorJson(TextWriter stdout, string commandName, OperationalError error) =>
        JsonRenderer.RenderOperationalError(stdout, commandName, error);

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
