using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Ddd;
using Shop.Refunds.Contracts;
using Shop.Refunds.Domain;

namespace Shop.Refunds.Integration;

/// <summary>What other modules hear of a refund.</summary>
internal static class RefundsIntegrationEvents
{
    public static IServiceCollection AddRefundsIntegrationEvents(this IServiceCollection services) => services
        .AddIntegrationEventMapping<RefundOrder, RefundApproved, RefundWasApproved>(e => new(e.ShopId, e.OrderId, e.Amount));
}
