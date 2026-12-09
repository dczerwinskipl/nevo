using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging;
using NEvo.Messaging.Handling;
using NEvo.Messaging.Handling.Middleware;
using NEvo.Messaging.Publishing.External;

namespace Microsoft.Extensions.DependencyInjection;

public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers <see cref="InboxMessageProcessingMiddleware"/> at <see cref="MessageProcessingStage.Inbox"/> and
    /// <see cref="MessageProcessingHandlerStage.Inbox"/>. Which levels actually run is decided by <see cref="InboxOptions"/>.
    /// </summary>
    public static IServiceCollection AddInbox(this IServiceCollection services, Action<InboxOptions>? configure = null)
    {
        var options = services.FirstOrDefault(d => d.ServiceType == typeof(InboxOptions))?.ImplementationInstance as InboxOptions;
        if (options is null)
        {
            options = new InboxOptions();
            services.AddSingleton(options);
        }
        configure?.Invoke(options);

        if (!services.Any(d => d.ServiceType == typeof(InboxRegistrationMarker)))
        {
            services.AddMessageProcessingMiddleware<InboxMessageProcessingMiddleware>(MessageProcessingStage.Inbox);
            services.AddMessageProcessingHandlerMiddleware<InboxMessageProcessingMiddleware>(MessageProcessingHandlerStage.Inbox);
            services.AddSingleton(new InboxRegistrationMarker());
        }

        return services;
    }

    /// <summary>Registers <see cref="OutboxMessagePublishStrategy"/> as the external publish strategy.</summary>
    public static IServiceCollection AddOutbox(this IServiceCollection services)
    {
        services.TryAddScoped<IExternalMessagePublishStrategy, OutboxMessagePublishStrategy>();
        return services;
    }

    private sealed class InboxRegistrationMarker;
}
