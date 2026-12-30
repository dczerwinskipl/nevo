using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Handling;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registrations of <c>NEvo.Messaging.Ddd</c>.</summary>
public static class DomainEventServiceCollectionExtensions
{
    /// <summary>
    /// Registers domain event dispatch for aggregates that collect their events, and the host-wide rules of
    /// <see cref="DomainEventOptions"/>. Needs <c>AddMessages()</c>. Call it once per module; pass
    /// <paramref name="configure"/> only from the host. Every call configures the same options.
    /// </summary>
    public static IServiceCollection AddDomainEvents(this IServiceCollection services, Action<DomainEventOptions>? configure = null)
    {
        var options = services.AddDomainEventDispatching().DomainEventOptions();
        options.AggregatesCollectEvents = true;
        configure?.Invoke(options);
        return services;
    }

    /// <summary>
    /// Registers the mapper, scoped, that turns the domain events of one dispatch of <typeparamref name="TAggregate"/>, or
    /// of a class derived from it, into integration events. One per aggregate.
    /// </summary>
    /// <exception cref="DomainEventConfigurationException">
    /// <typeparamref name="TAggregate"/> is an interface, is no aggregate, or has a mapper already.
    /// </exception>
    public static IServiceCollection AddIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services)
        where TAggregate : class
        where TMapper : class, IIntegrationEventMapper<TAggregate>
    {
        var aggregate = typeof(TAggregate);
        var isAggregate = typeof(IDomainEventSource).IsAssignableFrom(aggregate)
            || aggregate.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAggregateRoot<>));
        if (aggregate.IsInterface || !isAggregate)
        {
            throw new DomainEventConfigurationException(
                $"'{aggregate.FullName}' cannot have a mapper: name a class that implements IDomainEventSource or IAggregateRoot<TId>.");
        }

        if (services.Any(d => d.ServiceType == typeof(IntegrationEventMapperRegistration)
                && ((IntegrationEventMapperRegistration)d.ImplementationInstance!).Aggregate == aggregate))
        {
            throw new DomainEventConfigurationException($"'{aggregate.FullName}' has a mapper already. One aggregate has one.");
        }

        services.TryAddScoped<TMapper>();
        services.AddSingleton(new IntegrationEventMapperRegistration(
            aggregate,
            (provider, raised) => provider.GetRequiredService<TMapper>().Map(raised)));
        return services;
    }

    /// <summary>
    /// The dispatcher and what runs domain event handlers, without the rules for aggregates that collect their events.
    /// Event sourcing registers this. Calling it again does nothing.
    /// </summary>
    internal static IServiceCollection AddDomainEventDispatching(this IServiceCollection services)
    {
        if (services.Any(d => d.ServiceType == typeof(DomainEventOptions)))
        {
            return services;
        }

        services.AddSingleton(new DomainEventOptions());
        services.AddEvents();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IMessageHandlerFactory, DomainEventHandlerAdapterFactory>());
        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddSingleton<DomainEventStartupValidator>();
        services.AddSingleton<IValidateOptions<DomainEventStartup>>(sp => sp.GetRequiredService<DomainEventStartupValidator>());
        services.AddOptions<DomainEventStartup>().ValidateOnStart();
        return services;
    }

    private static DomainEventOptions DomainEventOptions(this IServiceCollection services)
        => (DomainEventOptions)services.First(d => d.ServiceType == typeof(DomainEventOptions)).ImplementationInstance!;
}
