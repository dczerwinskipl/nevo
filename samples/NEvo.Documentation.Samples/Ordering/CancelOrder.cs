using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Events;

namespace Shop.Ordering;

/// <summary>For everyone: the order is off.</summary>
public sealed record OrderWasCancelled(Guid OrderId) : Event;

/// <summary>For the warehouse: these goods can go back on the shelf.</summary>
public sealed record GoodsReleased(Guid OrderId, IReadOnlyList<OrderLine> Lines) : Event;

internal static class CancelOrder
{
    // Two independent mappings of one event. The second needs the lines, which the event does not carry.
    public static IServiceCollection AddCancelOrder(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Order, OrderCancelled, OrderWasCancelled>(e => new(e.Order))
        .AddIntegrationEventMapping<Order, OrderCancelled, GoodsReleased>((order, e) => new(e.Order, [.. order.Lines]));
}
