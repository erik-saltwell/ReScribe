using System.Net;
using ReScribe.Core.Models;

namespace ReScribe.Core.Llm;

/// <summary>
/// Represents a failure from an LLM provider call, carrying whether the failure is transient, the optional HTTP status code and retry-after delay reported by the provider, and the diagnostic identifier <see cref="DiagnosticId"/>. Use <see cref="ToOperationalError(string?, string?)"/> to convert it into an <see cref="OperationalError"/> for reporting.
/// </summary>
public sealed class LlmFailureException : Exception
{
    /// <summary>
    /// Creates an LLM failure exception with the specified <paramref name="message"/>, retry classification, optional provider HTTP status, optional retry delay, and optional inner exception.
    /// </summary>
    /// <param name="message">The error message describing the failure, passed to the base exception.</param>
    /// <param name="isTransient">
    /// <see langword="true"/> if retrying the failed request is likely to succeed; otherwise, <see langword="false"/>.
    /// </param>
    /// <param name="statusCode">
    /// The HTTP status code returned by the LLM provider, or <see langword="null"/> if no HTTP response was received.
    /// </param>
    /// <param name="retryAfter">
    /// The retry delay suggested by the provider, or <see langword="null"/> if none was supplied.
    /// </param>
    /// <param name="innerException">
    /// The exception that caused this failure, or <see langword="null"/> if none exists.
    /// </param>
    public LlmFailureException(
        string message,
        bool isTransient = false,
        HttpStatusCode? statusCode = null,
        TimeSpan? retryAfter = null,
        Exception? innerException = null)
        : base(message, innerException)
    {
        IsTransient = isTransient;
        StatusCode = statusCode;
        RetryAfter = retryAfter;
    }

    /// <summary>
    /// Gets the identifier of the <c>RS9003</c> operational diagnostic rule, which is reported when LLM analysis or the underlying provider fails.
    /// </summary>
    public string DiagnosticId => DiagnosticCatalog.AnalysisOrProviderFailure.Id;

    /// <summary>
    /// Gets a value indicating whether the failure is likely to succeed if the LLM request is retried, as set when this exception was created.
    /// </summary>
    public bool IsTransient { get; }

    /// <summary>
    /// Gets the HTTP status code returned by the LLM provider for the failed request, or <see langword="null"/> when no HTTP response was received.
    /// </summary>
    public HttpStatusCode? StatusCode { get; }

    /// <summary>
    /// Gets the delay suggested by the provider before retrying the failed request, or <see langword="null"/> if no retry delay was supplied.
    /// </summary>
    public TimeSpan? RetryAfter { get; }

    /// <summary>
    /// Creates an <see cref="ReScribe.Core.Models.OperationalError"/> from this exception's <see cref="DiagnosticId"/> and <see cref="System.Exception.Message"/>, associating it with the optionally supplied file path and member documentation ID.
    /// </summary>
    /// <param name="filePath">
    /// The source file path to associate with the error, or <see langword="null"/> if no file is associated.
    /// </param>
    /// <param name="memberDocId">
    /// The documentation ID of the member to associate with the error, or <see langword="null"/> if no member is associated.
    /// </param>
    /// <returns>
    /// An <see cref="ReScribe.Core.Models.OperationalError"/> carrying this exception's diagnostic ID and message together with the supplied file path and member documentation ID.
    /// </returns>
    public OperationalError ToOperationalError(string? filePath = null, string? memberDocId = null) =>
        new(DiagnosticId, filePath, memberDocId, Message);
}
