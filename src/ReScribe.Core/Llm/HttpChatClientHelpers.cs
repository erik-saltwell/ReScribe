using System.Net;
using System.Net.Http.Headers;

namespace ReScribe.Core.Llm;

internal static class HttpChatClientHelpers
{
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
