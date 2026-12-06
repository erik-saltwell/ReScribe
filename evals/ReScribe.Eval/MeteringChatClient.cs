using System.Diagnostics;
using Microsoft.Extensions.AI;
using ReScribe.Eval.Models;

namespace ReScribe.Eval;

/// <summary>
/// Thread-safe per-scope decorator over <see cref="IChatClient"/> that measures exact LLM call counts,
/// prompt/completion tokens, and wall latency without modifying production <see cref="ReScribe.Core"/>.
/// </summary>
public sealed class MeteringChatClient : IChatClient
{
    private readonly IChatClient _inner;
    private int _calls;
    private long _inputTokens;
    private long _outputTokens;
    private long _latencyMs;

    public MeteringChatClient(IChatClient inner)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
    }

    public async Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        var response = await _inner.GetResponseAsync(messages, options, cancellationToken).ConfigureAwait(false);
        sw.Stop();

        Interlocked.Increment(ref _calls);
        Interlocked.Add(ref _latencyMs, sw.ElapsedMilliseconds);
        if (response.Usage?.InputTokenCount is { } inTok)
        {
            Interlocked.Add(ref _inputTokens, inTok);
        }

        if (response.Usage?.OutputTokenCount is { } outTok)
        {
            Interlocked.Add(ref _outputTokens, outTok);
        }

        return response;
    }

    public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages,
        ChatOptions? options = null,
        CancellationToken cancellationToken = default) =>
        _inner.GetStreamingResponseAsync(messages, options, cancellationToken);

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceType == typeof(MeteringChatClient) ? this : _inner.GetService(serviceType, serviceKey);

    public CallTelemetry Snapshot() =>
        new(
            Volatile.Read(ref _calls),
            Volatile.Read(ref _inputTokens),
            Volatile.Read(ref _outputTokens),
            Volatile.Read(ref _latencyMs));

    public void Dispose()
    {
        // Does not dispose shared inner client.
    }
}
