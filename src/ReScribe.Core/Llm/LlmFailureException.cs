using System.Net;
using ReScribe.Core.Models;

namespace ReScribe.Core.Llm;

public sealed class LlmFailureException : Exception
{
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

    public string DiagnosticId => DiagnosticCatalog.AnalysisOrProviderFailure.Id;

    public bool IsTransient { get; }

    public HttpStatusCode? StatusCode { get; }

    public TimeSpan? RetryAfter { get; }

    public OperationalError ToOperationalError(string? filePath = null, string? memberDocId = null) =>
        new(DiagnosticId, filePath, memberDocId, Message);
}
