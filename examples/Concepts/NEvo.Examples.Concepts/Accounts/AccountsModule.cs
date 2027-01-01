using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Handling;
using Shop.Accounts.Integration;

namespace Shop.Accounts;

public static class AccountsModule
{
    /// <summary>Registers the handlers of Accounts. The host registers the DbContext of Accounts.</summary>
    public static IServiceCollection AddAccounts(this IServiceCollection services) =>
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
            o.Handlers.Add(typeof(RefundWasApprovedHandler)));
}
