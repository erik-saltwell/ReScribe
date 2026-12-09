using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace ReScribe.Core.Llm;

/// <summary>
/// Lightweight <see cref="IChatClient"/> adapter for Anthropic Messages API (<c>/v1/messages</c>)
/// with ephemeral prompt-prefix caching on the static leading system prompt.
/// </summary>
public sealed class AnthropicChatClient : IChatClient
{
    private const string DefaultEndpoint = "https://api.anthropic.com/v1/messages";
    private const string AnthropicVersion = "2023-06-01";

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly string _model;
    private readonly string _messagesUrl;
    private readonly string _apiKey;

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

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = options?.ModelId ?? _model;
        var jsonFormat = options?.ResponseFormat as ChatResponseFormatJson;

        var (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeOutputConfig: true, cancellationToken)
            .ConfigureAwait(false);

        if (response.StatusCode == HttpStatusCode.BadRequest && jsonFormat?.Schema is not null)
        {
            response.Dispose();
            (response, body) = await SendRequestAsync(messages, model, jsonFormat, includeOutputConfig: false, cancellationToken)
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

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("ReScribe uses non-streaming structured JSON completions.");

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(AnthropicChatClient) ? this : null;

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
            ["max_tokens"] = 4096,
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
