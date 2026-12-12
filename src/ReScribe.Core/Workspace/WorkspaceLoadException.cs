using ReScribe.Core.Models;

namespace ReScribe.Core.Workspace;

/// <summary>
/// Exception thrown when a workspace fails to load, optionally identifying the file that failed through <see cref="FilePath"/>. <see cref="ToOperationalError"/> converts it to an <see cref="OperationalError"/> carrying <see cref="DiagnosticId"/> and the original message.
/// </summary>
public sealed class WorkspaceLoadException : Exception
{
    /// <summary>
    /// Creates a workspace load exception with the specified <paramref name="message"/>, optionally associated with <paramref name="filePath"/> and wrapping <paramref name="innerException"/>.
    /// </summary>
    /// <param name="message">The description of the load failure, passed to the base exception.</param>
    /// <param name="filePath">
    /// The path of the workspace file that caused the failure, or <see langword="null"/> if no specific file is associated. Exposed through <see cref="FilePath"/>.
    /// </param>
    /// <param name="innerException">
    /// The exception that caused this failure, or <see langword="null"/> if there is none.
    /// </param>
    public WorkspaceLoadException(
        string message,
        string? filePath = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }

    /// <summary>
    /// Gets the diagnostic identifier of the workspace load failure diagnostic, which is <c>RS9002</c>.
    /// </summary>
    public string DiagnosticId => DiagnosticCatalog.WorkspaceLoadFailure.Id;

    /// <summary>
    /// Gets the path of the workspace file that caused the load failure, or <see langword="null"/> if no specific file is associated with the exception.
    /// </summary>
    public string? FilePath { get; }

    /// <summary>
    /// Converts this exception into an <see cref="OperationalError"/> that carries <see cref="DiagnosticId"/>, <see cref="FilePath"/>, and <see cref="System.Exception.Message"/>, with no member association.
    /// </summary>
    /// <returns>
    /// An <see cref="OperationalError"/> whose file is <see cref="FilePath"/> and whose <c>Member</c> is <see langword="null"/>.
    /// </returns>
    public OperationalError ToOperationalError() =>
        new(DiagnosticId, FilePath, Member: null, Message: Message);
}
