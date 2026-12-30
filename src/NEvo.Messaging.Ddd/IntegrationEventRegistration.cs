using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Ddd;

/// <summary>What one aggregate, and every class derived from it, announces.</summary>
internal abstract record IntegrationEventRegistration(Type Aggregate)
{
    public bool AppliesTo(Type aggregateType) => Aggregate.IsAssignableFrom(aggregateType);
}

/// <summary>One domain event becomes one integration event. The aggregate is null when only its events were dispatched.</summary>
internal sealed record IntegrationEventMapping(
    Type Aggregate,
    Type DomainEvent,
    Type IntegrationEvent,
    Func<IDomainEventSource?, IDomainEvent, Event?> Map)
    : IntegrationEventRegistration(Aggregate);

/// <summary>A mapper class, resolved from the scope of the dispatch. The aggregate is null when only its events were dispatched.</summary>
internal sealed record IntegrationEventMapperRegistration(
    Type Aggregate,
    Type Mapper,
    Func<IServiceProvider, IDomainEventSource?, IReadOnlyList<IDomainEvent>, IEnumerable<Event?>> Map)
    : IntegrationEventRegistration(Aggregate);
