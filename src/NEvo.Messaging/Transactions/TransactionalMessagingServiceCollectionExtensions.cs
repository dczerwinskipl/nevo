using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Transactions;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers policy-driven transactional messaging: <see cref="TransactionalMessagingOptions"/> (as a singleton instance),
    /// the policy resolver, <see cref="TransactionMessageProcessingMiddleware"/> at <see cref="MessageProcessingStage.Transaction"/>
    /// and <see cref="TransactionHandlerMiddleware"/> at <see cref="MessageProcessingHandlerStage.Transaction"/>.
    /// An <see cref="ITransactionProvider"/> must be registered separately (e.g. by an Entity Framework adapter).
    /// Calling it again only applies <paramref name="configure"/> to the same options instance.
    /// </summary>
    public static IServiceCollection AddTransactionalMessaging(this IServiceCollection services, Action<TransactionalMessagingOptions>? configure = null)
    {
        var options = services.FirstOrDefault(d => d.ServiceType == typeof(TransactionalMessagingOptions))?.ImplementationInstance as TransactionalMessagingOptions;
        if (options is null)
        {
            options = new TransactionalMessagingOptions();
            services.AddSingleton(options);
        }
        configure?.Invoke(options);

        if (services.Any(d => d.ServiceType == typeof(TransactionalMessagingMarker)))
        {
            return services;
        }

        services.AddSingleton(new TransactionalMessagingMarker());
        services.TryAddSingleton(sp => new TransactionPolicyResolver(
            sp.GetRequiredService<TransactionalMessagingOptions>(),
            sp.GetServices<IMessageTransactionPolicyContributor>()));
        services.TryAddScoped<IMessagePipelineExecutor, MessagePipelineExecutor>();
        services.TryAddScoped<IMessageHandlerPipelineExecutor, MessageHandlerPipelineExecutor>();

        services.TryAddScoped(sp => new TransactionMessageProcessingMiddleware(
            sp.GetRequiredService<TransactionPolicyResolver>(),
            sp.GetRequiredService<IMessageHandlerRegistry>(),
            sp.GetRequiredService<IMessageContextAccessor>(),
            sp,
            sp.GetService<EventProcessingOptions>()));
        services.TryAddScoped(sp => new TransactionHandlerMiddleware(
            sp.GetRequiredService<TransactionPolicyResolver>(),
            sp.GetRequiredService<TransactionalMessagingOptions>(),
            sp.GetRequiredService<IMessageContextAccessor>(),
            sp,
            sp.GetService<EventProcessingOptions>()));

        services.TryAddScoped(sp => new TransactionRetryMessageProcessingMiddleware(
            sp.GetRequiredService<TransactionMessageProcessingMiddleware>(),
            sp.GetRequiredService<IMessageContextAccessor>(),
            sp.GetRequiredService<TransactionalMessagingOptions>()));
        services.AddMessageProcessingMiddleware<TransactionRetryMessageProcessingMiddleware>(MessageProcessingStage.TransactionRetry);
        services.AddMessageProcessingMiddleware<TransactionMessageProcessingMiddleware>(MessageProcessingStage.Transaction);
        services.AddMessageProcessingHandlerMiddleware<TransactionHandlerMiddleware>(MessageProcessingHandlerStage.Transaction);

        return services;
    }
}
