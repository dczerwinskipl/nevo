---
id: packages.nevo-messaging
type: reference
title: NEvo.Messaging
status: current
dependencies:
  - NEvo.Core
  - NEvo.Transactions
summary: >
  Message processing pipeline: dispatch, middleware chain, handler resolution, context
  propagation, and opt-in inbox/outbox abstractions. The foundation every
  NEvo.Messaging.* extension package builds on.
read_when:
  - inspecting NEvo.Messaging pipeline, middleware, and context contracts
---

# NEvo.Messaging

This is a package-level overview (purpose, dependencies, registration, when to reach for
what). For the pipeline execution order, middleware chain details, and full interface
signatures, see the deep-dive maintainer docs linked throughout — this doc does not
duplicate their content. For a task-oriented "how do I dispatch a command / publish an
event" walkthrough, see `docs/usage/commands.md` and `docs/usage/events.md`.

## When to use

Whenever you need message dispatch, middleware, or the event pub/sub pattern — this is
the foundation every messaging extension package builds on. Most consumers reach it
indirectly through `NEvo.Messaging.Cqrs` (commands) rather than using it standalone.

## When not to use

If you only need the `Either<Exception, T>`/middleware primitives without any message
dispatch concept, [`NEvo.Core`](NEvo.Core.md) alone is sufficient.

## Purpose

`NEvo.Messaging` is the core message-processing pipeline: dispatching a message through
a configurable middleware chain, selecting a processing strategy (single-handler command
vs. multi-handler event, sequential or parallel), resolving handlers, and invoking them —
all through the `Either<Exception, T>` convention inherited from
[`NEvo.Core`](NEvo.Core.md). It also defines the opt-in inbox (idempotency) and outbox
(transactional publishing) abstractions used by messaging extension packages.

## Responsibilities

- Define the message contract (`IMessage`, `IMessage<TResult>`) and handler contract
  (`IMessageHandler`).
- Dispatch messages through `IMessageProcessor`, executing the middleware chain and
  invoking the resolved handler(s) — see `docs/development/messaging-pipeline.md` for
  the full execution order.
- Propagate cross-cutting context (correlation/causation IDs, ambient feature storage)
  via `IMessageContext`/`IMessageContextAccessor` — see
  `docs/development/message-context.md` for the full contract.
- Provide opt-in idempotency (`IMessageInbox`), transactional-publish (`IMessageOutbox`),
  and repeatable user operations (`IRepeatableMessage`, `IOperationStore`, `IOperationCaller`,
  `AddOperations()`) abstractions — see `docs/development/inbox-outbox.md` and
  `docs/usage/repeatable-operations.md`.
- Define the event side of messaging (`NEvo.Messaging.Events` namespace: `Event`,
  `IEventHandler<T>`, `IEventPublisher`) — unlike commands, this lives in
  `NEvo.Messaging` itself, not `NEvo.Messaging.Cqrs`. See "Public surface" below.

## Dependencies

Depends on `NEvo.Core` and `NEvo.Transactions` — see `src/NEvo.Messaging/NEvo.Messaging.csproj`'s
`ProjectReference` entries and `docs/development/package-boundaries.md`. `NEvo.Messaging` does
not depend on any of its own extension packages (`*.Cqrs`, `*.Authorization`, `*.Web`,
`*.EntityFramework`) — dependencies flow the other way (package-boundaries.md rule 4).

## Public surface

The message contract is small; everything else (processing strategies, handler
registry, middleware) is covered in the linked maintainer docs.

```csharp
public interface IMessage
{
    Guid Id { get; }
    DateTime CreatedAt { get; }
}

public interface IMessage<TResult> : IMessage { }
```

`IMessageHandler` (what you implement to handle a message) carries a
`MessageHandlerDescription` used for reflection-based registration, and
`HandleAsync(IMessage, IMessageContext, CancellationToken) -> Task<Either<Exception,
object>>` — see `docs/development/messaging-pipeline.md` § "Handler registration" for
how handlers are discovered and adapted.

**Breaking change.** `MessageHandlerAdapterBase<TMessageGroup>` and the two adapter
types built on it — `CommandHandlerAdapter` (`NEvo.Messaging.Cqrs`) and
`EventHandlerAdapter` — were `public` types and have been **removed**. They are
replaced by one shared, public, non-generic `MessageHandlerAdapter` (in this package's
`NEvo.Messaging.Handling` namespace) that `CommandHandlerAdapterFactory`,
`EventHandlerAdapterFactory`, and `QueryHandlerAdapterFactory` all construct. This only
affects code that referenced one of the three removed types directly — the documented
`ICommandHandler<T>`/`IEventHandler<T>`/`IMessageHandlerFactory` extension surface is
unaffected. `MessageHandlerAdapter` is not itself a documented extension point; it is
constructed by the factories above, never by third-party code.

### Reserved headers (`NEvo.Messaging.Context`)

```csharp
public static class ReservedHeaders
{
    public const string Prefix = "nevo-auth-";              // case-insensitive
    public static bool IsReserved(string key);
    public static (MessageContextHeaders Headers, IReadOnlyList<string> Removed) Strip(IReadOnlyDictionary<string, string> headers);
}

public interface IInboundHeaderPolicy
{
    Either<Exception, Unit> Admit(IReadOnlyList<string> removedReservedKeys, IMessageContext context);
}

public class ResourceNotFoundException(string message) : Exception(message);

public class MessageRefusedException(string code, string message) : Exception(message)
{
    public string Code { get; }   // stable, for example "room.not-available"
}
```

Reserved headers are framework-owned and never cross an untrusted boundary. They are
stripped at `/dispatch` ingress, by `OutboxMessagePublishStrategy` before the outbox
persists, on save and restore in the EF outbox, and on REST egress.
`AddMessages()` registers an admit-all `IInboundHeaderPolicy` with `TryAdd`; register your
own first to reject messages that carried reserved keys. `ResourceNotFoundException` is
the intentional not-found result that `NEvo.Messaging.Web` maps to 404. `MessageRefusedException` is an expected business "no"
of a handler, which it maps to 409; a module may derive its own type, and callers compare the `Code`.

`NEvo.Messaging.Outbox` also has the failure for a receiver that gave no usable answer:

```csharp
public class MessageReceiverUnavailableException(string receiver, bool reached, Exception innerException) : Exception
{
    public string Receiver { get; }
    public bool Reached { get; }   // false when the way to the receiver seems broken
}
```

The same message may be sent again, although the receiver may have handled it. `/dispatch` of `NEvo.Messaging.Web` treats it as
[transient](../../development/failure-semantics.md), whatever its cause is. The REST client of
[`NEvo.Messaging.Web`](NEvo.Messaging.Web.md#how-the-caller-reads-an-answer) returns it.

### Repeatable operations (`NEvo.Messaging.Operations`)

Opt-in at-most-once execution for user-retried commands (see [Repeatable operations](../../usage/repeatable-operations.md)):

```csharp
namespace NEvo.Messaging.Operations;

public interface IRepeatableMessage : IMessage { Guid OperationId { get; } }

public sealed class OperationOptions
{
    public TimeSpan Retention { get; set; } = TimeSpan.FromDays(7);
}

public interface IOperationCaller
{
    Either<Exception, string> Identify(IMessageHandler handler, IMessage message, IMessageContext context);
}

public interface IOperationStore
{
    Task<Either<Exception, Option<OperationEntry>>> ClaimAsync(OperationEntry entry, CancellationToken cancellationToken);
    Task<Either<Exception, Unit>> SetResultAsync(OperationKey key, string result, CancellationToken cancellationToken);
    Task<Either<Exception, int>> RemoveAsync(DateTimeOffset before, int atMost, CancellationToken cancellationToken);
}

public sealed record OperationKey(string Caller, Guid OperationId);
public sealed record OperationEntry(OperationKey Key, string Fingerprint, DateTimeOffset ExpiresAt, string? Code = null, string? Detail = null, string? Result = null);
public class MalformedMessageException(string code, string message) : Exception(message) { public string Code { get; } }

// Microsoft.Extensions.DependencyInjection
public static IServiceCollection AddOperations(this IServiceCollection services, Action<OperationOptions>? configure = null);
```

`AddOperations()` registers the two stage-350 middlewares (`MessageProcessingStage.Operation = 350`,
`MessageProcessingHandlerStage.Operation = 350`). Any registered handler for an `IRepeatableMessage`
without `AddOperations()` fails startup validation (`ValidateOnStart`) and runtime dispatch.
Results stored for replay must remain safe to disclose throughout `Retention`.

### Events (`NEvo.Messaging.Events`)

```csharp
public record Event : Message;

public interface IEventHandler<in TMessage> where TMessage : Event
{
    Task<Either<Exception, Unit>> HandleAsync(TMessage message, IMessageContext messageContext, CancellationToken cancellationToken);
}

public interface IEventPublisher
{
    Task<Either<Exception, Unit>> PublishAsync(Event @event, CancellationToken cancellationToken);
}
```

Unlike a command (exactly one handler expected), an event can have **multiple**
handlers, processed either sequentially or in parallel
(`SequentialEventProcessingStrategy`/`ParallelEventProcessingStrategy`, both
registered by `AddEvents()` below) — see `docs/development/messaging-pipeline.md` for
how the processing strategy is selected per message, and
`docs/development/failure-semantics.md` for what happens when one of several handlers
fails.

The `[DomainEvent]` attribute (`DomainEventAttribute`) has been **removed**. Use `[PrivateMessage]` for a message that stays
in the host, or a domain event of [`NEvo.Ddd`](NEvo.Ddd.md), handled through
[`NEvo.Messaging.Ddd`](NEvo.Messaging.Ddd.md).

**The in-process message** is internal to NEvo: it carries a domain event through the pipeline and changes its behaviour
in seven places (sequential, stops at the first failure, joins the publisher's transaction, no inbox, handlers get the
content, no envelope in or out, so `/dispatch` refuses it, and telemetry names the content). See
[the pipeline](../../development/messaging-pipeline.md#the-in-process-message) and how
[domain and integration events fail](../../development/failure-semantics.md#domain-events-and-integration-events).

### Outbox delivery storage (`NEvo.Messaging.Outbox`)

`IOutboxDeliveryStore` is the storage side of delivering the outbox to several receivers. It is separate from `IMessageOutbox`, so
an implementation of that interface does not change. `NEvo.Messaging.EntityFramework` implements it; an application can register
its own.

```csharp
public sealed record OutboxDelivery(MessageEnvelopeDto Message, string Receiver, int Attempts, int Deferrals, Guid LeaseId, DateTime LeasedUntil);

public sealed record UndeliveredEvent(Guid MessageId, string MessageType, string Receiver, string? Key, OutboxDeliveryStatus Status,
    int Attempts, int Deferrals, DateTime? NextAttemptAt, string? LastError, int Behind);

public enum OutboxDeliveryStatus { Waiting, SetAside }

public interface IOutboxDeliveryStore
{
    Task<Either<Exception, Unit>> SaveAsync(MessageEnvelopeDto message, IReadOnlyCollection<string> receivers, CancellationToken cancellationToken = default);
    Task<Either<Exception, IReadOnlyList<OutboxDelivery>>> LeaseAsync(IReadOnlyCollection<string> receivers, int count, TimeSpan duration, CancellationToken cancellationToken = default);

    Task<Either<Exception, bool>> CompleteAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> ReleaseAsync(OutboxDelivery delivery, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> DeferAsync(OutboxDelivery delivery, string error, DateTime retryAt, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> FailAsync(OutboxDelivery delivery, string error, DateTime? retryAt, CancellationToken cancellationToken = default);

    Task<Either<Exception, IReadOnlyList<UndeliveredEvent>>> GetUndeliveredAsync(int count, string? receiver = null, string? key = null, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> RetryAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
    Task<Either<Exception, bool>> DiscardAsync(Guid messageId, string receiver, CancellationToken cancellationToken = default);
}
```

A row is **undelivered** while it waits or is set aside.

- `SaveAsync` stores one row per receiver in the active transaction. The key of the order is `PartitionKey` of the envelope.
- `LeaseAsync` takes, for a limited time, only the first undelivered event of each key and receiver. Rows with the fewest
  deferrals come first, then the order of publishing. Events without a key do not wait for each other. A set aside row holds
  back the later ones with its key. A row that cannot be read is set aside and does not stop the others.
- The four calls that settle a delivery return `Right(false)` when another worker or an operator has changed the row since.
  `ReleaseAsync` leaves the row as it was, `DeferAsync` counts a deferral, `FailAsync` counts an attempt and, with a `null` time,
  sets the row aside. Times are in UTC.
- `RetryAsync` and `DiscardAsync` work for every undelivered row that no worker holds. `RetryAsync` also sets both counters back
  to zero. `GetUndeliveredAsync` lists set aside rows first, then rows with an error, then the others; `Behind` counts the later
  events of the same key and receiver.

### Publishing to several receivers (`NEvo.Messaging.Outbox`)

With the outbox delivery, registered by
[`AddEntityFrameworkOutboxDelivery`](NEvo.Messaging.EntityFramework.md#outbox-delivery), an event can have handlers in this host
and several receivers elsewhere. The
[worker](#delivery-of-the-outbox-nevomessagingoutbox) of that package sends the rows.

```csharp
public sealed class OutboxDeliveryOptions
{
    public OutboxDeliveryOptions Route(Type eventType, params string[] receivers);   // exact type; calls add receivers
    public int BatchSize { get; set; } = 20;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(1);
    public TimeSpan LeaseDuration { get; set; } = TimeSpan.FromSeconds(30);
    public int MaxAttempts { get; set; } = 10;
    public TimeSpan MaxPause { get; set; } = TimeSpan.FromMinutes(5);
}

public class EventWithoutReceiverException(Type eventType) : InvalidOperationException;
```

| Published event | Result |
|---|---|
| Handlers here and receivers elsewhere | One row per receiver is stored first, then the handlers run. Rows and handlers that **join** the active transaction commit or roll back together |
| Parallel or isolated (`RequiresNew`, `Suppress`) handlers here | They commit on their own. Their work stays when the rows are rolled back, and they can run again when the publisher repeats |
| Neither a handler here nor a receiver | `Left(EventWithoutReceiverException)` |
| Outside a transaction | The rows are saved at once. A handler that fails afterwards does not take them back |

- A `[PrivateMessage]` event stays in process and is never stored.
- When the event cannot be stored, no handler runs. That failure, `EventWithoutReceiverException` included, marks the active
  transaction rollback-only, so a publisher that ignores it cannot commit.
- A handler with its own transaction writes while the publisher's rows are already written. SQLite has one writer, so such a
  handler of a sequential event is locked out there.
- With only `AddOutbox()` nothing of this applies: one row without a receiver is stored, and no handler of this host runs.

**Order key.** A property with `[PartitionKey]` (`NEvo.Messaging.Attributes`) gives the key of the order: the value as invariant
text (dates and times in the round-trip format), or `Type:value` when `Type` is set. Events of one key are delivered to a
receiver in the order of publishing. An event without the attribute, or with a `null` value, has no order. Two such properties
make publishing return `Left(InvalidOperationException)`. The column holds at most 255 characters.

```csharp
public sealed record ReservationCancelled([property: PartitionKey(Type = "reservation")] Guid ReservationId) : Event;
```

**Breaking change.** `PartitionKeyAttribute` and `PartitionKeyTypeAttribute` moved from the misspelled namespace
`NEvo.Messaging.Attribues` to `NEvo.Messaging.Attributes`. The former namespace is gone; change the `using`.

### Delivery of the outbox (`NEvo.Messaging.Outbox`)

```csharp
public interface IOutboxTransport
{
    string Receiver { get; }
    Task<Either<Exception, Unit>> SendAsync(MessageEnvelopeDto message, CancellationToken cancellationToken);
}
```

A transport is the way to one receiver. The worker of
[`AddEntityFrameworkOutboxDelivery`](NEvo.Messaging.EntityFramework.md#outbox-delivery) runs one loop per transport, so a slow
receiver does not delay another one. It takes up to `BatchSize` rows for `LeaseDuration` and sends them one after the other;
with nothing to take it waits `PollInterval`. Every message has its own service scope, from which the transport is resolved, and
its own message context with the headers of the message.

| What `SendAsync` returns | What happens with the event |
|---|---|
| Success | Marked as published |
| `Left(MessageReceiverUnavailableException)` | Deferred, not counted, without a limit. Later events of its key wait |
| Any other `Left`, or a thrown exception | Counted. After `MaxAttempts` the event is set aside and logged as an error |
| No result when the lease ends (the token is cancelled) | Deferred, not counted |

- **Pauses** start at one second and double up to `MaxPause`. With the defaults an event is set aside after about eight and a
  half minutes.
- **A receiver is paused** only after three different events in a row were not reached (`Reached` = false) without a success
  between them. The rows the worker still holds are released. After the pause one more such answer pauses it again, until an
  event arrives.
- **Delivery is at least once.** An event is sent again when its outcome could not be recorded, so the receiver needs the inbox.
  Recording is repeated a few times first, for example after a deadlock.
- A later row of a batch is sent only while at least half of its lease is left; otherwise it is released and taken again.
- When the host stops, the running call is cancelled and the rows are released. A transport that ignores the token delays the
  stop, and its row comes back when the lease ends.

### Local transactions and persistence

`AddTransactionalMessaging()` installs the retry (500), message transaction (300) and
handler transaction (400) stages. They are adapters over the engine in
[`NEvo.Transactions`](NEvo.Transactions.md), which owns the policy types, the retry loop
and the ambient scope; the same engine serves `ITransactionalExecutor`, and both share
one `TransactionalOptions` instance (`TransactionalMessagingOptions` forwards
`DefaultIsolationLevel`, `DefaultStoreKey`, `DefaultRetryMode` and `Retry`). Supply an
`ITransactionProvider` (`NEvo.Transactions.Extensibility`) for local boundaries. `TransactionalMessagingOptions` supports
`ForMessage<TMessage>` and `ForHandler<THandler>` overrides alongside `[Transactional]`.
`Required` joins or starts, `Supports` joins when available, `RequiresNew` isolates
a new transaction and `Suppress` runs outside it. Automatic replay defaults to disabled.
Read `context.GetTransactionContext()` for transaction state through
`ITransactionContext`; the engine scope tree is the only holder of transaction state.
For isolated handlers,
`IMessageContext.CreateChildContext` copies headers and `IMessageContextAccessor.BeginScope`
installs the child until the returned scope is disposed.

`AddEvents` defaults to sequential execution. Use `EventProcessingOptions` or
`[EventExecution]` for parallel handlers. `MessageProcessingStage` and
`MessageProcessingHandlerStage` order middleware independently of registration order.
`AddInbox` configures `InboxOptions` and `AddOutbox` supplies an external publish
strategy, which stores an event instead of running its handlers in this host. See [async store contracts](../../development/inbox-outbox.md).

`NEvo.Messaging.Transactions.IsolatedHandlerException` (still in Messaging) identifies a failed
sequential `RequiresNew` or `Suppress` handler. Inspect `HandlerType`,
`Propagation` and `InnerException` on each wrapper in the event's
`AggregateException.InnerExceptions`. See [publisher decisions](../../development/failure-semantics.md).

When a handler throws or returns an error, `MessageHandlerAdapter` asks the registered
`ITransactionProvider` to
[translate a concurrency conflict](NEvo.Transactions.md#concurrency-conflicts) before it marks
the transaction rollback-only, with or without a transaction. Without a usable provider the
error of the handler stays. Publishing still returns an `AggregateException`. See
[what changes for existing code](NEvo.Transactions.md#what-changes-for-existing-code).

### Migrating from the interim transaction API

| Previous behavior | Current behavior | Migration |
|---|---|---|
| `TransactionPolicy.RetryMode` (then `ResolvedTransactionPolicy`) defaulted to `Disabled` | It defaults to `Default`. Explicit `Disabled` overrides `DefaultRetryMode`. | In custom `IMessageTransactionPolicyContributor` implementations, leave `RetryMode` unset to inherit configuration. Set `Disabled` to opt out. |
| Consumers could access the transaction feature directly | `TransactionExecutionContext` is removed. | Replace direct feature access with `context.GetTransactionContext()`. |
| Transaction types lived in `NEvo.Messaging.Transactions` | `TransactionPropagation`, `TransactionRetryMode`, `TransactionPolicy` (was `ResolvedTransactionPolicy`), the transaction exceptions and `TransactionalOptions` are in `NEvo.Transactions`; `ITransactionProvider`, `ITransactionBoundary`, `ITransactionContext`, `TransactionOptions` and `TransactionCompletionState` are in `NEvo.Transactions.Extensibility`. | Update `using` directives and rename `ResolvedTransactionPolicy`. Members are unchanged. `[Transactional]`, `TransactionalMessagingOptions` and `IMessageTransactionPolicyContributor` stay in `NEvo.Messaging.Transactions`. |

## Configuration

```csharp
builder.Services.AddMessages();
builder.Services.AddEvents(); // registers IEventPublisher and event handler discovery
```

`AddMessages()` registers (per `src/NEvo.Messaging/ServiceCollectionExtensions.cs`):
the handler registry/provider (reflection-based discovery), `IMessageContextAccessor`,
the default `CorrelationIdMessageProcessingMiddleware`/
`CausationIdMessageProcessingMiddleware`/`TelemetryMessageProcessingMiddleware`,
`IMessageProcessor`, `IMessageContextProvider`, internal dispatch/publish strategies,
and transport defaults (`IMessageEnvelopeMapper`, `IMessageSerializer`,
`IMessageTypeMapper`). Additional middleware is registered via
`AddMessageProcessingMiddleware<T>()` / `AddMessageProcessingHandlerMiddleware<T>()`.
Inbox/outbox are **not** registered by `AddMessages()` — both are opt-in (see
`docs/development/inbox-outbox.md`) and require an explicit implementation registration
(e.g. from `NEvo.Messaging.EntityFramework`).

`AddEvents()` is a separate call (per `src/NEvo.Messaging/Events/
ServiceCollectionExtensions.cs`): registers the event handler adapter factory, both
sequential/parallel processing strategies, `IEventPublisher`, and the default event
publish-strategy factory. Call it alongside `AddMessages()` if you publish or handle
events, not just commands.

## Limitations

- Command handler resolution requires exactly one handler —
  `MoreThanOneHandlerFoundException` if multiple are found for the same command type
  (events allow multiple handlers).
- Outbox partition-assignment semantics are not yet implemented — see
  `docs/development/failure-semantics.md` § "Outbox partition-assignment semantics".
- This package has no hosted service: the outbox delivery worker is in `NEvo.Messaging.EntityFramework`.

## Related packages

- [`NEvo.Core`](NEvo.Core.md) — provides the middleware primitive this package's
  pipeline is built on.
- [`NEvo.Transactions`](NEvo.Transactions.md) — the transaction engine the transactional
  stages adapt.
- [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md),
  [`NEvo.Messaging.Authorization`](NEvo.Messaging.Authorization.md),
  [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md),
  [`NEvo.Messaging.EntityFramework`](NEvo.Messaging.EntityFramework.md) — extension
  packages that depend on this one.

## Examples and tests

`tests/NEvo.Messaging.Tests/` — the primary coverage for pipeline dispatch, middleware
chain execution, and handler resolution.
