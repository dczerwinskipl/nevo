using NEvo.Messaging.Context;
using NEvo.Messaging.Ddd;

namespace NEvo.Ddd.EventSourcing.Executing;

public class EventSourcedCommandExecutor(IAggregateRepository repository, IDomainEventDispatcher dispatcher) : IEventSourcedCommandExecutor
{
    private readonly IAggregateRepository _repository = repository;
    private readonly IDomainEventDispatcher _dispatcher = dispatcher;

    public EitherAsync<Exception, Unit> ExecuteAsync<TCommand, TAggregate, TId>(
        TCommand command,
        IMessageContext context,
        IAggregateAuthorization<TCommand, TAggregate, TId> authorization,
        Func<Option<TAggregate>, EitherAsync<Exception, IEnumerable<IAggregateEvent<TAggregate, TId>>>> decide,
        CancellationToken cancellationToken)
        where TCommand : Command, IAggregateCommand<TAggregate, TId>
        where TAggregate : IAggregateRoot<TId>
        where TId : notnull
        => from loaded in _repository.LoadAggregateAsync<TAggregate, TId>(command.StreamId, cancellationToken)
           from _ in authorization.AuthorizeAsync(command, loaded.Map(l => l.Aggregate), context, cancellationToken)
           from events in decide(loaded.Map(l => l.Aggregate))
           from __ in AppendAndDispatch(command.StreamId, loaded, events, cancellationToken)
           select Unit.Default;

    // Append must complete before the synchronous dispatch, so a downstream
    // handler that reloads the aggregate observes the newly appended state.
    private EitherAsync<Exception, Unit> AppendAndDispatch<TAggregate, TId>(
        TId streamId,
        Option<(TAggregate Aggregate, int Version)> loaded,
        IEnumerable<IAggregateEvent<TAggregate, TId>> events,
        CancellationToken cancellationToken)
        where TAggregate : IAggregateRoot<TId>
        where TId : notnull
    {
        var eventList = events.ToList();

        // A hand-written handler is not seen by the check at start, and a stored event cannot be taken back.
        if (eventList.FirstOrDefault(@event => @event is Event) is { } message)
        {
            return EitherAsync<Exception, Unit>.Left(new DomainEventConfigurationException(
                $"The event '{message.GetType().FullName}' of '{typeof(TAggregate).FullName}' derives from Event. "
                + "A domain event is a plain type."));
        }

        var expectedState = loaded.Match(
            Some: l => ExpectedStreamState.Exact(l.Version),
            None: () => ExpectedStreamState.NoStream
        );

        return from _ in _repository.AppendEventsAsync(streamId, eventList, expectedState, cancellationToken)
               from __ in _dispatcher.DispatchAsync<TAggregate>(eventList, cancellationToken).ToAsync()
               select Unit.Default;
    }
}
