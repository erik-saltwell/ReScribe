using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Microsoft.Extensions.AI;
using ReScribe.Core.Config;
using ReScribe.Core.Llm;
using ReScribe.Core.Models;
using ReScribe.Core.Test.Config;

namespace ReScribe.Core.Test.Llm;

public sealed class LlmLayerTests
{
    private sealed class ScriptedChatClient(Func<int, IReadOnlyList<ChatMessage>, ChatResponse> handler) : IChatClient
    {
        private int _calls;
        public int Calls => _calls;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            var idx = Interlocked.Increment(ref _calls);
            return Task.FromResult(handler(idx, messages.ToList()));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<ChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;
        public void Dispose() { }
    }

    private sealed class MockHttpMessageHandler(Func<HttpRequestMessage, int, HttpResponseMessage> handler) : HttpMessageHandler
    {
        private int _calls;
        public List<(HttpRequestMessage Request, string Body)> Recorded { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is not null
                ? await request.Content.ReadAsStringAsync(cancellationToken)
                : string.Empty;
            var idx = Interlocked.Increment(ref _calls);
            Recorded.Add((request, body));
            return handler(request, idx);
        }
    }

    [Fact]
    public void ChatClientFactory_MissingProviderOrApiKey_ThrowsRS9001()
    {
        using var ws = new TempWorkspace();
        var resolverNoProvider = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, new FakeEnvironmentReader());
        var factory = new ChatClientFactory(new FakeEnvironmentReader());

        var ex1 = Assert.Throws<ConfigurationException>(() => factory.Create(resolverNoProvider));
        Assert.Equal("RS9001", ex1.DiagnosticId);

        ws.WriteFile("rescribe.toml", """
            [llm]
            provider = "anthropic"
            model = "claude-sonnet"
            """);
        var resolverNoKey = ConfigResolver.Create(ws.RootPath, CliConfigOverrides.Empty, new FakeEnvironmentReader());
        var ex2 = Assert.Throws<ConfigurationException>(() => factory.Create(resolverNoKey));
        Assert.Equal("RS9001", ex2.DiagnosticId);
        Assert.Contains("ANTHROPIC_API_KEY", ex2.Message);
    }

    [Fact]
    public async Task StructuredOutputInvoker_RetriesTransient429WithRetryAfterAnd503Backoff()
    {
        var recordedDelays = new List<TimeSpan>();
        var invoker = new StructuredOutputInvoker(
            delayAsync: (d, _) => { recordedDelays.Add(d); return Task.CompletedTask; },
            jitterRandom: () => 0.0);

        var fakeClient = new ScriptedChatClient((attempt, _) =>
        {
            if (attempt == 1)
            {
                throw new LlmFailureException("Rate limited", isTransient: true, HttpStatusCode.TooManyRequests, retryAfter: TimeSpan.FromSeconds(3));
            }

            if (attempt == 2)
            {
                throw new LlmFailureException("Service unavailable", isTransient: true, HttpStatusCode.ServiceUnavailable);
            }

            return new ChatResponse(new ChatMessage(ChatRole.Assistant, "{\"sections\":[{\"tag\":\"summary\",\"name\":null,\"content\":\"Works.\"}],\"use_inheritdoc\":false}"))
            {
                FinishReason = ChatFinishReason.Stop
            };
        });

        var result = await invoker.InvokeAsync<GenerateDocResponse>(
            fakeClient,
            [new ChatMessage(ChatRole.User, "test")],
            ResponseSchemas.GenerateDocResponseFormat,
            new StructuredInvocationOptions(MaxTransientRetries: 3, BaseBackoff: TimeSpan.FromMilliseconds(200)));

        Assert.Equal(3, fakeClient.Calls);
        Assert.Equal(2, recordedDelays.Count);
        Assert.Equal(TimeSpan.FromSeconds(3), recordedDelays[0]); // Honored Retry-After!
        Assert.Equal(TimeSpan.FromMilliseconds(400), recordedDelays[1]); // 200ms * 2^1
        Assert.Single(result.Value.Sections);
        Assert.Equal("Works.", result.Value.Sections[0].Content);
    }

    [Theory]
    [InlineData("content_filter")]
    [InlineData("length")]
    public async Task StructuredOutputInvoker_RefusalOrTruncation_ThrowsRS9003Immediately(string finishKind)
    {
        var invoker = new StructuredOutputInvoker(delayAsync: (_, _) => Task.CompletedTask);
        var reason = finishKind == "content_filter" ? ChatFinishReason.ContentFilter : ChatFinishReason.Length;

        var fakeClient = new ScriptedChatClient((_, _) =>
            new ChatResponse(new ChatMessage(ChatRole.Assistant, "partial")) { FinishReason = reason });

        var ex = await Assert.ThrowsAsync<LlmFailureException>(() =>
            invoker.InvokeAsync<GenerateDocResponse>(
                fakeClient,
                [new ChatMessage(ChatRole.User, "test")],
                ResponseSchemas.GenerateDocResponseFormat));

        Assert.Equal("RS9003", ex.DiagnosticId);
        Assert.Equal(1, fakeClient.Calls);
    }

    [Fact]
    public async Task StructuredOutputInvoker_FenceStrippedLocalJsonFallback_AndSchemaRetry()
    {
        var invoker = new StructuredOutputInvoker(delayAsync: (_, _) => Task.CompletedTask);

        // Attempt 1 returns broken JSON; Attempt 2 returns markdown-fenced JSON wrapped with prose.
        var fakeClient = new ScriptedChatClient((attempt, _) =>
        {
            var text = attempt == 1
                ? "not json at all"
                : "Here is the JSON:\n```json\n{\"claims\":[],\"proposed_edits\":[]}\n```";
            return new ChatResponse(new ChatMessage(ChatRole.Assistant, text)) { FinishReason = ChatFinishReason.Stop };
        });

        var result = await invoker.InvokeAsync<AnalyzeDocResponse>(
            fakeClient,
            [new ChatMessage(ChatRole.User, "test")],
            ResponseSchemas.AnalyzeDocResponseFormat);

        Assert.Equal(2, fakeClient.Calls);
        Assert.Empty(result.Value.Claims);
        Assert.Empty(result.Value.ProposedEdits);
    }

    [Fact]
    public async Task ProviderHttpAdapters_OpenAiFallback_AnthropicHeaders_AndGeminiHeaderAuth()
    {
        // 1. OpenAI-compatible local server rejects json_schema with 400 -> adapter falls back to json_object!
        var oaiHandler = new MockHttpMessageHandler((_, idx) =>
        {
            if (idx == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("{\"error\":\"json_schema unsupported\"}", Encoding.UTF8, "application/json")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"model":"local-qwen","choices":[{"message":{"role":"assistant","content":"{\"claims\":[],\"proposed_edits\":[]}"},"finish_reason":"stop"}]}
                    """, Encoding.UTF8, "application/json")
            };
        });
        using var oaiHttp = new HttpClient(oaiHandler);
        using var oaiClient = new OpenAiCompatibleChatClient(
            LlmProviderKind.OpenAiCompatible,
            "local-qwen",
            new Uri("http://localhost:11434/v1"),
            apiKey: null,
            TimeSpan.FromSeconds(10),
            oaiHttp);

        var oaiResp = await oaiClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, "usr")],
            new ChatOptions { ResponseFormat = ResponseSchemas.AnalyzeDocResponseFormat });

        Assert.Equal(2, oaiHandler.Recorded.Count);
        Assert.Contains("\"json_schema\"", oaiHandler.Recorded[0].Body);
        Assert.Contains("\"json_object\"", oaiHandler.Recorded[1].Body);
        Assert.Equal(ChatFinishReason.Stop, oaiResp.FinishReason);

        // 2. Anthropic adapter: verifies x-api-key header & ephemeral cache_control on system prompt.
        var antHandler = new MockHttpMessageHandler((_, _) =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"model":"claude-sonnet","stop_reason":"end_turn","content":[{"type":"text","text":"{\"claims\":[],\"proposed_edits\":[]}"}],"usage":{"input_tokens":10,"output_tokens":5}}
                    """, Encoding.UTF8, "application/json")
            });
        using var antHttp = new HttpClient(antHandler);
        using var antClient = new AnthropicChatClient("claude-sonnet", null, "ant-secret", TimeSpan.FromSeconds(10), antHttp);
        var antResp = await antClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, "rubric"), new ChatMessage(ChatRole.User, "pkt")],
            new ChatOptions { ResponseFormat = ResponseSchemas.AnalyzeDocResponseFormat });

        Assert.True(antHandler.Recorded[0].Request.Headers.TryGetValues("x-api-key", out var antKeys));
        Assert.Equal("ant-secret", Assert.Single(antKeys));
        Assert.Contains("\"ephemeral\"", antHandler.Recorded[0].Body);
        Assert.Contains("\"max_tokens\":16384", antHandler.Recorded[0].Body);
        Assert.DoesNotContain("\"temperature\"", antHandler.Recorded[0].Body);
        Assert.Equal(10, antResp.Usage?.InputTokenCount);

        // 3. Gemini adapter: verifies x-goog-api-key header (NEVER in query string!) and 429 Retry-After parsing.
        var gemHandler = new MockHttpMessageHandler((_, idx) =>
        {
            if (idx == 1)
            {
                var r429 = new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = new StringContent("rate limit")
                };
                r429.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(7));
                return r429;
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"candidates":[{"content":{"parts":[{"text":"{\"claims\":[],\"proposed_edits\":[]}"}]},"finishReason":"STOP"}]}
                    """, Encoding.UTF8, "application/json")
            };
        });
        using var gemHttp = new HttpClient(gemHandler);
        using var gemClient = new GeminiChatClient("gemini-2.5-flash", null, "gem-secret", TimeSpan.FromSeconds(10), gemHttp);

        var gemEx = await Assert.ThrowsAsync<LlmFailureException>(() =>
            gemClient.GetResponseAsync([new ChatMessage(ChatRole.User, "hi")]));
        Assert.True(gemEx.IsTransient);
        Assert.Equal(TimeSpan.FromSeconds(7), gemEx.RetryAfter);
        Assert.DoesNotContain("gem-secret", gemHandler.Recorded[0].Request.RequestUri!.ToString());
        Assert.True(gemHandler.Recorded[0].Request.Headers.TryGetValues("x-goog-api-key", out var gemKeys));
        Assert.Equal("gem-secret", Assert.Single(gemKeys));
    }

    [Fact]
    public async Task SchemaCompatibility_AndNullFieldDefense_PreventAnthropicFallbackCrash()
    {
        // 1. AnalyzeDocSchema uses `anyOf` (never combining `type: ["string", "null"]` with `enum`, which Anthropic rejects).
        var recProp = ResponseSchemas.AnalyzeDocSchemaElement
            .GetProperty("properties")
            .GetProperty("claims")
            .GetProperty("items")
            .GetProperty("properties")
            .GetProperty("recommendation");
        Assert.True(recProp.TryGetProperty("anyOf", out _));
        Assert.False(recProp.TryGetProperty("type", out _));

        // 2. Anthropic fallback appends exact JSON Schema to system blocks when native output_config returns 400.
        var antFallbackHandler = new MockHttpMessageHandler((_, idx) =>
        {
            if (idx == 1)
            {
                return new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("""{"error":{"message":"output_config unsupported"}}""")
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""
                    {"model":"claude-haiku-4-5","stop_reason":"end_turn","content":[{"type":"text","text":"{\"claims\":[],\"proposed_edits\":[]}"}]}
                    """, Encoding.UTF8, "application/json")
            };
        });
        using var antFallbackHttp = new HttpClient(antFallbackHandler);
        using var antFallbackClient = new AnthropicChatClient("claude-haiku-4-5", null, "ant-key", TimeSpan.FromSeconds(10), antFallbackHttp);
        _ = await antFallbackClient.GetResponseAsync(
            [new ChatMessage(ChatRole.System, "sys"), new ChatMessage(ChatRole.User, "usr")],
            new ChatOptions { ResponseFormat = ResponseSchemas.AnalyzeDocResponseFormat });

        Assert.Equal(2, antFallbackHandler.Recorded.Count);
        Assert.Contains("\"output_config\"", antFallbackHandler.Recorded[0].Body);
        Assert.DoesNotContain("\"output_config\"", antFallbackHandler.Recorded[1].Body);
        Assert.Contains("claim_text", antFallbackHandler.Recorded[1].Body);
        Assert.Contains("proposed_edits", antFallbackHandler.Recorded[1].Body);

        // 3. StructuredOutputInvoker rejects missing required item fields (e.g. missing `claim_text` or `tag`)
        //    and retries with schema feedback instead of leaking null keys into Layer1XmlValidator / EditGuard.
        var fake = new ScriptedChatClient((call, _) => call == 1
            ? new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                """{"claims":[{"element_id":"E0","claim":"wrong key name","evidence":"ok","judgment":"Supported"}],"proposed_edits":[{"action":"add_section","section":"param","name":"x","content":"desc","classification":"safe_additive","reason":"missing"}]}"""))
            : new ChatResponse(new ChatMessage(
                ChatRole.Assistant,
                """{"claims":[{"element_id":"E0","claim_text":"Valid claim","evidence":"ok","judgment":"Supported","observed_behavior":null,"recommendation":null}],"proposed_edits":[]}""")));

        var invoker = new StructuredOutputInvoker((_, _) => Task.CompletedTask);
        var result = await invoker.InvokeAsync<AnalyzeDocResponse>(
            fake,
            [new ChatMessage(ChatRole.User, "analyze")],
            ResponseSchemas.AnalyzeDocResponseFormat);

        Assert.Equal(2, result.Attempts);
        Assert.Single(result.Value.Claims);
        Assert.Equal("Valid claim", result.Value.Claims[0].ClaimText);

        // 4. DocSectionMatrix.TryParseSelector handles null cleanly without throwing ArgumentNullException("key").
        Assert.False(DocSectionMatrix.TryParseSelector(null, out _));
        Assert.False(DocSectionMatrix.TryParseSelector("", out _));
    }
}
