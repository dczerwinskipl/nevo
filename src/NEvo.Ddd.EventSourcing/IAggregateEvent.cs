namespace NEvo.Ddd.EventSourcing;

/// <summary>
/// An event of an event-sourced aggregate: a plain domain event, private to its bounded context. It must not derive
/// from <c>NEvo.Messaging.Events.Event</c>; other contexts hear of it through an integration event of a mapper.
/// </summary>
public interface IAggregateEvent<TAggregate, TId> : IDomainEvent
    where TAggregate : IAggregateRoot<TId> where TId : notnull
{
    public TId StreamId { get; }
}
