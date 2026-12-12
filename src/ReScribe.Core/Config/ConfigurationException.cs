using ReScribe.Core.Models;

namespace ReScribe.Core.Config;

/// <summary>
/// Represents a configuration error raised while loading or validating configuration, optionally identifying the <see cref="FilePath"/> and <see cref="LineNumber"/> where the problem occurred. <see cref="ToOperationalError"/> converts the exception into an <see cref="OperationalError"/> carrying <see cref="DiagnosticId"/> and <see cref="FormatMessage"/> output.
/// </summary>
public sealed class ConfigurationException : Exception
{
    /// <summary>
    /// Creates a configuration exception with the specified <paramref name="message"/>, optional source location, and optional <paramref name="innerException"/> that is passed to the base <see cref="System.Exception"/> constructor.
    /// </summary>
    /// <param name="message">The description of the configuration error.</param>
    /// <param name="filePath">
    /// The path of the configuration file associated with the error, or <see langword="null"/> if no file is associated.
    /// </param>
    /// <param name="lineNumber">
    /// The line number in the configuration source where the error occurred, or <see langword="null"/> if the line number is unknown.
    /// </param>
    /// <param name="innerException">
    /// The exception that caused this error, or <see langword="null"/> if there is no underlying exception.
    /// </param>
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

    /// <summary>
    /// Gets the identifier of the configuration error diagnostic, <c>RS9001</c>, from <see cref="DiagnosticCatalog.ConfigurationError"/>.
    /// </summary>
    public string DiagnosticId => DiagnosticCatalog.ConfigurationError.Id;

    /// <summary>
    /// Gets the path of the configuration file associated with the error, or <see langword="null"/> if no file path was supplied.
    /// </summary>
    public string? FilePath { get; }

    /// <summary>
    /// Gets the line number in the configuration source where the error occurred, or <see langword="null"/> if the line number is unknown.
    /// </summary>
    public int? LineNumber { get; }

    /// <summary>
    /// Converts this exception into a <see cref="ReScribe.Core.Models.OperationalError"/> that carries <see cref="DiagnosticId"/>, <see cref="FilePath"/>, and the location-prefixed message from <see cref="FormatMessage"/>, with no member association.
    /// </summary>
    /// <returns>
    /// A <see cref="ReScribe.Core.Models.OperationalError"/> describing this configuration error, with a <see langword="null"/> member.
    /// </returns>
    public OperationalError ToOperationalError() =>
        new(DiagnosticId, FilePath, Member: null, Message: FormatMessage());

    /// <summary>
    /// Formats the exception <see cref="System.Exception.Message"/> with <see cref="FilePath"/> and <see cref="LineNumber"/> as a location prefix when they are available. The file path and line number are prepended as <c>path(line): message</c> when both are present, or as <c>path: message</c> when only the file path is present.
    /// </summary>
    /// <returns>
    /// The message text, prefixed with the file path and line number when <see cref="FilePath"/> is non-null, or with only the file path when <see cref="LineNumber"/> is <see langword="null"/>; otherwise the unmodified <see cref="System.Exception.Message"/>.
    /// </returns>
    public string FormatMessage() => (FilePath, LineNumber) switch
    {
        (not null, not null) => $"{FilePath}({LineNumber}): {Message}",
        (not null, null) => $"{FilePath}: {Message}",
        _ => Message
    };
}
