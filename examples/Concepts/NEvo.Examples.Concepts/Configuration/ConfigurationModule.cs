using Microsoft.Extensions.DependencyInjection;
using NEvo.Messaging.Handling;
using Shop.Configuration.UseCases;

namespace Shop.Configuration;

public static class ConfigurationModule
{
    /// <summary>
    /// Registers the message handlers of Configuration. The host registers the store and audit, and, before it dispatches
    /// these messages, authorization with <c>AddMessageAuthorization()</c>: without it nothing checks their permissions.
    /// </summary>
    public static IServiceCollection AddConfiguration(this IServiceCollection services) =>
        services.Configure<MessageHandlerExtractorConfiguration>(o =>
        {
            o.Handlers.Add(typeof(ChangeSettingHandler));
            o.Handlers.Add(typeof(RotateApiKeyHandler));
            o.Handlers.Add(typeof(GetSettingHistoryHandler));
        });
}
