using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Messaging.Context;
using NEvo.Messaging.Dispatching;
using NEvo.Messaging.Dispatching.Internal;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Handling.Strategies;
using NEvo.Messaging.Operations;
using NEvo.Messaging.Publish;
using NEvo.Messaging.Publishing.Internal;
using NEvo.Messaging.Transporting;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    public static IServiceCollection AddMessages(this IServiceCollection services)
    {
        // TODO: check scopes
        services.TryAddSingleton<IMessageHandlerProvider, MessageHandlerExtractor>();
        services.TryAddSingleton<IMessageHandlerRegistry, MessageHandlerRegistry>();
        services.TryAddSingleton<IMessageContextAccessor, MessageContextAccessor>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<NEvo.Transactions.Engine.IAmbientScopeBinder, NEvo.Messaging.Transactions.MessageContextScopeBinder>());
        services.TryAddSingleton<IInboundHeaderPolicy, AdmitAllInboundHeaderPolicy>();

        // default middlesares
        services.AddMessageProcessingMiddleware<CorrelationIdMessageProcessingMiddleware>(MessageProcessingStage.Context);
        services.AddMessageProcessingMiddleware<CausationIdMessageProcessingMiddleware>(MessageProcessingStage.Context + 10);
        // TOOD: optional?
        services.AddMessageProcessingMiddleware<TelemetryMessageProcessingMiddleware>(MessageProcessingStage.Observability + 10);
        services.AddMessageProcessingHandlerMiddleware<TelemetryMessageProcessingMiddleware>(MessageProcessingHandlerStage.Observability);

        // processing
        services.AddScoped<IMessageProcessingStrategyFactory, MessageProcessingStrategyFactory>();
        services.AddScoped<IMessageProcessor, MessageProcessor>();
        services.AddScoped<IMessageContextProvider, MessageContextProvider>();

        // dispatch
        services.AddScoped<IMessageDispatchStrategy, InternalSyncProcessDispatchStrategy>();
        services.AddScoped<IInternalMessageDispatchStrategy, InternalSyncProcessDispatchStrategy>();

        // publish
        services.AddScoped<IMessagePublishStrategy, InternalSyncProcessPublishStrategy>();
        services.AddScoped<IInternalMessagePublishStrategy, InternalSyncProcessPublishStrategy>();

        // transport
        services.AddSingleton<IMessageEnvelopeMapper, MessageEnvelopeMapper>();
        services.AddSingleton<IMessageSerializer, DefaultMessageSerializer>();
        services.AddSingleton<IMessageTypeMapper, DefaultMessageTypeMapper>();

        // startup check: IRepeatableMessage handlers require AddOperations()
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<RepeatableMessageRegistrationValidation>, RepeatableMessageStartupValidator>());
        services.AddOptions<RepeatableMessageRegistrationValidation>().ValidateOnStart();

        return services;
    }

    /// <summary>Registers a message-level middleware.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="order">Pipeline position, see <see cref="MessageProcessingStage"/>; lower values run further out.</param>
    public static IServiceCollection AddMessageProcessingMiddleware<TMiddleware>(this IServiceCollection services, int order = MessageProcessingStage.Custom) where TMiddleware : class, IMessageProcessingMiddleware
    {
        // TODO: different scopes?
        services.TryAddScoped<TMiddleware>();
        services.AddScoped(sp => new MessageProcessingMiddlewareConfig(sp.GetRequiredService<TMiddleware>(), order: order));

        return services;
    }

    /// <summary>Registers a handler-level middleware.</summary>
    /// <param name="services">The service collection.</param>
    /// <param name="order">Pipeline position, see <see cref="MessageProcessingHandlerStage"/>; lower values run further out.</param>
    public static IServiceCollection AddMessageProcessingHandlerMiddleware<TMiddleware>(this IServiceCollection services, int order = MessageProcessingHandlerStage.Custom) where TMiddleware : class, IMessageProcessingHandlerMiddleware
    {
        // TODO: different scopes?
        services.TryAddScoped<TMiddleware>();
        services.AddScoped(sp => new MessageProcessingHandlerMiddlewareConfig(sp.GetRequiredService<TMiddleware>(), order: order));

        return services;
    }
}
