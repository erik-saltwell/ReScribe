using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

/// <summary>
/// Sends chat requests to the Anthropic Messages API and returns the parsed assistant response. Uses <paramref name="model"/>-independent per-request model selection via <see cref="Microsoft.Extensions.AI.ChatOptions.ModelId"/> when provided, and supports JSON schema-constrained output with a fallback that embeds the schema in the system prompt when native constrained decoding is rejected. Streaming is not supported and throws <see cref="NotSupportedException"/>.
/// </summary>
public sealed class AnthropicChatClient : IChatClient
{
    private const string DefaultEndpoint = "https://api.anthropic.com/v1/messages";
    private const string AnthropicVersion = "2023-06-01";
    private const int DefaultMaxTokens = 16384;
    private const int LegacyFallbackMaxTokens = 4096;

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _model;
    private readonly string _messagesUrl;
    private readonly string _apiKey;

    /// <summary>
    /// Creates a chat client that posts to the Anthropic Messages API using <paramref name="model"/> and the trimmed <paramref name="apiKey"/>. The request URL is derived from <paramref name="endpoint"/>, defaulting to the public Anthropic messages endpoint when it is <see langword="null"/>.
    /// </summary>
    /// <param name="model">The model identifier sent with each request.</param>
    /// <param name="endpoint">
    /// The base endpoint or full messages URL; a value not already ending in <c>/messages</c> has <c>/v1/messages</c> appended, and <see langword="null"/> selects the default Anthropic endpoint.
    /// </param>
    /// <param name="apiKey">The API key, with leading and trailing whitespace removed.</param>
    /// <param name="timeout">
    /// The request timeout applied only when <paramref name="httpClient"/> is <see langword="null"/> and an internal client is created.
    /// </param>
    /// <param name="httpClient">
    /// An optional HTTP client to use for requests; when <see langword="null"/>, the client creates and owns its own instance.
    /// </param>
    public AnthropicChatClient(
        string model,
        Uri? endpoint,
        string apiKey,
        TimeSpan timeout,
        HttpClient? httpClient = null)
    {
        _model = model;
        _apiKey = apiKey.Trim();
        _messagesUrl = endpoint is null
            ? DefaultEndpoint
            : endpoint.ToString().TrimEnd('/').EndsWith("/messages", StringComparison.OrdinalIgnoreCase)
                ? endpoint.ToString().TrimEnd('/')
                : endpoint.ToString().TrimEnd('/') + "/v1/messages";

        if (httpClient is not null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient { Timeout = timeout };
            _ownsHttpClient = true;
        }
    }

    /// <summary>
    /// Sends <paramref name="messages"/> to the Anthropic Messages API and returns the parsed assistant reply. If the first request fails with HTTP 400 and mentions max_tokens, it is resent with the max token limit reduced to 4096; if it still fails with HTTP 400 while a JSON schema is requested, it is resent without native structured output. Throws <see cref="LlmFailureException"/> for any non-success response after these attempts.
    /// </summary>
    /// <param name="messages">
    /// The chat messages to send. System messages are sent as system content, and all other messages are sent as conversation turns.
    /// </param>
    /// <param name="options">
    /// Optional request settings. <c>ModelId</c> overrides the configured model, <c>MaxOutputTokens</c> sets the positive token limit (otherwise 16384 is used), and a JSON <c>ResponseFormat</c> with a schema requests schema-constrained output.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the HTTP requests.</param>
    /// <returns>
    /// The parsed chat response containing the assistant text, model identifier, finish reason, and token usage when reported by the provider.
    /// </returns>
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = options?.ModelId ?? _model;
        var jsonFormat = options?.ResponseFormat as ChatResponseFormatJson;
        var maxTokens = options?.MaxOutputTokens is > 0 ? options.MaxOutputTokens.Value : DefaultMaxTokens;
        var includeOutputConfig = jsonFormat?.Schema is not null;

        var (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeOutputConfig, maxTokens, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.BadRequest &&
            maxTokens > LegacyFallbackMaxTokens &&
            body.Contains("max_tokens", StringComparison.OrdinalIgnoreCase))
        {
            response.Dispose();
            maxTokens = LegacyFallbackMaxTokens;
            (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeOutputConfig, maxTokens, cancellationToken)
                .ConfigureAwait(false);
        }

        if (response.StatusCode == HttpStatusCode.BadRequest && includeOutputConfig)
        {
            response.Dispose();
            includeOutputConfig = false;
            (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeOutputConfig, maxTokens, cancellationToken)
                .ConfigureAwait(false);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw HttpChatClientHelpers.CreateHttpFailure("Anthropic", response, body);
            }

            return ParseResponse(body, model);
        }
    }

    /// <summary>
    /// Always throws <see cref="System.NotSupportedException"/> because streaming responses are not supported; use the non-streaming completion method instead.
    /// </summary>
    /// <param name="messages">The chat messages to send. Not used because the call always throws.</param>
    /// <param name="options">The chat options for the request. Not used because the call always throws.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. Not used because the call always throws.
    /// </param>
    /// <returns>Never returns; the method always throws <see cref="System.NotSupportedException"/>.</returns>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("ReScribe uses non-streaming structured JSON completions.");

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(AnthropicChatClient) ? this : null;

    /// <summary>
    /// Releases the <see cref="System.Net.Http.HttpClient"/> created by this instance when it was not supplied by the caller; otherwise leaves the supplied client undisposed.
    /// </summary>
    public void Dispose()
    {
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }

    private async Task<(HttpResponseMessage Response, string Body)> SendRequestAsync(
        IEnumerable<ChatMessage> messages,
        string model,
        ChatResponseFormatJson? jsonFormat,
        bool includeOutputConfig,
        int maxTokens,
        CancellationToken cancellationToken)
    {
        var systemBlocks = new JsonArray();
        var conversation = new JsonArray();

        foreach (var msg in messages)
        {
            if (msg.Role == ChatRole.System)
            {
                systemBlocks.Add(new JsonObject
                {
                    ["type"] = "text",
                    ["text"] = msg.Text ?? string.Empty,
                    ["cache_control"] = new JsonObject { ["type"] = "ephemeral" }
                });
            }
            else
            {
                conversation.Add(new JsonObject
                {
                    ["role"] = msg.Role == ChatRole.Assistant ? "assistant" : "user",
                    ["content"] = msg.Text ?? string.Empty
                });
            }
        }

        var payload = new JsonObject
        {
            ["model"] = model,
            ["max_tokens"] = maxTokens,
            ["messages"] = conversation
        };

        if (systemBlocks.Count > 0)
        {
            payload["system"] = systemBlocks;
        }

        if (includeOutputConfig && jsonFormat?.Schema is { } schemaElem)
        {
            payload["output_config"] = new JsonObject
            {
                ["format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["schema"] = JsonNode.Parse(schemaElem.GetRawText())
                }
            };
        }
        else if (!includeOutputConfig && jsonFormat?.Schema is { } fallbackSchema)
        {
            // When falling back without native constrained decoding, append the exact JSON schema
            // so the model knows every required property name and type.
            systemBlocks.Add(new JsonObject
            {
                ["type"] = "text",
                ["text"] = $"Return ONLY a single raw JSON object strictly conforming to this JSON Schema (exact property names, no markdown fences):\n{fallbackSchema.GetRawText()}"
            });
            payload["system"] = systemBlocks;
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, _messagesUrl)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("x-api-key", _apiKey);
        req.Headers.TryAddWithoutValidation("anthropic-version", AnthropicVersion);

        var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return (resp, body);
    }

    private static ChatResponse ParseResponse(string body, string fallbackModel)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var model = root.TryGetProperty("model", out var mEl) ? mEl.GetString() ?? fallbackModel : fallbackModel;
        var textSb = new StringBuilder();
        if (root.TryGetProperty("content", out var contentArr) && contentArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var block in contentArr.EnumerateArray())
            {
                if (block.TryGetProperty("type", out var tEl) &&
                    tEl.GetString() == "text" &&
                    block.TryGetProperty("text", out var txtEl))
                {
                    textSb.Append(txtEl.GetString());
                }
            }
        }

        ChatFinishReason? finishReason = null;
        if (root.TryGetProperty("stop_reason", out var srEl) && srEl.ValueKind == JsonValueKind.String)
        {
            finishReason = srEl.GetString() switch
            {
                "end_turn" or "stop_sequence" => ChatFinishReason.Stop,
                "max_tokens" => ChatFinishReason.Length,
                "refusal" => ChatFinishReason.ContentFilter,
                var other when !string.IsNullOrEmpty(other) => new ChatFinishReason(other),
                _ => null
            };
        }

        UsageDetails? usage = null;
        if (root.TryGetProperty("usage", out var uEl))
        {
            long? input = uEl.TryGetProperty("input_tokens", out var it) && it.TryGetInt64(out var iv) ? iv : null;
            long? output = uEl.TryGetProperty("output_tokens", out var ot) && ot.TryGetInt64(out var ov) ? ov : null;
            usage = new UsageDetails
            {
                InputTokenCount = input,
                OutputTokenCount = output,
                TotalTokenCount = input.HasValue && output.HasValue ? input + output : null
            };
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, textSb.ToString()))
        {
            ModelId = model,
            FinishReason = finishReason,
            Usage = usage
        };
    }
}
