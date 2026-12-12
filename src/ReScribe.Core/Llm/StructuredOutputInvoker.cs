using System.Net;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

/// <summary>
/// Specifies the model selection, retry limits, request timeout, and backoff settings for a structured LLM invocation.
/// </summary>
/// <param name="ModelId">
/// The model identifier to use for the invocation, or <see langword="null"/> when not specified.
/// </param>
/// <param name="MaxTransientRetries">
/// The maximum number of retries for transient failures. Defaults to <c>3</c>.
/// </param>
/// <param name="MaxSchemaRetries">
/// The maximum number of retries when the structured response does not match the expected schema. Defaults to <c>2</c>.
/// </param>
/// <param name="RequestTimeout">The request timeout, or <see langword="null"/> when not specified.</param>
/// <param name="BaseBackoff">
/// The base delay used for retry backoff, or <see langword="null"/> when not specified.
/// </param>
public sealed record StructuredInvocationOptions(
    string? ModelId = null,
    int MaxTransientRetries = 3,
    int MaxSchemaRetries = 2,
    TimeSpan? RequestTimeout = null,
    TimeSpan? BaseBackoff = null);

/// <summary>
/// Represents the outcome of a structured LLM invocation, carrying the parsed <paramref name="Value"/>, the raw JSON response, the number of attempts made, and optional input and output token counts.
/// </summary>
/// <typeparam name="T">The type of the parsed value produced by the invocation.</typeparam>
/// <param name="Value">The parsed result value.</param>
/// <param name="RawJson">The raw JSON text returned by the model.</param>
/// <param name="Attempts">The number of invocation attempts made to obtain <paramref name="Value"/>.</param>
/// <param name="InputTokens">
/// The number of input tokens consumed, or <see langword="null"/> if not reported.
/// </param>
/// <param name="OutputTokens">
/// The number of output tokens produced, or <see langword="null"/> if not reported.
/// </param>
public sealed record StructuredInvocationResult<T>(
    T Value,
    string RawJson,
    int Attempts,
    long? InputTokens = null,
    long? OutputTokens = null);

/// <summary>
/// Invokes an <see cref="Microsoft.Extensions.AI.IChatClient"/> to obtain a JSON response conforming to a supplied response format, retrying transient provider failures and schema-invalid responses with correction turns, and deserializing the result into <typeparamref name="T"/>. Throws <see cref="LlmFailureException"/> on content-filter refusals, truncated responses, non-transient provider errors, or when schema-valid JSON is not produced within the allowed attempts.
/// </summary>
public sealed class StructuredOutputInvoker
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly Func<double> _jitterRandom;

    /// <summary>
    /// Creates an invoker that uses the supplied delay and jitter sources, substituting <see cref="System.Threading.Tasks.Task.Delay(System.TimeSpan,System.Threading.CancellationToken)"/> and a shared random number generator when they are omitted.
    /// </summary>
    /// <param name="delayAsync">
    /// The delay function invoked with a time span and cancellation token to wait between attempts. When <see langword="null"/>, waits using <see cref="System.Threading.Tasks.Task.Delay(System.TimeSpan,System.Threading.CancellationToken)"/>.
    /// </param>
    /// <param name="jitterRandom">
    /// The function that supplies a random value used to add jitter to delays. When <see langword="null"/>, uses a value from <see cref="System.Random.Shared"/> via <see cref="System.Random.NextDouble"/>.
    /// </param>
    public StructuredOutputInvoker(
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Func<double>? jitterRandom = null)
    {
        _delayAsync = delayAsync ?? ((delay, ct) => Task.Delay(delay, ct));
        _jitterRandom = jitterRandom ?? (() => Random.Shared.NextDouble());
    }

    /// <summary>
    /// Sends the conversation to <paramref name="chatClient"/> with the JSON response format and deserializes the reply into <typeparamref name="T"/>. When the reply is not valid JSON for the schema, feeds the error back to the model for a correction turn, up to <see cref="StructuredInvocationOptions.MaxSchemaRetries"/> times. Throws <see cref="ArgumentNullException"/> if <paramref name="chatClient"/>, <paramref name="initialMessages"/>, or <paramref name="responseFormat"/> is <see langword="null"/>, and <see cref="LlmFailureException"/> if the response is refused, truncated, or still invalid after all schema retries.
    /// </summary>
    /// <typeparam name="T">The reference type that the model's JSON response is deserialized into.</typeparam>
    /// <param name="chatClient">
    /// The chat client used to send each request. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="initialMessages">
    /// The starting conversation messages. The list is copied and is not modified. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="responseFormat">
    /// The JSON response format requested from the model. Its schema name appears in failure messages. Must not be <see langword="null"/>.
    /// </param>
    /// <param name="options">
    /// The model, retry, and timeout settings, or <see langword="null"/> to use default settings.
    /// </param>
    /// <param name="cancellationToken">
    /// The token that cancels the invocation. User cancellation propagates as <see cref="System.OperationCanceledException"/>.
    /// </param>
    /// <returns>
    /// A <see cref="StructuredInvocationResult{T}"/> containing the parsed value, its canonical JSON, the total number of attempts, and accumulated input and output token counts, each <see langword="null"/> when zero.
    /// </returns>
    public async Task<StructuredInvocationResult<T>> InvokeAsync<T>(
        IChatClient chatClient,
        IReadOnlyList<ChatMessage> initialMessages,
        ChatResponseFormatJson responseFormat,
        StructuredInvocationOptions? options = null,
        CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(chatClient);
        ArgumentNullException.ThrowIfNull(initialMessages);
        ArgumentNullException.ThrowIfNull(responseFormat);

        var opts = options ?? new StructuredInvocationOptions();
        var conversation = new List<ChatMessage>(initialMessages);
        var totalAttempts = 0;
        long totalInTokens = 0;
        long totalOutTokens = 0;

        for (var schemaAttempt = 0; schemaAttempt <= opts.MaxSchemaRetries; schemaAttempt++)
        {
            var chatOptions = new ChatOptions
            {
                ModelId = opts.ModelId,
                ResponseFormat = responseFormat,
                Temperature = 0.0f
            };

            var response = await SendWithTransientRetriesAsync(
                chatClient,
                conversation,
                chatOptions,
                opts,
                cancellationToken).ConfigureAwait(false);

            totalAttempts++;
            totalInTokens += response.Usage?.InputTokenCount ?? 0;
            totalOutTokens += response.Usage?.OutputTokenCount ?? 0;

            // Refusals and truncations are hard RS9003 failures (never silently pass).
            if (response.FinishReason == ChatFinishReason.ContentFilter)
            {
                throw new LlmFailureException(
                    "LLM refused the request (finish_reason = ContentFilter).",
                    isTransient: false);
            }

            if (response.FinishReason == ChatFinishReason.Length)
            {
                throw new LlmFailureException(
                    "LLM response was truncated before completion (finish_reason = Length).",
                    isTransient: false);
            }

            var rawText = response.Text ?? string.Empty;
            var extractedJson = ExtractJsonObject(rawText);

            if (TryDeserialize<T>(extractedJson, out var parsed, out var parseError) && parsed is not null)
            {
                var canonicalJson = JsonSerializer.Serialize(parsed, ResponseSchemas.SerializerOptions);
                return new StructuredInvocationResult<T>(
                    parsed,
                    canonicalJson,
                    totalAttempts,
                    totalInTokens > 0 ? totalInTokens : null,
                    totalOutTokens > 0 ? totalOutTokens : null);
            }

            if (schemaAttempt == opts.MaxSchemaRetries)
            {
                throw new LlmFailureException(
                    $"LLM failed to produce valid JSON matching schema '{responseFormat.SchemaName}' after {schemaAttempt + 1} attempt(s): {parseError}",
                    isTransient: false);
            }

            // Feed exact JSON/schema error back to the model for a correction turn.
            conversation.Add(new ChatMessage(ChatRole.Assistant, rawText));
            var schemaHint = responseFormat.Schema is { } schemaElem
                ? $"\nExpected JSON Schema:\n{schemaElem.GetRawText()}"
                : string.Empty;
            conversation.Add(new ChatMessage(
                ChatRole.User,
                $"Your previous response was not valid JSON matching schema '{responseFormat.SchemaName}': {parseError}. Return ONLY the raw valid JSON object with exact property names and no markdown fences or extra text.{schemaHint}"));
        }

        throw new LlmFailureException("Unreachable structured output invocation state.", isTransient: false);
    }

    private async Task<ChatResponse> SendWithTransientRetriesAsync(
        IChatClient chatClient,
        IReadOnlyList<ChatMessage> messages,
        ChatOptions chatOptions,
        StructuredInvocationOptions opts,
        CancellationToken cancellationToken)
    {
        var timeout = opts.RequestTimeout ?? TimeSpan.FromSeconds(60);
        var baseBackoff = opts.BaseBackoff ?? TimeSpan.FromMilliseconds(500);
        Exception? lastError = null;

        for (var attempt = 0; attempt <= opts.MaxTransientRetries; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            using var perCallCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            perCallCts.CancelAfter(timeout);

            try
            {
                return await chatClient.GetResponseAsync(messages, chatOptions, perCallCts.Token)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (OperationCanceledException ex)
            {
                // Per-request timeout (not user cancellation) -> transient retry.
                lastError = new LlmFailureException(
                    $"LLM request timed out after {timeout.TotalSeconds:0.#}s.",
                    isTransient: true,
                    statusCode: HttpStatusCode.RequestTimeout,
                    innerException: ex);

                if (attempt == opts.MaxTransientRetries)
                {
                    throw lastError;
                }

                var delay = ComputeBackoffDelay(attempt, baseBackoff, retryAfter: null, timeout);
                await _delayAsync(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (LlmFailureException ex) when (ex.IsTransient)
            {
                lastError = ex;
                if (attempt == opts.MaxTransientRetries)
                {
                    throw;
                }

                var delay = ComputeBackoffDelay(attempt, baseBackoff, ex.RetryAfter, timeout);
                await _delayAsync(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (LlmFailureException)
            {
                // Non-transient provider error (e.g. 401 Unauthorized, 400 Bad Request) -> fail immediately.
                throw;
            }
            catch (HttpRequestException ex) when (IsTransientHttpError(ex))
            {
                lastError = new LlmFailureException(
                    $"Transient HTTP error calling LLM provider: {ex.Message}",
                    isTransient: true,
                    statusCode: ex.StatusCode,
                    innerException: ex);

                if (attempt == opts.MaxTransientRetries)
                {
                    throw lastError;
                }

                var delay = ComputeBackoffDelay(attempt, baseBackoff, retryAfter: null, timeout);
                await _delayAsync(delay, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new LlmFailureException(
                    $"LLM provider invocation failed: {ex.Message}",
                    isTransient: false,
                    innerException: ex);
            }
        }

        throw lastError ?? new LlmFailureException("LLM retries exhausted.", isTransient: true);
    }

    /// <summary>
    /// Computes the delay before the next retry attempt, preferring a positive <paramref name="retryAfter"/> value clamped to the cap, and otherwise using exponential backoff with added jitter that is limited to the cap.
    /// </summary>
    /// <param name="attempt">The zero-based retry attempt number used as the exponent of the backoff growth.</param>
    /// <param name="baseBackoff">
    /// The base delay scaled by a power of two for each attempt and by jitter when no positive <paramref name="retryAfter"/> is supplied.
    /// </param>
    /// <param name="retryAfter">
    /// An optional server-requested delay. When it is greater than <see cref="System.TimeSpan.Zero"/>, it is returned, clamped to the effective cap; otherwise it is ignored.
    /// </param>
    /// <param name="maxCap">
    /// The upper bound for the returned delay. Values greater than 30 seconds are reduced to 30 seconds.
    /// </param>
    /// <returns>
    /// The delay to wait before the next attempt, at most the effective cap (30 seconds or <paramref name="maxCap"/>, whichever is smaller).
    /// </returns>
    internal TimeSpan ComputeBackoffDelay(
        int attempt,
        TimeSpan baseBackoff,
        TimeSpan? retryAfter,
        TimeSpan maxCap)
    {
        var cap = maxCap > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : maxCap;
        if (cap < TimeSpan.Zero)
        {
            cap = TimeSpan.Zero;
        }

        if (retryAfter is { } ra && ra > TimeSpan.Zero)
        {
            return ra <= cap ? ra : cap;
        }

        var expMs = baseBackoff.TotalMilliseconds * Math.Pow(2, attempt);
        var jitterMs = _jitterRandom() * baseBackoff.TotalMilliseconds * 0.5;
        var totalMs = Math.Min(cap.TotalMilliseconds, expMs + jitterMs);
        if (double.IsNaN(totalMs))
        {
            // A zero base backoff with an overflowing exponent yields 0 * Infinity = NaN; fall back to the minimum delay.
            totalMs = 0;
        }

        return TimeSpan.FromMilliseconds(Math.Min(cap.TotalMilliseconds, Math.Max(1, totalMs)));
    }

    /// <summary>
    /// Extracts candidate JSON object text from <paramref name="raw"/> by removing markdown code fences and surrounding explanatory prose. Returns <c>string.Empty</c> when <paramref name="raw"/> is <see langword="null"/>, empty, or consists only of white-space characters.
    /// </summary>
    /// <param name="raw">
    /// The model response text that may contain a markdown code fence or explanatory prose around a JSON object.
    /// </param>
    /// <returns>
    /// The text from the first <c>{</c> through the last <c>}</c> when both are present after fence removal, otherwise the trimmed text after fence removal.
    /// </returns>
    internal static string ExtractJsonObject(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();

        // Strip markdown code fences (```json ... ``` or ``` ... ```).
        if (trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            var firstNewLine = trimmed.IndexOf('\n');
            if (firstNewLine > 0)
            {
                var rest = trimmed[(firstNewLine + 1)..];
                var closingFence = rest.LastIndexOf("```", StringComparison.Ordinal);
                if (closingFence >= 0)
                {
                    trimmed = rest[..closingFence].Trim();
                }
            }
        }

        // If already starts with '{', return directly.
        if (trimmed.StartsWith('{') && trimmed.EndsWith('}'))
        {
            return trimmed;
        }

        // Fallback for non-strict local models that wrap JSON in explanatory prose.
        var firstBrace = trimmed.IndexOf('{');
        var lastBrace = trimmed.LastIndexOf('}');
        if (firstBrace >= 0 && lastBrace > firstBrace)
        {
            return trimmed[firstBrace..(lastBrace + 1)];
        }

        return trimmed;
    }

    private static bool TryDeserialize<T>(string json, out T? result, out string? error)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            result = null;
            error = "Response body was empty.";
            return false;
        }

        try
        {
            result = JsonSerializer.Deserialize<T>(json, ResponseSchemas.SerializerOptions);
            if (result is null)
            {
                error = "Deserialized JSON payload was null.";
                return false;
            }

            // Required-field sanity checks for our two V1 DTOs so non-strict/fallback providers
            // trigger schema-correction retries instead of leaking null fields downstream.
            if (result is GenerateDocResponse gen)
            {
                if (gen.Sections is null)
                {
                    result = null;
                    error = "Missing required 'sections' array.";
                    return false;
                }

                for (var i = 0; i < gen.Sections.Count; i++)
                {
                    var sec = gen.Sections[i];
                    if (sec is null)
                    {
                        result = null;
                        error = $"sections[{i}] was null.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(sec.Tag))
                    {
                        result = null;
                        error = $"sections[{i}] is missing required string property 'tag'.";
                        return false;
                    }

                    if (sec.Content is null)
                    {
                        result = null;
                        error = $"sections[{i}] is missing required string property 'content'.";
                        return false;
                    }
                }
            }

            if (result is AnalyzeDocResponse ana)
            {
                if (ana.Claims is null || ana.ProposedEdits is null)
                {
                    result = null;
                    error = "Missing required 'claims' or 'proposed_edits' array.";
                    return false;
                }

                for (var i = 0; i < ana.Claims.Count; i++)
                {
                    var claim = ana.Claims[i];
                    if (claim is null)
                    {
                        result = null;
                        error = $"claims[{i}] was null.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(claim.ElementId))
                    {
                        result = null;
                        error = $"claims[{i}] is missing required string property 'element_id'.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(claim.ClaimText))
                    {
                        result = null;
                        error = $"claims[{i}] is missing required string property 'claim_text'.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(claim.Judgment))
                    {
                        result = null;
                        error = $"claims[{i}] is missing required string property 'judgment'.";
                        return false;
                    }

                    if (claim.Evidence is null)
                    {
                        result = null;
                        error = $"claims[{i}] is missing required string property 'evidence'.";
                        return false;
                    }
                }

                for (var i = 0; i < ana.ProposedEdits.Count; i++)
                {
                    var edit = ana.ProposedEdits[i];
                    if (edit is null)
                    {
                        result = null;
                        error = $"proposed_edits[{i}] was null.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(edit.Action))
                    {
                        result = null;
                        error = $"proposed_edits[{i}] is missing required string property 'action'.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(edit.Tag))
                    {
                        result = null;
                        error = $"proposed_edits[{i}] is missing required string property 'tag'.";
                        return false;
                    }

                    if (string.IsNullOrWhiteSpace(edit.Classification))
                    {
                        result = null;
                        error = $"proposed_edits[{i}] is missing required string property 'classification'.";
                        return false;
                    }

                    if (edit.Reason is null)
                    {
                        result = null;
                        error = $"proposed_edits[{i}] is missing required string property 'reason'.";
                        return false;
                    }
                }
            }

            error = null;
            return true;
        }
        catch (JsonException ex)
        {
            result = null;
            error = ex.Message;
            return false;
        }
    }

    private static bool IsTransientHttpError(HttpRequestException ex)
    {
        if (ex.StatusCode is null)
        {
            // Network/DNS/socket error.
            return true;
        }

        var code = (int)ex.StatusCode.Value;
        return code == 429 || code == 408 || (code >= 500 && code <= 599);
    }
}
