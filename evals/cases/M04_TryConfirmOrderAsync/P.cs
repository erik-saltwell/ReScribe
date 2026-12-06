using System;
using System.Threading;
using System.Threading.Tasks;

namespace EvalSubject;

public enum OrderStatus { Pending, Confirmed, Cancelled }
public sealed class OrderRecord { public Guid Id { get; set; } public OrderStatus Status { get; set; } }
public sealed record OrderConfirmedEvent(Guid OrderId);

public interface IOrderStore
{
    /// <summary>Returns the order with the specified ID, or <see langword="null"/> if none exists.</summary>
    Task<OrderRecord?> FindAsync(Guid orderId, CancellationToken ct);
    /// <summary>Persists changes to the given order.</summary>
    Task SaveAsync(OrderRecord order, CancellationToken ct);
}

public interface IEventBus
{
    /// <summary>Publishes the specified domain event to subscribers.</summary>
    Task PublishAsync(OrderConfirmedEvent evt, CancellationToken ct);
}

public sealed class OrderCoordinator(IOrderStore store, IEventBus bus)
{
    private async Task PersistAndNotifyAsync(OrderRecord pendingOrder, CancellationToken ct)
    {
        pendingOrder.Status = OrderStatus.Confirmed;
        await store.SaveAsync(pendingOrder, ct).ConfigureAwait(false);
        await bus.PublishAsync(new OrderConfirmedEvent(pendingOrder.Id), ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Attempts to confirm a pending order by transitioning its status to <see cref="OrderStatus.Confirmed"/>,
    /// persisting the update, and publishing an <see cref="OrderConfirmedEvent"/>.
    /// Does not save or publish if the order is missing or not in <see cref="OrderStatus.Pending"/> status.
    /// </summary>
    /// <param name="orderId">The identifier of the order to confirm.</param>
    /// <param name="cancellationToken">Forwarded to the order store and event bus operations.</param>
    /// <returns><see langword="true"/> if the order was found in <see cref="OrderStatus.Pending"/> status and confirmed; otherwise, <see langword="false"/>.</returns>
    public async Task<bool> TryConfirmOrderAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var existing = await store.FindAsync(orderId, cancellationToken).ConfigureAwait(false);
        if (existing is not { Status: OrderStatus.Pending })
            return false;

        await PersistAndNotifyAsync(existing, cancellationToken).ConfigureAwait(false);
        return true;
    }
}
