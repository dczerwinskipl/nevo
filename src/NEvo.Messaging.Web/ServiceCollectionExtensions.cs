using Microsoft.Extensions.DependencyInjection.Extensions;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Dispatching.External;
using NEvo.Messaging.Web;
using NEvo.Web.Client;

namespace Microsoft.Extensions.DependencyInjection;

public static class ServiceCollectionExtensions
{
    //TODO: make it more like builder
    public static IServiceCollection AddRestMessageDispatcher(this IServiceCollection services)
    {
        services.TryAddSingleton<IRestMessageClientFactory, RestMessageClientFactory>();
        services.TryAddScoped<IExternalMessageDispatchStrategy, RestExternalMessageDispatchStrategy>();
        return services;
    }

    public static IServiceCollection AddRestMessageDispatcher(this IServiceCollection services, Action<HttpClientServiceConfiguration> configure, params Type[] messages)
    {
        services.AddRestMessageDispatcher();
        services.AddHttpClientServices(configure, out var name);
        services.AddHttpClient(name).DoNotFollowRedirects();
        services.Configure<RestMessageClientFactoryConfiguration>(opts =>
        {
            foreach (var type in messages)
            {
                opts.MessageMapping[type] = name;
            }
        });
        services.Configure<CommandDispatchStrategyConfiguration>(opts =>
        {
            foreach (var type in messages.Where(type => !IsQuery(type)))
            {
                opts.ExternalTypes.Add(type);
            }
        });
        services.Configure<QueryDispatchStrategyConfiguration>(opts =>
        {
            foreach (var type in messages.Where(IsQuery))
            {
                opts.ExternalTypes.Add(type);
            }
        });
        return services;
    }

    private static bool IsQuery(Type type) => typeof(IQuery).IsAssignableFrom(type);

    // A redirect is an answer of something on the way. Followed, a sign-in page that answers 200 would count as handled.
    private static void DoNotFollowRedirects(this IHttpClientBuilder builder)
        => builder.ConfigurePrimaryHttpMessageHandler((handler, _) =>
        {
            switch (handler)
            {
                case SocketsHttpHandler sockets:
                    sockets.AllowAutoRedirect = false;
                    break;
                case HttpClientHandler client:
                    client.AllowAutoRedirect = false;
                    break;
            }
        });
}
