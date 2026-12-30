namespace NEvo.Ddd;

/// <summary>Collects domain events until they are dispatched. Implement it when <see cref="AggregateRoot{TId}"/> cannot be the base class.</summary>
public interface IDomainEventSource
{
    /// <summary>The events that wait, in the order they were raised. Tests read this.</summary>
    IReadOnlyList<IDomainEvent> DomainEvents { get; }

    /// <summary>Returns the waiting events and forgets them. Called by the framework.</summary>
    IReadOnlyList<IDomainEvent> TakeDomainEvents();
}
