using ReScribe.Core.Pipeline;

namespace ReScribe.Cli.Rendering;

/// <summary>
/// Reports pipeline progress to a stderr <see cref="System.IO.TextWriter"/>. When verbosity is greater than zero and quiet is not set, each stage and member update is written as its own line. Otherwise, when progress is interactive and not disabled by noProgress or quiet, a single status line is rewritten in place and cleared by <see cref="Finish"/>. Nothing is written when progress is suppressed. The constructor throws <see cref="System.ArgumentNullException"/> if the stderr writer is <see langword="null"/>.
/// </summary>
public sealed class StderrProgressReporter : IProgressReporter
{
    private const int MaxInlineLength = 72;

    private readonly TextWriter _stderr;
    private readonly bool _enabled;
    private readonly bool _verbose;
    private readonly object _lock = new();
    private int _lastInlineLength;

    /// <summary>
    /// Creates a progress reporter that writes to <paramref name="stderr"/>. Throws <see cref="ArgumentNullException"/> if <paramref name="stderr"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="stderr">
    /// The writer that progress output is written to. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="isInteractiveStderr">
    /// Indicates whether the standard error stream is interactive. Progress output is enabled only when <see langword="true"/>.
    /// </param>
    /// <param name="noProgress">When <see langword="true"/>, disables progress output.</param>
    /// <param name="quiet">When <see langword="true"/>, disables progress output and verbose output.</param>
    /// <param name="verbosity">
    /// The verbosity level. Verbose output is enabled when this value is greater than <c>0</c> and <paramref name="quiet"/> is <see langword="false"/>.
    /// </param>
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

    /// <summary>
    /// Reports <paramref name="message"/> as a progress stage. When verbose, clears any inline progress line and writes <paramref name="message"/> as its own line; otherwise, when progress output is enabled, replaces the current inline progress line with <paramref name="message"/>; when progress output is disabled, writes nothing.
    /// </summary>
    /// <param name="message">The stage text to report.</param>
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

            WriteInlineLocked(message);
        }
    }

    /// <summary>
    /// Reports analysis progress for a member to the stderr stream. When verbose, writes a full <c>[completed/total] memberDocId</c> line with a <c>(cache)</c> suffix if <paramref name="fromCache"/> is <see langword="true"/>. Otherwise, when progress display is enabled, rewrites a single inline line showing the shortened member name, and writes nothing when neither mode is active.
    /// </summary>
    /// <param name="completed">
    /// The number of members analyzed so far, rendered as the numerator of the progress indicator.
    /// </param>
    /// <param name="total">
    /// The total number of members being analyzed, rendered as the denominator of the progress indicator.
    /// </param>
    /// <param name="memberDocId">
    /// The documentation identifier of the member being reported. In non-verbose mode, the inline display shows its name with the type prefix and parameter list removed.
    /// </param>
    /// <param name="fromCache">
    /// <see langword="true"/> if the member's result was obtained from cache; this adds a <c>(cache)</c> marker in verbose mode only.
    /// </param>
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
            WriteInlineLocked($"Analyzing {completed}/{total}: {shortName}");
        }
    }

    /// <summary>
    /// Clears the inline progress line currently written to standard error, if one is active, by overwriting it with spaces and returning the cursor to the start of the line. Acquires an internal lock before clearing.
    /// </summary>
    public void Finish()
    {
        lock (_lock)
        {
            ClearInlineLineLocked();
        }
    }

    private void WriteInlineLocked(string text)
    {
        if (text.Length > MaxInlineLength)
        {
            text = text[..(MaxInlineLength - 3)] + "...";
        }

        var pad = Math.Max(0, _lastInlineLength - text.Length);
        _stderr.Write($"\r{text}{(pad > 0 ? new string(' ', pad) : string.Empty)}");
        _stderr.Flush();
        _lastInlineLength = text.Length;
    }

    private void ClearInlineLineLocked()
    {
        if (_lastInlineLength == 0)
        {
            return;
        }

        _stderr.Write("\r" + new string(' ', _lastInlineLength) + "\r");
        _stderr.Flush();
        _lastInlineLength = 0;
    }

    private static string ShortenMemberName(string docId)
    {
        var paren = docId.IndexOf('(');
        var trimmed = paren > 0 ? docId[..paren] : docId;
        var colon = trimmed.IndexOf(':');
        return colon >= 0 && colon + 1 < trimmed.Length ? trimmed[(colon + 1)..] : trimmed;
    }
}
