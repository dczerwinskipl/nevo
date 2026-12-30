---
id: packages.nevo-messaging-ddd
type: reference
title: NEvo.Messaging.Ddd
status: current
dependencies:
  - NEvo.Ddd
  - NEvo.Messaging
summary: >
  Dispatches the domain events of an aggregate to their handlers in the transaction of the
  command, and publishes the integration events that mappings and mappers make of them.
read_when:
  - handling domain events or publishing integration events made from them
  - inspecting IDomainEventDispatcher, the mapping registrations or DomainEventOptions
---

# NEvo.Messaging.Ddd

## Purpose

Carry the domain events of [`NEvo.Ddd`](NEvo.Ddd.md) through the message pipeline of
[`NEvo.Messaging`](NEvo.Messaging.md), without making them messages of the host. The handler of a command dispatches the
aggregate; domain event handlers run in the same transaction; then the integration events are published.

## Responsibilities

- `IDomainEventHandler<T>` and its discovery.
- The dispatcher, and the rule that a failed dispatch leaves the transaction only able to roll back.
- Mappings and mappers, which say what an aggregate announces to others.
- Start-up validation of the set-ups that would lose, leak or detach a domain event.
- The registration point of an application's own check for forgotten events.

## When to use

When aggregates raise domain events that other code of the same bounded context reacts to, or that become integration
events. [`NEvo.Ddd.EventSourcing`](NEvo.Ddd.EventSourcing.md) registers the dispatcher of this package itself.

## When not to use

For facts that other modules or services react to, publish an [`Event`](NEvo.Messaging.md#events-nevomessagingevents). A
domain event never leaves its bounded context.

## Dependencies

`NEvo.Ddd` and `NEvo.Messaging` (`src/NEvo.Messaging.Ddd/NEvo.Messaging.Ddd.csproj`). No EF Core: the EF Core check is in
[`NEvo.Ddd.EntityFramework`](NEvo.Ddd.EntityFramework.md), and the two packages do not reference each other.

## Public surface

```csharp
namespace NEvo.Messaging.Ddd;

public interface IDomainEventHandler<in TEvent> where TEvent : IDomainEvent
{
    Task<Either<Exception, Unit>> HandleAsync(TEvent domainEvent, IMessageContext context, CancellationToken cancellationToken);
}

public interface IDomainEventDispatcher
{
    Task<Either<Exception, Unit>> DispatchAsync(IDomainEventSource aggregate, CancellationToken cancellationToken);
    Task<Either<Exception, Unit>> DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, CancellationToken cancellationToken);
}

public interface IIntegrationEventMapper<TAggregate>
{
    IEnumerable<Event> Map(IReadOnlyList<IDomainEvent> raised);
}

public interface IAggregateIntegrationEventMapper<in TAggregate> where TAggregate : IDomainEventSource
{
    IEnumerable<Event> Map(TAggregate aggregate, IReadOnlyList<IDomainEvent> raised);
}

public sealed class DomainEventOptions              // one for the whole host
{
    public bool RequireTransaction { get; set; } = true;
    public bool RequireUndispatchedEventCheck { get; set; } = true;
}

public static class RefusalExtensions
{
    public static Exception ToException(this Refusal refusal);   // MessageRefusedException: 409 over HTTP
}
```

Registrations, in `Microsoft.Extensions.DependencyInjection` (`DomainEventServiceCollectionExtensions`):

```csharp
IServiceCollection AddDomainEvents(Action<DomainEventOptions>? configure = null);

IServiceCollection AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(
    Func<TDomainEvent, TIntegrationEvent> map)
    where TAggregate : class where TDomainEvent : IDomainEvent where TIntegrationEvent : Event;

IServiceCollection AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>(
    Func<TAggregate, TDomainEvent, TIntegrationEvent> map)
    where TAggregate : class, IDomainEventSource where TDomainEvent : IDomainEvent where TIntegrationEvent : Event;

IServiceCollection AddIntegrationEventMapper<TAggregate, TMapper>()
    where TAggregate : class where TMapper : class, IIntegrationEventMapper<TAggregate>;

IServiceCollection AddAggregateIntegrationEventMapper<TAggregate, TMapper>()
    where TAggregate : class, IDomainEventSource where TMapper : class, IAggregateIntegrationEventMapper<TAggregate>;

IServiceCollection AddCustomDomainEventCheck<TValidator>() where TValidator : class, ITransactionValidator;
```

### Dispatch

`DispatchAsync(aggregate, …)` takes the waiting events off the aggregate, gives each to all its handlers in the order the
events were raised, maps them and publishes the result. Events that a handler raises on the **same** aggregate join the
running dispatch; after 32 such rounds it fails. A handler that dispatches the aggregate being handled gets success at once,
and the outer dispatch takes the new events. This ends when the mapping is done: an in-process handler of a published
integration event that dispatches the same aggregate starts a dispatch of its own, with its own count of 32 rounds. A handler that changes **another** aggregate dispatches that one itself.

The second overload takes the events directly, for an aggregate that returns them instead of collecting them. No check can
see such events, so the caller must not lose them.

No method throws. After any `Left` the active transaction can only roll back. A dispatcher is scoped and is not for parallel
calls within one scope. The order of events, failures and retries is described in
[failure semantics](../../development/failure-semantics.md#domain-events-and-integration-events).

### What an aggregate announces

- `AddIntegrationEventMapping` says "from this domain event to this integration event". One domain event can have any number
  of mappings, one per type of integration event.
- The mapping that takes the aggregate sees it **as it is after the handlers** of its domain events, not as it was when the
  event was raised. Event sourcing cannot use it: for an aggregate that does not collect events it does not compile. If an
  aggregate that does is dispatched by its events only, the dispatch fails.
- `AddIntegrationEventMapper` registers a scoped class that sees all events of one dispatch and returns none, one or several
  integration events. A condition or a joining of events belongs in a mapper. Splitting one dispatch into several changes
  what such a mapper can join.
- `AddAggregateIntegrationEventMapper` registers an `IAggregateIntegrationEventMapper<TAggregate>`: a scoped mapper that
  also gets the aggregate, **as it is after the handlers** of its domain events. Use it when the result of several events
  needs data that they do not carry. Only for aggregates that collect their events: event sourcing cannot use it, and a
  dispatch of the events alone fails.
- An aggregate can have any number of mappings and mappers, registered from any number of places; all apply.
- **Registrations add up along inheritance.** What is registered for a base class also applies to every derived class.
- **Order:** first the mappings, in the order the events were raised, and for each event those of the base class first, then
  by registration; then the mappers of both kinds together, base class first, then by registration. So a mapper can announce something after a
  mapping of a later event. When a receiver depends on the order, let one mapper announce both.
- Registration **refuses** (`DomainEventConfigurationException`): an interface or a class that is no aggregate, an abstract
  or interface domain event in a mapping, and the same mapping (aggregate, domain event, integration event) or the same
  mapper (of either kind) twice, also across a base and a derived class.
- A mapping or mapper that returns `null` fails the dispatch, and nothing is published.
- For an event-sourced aggregate, [a mapping of a state is refused](NEvo.Ddd.EventSourcing.md#domain-events).

### A check of your own

`AddCustomDomainEventCheck<TValidator>()` is for aggregates that are not stored with EF Core. The validator is an ordinary
[`ITransactionValidator`](NEvo.Transactions.md#validators-before-a-commit), registered as scoped; with it the host starts
without `AddDomainEventCheck<TDbContext>()`. It reports `UndispatchedDomainEventsException` and takes the events off in
`Abandon`. **It covers only its own store.** It does not cover EF Core contexts: every `DbContext` that stores aggregates
still needs [`AddDomainEventCheck`](NEvo.Ddd.EntityFramework.md). The engine asks validators in the scope that opened the
transaction, so a repository in a nested scope has to share what it noted, for example by `TransactionId`.

## Configuration

```csharp
services.AddMessages();
services.AddDomainEvents();                       // once per module; AddEvents() included
services.AddDomainEventCheck<ShopDbContext>();    // NEvo.Ddd.EntityFramework
services.AddIntegrationEventMapping<Order, OrderPlaced, OrderWasPlaced>(e => new(e.OrderId.Value));
```

A handler is registered like any other one, with `MessageHandlerExtractorConfiguration`. `AddDomainEvents()` switches on the
two rules of `DomainEventOptions`: a dispatch needs an active transaction, and the host needs a check. Pass `configure` only
from the host; every call configures the same options. With `AddEventSourcing()` alone the two rules do not apply.

The host does not start when a domain event is handled as a message (`IEventHandler<T>` of an event that is both), a handler
is for an abstract event or an interface, a handler asks for `RequiresNew` or `Suppress`, the outbox has a route for a
domain event, or the required check is missing. While `AddDomainEvents()` is active and `RequireUndispatchedEventCheck`
is on, it also does not start when a `DbContext` in NEvo transactions stores aggregates that collect events and has no
`AddDomainEventCheck`, also when a check of your own is registered. A Generic Host reports all of these at start; without one, the first
dispatch does.

## Limitations

- A domain event handler always joins the transaction of its command, whatever the host set as default for events.
- `[Audited]` without an operation name records the internal envelope name, see
  [known issues](../../project/known-issues.md).

## Related packages

- [`NEvo.Ddd`](NEvo.Ddd.md), [`NEvo.Messaging`](NEvo.Messaging.md): the two dependencies.
- [`NEvo.Ddd.EntityFramework`](NEvo.Ddd.EntityFramework.md): the check for aggregates stored with EF Core.
- [`NEvo.Ddd.EventSourcing`](NEvo.Ddd.EventSourcing.md): uses the dispatcher and the same mappings.

## Examples and tests

- `tests/NEvo.Messaging.Ddd.Tests`: dispatch rules and failures, mappings and mappers, start-up validation, the in-process
  message and a custom check.
- `examples/BookingSystem/NEvo.Booking.Reservations` and `NEvo.Booking.Availability`: handlers, dispatch and mappings.
- `examples/Concepts/NEvo.Examples.Concepts/Ordering`: the ways to announce events.
