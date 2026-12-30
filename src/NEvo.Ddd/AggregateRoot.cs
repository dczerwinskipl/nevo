using System.ComponentModel.DataAnnotations.Schema;

namespace NEvo.Ddd;

/// <summary>Optional base class for a state-based aggregate root.</summary>
public abstract class AggregateRoot<TId> : IAggregateRoot<TId>, IDomainEventSource where TId : notnull
{
    private readonly List<IDomainEvent> _domainEvents = [];

    /// <summary>For persistence.</summary>
    protected AggregateRoot()
    {
    }

    /// <summary>Creates an aggregate root with its identity.</summary>
    protected AggregateRoot(TId id)
    {
        Id = id;
    }

    /// <inheritdoc />
    public TId Id { get; private set; } = default!;

    /// <summary>A read-only view of the events that wait, in the order they were raised.</summary>
    [NotMapped]
    public IReadOnlyList<IDomainEvent> DomainEvents => _domainEvents.AsReadOnly();

    /// <summary>Records something that happened; it waits until it is dispatched.</summary>
    protected void Raise(IDomainEvent domainEvent)
    {
        ArgumentNullException.ThrowIfNull(domainEvent);
        _domainEvents.Add(domainEvent);
    }

    IReadOnlyList<IDomainEvent> IDomainEventSource.TakeDomainEvents()
    {
        var taken = _domainEvents.ToArray();
        _domainEvents.Clear();
        return taken;
    }
}
