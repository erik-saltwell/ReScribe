using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using ReScribe.Core.Models;

namespace ReScribe.Core.Llm;

/// <summary>
/// Chat client that sends messages to an OpenAI-compatible chat completions endpoint and returns the first choice as a <see cref="Microsoft.Extensions.AI.ChatResponse"/>. Streaming is not supported; <see cref="GetStreamingResponseAsync"/> throws <see cref="NotSupportedException"/>. Disposes the underlying <see cref="System.Net.Http.HttpClient"/> only when the client created it.
/// </summary>
public sealed class OpenAiCompatibleChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly LlmProviderKind _provider;
    private readonly string _model;
    private readonly string _completionsUrl;
    private readonly string? _apiKey;

    /// <summary>
    /// Creates a chat client for <paramref name="provider"/> and <paramref name="model"/> that sends requests to the completions URL derived from <paramref name="endpoint"/>. Throws <see cref="InvalidOperationException"/> if <paramref name="endpoint"/> is <see langword="null"/> for any provider other than OpenAI.
    /// </summary>
    /// <param name="provider">The provider kind that determines the form of the completions URL.</param>
    /// <param name="model">
    /// The model name, or the deployment name for Azure OpenAI, included in the completions URL.
    /// </param>
    /// <param name="endpoint">
    /// The base endpoint URI. May be <see langword="null"/> only for OpenAI, which uses its public completions URL.
    /// </param>
    /// <param name="apiKey">
    /// The API key, trimmed of surrounding whitespace. <see langword="null"/>, empty, or whitespace-only values are stored as <see langword="null"/>.
    /// </param>
    /// <param name="timeout">
    /// The request timeout applied to the internally created <see cref="System.Net.Http.HttpClient"/>. Ignored when <paramref name="httpClient"/> is supplied.
    /// </param>
    /// <param name="httpClient">
    /// The HTTP client used for requests. When <see langword="null"/>, the instance creates and owns a client that is disposed with it; a supplied client is not disposed by this instance.
    /// </param>
    public OpenAiCompatibleChatClient(
        LlmProviderKind provider,
        string model,
        Uri? endpoint,
        string? apiKey,
        TimeSpan timeout,
        HttpClient? httpClient = null)
    {
        _provider = provider;
        _model = model;
        _apiKey = string.IsNullOrWhiteSpace(apiKey) ? null : apiKey.Trim();
        _completionsUrl = ResolveCompletionsUrl(provider, endpoint, model);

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
    /// Sends <paramref name="messages"/> to the configured OpenAI-compatible chat completions endpoint and returns the parsed response. If the server responds with HTTP 400 to a JSON schema request for the OpenAI-compatible provider, the request is retried once using a JSON object response format. Throws <see cref="LlmFailureException"/> if the final HTTP response is not successful.
    /// </summary>
    /// <param name="messages">The chat messages to send to the provider.</param>
    /// <param name="options">
    /// Optional request settings. A non-null <see cref="ChatOptions.ModelId"/> overrides the configured model for this request, and a <see cref="ChatResponseFormatJson"/> response format requests structured JSON output. Passing <see langword="null"/> uses the configured model and no structured output format.
    /// </param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests while the HTTP request is in progress.
    /// </param>
    /// <returns>
    /// The chat response returned by the provider, including the assistant message, model identifier, finish reason when reported, and token usage when reported.
    /// </returns>
    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = options?.ModelId ?? _model;
        var jsonFormat = options?.ResponseFormat as ChatResponseFormatJson;

        var (response, body) = await SendRequestAsync(messages, model, jsonFormat, forceJsonObjectFallback: false, cancellationToken)
            .ConfigureAwait(false);

        // Fallback for local OpenAI-compatible servers that reject strict `json_schema` with HTTP 400.
        if (response.StatusCode == HttpStatusCode.BadRequest &&
            _provider == LlmProviderKind.OpenAiCompatible &&
            jsonFormat?.Schema is not null)
        {
            response.Dispose();
            (response, body) = await SendRequestAsync(messages, model, jsonFormat, forceJsonObjectFallback: true, cancellationToken)
                .ConfigureAwait(false);
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                throw HttpChatClientHelpers.CreateHttpFailure(_provider.ToString(), response, body);
            }

            return ParseChatResponse(body, model);
        }
    }

    /// <summary>
    /// Always throws <see cref="System.NotSupportedException"/> because streaming responses are not supported; use the non-streaming completion path instead.
    /// </summary>
    /// <param name="messages">The chat messages to send. Not used because the method always throws.</param>
    /// <param name="options">The chat options for the request. Not used because the method always throws.</param>
    /// <param name="cancellationToken">
    /// The token to monitor for cancellation requests. Not used because the method always throws.
    /// </param>
    /// <returns>Never returns; the method always throws <see cref="System.NotSupportedException"/>.</returns>
    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("ReScribe uses non-streaming structured JSON completions.");

    /// <inheritdoc/>
    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(OpenAiCompatibleChatClient) ? this : null;

    /// <summary>
    /// Releases the <see cref="System.Net.Http.HttpClient"/> instance created by this client when it was not supplied externally; otherwise, leaves the supplied <see cref="System.Net.Http.HttpClient"/> undisposed.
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
        bool forceJsonObjectFallback,
        CancellationToken cancellationToken)
    {
        var msgArray = new JsonArray();
        foreach (var msg in messages)
        {
            var role = msg.Role == ChatRole.System
                ? "system"
                : msg.Role == ChatRole.Assistant
                    ? "assistant"
                    : "user";
            msgArray.Add(new JsonObject
            {
                ["role"] = role,
                ["content"] = msg.Text ?? string.Empty
            });
        }

        var payload = new JsonObject
        {
            ["model"] = model,
            ["messages"] = msgArray
        };

        if (jsonFormat is not null)
        {
            if (!forceJsonObjectFallback && jsonFormat.Schema is { } schemaElem)
            {
                payload["response_format"] = new JsonObject
                {
                    ["type"] = "json_schema",
                    ["json_schema"] = new JsonObject
                    {
                        ["name"] = jsonFormat.SchemaName ?? "rescribe_response",
                        ["strict"] = true,
                        ["schema"] = JsonNode.Parse(schemaElem.GetRawText())
                    }
                };
            }
            else
            {
                payload["response_format"] = new JsonObject { ["type"] = "json_object" };
                if (jsonFormat.Schema is { } fallbackSchema)
                {
                    msgArray.Insert(0, new JsonObject
                    {
                        ["role"] = "system",
                        ["content"] = $"Return ONLY a single raw JSON object strictly conforming to this JSON Schema (exact property names, no markdown fences):\n{fallbackSchema.GetRawText()}"
                    });
                }
            }
        }

        using var req = new HttpRequestMessage(HttpMethod.Post, _completionsUrl)
        {
            Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
        };

        if (_apiKey is not null)
        {
            if (_provider == LlmProviderKind.AzureOpenAi)
            {
                req.Headers.TryAddWithoutValidation("api-key", _apiKey);
            }
            else
            {
                req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _apiKey);
            }
        }

        var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return (resp, body);
    }

    private static ChatResponse ParseChatResponse(string body, string fallbackModel)
    {
        using var doc = JsonDocument.Parse(body);
        var root = doc.RootElement;

        var model = root.TryGetProperty("model", out var mEl) ? mEl.GetString() ?? fallbackModel : fallbackModel;
        string content = string.Empty;
        ChatFinishReason? finishReason = null;

        if (root.TryGetProperty("choices", out var choices) && choices.GetArrayLength() > 0)
        {
            var choice = choices[0];
            if (choice.TryGetProperty("message", out var msg))
            {
                if (msg.TryGetProperty("refusal", out var refEl) &&
                    refEl.ValueKind == JsonValueKind.String &&
                    !string.IsNullOrWhiteSpace(refEl.GetString()))
                {
                    finishReason = ChatFinishReason.ContentFilter;
                }

                if (msg.TryGetProperty("content", out var contentEl) && contentEl.ValueKind == JsonValueKind.String)
                {
                    content = contentEl.GetString() ?? string.Empty;
                }
            }

            if (finishReason is null &&
                choice.TryGetProperty("finish_reason", out var frEl) &&
                frEl.ValueKind == JsonValueKind.String)
            {
                finishReason = frEl.GetString() switch
                {
                    "stop" => ChatFinishReason.Stop,
                    "length" => ChatFinishReason.Length,
                    "content_filter" => ChatFinishReason.ContentFilter,
                    var other when !string.IsNullOrEmpty(other) => new ChatFinishReason(other),
                    _ => null
                };
            }
        }

        UsageDetails? usage = null;
        if (root.TryGetProperty("usage", out var uEl))
        {
            long? input = uEl.TryGetProperty("prompt_tokens", out var pt) && pt.TryGetInt64(out var pv) ? pv : null;
            long? output = uEl.TryGetProperty("completion_tokens", out var ct) && ct.TryGetInt64(out var cv) ? cv : null;
            usage = new UsageDetails
            {
                InputTokenCount = input,
                OutputTokenCount = output,
                TotalTokenCount = input.HasValue && output.HasValue ? input + output : null
            };
        }

        return new ChatResponse(new ChatMessage(ChatRole.Assistant, content))
        {
            ModelId = model,
            FinishReason = finishReason,
            Usage = usage
        };
    }

    /// <summary>
    /// Resolves the chat completions request URL for <paramref name="provider"/> from <paramref name="endpoint"/>, appending the <c>/chat/completions</c> path when it is not already present. Throws <see cref="InvalidOperationException"/> if <paramref name="provider"/> is not <see cref="ReScribe.Core.Models.LlmProviderKind.OpenAi"/> and <paramref name="endpoint"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="provider">
    /// The provider kind that determines the URL form. <see cref="ReScribe.Core.Models.LlmProviderKind.AzureOpenAi"/> builds a deployment-specific URL.
    /// </param>
    /// <param name="endpoint">
    /// The base endpoint URI, with trailing slashes ignored. When <see langword="null"/> and <paramref name="provider"/> is OpenAI, the public OpenAI completions URL is returned.
    /// </param>
    /// <param name="model">
    /// The model or deployment name. Used only for Azure OpenAI, where it is URL-escaped into the deployment path; ignored for other providers.
    /// </param>
    /// <returns>The resolved chat completions URL string.</returns>
    internal static string ResolveCompletionsUrl(LlmProviderKind provider, Uri? endpoint, string model)
    {
        if (provider == LlmProviderKind.OpenAi)
        {
            if (endpoint is null)
            {
                return "https://api.openai.com/v1/chat/completions";
            }

            var s = endpoint.ToString().TrimEnd('/');
            return s.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
                ? s
                : $"{s}/chat/completions";
        }

        if (endpoint is null)
        {
            throw new InvalidOperationException($"Provider '{provider}' requires an endpoint URI.");
        }

        var raw = endpoint.ToString().TrimEnd('/');
        if (provider == LlmProviderKind.AzureOpenAi)
        {
            if (raw.Contains("/chat/completions", StringComparison.OrdinalIgnoreCase))
            {
                return raw;
            }

            return $"{raw}/openai/deployments/{Uri.EscapeDataString(model)}/chat/completions?api-version=2024-10-21";
        }

        return raw.EndsWith("/chat/completions", StringComparison.OrdinalIgnoreCase)
            ? raw
            : $"{raw}/chat/completions";
    }
}
