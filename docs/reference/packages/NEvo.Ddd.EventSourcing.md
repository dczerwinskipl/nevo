---
id: packages.nevo-ddd-eventsourcing
type: reference
title: NEvo.Ddd.EventSourcing
status: current
dependencies:
  - NEvo.Ddd
  - NEvo.Messaging.Ddd
  - NEvo.Messaging.Cqrs
  - NEvo.Messaging
summary: >
  Event-sourced aggregates: decide (command -> events) and evolve (events -> state)
  building blocks, wired into the NEvo.Messaging.Cqrs command pipeline. The registered
  default IEventStreamStore (FakeEventStore) is a real, working in-memory store with
  correct optimistic-concurrency semantics — not a production-durable one. See
  Limitations.
tags: [experimental]
read_when:
  - inspecting NEvo.Ddd.EventSourcing types, handlers, and limitations
---

# NEvo.Ddd.EventSourcing

**Status: experimental.** The command-handling, registration, and authorization API
surface is stable and safe to build on; the persistence layer stays experimental
because no real, durable `IEventStreamStore` provider ships in this repository yet. See
`docs/development/event-sourcing.md` § "Status" for the precise split before starting
any change here.

## Purpose

`NEvo.Ddd.EventSourcing` implements a decider/evolver pattern for event-sourced
aggregates: a **decider** turns a command (plus the aggregate's current state, if any)
into a list of domain events; an **evolver** folds events into aggregate state. Commands
are adapted into the standard `NEvo.Messaging` handler pipeline, so dispatch goes
through the same `ICommandDispatcher`/`IMessageProcessor` path as any other command (see
[`NEvo.Messaging.Cqrs.md`](NEvo.Messaging.Cqrs.md)).

## When to use

Modeling a domain as event-sourced aggregates behind ordinary NEvo commands/queries, in
a service that can tolerate the persistence layer's current limitations (see
"Limitations"). See [`docs/usage/event-sourcing.md`](../../usage/event-sourcing.md) for
the consumer-facing guide and `docs/development/event-sourcing.md` for maintainer-facing
architecture before changing this package itself.

## When not to use

For a real, durable production event store today — the only registered
`IEventStreamStore` is in-memory. If you need durable persistence now, this package
is not yet the right tool; a real provider is future specification work.

## Responsibilities

- Define the command/event contracts (the aggregate contract `IAggregateRoot<TId>` is in
  [`NEvo.Ddd`](NEvo.Ddd.md)): `IAggregateCommand<TAggregate, TId>`, `ICreateAggregateCommand<TAggregate, TId>`
  (declared but never referenced in resolution logic), `IAggregateEvent<TAggregate,
  TId>`.
- Define the persistence boundary: `IEventStreamStore` (raw stream read/append) and
  `IAggregateRepository` (rehydration + append, composing `IEventStreamStore` with the
  evolver) — see `IAggregateRepository.cs`.
- Discover and invoke deciders/evolvers reflectively from a set of registered aggregate
  types (`Deciding/`: `IDecider`, `IAggregateMethodDecider`, `AggregateDecider`,
  `IDeciderRegistry`, `IAggregateDeciderProvider`; `Evolving/`: `IEvolver`,
  `AggregateEvolver`, `IEvolverRegistry`), including per-invocation decision-method
  parameter injection (`Deciding/IDecisionMethodParameterResolver.cs`).
- Coordinate the shared load → authorize → decide → append → dispatch lifecycle
  (`Executing/EventSourcedCommandExecutor.cs`) for both command-handling approaches.
- Adapt both command-handling approaches into `NEvo.Messaging`'s `IMessageHandler` pipeline
  (`Handling/`): the aggregate-method convention (`DeciderCommandHandler`,
  `DeciderCommandHandlerAdapter`, `DeciderCommandHandlerProvider`, registered
  `HandlerRole.Fallback`) and the explicit `IEventSourcedCommandHandler<TCommand,
  TAggregate, TId>` (`EventSourcedCommandHandlerAdapter`,
  `EventSourcedCommandHandlerAdapterFactory`).
- Define the aggregate-aware authorization extension point
  (`Executing/IAggregateAuthorization.cs`, default `AllowAllAggregateAuthorization`).

## Dependencies

Depends on `NEvo.Ddd`, `NEvo.Messaging.Ddd`, `NEvo.Messaging.Cqrs` and `NEvo.Messaging` — see
`src/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.csproj`'s `ProjectReference` entries.
**No** reference to `NEvo.Messaging.Authorization` — the aggregate-aware authorization
hook's contract lives in this package without needing one; a concrete implementation of
that hook (e.g. an application's own `IAggregateAuthorization<...>`) is free to
reference `NEvo.Messaging.Authorization` itself. See
`docs/development/package-boundaries.md`.

## Public surface

Grounded directly in `src/NEvo.Ddd.EventSourcing/**/*.cs`.

```csharp
public interface IAggregateCommand<TAggregate, TId> where TAggregate : IAggregateRoot<TId> where TId : notnull
{ TId StreamId { get; } }

public interface IAggregateEvent<TAggregate, TId> : IDomainEvent
    where TAggregate : IAggregateRoot<TId> where TId : notnull
{ TId StreamId { get; } }

public interface IEventStreamStore
{
    EitherAsync<Exception, Unit> AppendEventsAsync<TAggregate, TId>(
        TId streamId, IEnumerable<IAggregateEvent<TAggregate, TId>> events,
        ExpectedStreamState expectedState, CancellationToken ct)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;

    EitherAsync<Exception, Option<(IEnumerable<IAggregateEvent<TAggregate, TId>> Events, int Version)>>
        LoadEventsStreamAsync<TAggregate, TId>(TId streamId, CancellationToken ct)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;
}

public interface IAggregateRepository
{
    EitherAsync<Exception, Unit> AppendEventsAsync<TAggregate, TId>(
        TId streamId, IEnumerable<IAggregateEvent<TAggregate, TId>> events,
        ExpectedStreamState expectedState, CancellationToken ct)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;

    EitherAsync<Exception, Option<(TAggregate Aggregate, int Version)>>
        LoadAggregateAsync<TAggregate, TId>(TId streamId, CancellationToken ct)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;
}

public abstract record ExpectedStreamState
{
    public sealed record NoStreamState : ExpectedStreamState;
    public sealed record ExactState(int Version) : ExpectedStreamState;
    public static ExpectedStreamState NoStream { get; }
    public static ExpectedStreamState Exact(int version);
}
```

```csharp
public interface IDecider
{
    IEnumerable<DeciderDescription> GetDeciderDescriptions();
    bool CanHandle<TCommand, TAggregate, TId>(TCommand command)
        where TCommand : Command, IAggregateCommand<TAggregate, TId>
        where TAggregate : IAggregateRoot<TId> where TId : notnull;
    EitherAsync<Exception, IEnumerable<IAggregateEvent<TAggregate, TId>>> DecideAsync<TAggregate, TId>(
        Option<TAggregate> aggregate, IAggregateCommand<TAggregate, TId> command, CancellationToken ct)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;
}

public interface IAggregateMethodDecider
{
    EitherAsync<Exception, IEnumerable<IAggregateEvent<TAggregate, TId>>> DecideAsync<TAggregate, TId>(
        Option<TAggregate> aggregate, IAggregateCommand<TAggregate, TId> command, CancellationToken ct)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;
}

public interface IEvolver
{
    Either<Exception, TAggregate> Evolve<TAggregate, TId>(Option<TAggregate> aggregate, IAggregateEvent<TAggregate, TId> @event)
        where TAggregate : IAggregateRoot<TId> where TId : notnull;
}

public interface IEventSourcedCommandHandler<TCommand, TAggregate, TId>
    where TCommand : Command, IAggregateCommand<TAggregate, TId>
    where TAggregate : IAggregateRoot<TId> where TId : notnull
{
    EitherAsync<Exception, IEnumerable<IAggregateEvent<TAggregate, TId>>> HandleAsync(
        TCommand command, Option<TAggregate> aggregate, CancellationToken ct);
}

public interface IAggregateAuthorization<TCommand, TAggregate, TId>
    where TCommand : Command, IAggregateCommand<TAggregate, TId>
    where TAggregate : IAggregateRoot<TId> where TId : notnull
{
    EitherAsync<Exception, Unit> AuthorizeAsync(
        TCommand command, Option<TAggregate> aggregate, IMessageContext context, CancellationToken ct);
}
```

`AggregateDecider`/`AggregateEvolver` discover the actual decide/evolve methods on your
aggregate types via reflection (`AggregateDeciderExtractor`/`AggregateEvolverExtractor`)
— you write plain methods on your aggregate, not implementations of `IDecider`/
`IEvolver` yourself. By convention (seen in
`examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/Domain/Document.cs`): a decide method
takes the command, optionally followed by additional framework-resolved parameters
(e.g. `ICurrentIdentity`), and returns `Either<Exception, IEnumerable<TEvent>>`
(e.g. `Create(CreateDocument)`, `Approve(ApproveDocument, ICurrentIdentity)`); an evolve method takes an event and returns the new aggregate state (e.g.
`Apply(DocumentCreated)` — evolving can change the aggregate's runtime type, not just
mutate it in place).

`EventSourcedCommandExecutor.ExecuteAsync` is the actual shared command-handling flow
for both levels: `IAggregateRepository.LoadAggregateAsync` → `IAggregateAuthorization.
AuthorizeAsync` → a caller-supplied `decide` delegate (either `IDecider.DecideAsync` for
the convention, or an explicit `IEventSourcedCommandHandler.HandleAsync`) →
`IAggregateRepository.AppendEventsAsync` (with `ExpectedStreamState` computed from the
loaded state) → `IDomainEventDispatcher.DispatchAsync<TAggregate>`, append always before
dispatch. See `docs/development/event-sourcing.md` for the full lifecycle and
authorization-ownership details.

`AggregateConcurrencyException`, the conflict of a stream append, derives from
[`ConcurrencyConflictException`](NEvo.Transactions.md#concurrency-conflicts). It keeps its name,
message and data. It is now also an `InvalidOperationException`, and a transaction never retries
it, also not through `TransactionRetryOptions.ShouldRetry`. See
[what changes for existing code](NEvo.Transactions.md#what-changes-for-existing-code).

## Domain events

Aggregate events are plain `IDomainEvent` types, **private** to their bounded context. They must not derive from
`NEvo.Messaging.Events.Event`, and they have no `Id` or `CreatedAt`. A time or a person that matters to the business is a
property of the event, filled from the command or a decision parameter. Technical values, such as a record id or the time of
storing, belong to the record of the `IEventStreamStore`.

```csharp
public record DocumentApproved(Guid DocumentId, string ApprovedBy) : IAggregateEvent<Document, Guid>
{
    public Guid StreamId => DocumentId;
}
```

After the append, the executor gives the events to the
[`IDomainEventDispatcher`](NEvo.Messaging.Ddd.md): `IDomainEventHandler<T>` handlers of the same context run, and the
mappings and mappers of the aggregate make integration events:

```csharp
services.AddIntegrationEventMapping<Document, DocumentApproved, DocumentWasApproved>(e => new(e.DocumentId));
```

`AddIntegrationEventMapping` and `IIntegrationEventMapper<TAggregate>` work as
[described for every aggregate](NEvo.Messaging.Ddd.md#what-an-aggregate-announces), except that a mapping cannot ask for the
aggregate, which only returns its events. A class derived from a registered aggregate is one of its **states**, and events
are dispatched for the aggregate the command names. So a mapping or mapper for a state would never run and is refused; the
error names the aggregate to register it for. A registration for a base class of the aggregate applies to it.

`AddEventSourcing` does not switch on the rules of `AddDomainEvents()`: no transaction and no check are required.

### What is refused

| Refused | Where |
|---|---|
| A decision or `Apply` method of a registered aggregate whose event derives from `Event` | At the start of a Generic Host, all at once; without one, when the deciders or evolvers are built |
| Such an event returned by a hand-written handler | By the executor, before anything is stored |
| Such an event given to the dispatcher | By the dispatcher |
| A mapping or mapper for a state of a registered aggregate | At the start of a Generic Host; without one, when the executor is created, before anything is stored |

All fail with `DomainEventConfigurationException`, which the executor and the dispatcher return as `Left`.

## Migrating from published aggregate events

Until now aggregate events derived from `Event` and the executor published each of them.

| Change | Who is affected | What to do | If it is forgotten |
|---|---|---|---|
| `DomainEventAttribute` removed from `NEvo.Messaging` | Events marked `[DomainEvent]` | `[PrivateMessage]` for a message that stays in the host, or a domain event | Does not compile |
| `IAggregateRoot<TId>` moved from `NEvo.Ddd.EventSourcing` to `NEvo.Ddd` | Every event-sourced aggregate | `using NEvo.Ddd;` | Does not compile |
| `IProjectable<TId>` removed | Code that used it directly | `IEntity<TId>` | Does not compile |
| Aggregate events must **not** derive from `Event` | Every event of an event-sourced aggregate | Remove `: Event` | The host does not start, or the executor refuses the event before storing it |
| `Id` and `CreatedAt` of aggregate events are gone | Code and tests that read them; owners of an `IEventStreamStore` | A time that matters to the business becomes a property of the event, filled from the command. Technical values belong to the record of the store | Does not compile. **A store that serializes events must keep both values itself if it needs them** |
| Aggregate events are no longer published | `IEventHandler<T>` for them, receivers in other hosts, outbox routes | Inside the bounded context: `IDomainEventHandler<T>`. For others: an integration event and `AddIntegrationEventMapping`, or a mapper | `IEventHandler<T>` does not compile, a route stops the start. **A receiver in another host simply hears nothing**: check them by hand |
| The constructor of `EventSourcedCommandExecutor` takes `IDomainEventDispatcher` | Code and tests that create it by hand | Pass the dispatcher or a test double | Does not compile |

## Configuration

```csharp
builder.Services.AddMessages();          // NEvo.Messaging
builder.Services.AddCommands();          // NEvo.Messaging.Cqrs
builder.Services.AddEventSourcing(
    options => options.UseAggregateMethodFallback = true,   // default; additive overload
    typeof(MyAggregate), typeof(MyOtherAggregate));
```

`AddEventSourcing` registers, all via `TryAdd*` (idempotent): `IEventStreamStore` →
`FakeEventStore` (in-memory), `IAggregateRepository` → `AggregateRepository`,
`IEvolverRegistry`/`IDeciderRegistry`/`IAggregateDeciderProvider`, `IEventSourcedCommandExecutor`,
`IAggregateAuthorization<,,>` → `AllowAllAggregateAuthorization<,,>` (permit-everything
default), and — only when `EventSourcingOptions.UseAggregateMethodFallback` is `true`
(the default) — the convention route's `IMessageHandlerProvider`. The older
`AddEventSourcing(params Type[])` overload still compiles, delegating to the options
overload with defaults.

## Limitations

- **No real, durable event store ships in this package.** The registered default,
  `FakeEventStore` (`src/NEvo.Ddd.EventSourcing/ServiceCollectionExtensions.cs`), is a
  real in-memory implementation with correct optimistic-concurrency semantics (not a
  discard-everything stub) — but it holds everything in memory for the process's
  lifetime only. A PostgreSQL/Marten/Kurrent-style provider is future specification
  work.
- No snapshot support, no event schema versioning/upcasting, no persisted-projection
  mechanism — see `docs/development/event-sourcing.md` § "Known open questions".
- Events are stored before they are dispatched. If a handler fails, events in a store outside the transaction stay stored.
- `ICreateAggregateCommand<TAggregate, TId>` is declared but never referenced by any
  resolution logic — create-vs-mutate is inferred purely from `Option<TAggregate>` being
  `None`/`Some`.

## Related packages

- [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md), [`NEvo.Messaging`](NEvo.Messaging.md)
  — both real dependencies; decider-backed commands are `Command`s dispatched through
  the normal CQRS/messaging pipeline.
- [`NEvo.Ddd`](NEvo.Ddd.md), [`NEvo.Messaging.Ddd`](NEvo.Messaging.Ddd.md) — the aggregate and event contracts, the
  dispatcher and the mappings.
- `NEvo.Authorization` — not a dependency of this package, but where
  `ICurrentIdentity` and `PermissionDeniedException` live; a decision method may
  request `ICurrentIdentity` via parameter injection without this package
  referencing that one.

## Examples and tests

- `examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api` — the canonical, runnable
  reference implementation: aggregate-method convention handling, message-level permission,
  decision-method parameter injection, both `MapCommandEndpoint`/`MapQueryEndpoint`
  mappings. See its own `WALKTHROUGH.md`.
- `tests/NEvo.Ddd.EventSourcing.Tests/Fixtures/Document.cs`,
  `DocumentCommands.cs`, `DocumentEvents.cs` — the decide/evolve fixture used by this
  package's own test suite.
- `tests/NEvo.Ddd.EventSourcing.Tests/Deciding/AggregateDeciderTests.cs`,
  `AggregateDeciderExtractorTests.cs`, `AggregateDeciderParameterInjectionTests.cs`,
  `DeciderCommandHandlerTests.cs`, `Evolving/AggregateEvolverTests.cs`,
  `AggregateDeciderEvolverIntegrationTests.cs`, `Executing/
  AllowAllAggregateAuthorizationTests.cs`, `FakeEventStoreExpectedStreamStateTests.cs` —
  the primary coverage for reflection-based discovery, parameter injection, the
  decide/append/evolve flow, and expected-stream-state/concurrency behavior.
