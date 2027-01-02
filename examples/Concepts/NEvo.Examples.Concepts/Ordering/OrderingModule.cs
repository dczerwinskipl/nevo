using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Ddd;
using Shop.Ordering.Integration;

namespace Shop.Ordering;

public static class OrderingModule
{
    /// <summary>The whole domain. The host calls only this; each slice registers what it announces.</summary>
    public static IServiceCollection AddOrdering(this IServiceCollection services) => services
        .AddDomainEvents()
        .AddPlaceOrder()
        .AddCancelOrder()
        .AddChangeOrder()
        .AddMoveStock();
}
