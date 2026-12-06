using ReScribe.Core.Pipeline;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// TTY-aware progress reporter writing exclusively to `stderr` (never contaminating stdout).
/// Automatically disabled when `--no-progress`, `-q`, or non-interactive/redirected stderr is active.
/// </summary>
public sealed class StderrProgressReporter : IProgressReporter
{
    private readonly TextWriter _stderr;
    private readonly bool _enabled;
    private readonly bool _verbose;
    private readonly object _lock = new();
    private bool _wroteInlineLine;

    public StderrProgressReporter(
        TextWriter stderr,
        bool isInteractiveStderr,
        bool noProgress,
        bool quiet,
        int verbosity)
    {
        _stderr = stderr ?? throw new ArgumentNullException(nameof(stderr));
        _verbose = verbosity > 0 && !quiet;
        _enabled = !noProgress && !quiet && isInteractiveStderr;
    }

    public void ReportStage(string message)
    {
        lock (_lock)
        {
            if (_verbose)
            {
                ClearInlineLineLocked();
                _stderr.WriteLine(message);
                return;
            }

            if (!_enabled)
            {
                return;
            }

            _stderr.Write($"\r{message,-72}");
            _wroteInlineLine = true;
        }
    }

    public void ReportMemberProgress(int completed, int total, string memberDocId, bool fromCache)
    {
        lock (_lock)
        {
            if (_verbose)
            {
                ClearInlineLineLocked();
                var cacheTag = fromCache ? " (cache)" : string.Empty;
                _stderr.WriteLine($"[{completed}/{total}] {memberDocId}{cacheTag}");
                return;
            }

            if (!_enabled)
            {
                return;
            }

            var shortName = ShortenMemberName(memberDocId);
            var status = $"Analyzing {completed}/{total}: {shortName}";
            if (status.Length > 72)
            {
                status = status[..69] + "...";
            }

            _stderr.Write($"\r{status,-72}");
            _wroteInlineLine = true;
        }
    }

    public void Finish()
    {
        lock (_lock)
        {
            ClearInlineLineLocked();
        }
    }

    private void ClearInlineLineLocked()
    {
        if (!_wroteInlineLine)
        {
            return;
        }

        _stderr.Write("\r" + new string(' ', 72) + "\r");
        _wroteInlineLine = false;
    }

    private static string ShortenMemberName(string docId)
    {
        var paren = docId.IndexOf('(');
        var trimmed = paren > 0 ? docId[..paren] : docId;
        var colon = trimmed.IndexOf(':');
        return colon >= 0 && colon + 1 < trimmed.Length ? trimmed[(colon + 1)..] : trimmed;
    }
}
