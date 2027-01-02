using Microsoft.Extensions.DependencyInjection;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using Shop.Ordering.Contracts;
using Shop.Ordering.Domain;

namespace Shop.Ordering.Integration;

/// <summary>Twenty moves in one delivery are one change for others, so that they do not calculate twenty times.</summary>
internal sealed class StockSummaryMapper : IIntegrationEventMapper<Product>
{
    // It sees one dispatch: moves that are dispatched separately are announced separately.
    public IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised)
    {
        var moves = raised.OfType<StockMoved>().ToList();
        if (moves.Count > 0)
        {
            var last = moves[^1];
            yield return new StockLevelChanged(last.Product, moves.Sum(move => move.Quantity), last.NewLevel);
        }
    }
}

internal static class MoveStock
{
    public static IServiceCollection AddMoveStock(this IServiceCollection services) => services
        .AddIntegrationEventMapper<Product, StockSummaryMapper>();
}
