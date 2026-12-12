using System.Net;
using System.Net.Http.Headers;

namespace ReScribe.Core.Llm;

/// <summary>
/// Provides internal helpers that build <see cref="LlmFailureException"/> instances from failed HTTP chat responses and parse <c>Retry-After</c> headers into a delay. Failures are classified as transient for HTTP 408, 429, and 5xx status codes.
/// </summary>
internal static class HttpChatClientHelpers
{
    /// <summary>
    /// Creates an <see cref="LlmFailureException"/> describing a non-success HTTP response from an LLM provider, classifying it as transient for HTTP 408, 429, and 5xx status codes and carrying any parsed Retry-After delay.
    /// </summary>
    /// <param name="providerName">The display name of the LLM provider, prefixed to the failure message.</param>
    /// <param name="response">
    /// The HTTP response whose status code, reason phrase, and Retry-After header are used to build the failure.
    /// </param>
    /// <param name="responseBody">
    /// The response body text included in the failure message; <see langword="null"/>, empty, or whitespace-only text is replaced with a placeholder, and the text is flattened to a single line and truncated to 400 characters.
    /// </param>
    /// <returns>
    /// A new <see cref="LlmFailureException"/> whose message includes the provider name, HTTP status code, reason phrase, and body snippet.
    /// </returns>
    public static LlmFailureException CreateHttpFailure(
        string providerName,
        HttpResponseMessage response,
        string responseBody)
    {
        var code = (int)response.StatusCode;
        var isTransient = code == 429 || code == 408 || (code >= 500 && code <= 599);
        var retryAfter = ParseRetryAfter(response.Headers.RetryAfter);
        var snippet = Truncate(responseBody, 400);

        return new LlmFailureException(
            $"{providerName} returned HTTP {code} ({response.ReasonPhrase}): {snippet}",
            isTransient: isTransient,
            statusCode: response.StatusCode,
            retryAfter: retryAfter);
    }

    /// <summary>
    /// Returns the positive delay represented by <paramref name="header"/>, preferring its delta value and otherwise using its date relative to the current UTC time, or <see langword="null"/> if <paramref name="header"/> is <see langword="null"/> or yields no positive delay.
    /// </summary>
    /// <param name="header">The parsed Retry-After header value to evaluate, or <see langword="null"/>.</param>
    /// <returns>
    /// The positive delay before retrying, or <see langword="null"/> if no positive delay can be derived from <paramref name="header"/>.
    /// </returns>
    public static TimeSpan? ParseRetryAfter(RetryConditionHeaderValue? header)
    {
        if (header is null)
        {
            return null;
        }

        if (header.Delta is { } delta && delta > TimeSpan.Zero)
        {
            return delta;
        }

        if (header.Date is { } date)
        {
            var diff = date - DateTimeOffset.UtcNow;
            if (diff > TimeSpan.Zero)
            {
                return diff;
            }
        }

        return null;
    }

    private static string Truncate(string text, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return "(empty body)";
        }

        var singleLine = text.Replace("\r\n", " ").Replace("\n", " ").Trim();
        return singleLine.Length <= maxLen ? singleLine : singleLine[..maxLen] + "...";
    }
}
