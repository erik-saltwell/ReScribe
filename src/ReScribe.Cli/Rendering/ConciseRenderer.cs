using ReScribe.Core.Config;
using ReScribe.Core.Models;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Writes a concise, human-readable report of a run to <paramref name="stdout"/>, including unsafe applied edits, findings, and errors, followed by a summary line unless <paramref name="quiet"/> is <see langword="true"/>. File paths are displayed relative to <paramref name="workingDirectory"/>, and <paramref name="color"/> applies emphasis to labels.
/// </summary>
public static class ConciseRenderer
{
    /// <summary>
    /// Writes a line for each unsafe applied edit, each finding, and each operational error to <paramref name="stdout"/>, with file paths shown relative to <paramref name="workingDirectory"/> where applicable. Unless <paramref name="quiet"/> is <see langword="true"/>, a separator line is written before a final run summary line when any findings, errors, or unsafe applied edits exist.
    /// </summary>
    /// <param name="stdout">The writer that receives the rendered lines.</param>
    /// <param name="report">The run report whose applied edits, findings, and errors are rendered.</param>
    /// <param name="workingDirectory">The root directory used to format file paths relative to the workspace.</param>
    /// <param name="quiet">
    /// When <see langword="true"/>, suppresses the trailing run summary line and its preceding separator.
    /// </param>
    /// <param name="color">
    /// The formatter used to colorize diagnostic labels, finding identifiers, and error labels; returns text unchanged when color output is disabled.
    /// </param>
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

    /// <summary>
    /// Writes a one-line run summary to <paramref name="stdout"/> whose wording depends on whether <paramref name="report"/> was produced by the <c>update</c> command, reporting files checked, findings, and applied edits as applicable. When <see cref="P:ReScribe.Core.Models.RunReport.Complete"/> is <see langword="false"/>, an <c>(incomplete)</c> marker is appended, colored through <paramref name="color"/>.
    /// </summary>
    /// <param name="stdout">The writer that receives the summary line, terminated by a line terminator.</param>
    /// <param name="report">
    /// The run report supplying the command name, completion state, and summary totals used in the line.
    /// </param>
    /// <param name="color">
    /// The formatter used to decorate the incomplete marker; it returns the marker unchanged when color output is disabled.
    /// </param>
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
