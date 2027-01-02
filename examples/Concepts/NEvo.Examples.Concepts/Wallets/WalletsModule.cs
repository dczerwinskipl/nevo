using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.Handling;
using Shop.Wallets.Domain.Services;
using Shop.Wallets.UseCases;

namespace Shop.Wallets;

public static class WalletsModule
{
    /// <summary>
    /// Registers the handler of Wallets and its domain service. The host chooses the <c>ITransferFeePolicy</c> and registers
    /// the DbContext, transactions and authorization.
    /// </summary>
    public static IServiceCollection AddWallets(this IServiceCollection services)
    {
        services.TryAddScoped<MoneyTransfer>();
        return services.Configure<MessageHandlerExtractorConfiguration>(o => o.Handlers.Add(typeof(TransferMoneyHandler)));
    }
}
