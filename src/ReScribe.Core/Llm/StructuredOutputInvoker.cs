using System.Net;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

public sealed record StructuredInvocationOptions(
    string? ModelId = null,
    int MaxTransientRetries = 3,
    int MaxSchemaRetries = 2,
    TimeSpan? RequestTimeout = null,
    TimeSpan? BaseBackoff = null);

public sealed record StructuredInvocationResult<T>(
    T Value,
    string RawJson,
    int Attempts,
    long? InputTokens = null,
    long? OutputTokens = null);

/// <summary>
/// Executes structured-output <see cref="IChatClient"/> calls with:
/// - Native <see cref="ChatResponseFormat.ForJsonSchema"/> plus markdown-fence-stripped JSON fallback
///   for non-strict local models (up to <c>MaxSchemaRetries</c> correction turns).
/// - Bounded exponential backoff with jitter honoring <c>Retry-After</c> on transient 429/5xx/timeout errors.
/// - Immediate <see cref="LlmFailureException"/> (<c>RS9003</c>) on refusals (<c>ContentFilter</c>),
///   truncations (<c>Length</c>), or retry exhaustion.
/// </summary>
public sealed class StructuredOutputInvoker
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delayAsync;
    private readonly Func<double> _jitterRandom;

    public StructuredOutputInvoker(
        Func<TimeSpan, CancellationToken, Task>? delayAsync = null,
        Func<double>? jitterRandom = null)
    {
        _delayAsync = delayAsync ?? ((delay, ct) => Task.Delay(delay, ct));
        _jitterRandom = jitterRandom ?? (() => Random.Shared.NextDouble());
    }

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

    internal TimeSpan ComputeBackoffDelay(
        int attempt,
        TimeSpan baseBackoff,
        TimeSpan? retryAfter,
        TimeSpan maxCap)
    {
        var cap = maxCap > TimeSpan.FromSeconds(30) ? TimeSpan.FromSeconds(30) : maxCap;
        if (retryAfter is { } ra && ra > TimeSpan.Zero)
        {
            return ra <= cap ? ra : cap;
        }

        var expMs = baseBackoff.TotalMilliseconds * Math.Pow(2, attempt);
        var jitterMs = _jitterRandom() * baseBackoff.TotalMilliseconds * 0.5;
        var totalMs = Math.Min(cap.TotalMilliseconds, expMs + jitterMs);
        return TimeSpan.FromMilliseconds(Math.Max(1, totalMs));
    }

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
