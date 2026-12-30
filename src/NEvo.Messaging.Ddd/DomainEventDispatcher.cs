using Microsoft.Extensions.DependencyInjection;
using NEvo.Ddd;
using NEvo.Messaging.Context;
using NEvo.Messaging.Events;
using NEvo.Messaging.Handling;
using NEvo.Transactions.Extensibility;

namespace NEvo.Messaging.Ddd;

/// <summary>Scoped: it remembers the aggregates it is dispatching in the current scope.</summary>
internal sealed class DomainEventDispatcher(
    IMessageProcessor messageProcessor,
    IEventPublisher eventPublisher,
    IMessageContextAccessor contextAccessor,
    IMessageContextProvider contextProvider,
    IServiceProvider services,
    IntegrationEventMappings mappings,
    DomainEventOptions options,
    DomainEventStartupValidator startupValidator) : IDomainEventDispatcher
{
    private const int MaxRounds = 32;

    private readonly System.Collections.Generic.HashSet<IDomainEventSource> _handling = new(ReferenceEqualityComparer.Instance);

    private ITransactionBoundary? Transaction => services.GetService<ITransactionContext>()?.CurrentTransaction;

    private bool RequiresTransaction => options is { AggregatesCollectEvents: true, RequireTransaction: true };

    public Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
        => RollBackOnFailureAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(aggregate);
            if (startupValidator.Error is { } configurationError)
            {
                return configurationError;
            }

            if (RequiresTransaction && Transaction is null)
            {
                return new DomainEventConfigurationException(
                    $"The domain events of '{aggregate.GetType().FullName}' are dispatched without a transaction. "
                    + "Run the command in one, or set DomainEventOptions.RequireTransaction = false.");
            }

            // A handler dispatches the aggregate that is being handled: the running dispatch takes its new events.
            if (_handling.Contains(aggregate))
            {
                return Unit.Default;
            }

            return await HandleAndMapAsync(aggregate, cancellationToken)
                .BindAsync(integrationEvents => PublishAsync(integrationEvents, cancellationToken));
        });

    public Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken)
        => RollBackOnFailureAsync(async () =>
        {
            ArgumentNullException.ThrowIfNull(events);
            if (startupValidator.Error is { } configurationError)
            {
                return configurationError;
            }

            var raised = events.ToArray();
            return await HandleAllAsync(raised, cancellationToken)
                .BindAsync(_ => PublishAsync(mappings.Map(services, typeof(TAggregate), aggregate: null, raised), cancellationToken));
        });

    /// <summary>No dispatch throws, and after a failed one the transaction can only roll back, also when the caller goes on.</summary>
    private async Task<Either<Exception, Unit>> RollBackOnFailureAsync(Func<Task<Either<Exception, Unit>>> dispatch)
    {
        Either<Exception, Unit> result;
        try
        {
            result = await dispatch();
        }
        catch (Exception exception)
        {
            result = exception;
        }

        // Also for errors of a mapper or the publisher, which mark nothing themselves.
        result.IfLeft(error => Transaction?.MarkRollbackOnly(error));
        return result;
    }

    /// <summary>
    /// Handles the waiting events and returns what they mean for others. While this runs, a dispatch of the same aggregate joins
    /// it; when the result is published, it no longer does.
    /// </summary>
    private async Task<Either<Exception, Event[]>> HandleAndMapAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
    {
        _handling.Add(aggregate);
        try
        {
            var raised = new List<IDomainEvent>();
            return await HandleUntilNoneWaitsAsync(aggregate, raised, cancellationToken)
                .MapAsync(_ => mappings.Map(services, aggregate.GetType(), aggregate, raised));
        }
        finally
        {
            _handling.Remove(aggregate);
        }
    }

    /// <summary>Handles the events of the aggregate, and those its handlers raise on it, and adds them to <paramref name="raised"/>.</summary>
    private async Task<Either<Exception, Unit>> HandleUntilNoneWaitsAsync(
        IDomainEventSource aggregate, List<IDomainEvent> raised, CancellationToken cancellationToken)
    {
        var rounds = 0;
        while (aggregate.TakeDomainEvents() is { Count: > 0 } events)
        {
            rounds++;
            if (rounds > MaxRounds)
            {
                return new InvalidOperationException(
                    $"The handlers of the domain events of '{aggregate.GetType().FullName}' still raise new ones after {MaxRounds} rounds.");
            }

            var handled = await HandleAllAsync(events, cancellationToken);
            if (handled.IsLeft)
            {
                return handled;
            }

            raised.AddRange(events);
        }

        return Unit.Default;
    }

    /// <summary>Handles the events one after the other, up to the first failure.</summary>
    private async Task<Either<Exception, Unit>> HandleAllAsync(IReadOnlyList<IDomainEvent> events, CancellationToken cancellationToken)
    {
        if (events.FirstOrDefault(domainEvent => domainEvent is Event) is { } message)
        {
            return new DomainEventConfigurationException(
                $"The domain event '{message.GetType().FullName}' derives from Event. A domain event is a plain type.");
        }

        foreach (var domainEvent in events)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var handled = await HandleAsync(domainEvent, cancellationToken);
            if (handled.IsLeft)
            {
                return handled;
            }
        }

        return Unit.Default;
    }

    private async Task<Either<Exception, Unit>> HandleAsync(IDomainEvent domainEvent, CancellationToken cancellationToken)
    {
        var message = (IMessage)Activator.CreateInstance(typeof(DomainEventMessage<>).MakeGenericType(domainEvent.GetType()), domainEvent)!;
        var context = contextAccessor.MessageContext ??= contextProvider.CreateContext();
        var handled = await messageProcessor.ProcessMessageAsync(message, context, cancellationToken);

        // The event strategy wraps the error of the one handler that failed.
        return handled.MapLeft(exception => exception is AggregateException { InnerExceptions.Count: 1 } aggregate
            ? aggregate.InnerExceptions[0]
            : exception);
    }

    /// <summary>Errors pass through as they are: a failure of a receiver must not look like a refusal of this command.</summary>
    private async Task<Either<Exception, Unit>> PublishAsync(Event[] integrationEvents, CancellationToken cancellationToken)
    {
        foreach (var integrationEvent in integrationEvents)
        {
            var published = await eventPublisher.PublishAsync(integrationEvent, cancellationToken);
            if (published.IsLeft)
            {
                return published;
            }
        }

        return Unit.Default;
    }
}
