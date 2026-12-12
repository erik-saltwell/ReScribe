namespace ReScribe.Core.Pipeline;

/// <summary>
/// Defines a sink for pipeline progress, receiving stage announcements via <see cref="ReportStage"/>, per-member completion counts via <see cref="ReportMemberProgress"/>, and a completion signal via <see cref="Finish"/>.
/// </summary>
public interface IProgressReporter
{
    /// <summary>
    /// Reports that the pipeline has entered the stage identified by <paramref name="message"/>. The contract for how the message is surfaced is defined by the implementation.
    /// </summary>
    /// <param name="message">The human-readable description of the stage being started.</param>
    void ReportStage(string message);

    /// <summary>
    /// Reports progress for the member identified by <paramref name="memberDocId"/> as part of a pipeline run, indicating how many members have been completed out of the total.
    /// </summary>
    /// <param name="completed">
    /// The number of members completed so far in the current run, including the member identified by <paramref name="memberDocId"/>.
    /// </param>
    /// <param name="total">The total number of members in the current run.</param>
    /// <param name="memberDocId">The documentation ID of the member whose progress is being reported.</param>
    /// <param name="fromCache">
    /// <see langword="true"/> if the member's documentation was satisfied from cached output; otherwise, <see langword="false"/>.
    /// </param>
    void ReportMemberProgress(int completed, int total, string memberDocId, bool fromCache);

    /// <summary>
    /// Signals that the pipeline run has completed, allowing the reporter to finalize its progress output.
    /// </summary>
    void Finish();
}

/// <summary>
/// A no-op implementation of <see cref="IProgressReporter"/> that discards stage, member progress, and finish notifications. Use <see cref="Instance"/> to obtain a shared instance.
/// </summary>
public sealed class NullProgressReporter : IProgressReporter
{
    /// <summary>
    /// Gets a shared <see cref="NullProgressReporter"/> instance that discards all progress reports.
    /// </summary>
    public static NullProgressReporter Instance { get; } = new();

    /// <summary>
    /// No-op implementation of progress reporting that discards <paramref name="message"/> without producing any output or side effects.
    /// </summary>
    /// <param name="message">The stage description supplied by the caller; ignored by this implementation.</param>
    public void ReportStage(string message) { }

    /// <summary>
    /// Discards progress notifications for a member, performing no observable action regardless of <paramref name="completed"/>, <paramref name="total"/>, <paramref name="memberDocId"/>, or <paramref name="fromCache"/>.
    /// </summary>
    /// <param name="completed">The number of members reported as processed so far. Ignored.</param>
    /// <param name="total">The total number of members in the run. Ignored.</param>
    /// <param name="memberDocId">The documentation identifier of the member being reported. Ignored.</param>
    /// <param name="fromCache">
    /// A value indicating whether the member's result was obtained from a cache. Ignored.
    /// </param>
    public void ReportMemberProgress(int completed, int total, string memberDocId, bool fromCache) { }

    /// <summary>
    /// Does nothing; completes progress reporting without emitting any output or raising any exception.
    /// </summary>
    public void Finish() { }
}
