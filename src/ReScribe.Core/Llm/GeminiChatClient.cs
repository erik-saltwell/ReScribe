using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

/// <summary>
/// Lightweight <see cref="IChatClient"/> adapter for Google Gemini REST API
/// (<c>v1beta/models/{model}:generateContent</c>) using <c>x-goog-api-key</c> header auth
/// (never exposing keys in URLs).
/// </summary>
public sealed class GeminiChatClient : IChatClient
{
    private const string DefaultBaseUrl = "https://generativelanguage.googleapis.com/v1beta";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _model;
    private readonly string _baseUrl;
    private readonly string _apiKey;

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

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("ReScribe uses non-streaming structured JSON completions.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(GeminiChatClient) ? this : null;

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
