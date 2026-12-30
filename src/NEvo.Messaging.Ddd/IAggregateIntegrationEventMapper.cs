using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Ddd;

/// <summary>
/// Turns the domain events of one dispatch into integration events, using the aggregate too. For aggregates that collect
/// their events.
/// </summary>
/// <remarks>Register it with AddAggregateIntegrationEventMapper.</remarks>
public interface IAggregateIntegrationEventMapper<in TAggregate> where TAggregate : IDomainEventSource
{
    /// <summary>Maps all events of one dispatch, in the order they were raised.</summary>
    /// <param name="aggregate">The aggregate as it is after the handlers of its domain events have run.</param>
    /// <param name="raised">All events of one dispatch.</param>
    IEnumerable<Event> Map(TAggregate aggregate, IReadOnlyList<IDomainEvent> raised);
}
