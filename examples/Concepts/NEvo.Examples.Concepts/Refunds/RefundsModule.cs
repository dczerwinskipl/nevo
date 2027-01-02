using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Handling;
using Shop.Refunds.Integration;
using Shop.Refunds.Persistence;
using Shop.Refunds.UseCases;

namespace Shop.Refunds;

public static class RefundsModule
{
    /// <summary>
    /// Registers the handlers of Refunds and what it announces. The host registers <see cref="RefundsDbContext"/> with
    /// <c>AddTransactionalDbContext</c>, messaging, repeatable operations, authorization and audit.
    /// </summary>
    public static IServiceCollection AddRefunds(this IServiceCollection services)
    {
        services.AddDomainEvents();
        services.AddDomainEventCheck<RefundsDbContext>();
        services.AddRefundsIntegrationEvents();

        return services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(ApproveRefundHandler));
            o.Handlers.Add(typeof(RenameShopHandler));
        });
    }
}
