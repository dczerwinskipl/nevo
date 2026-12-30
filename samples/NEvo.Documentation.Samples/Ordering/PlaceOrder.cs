using Microsoft.Extensions.DependencyInjection;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;

namespace Shop.Ordering;

/// <summary>For the warehouse: a complete order to pack.</summary>
public sealed record OrderWasPlaced(Guid OrderId, Guid CustomerId, IReadOnlyList<OrderLine> Lines) : Event;

/// <summary>A header with its lines: the warehouse can pack only a complete order, so it gets one event and not one per line.</summary>
internal sealed class OrderWithLinesMapper : IIntegrationEventMapper<Order>
{
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
    {
        var lines = raised.OfType<LineAdded>().Select(line => new OrderLine(line.Product, line.Quantity)).ToList();
        foreach (var placed in raised.OfType<OrderPlaced>())
        {
            yield return new OrderWasPlaced(placed.Order, placed.Customer, lines);
        }
    }
}

internal static class PlaceOrder
{
    public static IServiceCollection AddPlaceOrder(this IServiceCollection services) => services
        .AddIntegrationEventMapper<Order, OrderWithLinesMapper>();
}
