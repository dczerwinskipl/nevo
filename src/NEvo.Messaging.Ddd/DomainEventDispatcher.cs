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
    IEnumerable<IntegrationEventMapperRegistration> mappers,
    DomainEventOptions options,
    DomainEventStartupValidator startupValidator) : IDomainEventDispatcher
{
    private const int MaxRounds = 32;

    private readonly System.Collections.Generic.HashSet<IDomainEventSource> _running = new(ReferenceEqualityComparer.Instance);

    private ITransactionBoundary? Transaction => services.GetService<ITransactionContext>()?.CurrentTransaction;

    public async Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken)
    {
        var tracked = false;
        try
        {
            ArgumentNullException.ThrowIfNull(aggregate);
            if (startupValidator.Error is { } configurationError)
            {
                return Doom(configurationError);
            }

            if (options is { AggregatesCollectEvents: true, RequireTransaction: true } && Transaction is null)
            {
                return new DomainEventConfigurationException(
                    $"The domain events of '{aggregate.GetType().FullName}' are dispatched without a transaction. "
                    + "Run the command in one, or set DomainEventOptions.RequireTransaction = false.");
            }

            // A handler that dispatches the aggregate being handled joins the running dispatch, which takes its new events.
            tracked = _running.Add(aggregate);
            if (!tracked)
            {
                return Unit.Default;
            }

            return await RunAsync(aggregate.GetType(), aggregate.TakeDomainEvents, StopTracking, cancellationToken);
        }
        catch (Exception exception)
        {
            return Doom(exception);
        }
        finally
        {
            StopTracking();
        }

        // Only once: after this a new dispatch of the same aggregate may have started and be tracked itself.
        void StopTracking()
        {
            if (tracked)
            {
                tracked = false;
                _running.Remove(aggregate);
            }
        }
    }

    public async Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken)
    {
        try
        {
            ArgumentNullException.ThrowIfNull(events);
            if (startupValidator.Error is { } configurationError)
            {
                return Doom(configurationError);
            }

            IReadOnlyList<IDomainEvent> waiting = events.ToArray();

            IReadOnlyList<IDomainEvent> Take()
            {
                var taken = waiting;
                waiting = [];
                return taken;
            }

            return await RunAsync(typeof(TAggregate), Take, mapped: null, cancellationToken);
        }
        catch (Exception exception)
        {
            return Doom(exception);
        }
    }

    /// <param name="aggregateType">Where the lookup of the mapper starts.</param>
    /// <param name="take">The events of the next round; they are not put back.</param>
    /// <param name="mapped">Called after the mapper, before anything is published.</param>
    /// <param name="cancellationToken">Checked before each event.</param>
    private async Task<Either<Exception, Unit>> RunAsync(
        Type aggregateType,
        Func<IReadOnlyList<IDomainEvent>> take,
        Action? mapped,
        CancellationToken cancellationToken)
    {
        var raised = new List<IDomainEvent>();
        var rounds = 0;
        for (var round = take(); round.Count > 0; round = take())
        {
            if (++rounds > MaxRounds)
            {
                return Doom(new InvalidOperationException(
                    $"The handlers of the domain events of '{aggregateType.FullName}' still raise new ones after {MaxRounds} rounds."));
            }

            if (round.FirstOrDefault(domainEvent => domainEvent is Event) is { } message)
            {
                return Doom(new DomainEventConfigurationException(
                    $"The domain event '{message.GetType().FullName}' derives from Event. A domain event is a plain type."));
            }

            foreach (var domainEvent in round)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var handled = await HandleAsync(domainEvent, cancellationToken);
                if (handled.IsLeft)
                {
                    return handled.MapLeft(Doomed);
                }
            }

            raised.AddRange(round);
        }

        if (raised.Count == 0)
        {
            return Unit.Default;
        }

        var integrationEvents = Map(aggregateType, raised);
        mapped?.Invoke();

        foreach (var integrationEvent in integrationEvents)
        {
            // Passed through as it is: a failure of a receiver must not look like a refusal of this command.
            var published = await eventPublisher.PublishAsync(integrationEvent, cancellationToken);
            if (published.IsLeft)
            {
                return published.MapLeft(Doomed);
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

    // The mapper of the aggregate itself, else of its nearest base class. A lazy result is read here, as part of the mapper.
    private IReadOnlyList<Event> Map(Type aggregateType, IReadOnlyList<IDomainEvent> raised)
    {
        for (var type = aggregateType; type is not null; type = type.BaseType)
        {
            if (mappers.FirstOrDefault(mapper => mapper.Aggregate == type) is { } registration)
            {
                return registration.Map(services, raised).ToArray();
            }
        }

        return [];
    }

    // The error may come from the mapper or the publisher, which mark nothing themselves.
    private Exception Doomed(Exception exception)
    {
        Transaction?.MarkRollbackOnly(exception);
        return exception;
    }

    private Either<Exception, Unit> Doom(Exception exception) => Doomed(exception);
}
