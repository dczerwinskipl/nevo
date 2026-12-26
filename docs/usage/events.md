---
id: guides.events
type: product
title: Events
status: current
summary: >
  Publishing and handling events, and choosing sequential vs. parallel processing for
  multiple handlers of the same event.
read_when:
  - publishing and handling events with NEvo.Messaging
---

# Events

## Goal

Publish an event from a command handler (or anywhere with access to `IEventPublisher`)
and react to it with one or more independent handlers.

## Prerequisites

- `NEvo.Messaging` registered with `AddMessages()` + `AddEvents()` — see [Quick
  start](quick-start.md) step 6 if you haven't done this yet. `AddEvents()` lives in
  `NEvo.Messaging` itself, not `NEvo.Messaging.Cqrs`.

## Steps

### 1. Define an event

```csharp
public record OrderCreated(string OrderId) : Event;
```

### 2. Write one or more handlers

```csharp
public class OrderCreatedAuditHandler : IEventHandler<OrderCreated>
{
    public Task<Either<Exception, Unit>> HandleAsync(OrderCreated message, IMessageContext context, CancellationToken cancellationToken)
    {
        Console.WriteLine($"Audit: order {message.OrderId} created");
        return UnitExt.DefaultEitherTask;
    }
}
```

Unlike a command (exactly one handler expected), an event supports **multiple**
independent handlers — each is discovered and invoked separately.

### 3. Publish it

```csharp
await eventPublisher.PublishAsync(new OrderCreated(orderId), cancellationToken);
```

### 4. Choose sequential or parallel processing

Which strategy handles a given event — `SequentialEventProcessingStrategy` (default) or
`ParallelEventProcessingStrategy` (opt-in) — is selected by `EventExecutionMode`
(default `Sequential`). Both strategies are registered by `AddEvents()`; you select between them per event:

```csharp
[EventExecution(EventExecutionMode.Parallel)]
public record OrderCreated(Guid OrderId) : Event;

// or centrally
services.AddEvents(o => o.ForEvent<OrderCreated>(EventExecutionMode.Parallel));
```

Parallel handlers each get an isolated DI scope (distinct scoped services, e.g. a `DbContext`), a child
message context with cloned headers (`CorrelationId` preserved), and their own handler middleware chain.
`EventProcessingOptions.StopOnFirstFailureWhenNonTransactional` stops sequential execution after the first failing handler only when there is no active transaction.

### Handlers here and receivers elsewhere

With the [outbox delivery](inbox-outbox.md#deliver-events-to-other-hosts), one event can have handlers in this host and
receivers in others. Publishing stores one row per receiver and then runs the handlers here, as described above. The handlers
of a receiver run later, in its own transaction, so their failure does not reach the publisher. An event with neither a
handler nor a receiver returns `Left(EventWithoutReceiverException)`.

With only `AddOutbox()` an event is stored and **no handler of this host runs**. An event marked `[PrivateMessage]` always
stays in this process.

## Constraints and failure modes

With transactional messaging, sequential events default to `Required`. A shared
failure marks the transaction rollback-only and stops later handlers. An isolated
`RequiresNew` or `Suppress` handler failure allows later handlers to run in an active shared transaction and still yields an event `Left`. If only
isolated handlers fail, a publishing command can handle that result and commit.
A root event returning `Left` rolls back its own transaction.

The handlers of an event in the publisher's host run inside the publisher's operation, so their errors are its result,
inside an `AggregateException`, also a single one. A publisher that answers one kind of error differently checks **every**
inner exception. For a [concurrency conflict](#concurrency-conflicts) it needs no code. Receivers in other hosts cannot fail
the publisher.

Parallel handlers cannot share a transaction. They default to `Suppress`.
Use `[Transactional(TransactionPropagation.RequiresNew)]` on a handler for an
independent commit. A sibling failure cannot undo that commit. The default
parallel inbox skips successful recorded handlers on redelivery. For sequential
`RequiresNew` handlers, explicitly [enable handler records](inbox-outbox.md).

## Concurrency conflicts

When a handler in the publisher's host changes data that somebody else has just changed,
publishing returns an `AggregateException` with the conflict in it. Return that error as any
other: the HTTP endpoint answers `409` with the code `concurrency-conflict`
([details](../reference/packages/NEvo.Messaging.Web.md#concurrency-conflicts)). The publisher
needs no code. An event from another host is different: `/dispatch` answers `500`, so the
sender can send it again.

**409 means that somebody else changed the data first. It does not promise that nothing was
stored:**

| Where the conflict happened | What is stored |
|---|---|
| In the transaction of the command, also in a handler that joined it | Nothing |
| In a handler with its own transaction (`RequiresNew`, `Suppress`) | Nothing of that handler. Other such handlers may have saved |
| In a handler of a parallel event | Nothing of that handler. The other handlers of the event may have saved |
| Without a transaction | Everything that was saved before the conflict |

In the last three cases, repeating the command can run a successful handler twice. Make such
handlers safe to repeat before you let a user or a client repeat on 409.

If two handlers of one event fail, the answer is `500`, also when both failures are conflicts.

## Verification

`dotnet build` confirms your handler satisfies `IEventHandler<TMessage>`; publishing the
event and observing every registered handler's side effect (e.g. each handler's own
`Console.WriteLine`) confirms all of them were discovered and invoked.

## Next steps

[Commands](commands.md) — for single-handler, write-side operations instead of
multi-handler fan-out. [Queries](queries.md) — for single-handler, typed-result
read-side operations.
