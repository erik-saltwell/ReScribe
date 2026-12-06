using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Renders MSBuild-compatible single-line diagnostics (`path(line,col): RS1001 [f-9a3c1e4b]: ...`).
/// Always lists applied unsafe contract edits (CLI Spec §7.2) and suppresses summary noise under `-q`.
/// </summary>
public static class ConciseRenderer
{
    public static void Render(
        TextWriter stdout,
        RunReport report,
        string workingDirectory,
        bool quiet,
        ColorFormatter color)
    {
        foreach (var applied in report.Applied)
        {
            if (applied.Category == AppliedEditCategory.Unsafe)
            {
                var displayPath = ConfigParsingHelpers.FormatDisplayPath(applied.File, workingDirectory);
                var action = applied.Action.ToString().ToLowerInvariant();
                stdout.WriteLine($"{displayPath}: {action} <{applied.Section}> on {applied.Member} {color.Yellow("[unsafe]")}");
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
            if (report.Findings.Count > 0 || report.Errors.Count > 0 || report.Applied.Any(a => a.Category == AppliedEditCategory.Unsafe))
            {
                stdout.WriteLine();
            }

            RenderSummaryLine(stdout, report, color);
        }
    }

    internal static void RenderSummaryLine(TextWriter stdout, RunReport report, ColorFormatter color)
    {
        var fileWord = report.Summary.FilesChecked == 1 ? "file" : "files";
        var findingWord = report.Summary.FindingsTotal == 1 ? "finding" : "findings";
        var appliedTotal = report.Summary.AppliedSafe + report.Summary.AppliedUnsafe;

        if (report.Command == "update")
        {
            var editWord = appliedTotal == 1 ? "edit" : "edits";
            var incomplete = !report.Complete ? $" {color.Red("(incomplete)")}" : string.Empty;
            stdout.WriteLine($"Updated {report.Summary.FilesChecked} {fileWord} ({appliedTotal} {editWord} applied). Remaining {report.Summary.FindingsTotal} {findingWord}.{incomplete}");
        }
        else
        {
            var incomplete = !report.Complete ? $" {color.Red("(incomplete)")}" : string.Empty;
            stdout.WriteLine($"Checked {report.Summary.FilesChecked} {fileWord}. Found {report.Summary.FindingsTotal} {findingWord}.{incomplete}");
        }
    }
}
