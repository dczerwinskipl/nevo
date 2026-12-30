# Migrate NEvo.Ddd.EventSourcing and Documents example to DDD events and mapper

## Goal

Migrate `NEvo.Ddd.EventSourcing`, its test suite, and the Documents example so event-sourced aggregates raise plain private `IDomainEvent` records, dispatch through `IDomainEventDispatcher`, and publish integration events only through explicit `IIntegrationEventMapper<TAggregate>` implementations (R9, R10, R19, D7, D12, D17, D22, D25, AC4, AC7, AC14).

## Scope

### Owns
- `src/NEvo.Ddd.EventSourcing/`:
  - Add `ProjectReference` to `NEvo.Messaging.Ddd`.
  - Update `IAggregateEvent<TAggregate, TId> : IDomainEvent where TAggregate : IAggregateRoot<TId> where TId : notnull`.
  - Update `EventSourcedCommandExecutor(IAggregateRepository repository, IDomainEventDispatcher dispatcher)`:
    - Refuse any aggregate event deriving from `NEvo.Messaging.Events.Event` **before** storing to `IEventStreamStore`, returning `Left(DomainEventConfigurationException)` (D22).
    - Dispatch stored events via `dispatcher.DispatchAsync<TAggregate>(events, cancellationToken)` (D25).
  - Update convention discovery (`AggregateDeciderExtractor`, `AggregateEvolverExtractor`, etc.): require `IDomainEvent` and reject types deriving from `Event`.
  - Update `AddEventSourcing(...)`:
    - Register the dispatcher using `NEvo.Messaging.Ddd`'s internal registration helper so an event-sourcing-only host requires **neither** transactions nor `AddDomainEventCheck` (D17, F11).
    - Add startup validation checking decision **and** `Apply` methods of every registered aggregate for any event deriving from `Event` (covers handwritten `IEventSourcedCommandHandler` aggregates too — D22, F14), throwing `DomainEventConfigurationException`.
- `examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/`:
  - Migrate `Document` aggregate events to plain `IDomainEvent` records (remove `: Event`; add explicit business timestamp property where needed instead of `Event.CreatedAt`).
  - Add one public integration event (e.g., `DocumentWasApproved : Event`) and `DocumentEventMapper : IIntegrationEventMapper<Document>` registered with `AddIntegrationEventMapper<Document, DocumentEventMapper>()` (matching `api-draft.md`), and migrate any in-context handlers to `IDomainEventHandler<T>` so event sourcing has a real compiled mapper example for R10, AC4, and `WALKTHROUGH.md`.
  - Keep the host free of transactions and EF check to prove D17.
- `tests/NEvo.Ddd.EventSourcing.Tests/` and `tests/NEvo.EventSourcingExample.Tests/`.

### Out of scope
- Durable event store, snapshots, or event versioning (non-goal).
- Touching leftover `tests/NEvo.Ddd.EventSourcing/NEvo.Ddd.EventSourcing.Tests.csproj` or `.github/workflows/dotnet.yml` (deferred per owner decision).

## Requirements & Contracts

1. **Loud failure on old event forms (AC14, D22)**:
   - Startup fails with `DomainEventConfigurationException` when a registered aggregate has a decision or `Apply` method referencing an event that derives from `Event`.
   - `EventSourcedCommandExecutor` refuses an `Event`-derived event before calling `IEventStreamStore.AppendAsync` (store remains untouched).
   - Old `IEventHandler<T>` for an `IDomainEvent` or an outbox route for an `IDomainEvent` is refused at build/start.
2. **Event-sourcing-only host (AC7, D17)**:
   - A host calling only `AddEventSourcing(...)` starts and dispatches cleanly with no transactions and no `AddDomainEventCheck`.
   - A host calling both `AddEventSourcing(...)` and `AddDomainEvents()` still enforces `AddDomainEventCheck` unless `RequireUndispatchedEventCheck = false`.
3. **Shared mapper (AC4, D7)**:
   - Base-class mapper `IIntegrationEventMapper<Document>` matches derived aggregate states (`EditableDocument`, `ApprovedDocument`).
   - Supports 0, 1, and many-to-1 / 1-to-many integration event mapping; unmapped domain events stay private.
4. **Existing failure semantics preserved**: events appended to an in-memory store outside a transaction remain stored if a domain event handler fails (documented trade-off).

## Testing & Verification

- Migrate all existing tests in `tests/NEvo.Ddd.EventSourcing.Tests` and `tests/NEvo.EventSourcingExample.Tests` to plain `IDomainEvent` events and `IDomainEventDispatcher`.
- Add new tests (following R8 naming `UnitOfWork_StateUnderTest_ExpectedBehavior` and visible phases — AC13) covering:
  - Startup refusal of `Event`-derived events on decision methods and on `Apply`-only methods (D22).
  - Executor refusal of `Event`-derived event **before** storing to `IEventStreamStore` (D22).
  - Event-sourcing-only host starts and executes commands without transactions or `AddDomainEventCheck` (D17, AC7).
  - Host combining `AddEventSourcing` + `AddDomainEvents` without check fails startup (D17, AC7).
  - `IIntegrationEventMapper<Document>` mapping 0/1/several events across `Document` subclasses (`EditableDocument`, `ApprovedDocument`) (AC4), including an end-to-end test in `NEvo.EventSourcingExample.Tests` verifying `DocumentEventMapper` publishes `DocumentWasApproved` when a document is approved while leaving unmapped domain events private.
  - Outbox route for an aggregate domain event refused at startup (AC14).

### Verification commands
Run each test project separately (`dotnet test` accepts a single project per invocation):
```bash
dotnet build
dotnet test tests/NEvo.Ddd.EventSourcing.Tests
dotnet test tests/NEvo.EventSourcingExample.Tests
```
