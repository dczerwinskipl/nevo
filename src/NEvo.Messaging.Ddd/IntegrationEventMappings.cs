using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Ddd;

/// <summary>Which mappings and mappers apply to an aggregate, and in which order.</summary>
internal sealed class IntegrationEventMappings(
    IEnumerable<IntegrationEventMapping> mappings,
    IEnumerable<IntegrationEventMapperRegistration> mappers)
{
    /// <summary>First the mappings, in the order the events were raised; then the result of each mapper.</summary>
    /// <param name="scope">The scope of the dispatch: the mappers come from it.</param>
    /// <param name="aggregateType">The class of the aggregate.</param>
    /// <param name="aggregate">The aggregate as it is now; null when the caller has only its events.</param>
    /// <param name="raised">All events of one dispatch.</param>
    /// <exception cref="DomainEventConfigurationException">
    /// A mapping or a mapper gave null, or one of them asks for an aggregate that is not there.
    /// </exception>
    public Event[] Map(IServiceProvider scope, Type aggregateType, IDomainEventSource? aggregate, IReadOnlyList<IDomainEvent> raised)
    {
        if (raised.Count == 0)
        {
            return [];
        }

        var announced = new List<Event>();
        var ofAggregate = For(mappings, aggregateType).ToLookup(mapping => mapping.DomainEvent);
        foreach (var domainEvent in raised)
        {
            foreach (var mapping in ofAggregate[domainEvent.GetType()])
            {
                announced.Add(mapping.Map(aggregate, domainEvent) ?? throw new DomainEventConfigurationException(
                    $"The mapping of '{mapping.DomainEvent.FullName}' to '{mapping.IntegrationEvent.FullName}' returned null. "
                    + "A mapping always announces its event; use a mapper class for a condition."));
            }
        }

        foreach (var mapper in For(mappers, aggregateType))
        {
            foreach (var integrationEvent in mapper.Map(scope, aggregate, raised))
            {
                announced.Add(integrationEvent ?? throw new DomainEventConfigurationException(
                    $"The mapper '{mapper.Mapper.FullName}' returned null as an integration event. Leave the event out instead."));
            }
        }

        return [.. announced];
    }

    // The sort keeps the order of registration within a class.
    private static IEnumerable<T> For<T>(IEnumerable<T> registrations, Type aggregateType)
        where T : IntegrationEventRegistration
        => registrations
            .Where(registration => registration.AppliesTo(aggregateType))
            .OrderBy(registration => NumberOfBaseClasses(registration.Aggregate));

    private static int NumberOfBaseClasses(Type type) => type.BaseType is { } parent ? 1 + NumberOfBaseClasses(parent) : 0;
}
