using ReScribe.Core.Models;

namespace ReScribe.Core.Config;

public sealed class ConfigurationException : Exception
{
    public ConfigurationException(
        string message,
        string? filePath = null,
        int? lineNumber = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
        LineNumber = lineNumber;
    }

    public string DiagnosticId => DiagnosticCatalog.ConfigurationError.Id;

    public string? FilePath { get; }

    public int? LineNumber { get; }

    public OperationalError ToOperationalError() =>
        new(DiagnosticId, FilePath, Member: null, Message: FormatMessage());

    public string FormatMessage() => (FilePath, LineNumber) switch
    {
        (not null, not null) => $"{FilePath}({LineNumber}): {Message}",
        (not null, null) => $"{FilePath}: {Message}",
        _ => Message
    };
}
