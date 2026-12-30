# Add integration event mapping API, custom check, and state-mapping validation

## Goal

Implement the mapping API, additive inheritance, custom non-EF undispatched-event check, `ITransactionValidator` contract clarification, and event-sourcing state-mapping refusal specified in `code-readability.md` (N-1, N-2, N-4, N-5, N-6) and `api-draft.md` (D18, D28, D33–D38, AC4, AC7, AC11, AC14, AC18), including F41 (non-host state-mapping check).

## Scope

### Owns
- **N-1 & N-2 (`src/NEvo.Messaging.Ddd/`):**
  - Replace `IntegrationEventMapperRegistration.cs` with internal `IntegrationEventRegistration.cs` and `IntegrationEventMappings.cs`.
  - Add both overloads of `AddIntegrationEventMapping<TAggregate, TDomainEvent, TIntegrationEvent>` (`Func<TDomainEvent, TIntegrationEvent>` with `where TAggregate : class`, and `Func<TAggregate, TDomainEvent, TIntegrationEvent>` with `where TAggregate : class, IDomainEventSource`).
  - Allow any number of independent mappings and `IIntegrationEventMapper<TAggregate>` registrations per aggregate, from any slice of a module (D34, D35).
  - Enforce registration guards throwing `DomainEventConfigurationException`:
    - `TAggregate` is an interface or implements neither `IDomainEventSource` nor `IAggregateRoot<TId>` (D28).
    - `TDomainEvent` is abstract or an interface (D28).
    - Duplicate mapping (same aggregate, domain event, integration event) or duplicate mapper class — **also across base and derived aggregate classes**, naming both classes in the error (D36).
  - Implement additive inheritance and deterministic ordering in `IntegrationEventMappings` + `DomainEventDispatcher` (D36):
    1. Mappings first, in the order domain events were raised; for one event, base class first (by inheritance depth), then registration order.
    2. Mappers second, base class first, then registration order.
    3. Refuse null returned from a mapping (naming both event types) or yielded by a mapper (naming the mapper) with `DomainEventConfigurationException` before anything is published.
    4. If a mapping asks for the aggregate (`Func<TAggregate, TDomainEvent, TIntegrationEvent>`) and only events are dispatched (`DispatchAsync<TAggregate>(events, ct)`), return `Left(DomainEventConfigurationException)` before publishing.
- **N-4 (`src/NEvo.Ddd/`, `src/NEvo.Ddd.EntityFramework/`, `src/NEvo.Messaging.Ddd/`):**
  - Move `UndispatchedDomainEventsException` from `NEvo.Ddd.EntityFramework` to `NEvo.Ddd` (D37) so EF Core and custom non-EF checks report the same public exception type.
  - Add `AddCustomDomainEventCheck<TValidator>(this IServiceCollection services) where TValidator : class, ITransactionValidator` in `NEvo.Messaging.Ddd`, registering `TValidator` as scoped `ITransactionValidator` and an internal `CustomDomainEventCheckMarker` implementing `NEvo.Ddd`'s check-registration marker (D18, D37).
  - Update the missing-check error message in `DomainEventStartupValidator` to name both `AddDomainEventCheck<TDbContext>()` and `AddCustomDomainEventCheck<TValidator>()`.
  - Confirm that a host with a custom check next to an unchecked `DbContext` that stores aggregates is still allowed when no EF check is registered, and that adding `AddDomainEventCheck<TDbContext>()` for one context still catches any other unchecked `DbContext` at start (D37).
- **N-5 (`src/NEvo.Transactions/Extensibility/ITransactionValidator.cs`):**
  - Update XML comments only (no code change) to match `api-draft.md`: a validator only reads and answers, rollback is local, and `Abandon` forgets notes rather than compensating other systems (D38).
- **N-6 + F41 (`src/NEvo.Ddd.EventSourcing/EventSourcingStartupValidator.cs` & non-host check):**
  - Fail startup with `DomainEventConfigurationException` when any mapping or mapper is registered for a class derived from an aggregate registered with `AddEventSourcing` (i.e. one of its states, such as `EditableDocument` of `Document`), naming the aggregate to register it for (D36).
  - **F41:** Run this same state-mapping validation **even without a Generic Host** (plain `ServiceProvider`, e.g., inside `AggregateDeciderProvider` or on first event-sourced dispatch) so a mapping for `EditableDocument` is never silently ignored when no host runs `ValidateOnStart`.
- **Tests:**
  - Follow `code-readability.md#tests-that-change` strictly: among existing tests, only `IntegrationEventMapperTests.Dispatch_DerivedAggregate_UsesItsOwnMapperElseTheOneOfItsBase` changes (becomes `Dispatch_DerivedAggregate_UsesTheMapperOfItsBaseAndItsOwn`), plus `TestHost.cs` and `TestDomain.cs` helpers in `NEvo.Messaging.Ddd.Tests`. If any other existing test fails, stop and report it.
  - Add `IntegrationEventMappingTests` in `tests/NEvo.Messaging.Ddd.Tests/` covering: one and several mappings of an event, mapping with the aggregate (verifying it sees post-handler state), dispatching events without an aggregate when a mapping needs the aggregate, base and derived classes registered in both orders, mappers alongside mappings and their order, a mapping that throws, null from a mapping and from a mapper, and every refused registration (interface/non-aggregate, abstract/interface domain event, duplicate mapping/mapper on same class and across base/derived).
  - Add `CustomDomainEventCheckTests` in `tests/NEvo.Messaging.Ddd.Tests/` proving a host without EF Core starts, catches forgotten events, and abandons on rollback using **public types only** (AC7, D37).
  - Add `MappingInheritanceTests` in `tests/NEvo.Ddd.EventSourcing.Tests/` covering: base class and aggregate registrations, state-class registration refused at host startup, **and** state-class registration refused without a Generic Host on plain `ServiceProvider` (F41).
  - Test isolation note (agent note `b06baad4`): when a test dispatches against two hosts or two DI scopes in one method, isolate each in its own `Task.Run` or `IMessageContextAccessor.BeginScope` because `CommandDispatcher`/`EventPublisher`/`QueryDispatcher` leave `MessageContext` in the caller's `AsyncLocal`.

### Out of scope
- Readability refactoring F-1 through F-9 and `docs/development/coding-conventions.md` (`simplify-framework-code-and-conventions`).
- Booking and Documents refactoring B-1 through B-7 (`simplify-booking-and-documents-with-mappings`).
- Ordering sample project N-3 (`add-ddd-and-ordering-samples`).

## Requirements & Contracts

1. All new tests follow R8 / AC13 (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert phases and pass each project's automated naming test).
2. Checklist items 1–7 from `code-readability.md#checklist-for-the-final-review` (code & test aspects) are satisfied by this Task.

## Verification commands

Run each test project separately (`dotnet test` accepts a single project per invocation):
```bash
dotnet build
dotnet test tests/NEvo.Ddd.Tests
dotnet test tests/NEvo.Messaging.Ddd.Tests
dotnet test tests/NEvo.Ddd.EntityFramework.Tests
dotnet test tests/NEvo.Ddd.EventSourcing.Tests
dotnet test tests/NEvo.Transactions.Tests
dotnet test tests/NEvo.EventSourcingExample.Tests
```
