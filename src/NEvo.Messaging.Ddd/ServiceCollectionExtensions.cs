using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using NEvo.Ddd;
using NEvo.Messaging.Ddd;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Transactions.Extensibility;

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
        var options = services.AddDomainEventDispatching().GetDomainEventOptions();
        options.AggregatesCollectEvents = true;
        configure?.Invoke(options);
        return services;
    }

    /// <summary>
    /// Says that a <typeparamref name="TDomainEvent"/> of <typeparamref name="TAggregate"/>, or of a class derived from it,
    /// becomes a <typeparamref name="TIntegrationEvent"/>. An aggregate can have any number of mappings and mappers; all of
    /// them apply.
    /// </summary>
    /// <exception cref="DomainEventConfigurationException">
    /// <typeparamref name="TAggregate"/> is an interface or no aggregate, <typeparamref name="TDomainEvent"/> is abstract or
    /// an interface, or the same mapping is registered for the class, a base class or a derived class already.
    /// </exception>
    public static IServiceCollection AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(
        this IServiceCollection services, Func<TDomainEvent, TIntegrationEvent> map)
        where TAggregate : class
        where TDomainEvent : IDomainEvent
        where TIntegrationEvent : Event
    {
        ArgumentNullException.ThrowIfNull(map);
        return services.AddMapping(
            typeof(TAggregate),
            typeof(TDomainEvent),
            typeof(TIntegrationEvent),
            (_, domainEvent) => map((TDomainEvent)domainEvent));
    }

    /// <summary>
    /// The same, when the integration event needs more than the domain event carries. The mapping sees the aggregate as it
    /// is after the handlers of its domain events. Only an aggregate that collects its events can use it, so event sourcing
    /// cannot; dispatching only the events of such an aggregate fails.
    /// </summary>
    /// <exception cref="DomainEventConfigurationException">
    /// <typeparamref name="TAggregate"/> is an interface, <typeparamref name="TDomainEvent"/> is abstract or an interface,
    /// or the same mapping is registered for the class, a base class or a derived class already.
    /// </exception>
    public static IServiceCollection AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(
        this IServiceCollection services, Func<TAggregate, TDomainEvent, TIntegrationEvent> map)
        where TAggregate : class, IDomainEventSource
        where TDomainEvent : IDomainEvent
        where TIntegrationEvent : Event
    {
        ArgumentNullException.ThrowIfNull(map);
        return services.AddMapping(
            typeof(TAggregate),
            typeof(TDomainEvent),
            typeof(TIntegrationEvent),
            (aggregate, domainEvent) => aggregate is TAggregate source
                ? map(source, (TDomainEvent)domainEvent)
                : throw new DomainEventConfigurationException(
                    $"The mapping of '{typeof(TDomainEvent).FullName}' to '{typeof(TIntegrationEvent).FullName}' asks for "
                    + $"'{typeof(TAggregate).FullName}', but only its events were dispatched. Dispatch the aggregate, or map "
                    + "the event alone."));
    }

    /// <summary>
    /// Registers a mapper, scoped, that turns the domain events of one dispatch of <typeparamref name="TAggregate"/>, or of
    /// a class derived from it, into integration events. An aggregate can have any number of mappers and mappings; the events of
    /// mappings are published before those of mappers.
    /// </summary>
    /// <exception cref="DomainEventConfigurationException">
    /// <typeparamref name="TAggregate"/> is an interface or no aggregate, or the same mapper is registered for the class, a
    /// base class or a derived class already.
    /// </exception>
    public static IServiceCollection AddIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services)
        where TAggregate : class
        where TMapper : class, IIntegrationEventMapper<TAggregate>
        => services.AddMapper<TMapper>(
            typeof(TAggregate),
            (provider, _, raised) => provider.GetRequiredService<TMapper>().Map(raised));

    /// <summary>
    /// The same, when the mapper also needs the aggregate. It sees the aggregate as it is after the handlers of its domain
    /// events. Only an aggregate that collects its events can use it, so event sourcing cannot; dispatching only the events
    /// of such an aggregate fails.
    /// </summary>
    /// <exception cref="DomainEventConfigurationException">
    /// <typeparamref name="TAggregate"/> is an interface, or the same mapper is registered for the class, a base class or a
    /// derived class already.
    /// </exception>
    public static IServiceCollection AddAggregateIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services)
        where TAggregate : class, IDomainEventSource
        where TMapper : class, IAggregateIntegrationEventMapper<TAggregate>
        => services.AddMapper<TMapper>(
            typeof(TAggregate),
            (provider, aggregate, raised) => aggregate is TAggregate source
                ? provider.GetRequiredService<TMapper>().Map(source, raised)
                : throw new DomainEventConfigurationException(
                    $"The mapper '{typeof(TMapper).FullName}' asks for '{typeof(TAggregate).FullName}', but only its events "
                    + "were dispatched. Dispatch the aggregate, or use a mapper that needs the events alone."));

    /// <summary>
    /// Registers your own check for undispatched domain events, scoped, for aggregates that are not stored with EF Core.
    /// It covers only its own store: every <c>DbContext</c> that stores aggregates still needs
    /// <c>AddDomainEventCheck</c>. Calling it again does nothing.
    /// </summary>
    public static IServiceCollection AddCustomDomainEventCheck<TValidator>(this IServiceCollection services)
        where TValidator : class, ITransactionValidator
    {
        ArgumentNullException.ThrowIfNull(services);

        services.TryAddEnumerable(ServiceDescriptor.Scoped<ITransactionValidator, TValidator>());
        services.TryAddSingleton<IDomainEventCheckMarker, CustomDomainEventCheckMarker>();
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
        services.TryAddSingleton<IntegrationEventMappings>();
        services.TryAddScoped<IDomainEventDispatcher, DomainEventDispatcher>();
        services.TryAddSingleton<DomainEventStartupValidator>();
        services.AddSingleton<IValidateOptions<DomainEventStartup>>(sp => sp.GetRequiredService<DomainEventStartupValidator>());
        services.AddOptions<DomainEventStartup>().ValidateOnStart();
        return services;
    }

    private static IServiceCollection AddMapping(
        this IServiceCollection services,
        Type aggregate,
        Type domainEvent,
        Type integrationEvent,
        Func<IDomainEventSource?, IDomainEvent, Event?> map)
    {
        ThrowIfNoAggregate(aggregate);
        if (domainEvent.IsAbstract || domainEvent.IsInterface)
        {
            throw new DomainEventConfigurationException(
                $"'{domainEvent.FullName}' cannot be mapped: it is abstract or an interface. A mapping is found by the exact "
                + "type of the event, so it would never run.");
        }

        var registered = services.RegisteredFor<IntegrationEventMapping>(aggregate)
            .FirstOrDefault(mapping => mapping.DomainEvent == domainEvent && mapping.IntegrationEvent == integrationEvent);
        if (registered is not null)
        {
            throw new DomainEventConfigurationException(
                $"The mapping of '{domainEvent.FullName}' to '{integrationEvent.FullName}' is registered for "
                + $"'{registered.Aggregate.FullName}' already, so it must not be registered for '{aggregate.FullName}': "
                + "the event would be published twice.");
        }

        services.AddSingleton(new IntegrationEventMapping(aggregate, domainEvent, integrationEvent, map));
        return services;
    }

    private static IServiceCollection AddMapper<TMapper>(
        this IServiceCollection services,
        Type aggregate,
        Func<IServiceProvider, IDomainEventSource?, IReadOnlyList<IDomainEvent>, IEnumerable<Event?>> map)
        where TMapper : class
    {
        ThrowIfNoAggregate(aggregate);
        var registered = services.RegisteredFor<IntegrationEventMapperRegistration>(aggregate)
            .FirstOrDefault(registration => registration.Mapper == typeof(TMapper));
        if (registered is not null)
        {
            throw new DomainEventConfigurationException(
                $"The mapper '{typeof(TMapper).FullName}' is registered for '{registered.Aggregate.FullName}' already, so it "
                + $"must not be registered for '{aggregate.FullName}': it would publish its events twice.");
        }

        services.TryAddScoped<TMapper>();
        services.AddSingleton(new IntegrationEventMapperRegistration(aggregate, typeof(TMapper), map));
        return services;
    }

    private static void ThrowIfNoAggregate(Type aggregate)
    {
        if (aggregate.IsInterface || !IsAggregate(aggregate))
        {
            throw new DomainEventConfigurationException(
                $"'{aggregate.FullName}' cannot announce integration events: name a class that implements IDomainEventSource "
                + "or IAggregateRoot<TId>.");
        }
    }

    private static bool IsAggregate(Type type)
        => typeof(IDomainEventSource).IsAssignableFrom(type)
            || type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IAggregateRoot<>));

    /// <summary>The registrations of this class, of its base classes and of its derived classes.</summary>
    private static IEnumerable<T> RegisteredFor<T>(this IServiceCollection services, Type aggregate)
        where T : IntegrationEventRegistration
        => services
            .Where(d => d.ServiceType == typeof(T))
            .Select(d => (T)d.ImplementationInstance!)
            .Where(registration => Meets(registration, aggregate));

    /// <summary>Whether a registration and this class are on one line of inheritance, so that both reach the same aggregate.</summary>
    private static bool Meets(IntegrationEventRegistration registration, Type aggregate)
        => registration.AppliesTo(aggregate) || aggregate.IsAssignableFrom(registration.Aggregate);

    private static DomainEventOptions GetDomainEventOptions(this IServiceCollection services)
        => (DomainEventOptions)services.First(d => d.ServiceType == typeof(DomainEventOptions)).ImplementationInstance!;
}
