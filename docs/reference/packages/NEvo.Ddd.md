---
id: packages.nevo-ddd
type: reference
title: NEvo.Ddd
status: current
dependencies: []
summary: >
  The building blocks of a domain model: aggregate roots that collect domain events, typed
  ids, refusals and the errors of the domain event rules. References nothing, so a domain
  project that uses it takes nothing else.
read_when:
  - writing an aggregate, a domain event or a typed id
  - inspecting the types of NEvo.Ddd
---

# NEvo.Ddd

## Purpose

`NEvo.Ddd` holds what a domain model needs to say what happened in it, without knowing how events are handled, stored or
sent. It has no project, package or framework reference.

## Responsibilities

- The contracts of entities, aggregate roots, domain events and typed ids.
- The optional base class that collects the domain events of a state-based aggregate.
- A business "no" as a value.
- The two exceptions that the dispatcher, the EF Core check and a check of the application all report, so that none of them
  has to reference another.

## When to use

In a domain project whose aggregates raise domain events or have typed ids. Event-sourced aggregates use its
`IAggregateRoot<TId>` and `IDomainEvent` through [`NEvo.Ddd.EventSourcing`](NEvo.Ddd.EventSourcing.md).

## When not to use

A module that only creates, reads, updates and deletes data needs none of this. To handle domain events, a host also needs
[`NEvo.Messaging.Ddd`](NEvo.Messaging.Ddd.md).

## Dependencies

None, see `src/NEvo.Ddd/NEvo.Ddd.csproj`. `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework` and `NEvo.Ddd.EventSourcing`
depend on it ([package boundaries](../../development/package-boundaries.md)).

## Public surface

Namespace `NEvo.Ddd`.

```csharp
public interface IDomainEvent;

public interface IEntity<TId> where TId : notnull { TId Id { get; } }

public interface IAggregateRoot<TId> : IEntity<TId> where TId : notnull;

public interface IDomainEventSource
{
    IReadOnlyList<IDomainEvent> DomainEvents { get; }
    IReadOnlyList<IDomainEvent> TakeDomainEvents();
}

public abstract class AggregateRoot<TId> : IAggregateRoot<TId>, IDomainEventSource where TId : notnull
{
    protected AggregateRoot();              // for persistence
    protected AggregateRoot(TId id);
    public TId Id { get; }
    public IReadOnlyList<IDomainEvent> DomainEvents { get; }   // [NotMapped]
    protected void Raise(IDomainEvent domainEvent);
}

public interface ITypedId<TSelf, TValue> : IFormattable
    where TSelf : struct, ITypedId<TSelf, TValue> where TValue : notnull
{
    TValue Value { get; }
    static abstract TSelf From(TValue value);
}

public sealed record Refusal(string Code, string Message);

public sealed class DomainEventConfigurationException(string message) : InvalidOperationException(message);

public sealed class UndispatchedDomainEventsException(string message) : InvalidOperationException(message);
```

- A **domain event** is a plain type, usually a record, private to its bounded context. It does not derive from
  `NEvo.Messaging.Events.Event`.
- `IDomainEventSource` is for an aggregate that cannot derive from `AggregateRoot<TId>`. `TakeDomainEvents` returns the
  waiting events and forgets them; the framework calls it.
- `IEntity<TId>` is optional: nothing in NEvo asks for it except `IAggregateRoot<TId>`.
- A **typed id** is a `readonly record struct` that overrides `ToString()` with `Value.ToString()!`. The contract covers
  `IFormattable`, which interpolation uses, but cannot replace the `ToString()` of a struct. It does not implement
  `IComparable`: sort in-memory collections by `Value`.
- `Refusal.Code` is stable: callers and clients may rely on it.
  [`RefusalExtensions.ToException`](NEvo.Messaging.Ddd.md#public-surface) turns a refusal into the error of a message.
- `DomainEventConfigurationException` says that the host is set up in a way that would lose, leak or detach a domain event.
- `UndispatchedDomainEventsException` says that an aggregate still had domain events when its transaction was about to
  commit. Its message names types, never values.

## Configuration

None.

## Limitations

- Nothing here dispatches or checks events. In a host without `NEvo.Messaging.Ddd` they stay on the aggregate, and
  without a check nobody reports them.

## Related packages

- [`NEvo.Messaging.Ddd`](NEvo.Messaging.Ddd.md): handles domain events and turns them into integration events.
- [`NEvo.Ddd.EntityFramework`](NEvo.Ddd.EntityFramework.md): the check before a commit and typed ids in EF Core.
- [`NEvo.Ddd.EventSourcing`](NEvo.Ddd.EventSourcing.md): event-sourced aggregates.

## Examples and tests

- `tests/NEvo.Ddd.Tests`: the aggregate base class, typed ids, and that the package references nothing.
- `examples/BookingSystem/NEvo.Booking.Reservations.Domain` and `NEvo.Booking.Availability.Domain`: aggregates with domain
  events and typed ids.
