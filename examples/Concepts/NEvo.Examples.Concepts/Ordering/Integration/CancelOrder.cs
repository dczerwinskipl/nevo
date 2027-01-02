using Microsoft.Extensions.DependencyInjection;
using Shop.Ordering.Contracts;
using Shop.Ordering.Domain;

namespace Shop.Ordering.Integration;

internal static class CancelOrder
{
    // Two independent mappings of one event. The second needs the lines, which the event does not carry.
    public static IServiceCollection AddCancelOrder(this IServiceCollection services) => services
        .AddIntegrationEventMapping<Order, OrderCancelled, OrderWasCancelled>(e => new(e.Order))
        .AddIntegrationEventMapping<Order, OrderCancelled, GoodsReleased>(
            (order, e) => new(e.Order, [.. order.Lines.Select(line => new OrderLineDto(line.Product, line.Quantity))]));
}
