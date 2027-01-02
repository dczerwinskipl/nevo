using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.Cqrs;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Dispatching;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Strategies;
using NEvo.Messaging.Transactions;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    public static IServiceCollection AddCommands(this IServiceCollection services)
    {
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMessageHandlerFactory, CommandHandlerAdapterFactory>());
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMessageHandlerFactory, CommandWithResultHandlerAdapterFactory>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMessageProcessingStrategy, CommandProcessingStrategy>());
        services.TryAddEnumerable(ServiceDescriptor.Scoped<IMessageProcessingStrategyWithResult, CommandProcessingStrategy>());
        services.TryAddScoped<ICommandDispatcher, CommandDispatcher>();
        services.TryAddScoped<IMessageDispatchStrategyFactory<Command>, DefaultCommandDispatchStrategyFactory>();

        // Command -> Required (overridable via ConfigureCqrs); inert unless AddTransactionalMessaging() consumes contributors.
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMessageTransactionPolicyContributor, CommandTransactionPolicyContributor>());

        return services;
    }
}
