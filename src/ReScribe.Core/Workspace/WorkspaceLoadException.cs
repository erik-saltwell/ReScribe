using ReScribe.Core.Models;

namespace ReScribe.Core.Workspace;

public sealed class WorkspaceLoadException : Exception
{
    public WorkspaceLoadException(
        string message,
        string? filePath = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }

    public string DiagnosticId => DiagnosticCatalog.WorkspaceLoadFailure.Id;

    public string? FilePath { get; }

    public OperationalError ToOperationalError() =>
        new(DiagnosticId, FilePath, Member: null, Message: Message);
}
