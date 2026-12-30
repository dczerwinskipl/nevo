using LanguageExt;
using NEvo.Messaging.Ddd;

namespace NEvo.Ddd.EventSourcing.Tests.Mocks;

// A minimal IDomainEventDispatcher test double that records every dispatched event and
// always succeeds — used by executor tests that need a real dispatch step without wiring
// the full messaging pipeline.
public class FakeDomainEventDispatcher(Func<CancellationToken, Task>? onDispatch = null) : IDomainEventDispatcher
{
    public List<IDomainEvent> DispatchedEvents { get; } = [];

    public Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
        => throw new NotSupportedException("Event sourcing dispatches the events themselves.");

    public async Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken)
    {
        DispatchedEvents.AddRange(events);
        if (onDispatch is not null)
        {
            await onDispatch(cancellationToken);
        }

        return Unit.Default;
    }
}
