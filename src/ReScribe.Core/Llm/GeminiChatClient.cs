using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

/// <summary>
/// Chat client that sends <see cref="Microsoft.Extensions.AI.ChatMessage"/> sequences to the Gemini <c>generateContent</c> REST endpoint and returns the parsed assistant reply as a non-streaming <see cref="Microsoft.Extensions.AI.ChatResponse"/>. When a JSON response format with a schema is requested and the service responds with HTTP 400, the request is retried once with the schema embedded as a system instruction instead. Streaming responses are not supported.
/// </summary>
public sealed class GeminiChatClient : IChatClient
{
    private const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _model;
    private readonly string _baseUrl;
    private readonly string _apiKey;

    /// <summary>
    /// Creates a chat client that sends requests for <paramref name="model"/> to the Gemini API, authenticated with <paramref name="apiKey"/>.
    /// </summary>
    /// <param name="model">The Gemini model identifier used in requests.</param>
    /// <param name="endpoint">
    /// The base URI for the API. If <see langword="null"/>, the default Gemini v1beta endpoint is used. Trailing slashes are removed.
    /// </param>
    /// <param name="apiKey">The API key used for authentication. Leading and trailing whitespace is removed.</param>
    /// <param name="timeout">
    /// The request timeout applied to the internally created HTTP client. Ignored when <paramref name="httpClient"/> is provided.
    /// </param>
    /// <param name="httpClient">
    /// The HTTP client used to send requests. If <see langword="null"/>, an internal client is created with <paramref name="timeout"/>.
    /// </param>
    public GeminiChatClient(
        string model,
        Uri? endpoint,
        string apiKey,
        TimeSpan timeout,
        HttpClient? httpClient = null)
    {
        _model = model;
        _apiKey = apiKey.Trim();
        _baseUrl = endpoint is null ? DefaultBaseUrl : endpoint.ToString().TrimEnd('/');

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
    /// Sends <paramref name="messages"/> to the Gemini generateContent endpoint and returns the parsed chat response. Throws <see cref="ReScribe.Core.Llm.LlmFailureException"/> if the final HTTP response is not successful.
    /// </summary>
    /// <param name="messages">
    /// The chat messages to send. System messages become system instructions, assistant messages are sent with the model role, and all other messages are sent as user content.
    /// </param>
    /// <param name="options">
    /// Optional request settings. <see cref="Microsoft.Extensions.AI.ChatOptions.ModelId"/> overrides the configured model when set. If the response format is a JSON format with a schema and the first request returns HTTP 400, the request is resent once with the schema supplied as a system instruction instead of a structured response schema.
    /// </param>
    /// <param name="cancellationToken">The token used to cancel the HTTP send and response body read.</param>
    /// <returns>
    /// The assistant response containing the generated text, the model ID, the finish reason when reported, and the usage details when reported.
    /// </returns>
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = options?.ModelId ?? _model;
        var jsonFormat = options?.ResponseFormat as ChatResponseFormatJson;

        var (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeJsonSchema: true, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.BadRequest && jsonFormat?.Schema is not null)
        {
            response.Dispose();
            (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeJsonSchema: false, cancellationToken)
                .ConfigureAwait(false);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw HttpChatClientHelpers.CreateHttpFailure("Gemini", response, body);
            }

            return ParseResponse(body, model);
        }
    }

    /// <summary>
    /// Always throws <see cref="System.NotSupportedException"/> because streaming responses are not supported; <see cref="GeminiChatClient"/> only produces non-streaming structured JSON completions.
    /// </summary>
    /// <param name="messages">
    /// The sequence of chat messages to send. Not used because the method throws before any request is made.
    /// </param>
    /// <param name="options">
    /// The chat options for the request. Not used because the method throws before any request is made.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. Not used because the method throws before any request is made.
    /// </param>
    /// <returns>Never returns a value; the method always throws <see cref="System.NotSupportedException"/>.</returns>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("ReScribe uses non-streaming structured JSON completions.");

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(GeminiChatClient) ? this : null;

    /// <summary>
    /// Releases the <see cref="HttpClient"/> created by this instance when it was not supplied by the caller; otherwise leaves the caller-provided client undisposed.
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
        bool includeJsonSchema,
        CancellationToken cancellationToken)
    {
        var systemParts = new JsonArray();
        var contents = new JsonArray();

        foreach (var msg in messages)
        {
            if (msg.Role == ChatRole.System)
            {
                systemParts.Add(new JsonObject { ["text"] = msg.Text ?? string.Empty });
            }
            else
            {
                contents.Add(new JsonObject
                {
                    ["role"] = msg.Role == ChatRole.Assistant ? "model" : "user",
                    ["parts"] = new JsonArray { new JsonObject { ["text"] = msg.Text ?? string.Empty } }
                });
            }
        }

        var genConfig = new JsonObject
        {
            ["temperature"] = 0.0
        };

        if (jsonFormat is not null)
        {
            genConfig["responseMimeType"] = "application/json";
            if (includeJsonSchema && jsonFormat.Schema is { } schemaElem)
            {
                genConfig["responseJsonSchema"] = JsonNode.Parse(schemaElem.GetRawText());
            }
            else if (!includeJsonSchema && jsonFormat.Schema is { } fallbackSchema)
            {
                systemParts.Add(new JsonObject
                {
                    ["text"] = $"Return ONLY a single raw JSON object strictly conforming to this JSON Schema (exact property names, no markdown fences):\n{fallbackSchema.GetRawText()}"
                });
            }
        }

        var payload = new JsonObject
        {
            ["contents"] = contents,
            ["generationConfig"] = genConfig
        };

        if (systemParts.Count > 0)
        {
            payload["systemInstruction"] = new JsonObject { ["parts"] = systemParts };
        }

        var url = _baseUrl.Contains(":generateContent", StringComparison.OrdinalIgnoreCase)
            ? _baseUrl
            : $"{_baseUrl}/models/{Uri.EscapeDataString(model)}:generateContent";

        using var req = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };
        req.Headers.TryAddWithoutValidation("x-goog-api-key", _apiKey);

        var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return (resp, body);
    }

    private static ChatResponse ParseResponse(string body, string model)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var textSb = new StringBuilder();
        ChatFinishReason? finishReason = null;

        if (root.TryGetProperty("candidates", out var candidates) && candidates.GetArrayLength() > 0)
        {
            var cand = candidates[0];
            if (cand.TryGetProperty("content", out var content) &&
                content.TryGetProperty("parts", out var parts) &&
                parts.ValueKind == JsonValueKind.Array)
            {
                foreach (var p in parts.EnumerateArray())
                {
                    if (p.TryGetProperty("text", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                    {
                        textSb.Append(tEl.GetString());
                    }
                }
            }

            if (cand.TryGetProperty("finishReason", out var frEl) && frEl.ValueKind == JsonValueKind.String)
            {
                finishReason = frEl.GetString() switch
                {
                    "STOP" => ChatFinishReason.Stop,
                    "MAX_TOKENS" => ChatFinishReason.Length,
                    "SAFETY" or "RECITATION" or "PROHIBITED_CONTENT" or "BLOCKLIST" => ChatFinishReason.ContentFilter,
                    var other when !string.IsNullOrEmpty(other) => new ChatFinishReason(other),
                    _ => null
                };
            }
        }
        else if (root.TryGetProperty("promptFeedback", out var pf) &&
                 pf.TryGetProperty("blockReason", out _))
        {
            finishReason = ChatFinishReason.ContentFilter;
        }

        UsageDetails? usage = null;
        if (root.TryGetProperty("usageMetadata", out var uEl))
        {
            long? input = uEl.TryGetProperty("promptTokenCount", out var pt) && pt.TryGetInt64(out var pv) ? pv : null;
            long? output = uEl.TryGetProperty("candidatesTokenCount", out var ct) && ct.TryGetInt64(out var cv) ? cv : null;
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
