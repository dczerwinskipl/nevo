using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Core;
using NEvo.Messaging;
using NEvo.Messaging.Cqrs.Commands;
using NEvo.Messaging.Cqrs.Queries;
using NEvo.Messaging.Dispatching.External;
using NEvo.Messaging.Events;
using NEvo.Messaging.Outbox;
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
        Check.Null(messages);
        var commandsWithResult = messages.Where(IsCommandWithResult).ToArray();
        if (commandsWithResult.Length > 0)
        {
            throw new ArgumentException(
                $"Commands with a result are not supported for REST dispatch to another host: {string.Join(", ", commandsWithResult.Select(t => t.FullName))}.",
                nameof(messages));
        }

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

    /// <summary>
    /// Sends <paramref name="events"/> to another host over REST: an <see cref="IOutboxTransport"/> and the routes to it. The name
    /// of the client is the name of the receiver. The worker of <c>AddEntityFrameworkOutboxDelivery</c> delivers; without it
    /// nothing is sent. Another call with the same name adds events.
    /// </summary>
    /// <remarks>The host does not start when a given type is not an event.</remarks>
    /// <exception cref="ArgumentException">The client has no name.</exception>
    public static IServiceCollection AddRestEventReceiver(this IServiceCollection services, Action<HttpClientServiceConfiguration> configure, params Type[] events)
    {
        Check.Null(events);
        services.AddHttpClientServices(configure, out var name);
        ArgumentException.ThrowIfNullOrWhiteSpace(name, nameof(configure));
        services.AddHttpClient(name).DoNotFollowRedirects();

        // One transport per receiver: the host does not start with two.
        var registration = new RestEventReceiver(name);
        if (!services.Any(d => !d.IsKeyedService && registration.Equals(d.ImplementationInstance)))
        {
            services.AddSingleton(registration);
            services.AddScoped<IOutboxTransport>(sp => new RestOutboxTransport(
                name,
                sp.GetRequiredService<IHttpClientServiceFactory>(),
                sp.GetRequiredService<IOptionsMonitor<HttpClientServiceConfiguration>>()));
        }

        var notEvents = events.Where(type => !typeof(Event).IsAssignableFrom(type)).ToArray();
        services.AddOptions<OutboxDeliveryOptions>()
            .Configure(options =>
            {
                foreach (var type in events)
                {
                    options.Route(type, name);
                }
            })
            .Validate(
                _ => notEvents.Length == 0,
                $"{nameof(AddRestEventReceiver)} for the receiver '{name}' takes events only, not: {string.Join(", ", notEvents.Select(t => t.FullName))}.")
            .ValidateOnStart();
        return services;
    }

    private sealed record RestEventReceiver(string Name);

    private static bool IsQuery(Type type) => typeof(IQuery).IsAssignableFrom(type);

    private static bool IsCommandWithResult(Type type)
        => typeof(Command).IsAssignableFrom(type)
           && type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IMessage<>));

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
