using Microsoft.Extensions.DependencyInjection;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using Shop.Ordering.Contracts;
using Shop.Ordering.Domain;

namespace Shop.Ordering.Integration;

/// <summary>
/// Several products removed in one dispatch are one change for the warehouse. It needs the lines that are left, which the
/// events do not carry, so the mapper asks for the aggregate too.
/// </summary>
internal sealed class ChangedOrderMapper : IAggregateIntegrationEventMapper<Order>
{
    public IEnumerable<Event> Map(Order order, IReadOnlyList<IDomainEvent> raised)
    {
        // OrderWasChanged tells the warehouse what to pack, and nobody packs a cancelled order.
        if (!order.IsCancelled && raised.OfType<ProductRemoved>().Any())
        {
            yield return new OrderWasChanged(order.Id, [.. order.Lines.Select(line => new OrderLineDto(line.Product, line.Quantity))]);
        }
    }
}

internal static class ChangeOrder
{
    public static IServiceCollection AddChangeOrder(this IServiceCollection services) => services
        .AddAggregateIntegrationEventMapper<Order, ChangedOrderMapper>();
}
