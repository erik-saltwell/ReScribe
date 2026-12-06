namespace ReScribe.Core.Pipeline;

/// <summary>
/// Receives optional live analysis progress events (rendered strictly to stderr by CLI).
/// </summary>
public interface IProgressReporter
{
    void ReportStage(string message);

    void ReportMemberProgress(int completed, int total, string memberDocId, bool fromCache);

    void Finish();
}

public sealed class NullProgressReporter : IProgressReporter
{
    public static NullProgressReporter Instance { get; } = new();

    public void ReportStage(string message) { }

    public void ReportMemberProgress(int completed, int total, string memberDocId, bool fromCache) { }

    public void Finish() { }
}
