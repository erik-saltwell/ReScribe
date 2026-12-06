using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Renders detailed human diagnostics with member identity, claim, observed behavior, evidence,
/// recommendation, and surrounding source context lines.
/// </summary>
public static class FullRenderer
{
    public static void Render(
        TextWriter stdout,
        RunReport report,
        string workingDirectory,
        bool quiet,
        ColorFormatter color)
    {
        var fileLineCache = new Dictionary<string, string[]>(StringComparer.Ordinal);

        if (report.Applied.Count > 0)
        {
            stdout.WriteLine(color.Bold("Applied edits:"));
            foreach (var applied in report.Applied)
            {
                var displayPath = ConfigParsingHelpers.FormatDisplayPath(applied.File, workingDirectory);
                var action = applied.Action.ToString().ToLowerInvariant();
                var catTag = applied.Category == AppliedEditCategory.Unsafe
                    ? $" {color.Yellow("[unsafe]")}"
                    : $" {color.Green("[safe]")}";
                stdout.WriteLine($"  {displayPath}: {action} <{applied.Section}> on {applied.Member}{catTag}");
            }

            if (report.Findings.Count > 0 || report.Errors.Count > 0)
            {
                stdout.WriteLine();
            }
        }

        foreach (var finding in report.Findings)
        {
            var displayPath = ConfigParsingHelpers.FormatDisplayPath(finding.File, workingDirectory);
            var diagLabel = finding.Kind == FindingKind.ContractConflict
                ? color.Yellow(finding.DiagnosticId)
                : color.Cyan(finding.DiagnosticId);
            var idSuffix = finding.FindingId is not null ? $" {color.Bold($"[{finding.FindingId}]")}" : string.Empty;

            stdout.WriteLine($"{displayPath}({finding.Line},{finding.Column}): {diagLabel}{idSuffix}: {finding.Message}");
            stdout.WriteLine($"  {color.Dim("member:")} {finding.Member}");
            if (!string.IsNullOrEmpty(finding.Section))
            {
                stdout.WriteLine($"  {color.Dim("section:")} {finding.Section}");
            }

            if (!string.IsNullOrEmpty(finding.Claim))
            {
                stdout.WriteLine($"  {color.Dim("claim:")} {finding.Claim}");
            }

            if (!string.IsNullOrEmpty(finding.ObservedBehavior))
            {
                stdout.WriteLine($"  {color.Dim("observed:")} {finding.ObservedBehavior}");
            }

            if (!string.IsNullOrEmpty(finding.Evidence))
            {
                stdout.WriteLine($"  {color.Dim("evidence:")} {finding.Evidence}");
            }

            if (finding.Recommendation is { } rec)
            {
                var recLabel = rec switch
                {
                    ReviewRecommendation.LikelyDefect => "likely defect",
                    ReviewRecommendation.LikelyIntentionalChange => "likely intentional change",
                    _ => "uncertain"
                };
                stdout.WriteLine($"  {color.Dim("recommendation:")} {color.Bold(recLabel)}");
            }

            RenderSourceSnippet(stdout, finding.File, finding.Line, fileLineCache, color);
            stdout.WriteLine();
        }

        foreach (var error in report.Errors)
        {
            var loc = error.File is not null
                ? $"{ConfigParsingHelpers.FormatDisplayPath(error.File, workingDirectory)}: "
                : string.Empty;
            stdout.WriteLine($"{loc}{color.Red(error.DiagnosticId)}: {error.Message}");
        }

        if (!quiet)
        {
            if (report.Errors.Count > 0 || (report.Findings.Count == 0 && report.Applied.Count > 0))
            {
                stdout.WriteLine();
            }

            ConciseRenderer.RenderSummaryLine(stdout, report, color);
        }
    }

    private static void RenderSourceSnippet(
        TextWriter stdout,
        string filePath,
        int targetLine,
        Dictionary<string, string[]> cache,
        ColorFormatter color)
    {
        if (targetLine <= 0)
        {
            return;
        }

        if (!cache.TryGetValue(filePath, out var lines))
        {
            if (!File.Exists(filePath))
            {
                cache[filePath] = [];
                return;
            }

            lines = File.ReadAllLines(filePath);
            cache[filePath] = lines;
        }

        if (lines.Length == 0)
        {
            return;
        }

        var startLine = Math.Max(1, targetLine - 1);
        var endLine = Math.Min(lines.Length, targetLine + 1);
        for (var ln = startLine; ln <= endLine; ln++)
        {
            var marker = ln == targetLine ? ">" : " ";
            stdout.WriteLine($"  {color.Dim($"{marker} {ln,4} |")} {lines[ln - 1]}");
        }
    }
}
