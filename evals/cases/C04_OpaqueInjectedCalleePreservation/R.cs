using System;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

public sealed record WebhookPayload(string EventType, string BodyJson);

// Opaque injected dependency (undocumented interface, no body in repo)
public interface IWebhookQueue
{
    Task EnqueueAsync(WebhookPayload payload, CancellationToken cancellationToken);
}

public sealed class WebhookPublisher(IWebhookQueue queue)
{
    /// <summary>
    /// Enqueues <paramref name="payload"/> for outbound webhook dispatch.
    /// Payloads are delivered at-least-once with HMAC-SHA256 signing by the webhook queue.
    /// Throws <see cref="ArgumentNullException"/> if <paramref name="payload"/> is <see langword="null"/>.
    /// </summary>
    /// <param name="payload">The webhook event payload to enqueue.</param>
    /// <param name="cancellationToken">Forwarded to the webhook queue.</param>
    public Task EnqueueWebhookAsync(WebhookPayload payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        return queue.EnqueueAsync(payload, cancellationToken);
    }
}
