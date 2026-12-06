using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Spike16.MaintenanceLoop;

public sealed class OpenAiClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly string _endpoint;
    private readonly string? _anthropicApiKey;
    private readonly string _anthropicEndpoint;
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public OpenAiClient(
        string apiKey,
        string endpoint = "https://api.openai.com/v1/chat/completions",
        string? anthropicApiKey = null,
        string anthropicEndpoint = "https://api.anthropic.com/v1/messages")
    {
        _endpoint = endpoint;
        _anthropicApiKey = string.IsNullOrWhiteSpace(anthropicApiKey) ? null : anthropicApiKey.Trim();
        _anthropicEndpoint = anthropicEndpoint;
        _http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
        if (!string.IsNullOrWhiteSpace(apiKey))
            _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", apiKey.Trim());
    }

    public async Task<(T Result, LlmCallMetrics Metrics)> CallStructuredAsync<T>(
        string stage,
        string model,
        string systemPrompt,
        string userPrompt,
        string schemaName,
        JsonNode jsonSchema,
        int maxCompletionTokens = 2000,
        CancellationToken ct = default)
    {
        if (model.StartsWith("claude-", StringComparison.OrdinalIgnoreCase))
            return await CallAnthropicStructuredAsync<T>(stage, model, systemPrompt, userPrompt, jsonSchema, maxCompletionTokens, ct).ConfigureAwait(false);

        var payload = new JsonObject
        {
            ["model"] = model,
            ["max_completion_tokens"] = Math.Max(maxCompletionTokens, 4096),
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "system", ["content"] = systemPrompt },
                new JsonObject { ["role"] = "user", ["content"] = userPrompt }
            },
            ["response_format"] = new JsonObject
            {
                ["type"] = "json_schema",
                ["json_schema"] = new JsonObject
                {
                    ["name"] = schemaName,
                    ["strict"] = true,
                    ["schema"] = jsonSchema.DeepClone()
                }
            }
        };

        var bodyJson = payload.ToJsonString();

        Exception? lastErr = null;
        for (int attempt = 1; attempt <= 4; attempt++)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, _endpoint)
                {
                    Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
                };

                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                var respText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                sw.Stop();

                if (resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode >= 500 ||
                    (resp.StatusCode == HttpStatusCode.BadRequest && respText.Contains("pc_blocked", StringComparison.OrdinalIgnoreCase) && attempt <= 2))
                {
                    var delayMs = (int)(Math.Pow(2, attempt) * 600 + Random.Shared.Next(100, 400));
                    if (resp.Headers.RetryAfter?.Delta is TimeSpan delta)
                        delayMs = Math.Max(delayMs, (int)delta.TotalMilliseconds);
                    await Task.Delay(delayMs, ct).ConfigureAwait(false);
                    lastErr = new InvalidOperationException($"HTTP {(int)resp.StatusCode}: {respText[..Math.Min(300, respText.Length)]}");
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"OpenAI error HTTP {(int)resp.StatusCode} ({stage}/{model}): {respText}");

                using var doc = JsonDocument.Parse(respText);
                var root = doc.RootElement;
                var resolvedModel = root.TryGetProperty("model", out var mEl) ? mEl.GetString() ?? model : model;
                var choice = root.GetProperty("choices")[0];
                var finishReason = choice.TryGetProperty("finish_reason", out var fr) ? fr.GetString() : null;
                var message = choice.GetProperty("message");

                if (message.TryGetProperty("refusal", out var refusal) && refusal.ValueKind == JsonValueKind.String && !string.IsNullOrEmpty(refusal.GetString()))
                    throw new InvalidOperationException($"Model refusal on {stage}: {refusal.GetString()}");

                if (finishReason == "length")
                    throw new InvalidOperationException($"Output truncated (max_completion_tokens) on {stage}/{model}");

                var content = message.GetProperty("content").GetString()
                    ?? throw new InvalidOperationException($"Empty content on {stage}/{model}");

                var usage = root.GetProperty("usage");
                var promptTokens = usage.GetProperty("prompt_tokens").GetInt32();
                var completionTokens = usage.GetProperty("completion_tokens").GetInt32();
                var cachedTokens = usage.TryGetProperty("prompt_tokens_details", out var ptd) && ptd.TryGetProperty("cached_tokens", out var ctEl)
                    ? ctEl.GetInt32() : 0;
                var reasoningTokens = usage.TryGetProperty("completion_tokens_details", out var ctd) && ctd.TryGetProperty("reasoning_tokens", out var rtEl)
                    ? rtEl.GetInt32() : 0;

                var parsed = JsonSerializer.Deserialize<T>(content, JsonOpts)
                    ?? throw new InvalidOperationException($"Failed to deserialize {typeof(T).Name} on {stage}: {content}");

                var metrics = new LlmCallMetrics(
                    Stage: stage,
                    RequestedModel: model,
                    ResolvedModel: resolvedModel,
                    PromptTokens: promptTokens,
                    CompletionTokens: completionTokens,
                    CachedTokens: cachedTokens,
                    ReasoningTokens: reasoningTokens,
                    LatencyMs: sw.ElapsedMilliseconds);

                return (parsed, metrics);
            }
            catch (Exception ex) when (attempt < 4 && ex is HttpRequestException or TaskCanceledException)
            {
                lastErr = ex;
                await Task.Delay(attempt * 1000, ct).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException($"Exhausted retries on {stage}/{model}", lastErr);
    }

    private async Task<(T Result, LlmCallMetrics Metrics)> CallAnthropicStructuredAsync<T>(
        string stage,
        string model,
        string systemPrompt,
        string userPrompt,
        JsonNode jsonSchema,
        int maxCompletionTokens,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_anthropicApiKey))
            throw new InvalidOperationException($"Missing Anthropic API key for model {model}. Pass --anthropic-api-key-file or set ANTHROPIC_API_KEY.");

        var payload = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = Math.Max(maxCompletionTokens, 4096),
            ["system"] = new JsonArray
            {
                new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = systemPrompt,
                    ["cache_control"] = new JsonObject { ["type"] = "ephemeral" }
                }
            },
            ["messages"] = new JsonArray
            {
                new JsonObject { ["role"] = "user", ["content"] = userPrompt }
            },
            ["output_config"] = new JsonObject
            {
                ["format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["schema"] = jsonSchema.DeepClone()
                }
            }
        };

        var bodyJson = payload.ToJsonString();

        Exception? lastErr = null;
        for (int attempt = 1; attempt <= 5; attempt++)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Post, _anthropicEndpoint)
                {
                    Content = new StringContent(bodyJson, Encoding.UTF8, "application/json")
                };
                req.Headers.TryAddWithoutValidation("x-api-key", _anthropicApiKey);
                req.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");

                using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                var respText = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                sw.Stop();

                if (resp.StatusCode == HttpStatusCode.TooManyRequests || (int)resp.StatusCode == 529 || (int)resp.StatusCode >= 500)
                {
                    var delayMs = (int)(Math.Pow(2, attempt) * 600 + Random.Shared.Next(100, 400));
                    if (resp.Headers.RetryAfter?.Delta is TimeSpan delta)
                        delayMs = Math.Max(delayMs, (int)delta.TotalMilliseconds);
                    await Task.Delay(delayMs, ct).ConfigureAwait(false);
                    lastErr = new InvalidOperationException($"Anthropic HTTP {(int)resp.StatusCode}: {respText[..Math.Min(300, respText.Length)]}");
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Anthropic error HTTP {(int)resp.StatusCode} ({stage}/{model}): {respText}");

                using var doc = JsonDocument.Parse(respText);
                var root = doc.RootElement;
                var resolvedModel = root.TryGetProperty("model", out var mEl) ? mEl.GetString() ?? model : model;
                var stopReason = root.TryGetProperty("stop_reason", out var sr) ? sr.GetString() : null;
                if (stopReason == "max_tokens")
                    throw new InvalidOperationException($"Anthropic output truncated (max_tokens) on {stage}/{model}");
                if (stopReason == "refusal")
                    throw new InvalidOperationException($"Anthropic refusal on {stage}/{model}");

                var sb = new StringBuilder();
                if (root.TryGetProperty("content", out var contentArr) && contentArr.ValueKind == JsonValueKind.Array)
                {
                    foreach (var block in contentArr.EnumerateArray())
                    {
                        if (block.TryGetProperty("type", out var tEl) && tEl.GetString() == "text" &&
                            block.TryGetProperty("text", out var txtEl))
                        {
                            sb.Append(txtEl.GetString());
                        }
                    }
                }
                var content = sb.ToString();
                if (string.IsNullOrWhiteSpace(content))
                    throw new InvalidOperationException($"Empty content on {stage}/{model}");

                var usage = root.GetProperty("usage");
                var uncachedInput = usage.TryGetProperty("input_tokens", out var itEl) ? itEl.GetInt32() : 0;
                var cacheCreate = usage.TryGetProperty("cache_creation_input_tokens", out var ccEl) ? ccEl.GetInt32() : 0;
                var cacheRead = usage.TryGetProperty("cache_read_input_tokens", out var crEl) ? crEl.GetInt32() : 0;
                var promptTokens = uncachedInput + cacheCreate + cacheRead;
                var completionTokens = usage.TryGetProperty("output_tokens", out var otEl) ? otEl.GetInt32() : 0;
                var reasoningTokens = usage.TryGetProperty("output_tokens_details", out var otd) && otd.TryGetProperty("thinking_tokens", out var thEl)
                    ? thEl.GetInt32() : 0;

                var parsed = JsonSerializer.Deserialize<T>(content, JsonOpts)
                    ?? throw new InvalidOperationException($"Failed to deserialize {typeof(T).Name} on {stage}: {content}");

                var metrics = new LlmCallMetrics(
                    Stage: stage,
                    RequestedModel: model,
                    ResolvedModel: resolvedModel,
                    PromptTokens: promptTokens,
                    CompletionTokens: completionTokens,
                    CachedTokens: cacheRead,
                    ReasoningTokens: reasoningTokens,
                    LatencyMs: sw.ElapsedMilliseconds);

                return (parsed, metrics);
            }
            catch (Exception ex) when (attempt < 5 && ex is HttpRequestException or TaskCanceledException)
            {
                lastErr = ex;
                await Task.Delay(attempt * 1000, ct).ConfigureAwait(false);
            }
        }

        throw new InvalidOperationException($"Exhausted retries on {stage}/{model}", lastErr);
    }

    public void Dispose() => _http.Dispose();
}
