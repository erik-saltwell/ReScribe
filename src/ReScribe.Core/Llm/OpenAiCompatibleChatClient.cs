using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;
using ReScribe.Core.Models;

namespace ReScribe.Core.Llm;

/// <summary>
/// Lightweight <see cref="IChatClient"/> adapter for OpenAI, Azure OpenAI, and OpenAI-compatible
/// local/cloud endpoints (Ollama, vLLM, LM Studio, OpenRouter).
/// </summary>
public sealed class OpenAiCompatibleChatClient : IChatClient
{
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly LlmProviderKind _provider;
    private readonly string _model;
    private readonly string _completionsUrl;
    private readonly string? _apiKey;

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

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("ReScribe uses non-streaming structured JSON completions.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(OpenAiCompatibleChatClient) ? this : null;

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
