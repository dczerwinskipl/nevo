using NEvo.Ddd;
using NEvo.Messaging.Events;

namespace NEvo.Messaging.Ddd;

/// <summary>Turns the domain events of one dispatch into integration events: none, one or several.</summary>
/// <remarks>For one domain event that becomes one integration event, a line with AddIntegrationEventMapping is enough.</remarks>
public interface IIntegrationEventMapper<TAggregate>
{
    /// <summary>Maps all events of one dispatch, in the order they were raised.</summary>
    IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised);
}
