using NEvo.Ddd;

namespace NEvo.Messaging.Ddd;

/// <summary>
/// Handles domain events in the transaction of the caller and publishes the integration events they map to. No method
/// throws; after any <c>Left</c> the active transaction can only roll back. Not for parallel calls within one scope.
/// </summary>
public interface IDomainEventDispatcher
{
    /// <summary>Takes the waiting events of the aggregate, handles them, maps them and publishes the result.</summary>
    Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken);

    /// <summary>The same for an aggregate that returns its events instead of collecting them. Event sourcing uses this.</summary>
    /// <remarks>No check can see these events. The caller must not lose them.</remarks>
    Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken);
}
