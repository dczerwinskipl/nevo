# Add in-process message to NEvo.Messaging and create NEvo.Messaging.Ddd

## Goal

Introduce the internal in-process message concept in `NEvo.Messaging` (removing `[DomainEvent]`) and create `NEvo.Messaging.Ddd` implementing domain event dispatch, integration event mapping, refusal translation, and startup/registration configuration validation (R1, R3, R5, R10, R14, R16, R20, R24, D3–D6, D11, D13–D18, D21–D23, D25, D27–D29).

## Scope

### Owns
- `src/NEvo.Messaging/`:
  - Remove `Events/Attributes/DomainEventAttribute.cs` (D14).
  - Expose `InternalsVisibleTo` for `NEvo.Messaging.Ddd`.
  - Add internal in-process message contract (e.g., `IInProcessMessage`) and apply its **seven** pipeline rules (F23):
    1. Execution mode: always sequential regardless of host default (even if default is `Parallel`).
    2. Sequential strategy: stops at the first failing handler, with or without a transaction.
    3. Transaction policy: always joins the caller's transaction regardless of `TransactionalMessagingOptions.DefaultSequentialEventPropagation` (`Suppress`, `RequiresNew`, `Supports`) (D16). Without an active transaction, opens one if the host has transactions.
    4. Inbox (message-level and handler-level): skipped.
    5. Handler call: invokes handlers with the inner payload event, not the envelope.
    6. Envelope mapper (both directions): refuses serialization and deserialization — covers `/dispatch` (D11), outbox, and REST dispatch. Other messages (including `[PrivateMessage]` and unmarked commands/events) remain unchanged (R1, AC1, AC6).
    7. Telemetry: records the inner domain event type name, not the internal envelope type.
- `src/NEvo.Messaging.Ddd/NEvo.Messaging.Ddd.csproj` (new; added to `NEvo.sln`; references ONLY `NEvo.Ddd` and `NEvo.Messaging`; `InternalsVisibleTo` for `NEvo.Ddd.EventSourcing` and `NEvo.Messaging.Ddd.Tests`).
- `src/NEvo.Messaging.Ddd/`:
  - `IDomainEventHandler<in TEvent> where TEvent : IDomainEvent`
  - `IIntegrationEventMapper<TAggregate>`
  - `IDomainEventDispatcher` (both `DispatchAsync(IDomainEventSource, CancellationToken)` and `DispatchAsync<TAggregate>(IEnumerable<IDomainEvent>, CancellationToken)` — D25)
  - `DomainEventOptions` (`RequireTransaction = true`, `RequireUndispatchedEventCheck = true`; XML docs clearly stating host-wide scope — F21)
  - `RefusalExtensions.ToException(this Refusal)` returning `MessageRefusedException`
  - Internal domain event envelope implementing `NEvo.Messaging`'s in-process message + handler adapter/provider so `IDomainEventHandler<TEvent>` integrates cleanly with `MessageHandlerExtractorConfiguration`
  - Dispatcher implementation enforcing all invariants I1–I8, D16, D17, D21 (F17), D22, D27 (F18)
  - DI registration (`Microsoft.Extensions.DependencyInjection`):
    - `AddDomainEvents(Action<DomainEventOptions>? configure = null)` (enables state-based transaction & check rules — D17)
    - Internal registration helper for `NEvo.Ddd.EventSourcing` (registers dispatcher without enabling state-based rules — D17)
    - `AddIntegrationEventMapper<TAggregate, TMapper>()` with `where TAggregate : class` and runtime validation (D28/F19)
  - Startup validation using `IValidateOptions<...>` + `.ValidateOnStart()` from `Microsoft.Extensions.Options` (matching `NEvo.Authorization` without adding `Microsoft.Extensions.Hosting.Abstractions`), with first-dispatch fallback when no Generic Host runs options validation on start
- `tests/NEvo.Messaging.Tests/`: add non-DDD independence test confirming a standard messaging host loads no `NEvo.Ddd*` assembly (AC1), plus characterization tests as needed before editing `NEvo.Messaging`.
- `tests/NEvo.Messaging.Ddd.Tests/` (new; added to `NEvo.sln`).

### Out of scope
- EF Core undispatched-event check (`NEvo.Ddd.EntityFramework`).
- Event sourcing migration (`migrate-event-sourcing-to-ddd`).
- Changing `/dispatch` behavior for `[PrivateMessage]` or commands (R1, D11).

## Requirements & Contracts

1. **Dispatch lifecycle (I1–I6, D21/F17)**:
   - Take events from aggregate before calling the first handler of each round (I2); never put events back on failure.
   - Process events strictly in raised order, running all handlers for one event before starting the next (I1).
   - Loop while the same aggregate has newly raised events, capped at 32 rounds (`InvalidOperationException` as `Left` if exceeded) (I3).
   - While domain events of an aggregate are being handled, a re-entrant `DispatchAsync(sameAggregate)` joins the running dispatch and returns `Right(unit)` immediately so the outer loop handles the new events and runs the mapper once with all events (I4, D21).
   - **Publishing phase (F17 / D21):** end the running-dispatch tracking for that aggregate **after the mapper finishes and before calling `IEventPublisher`**, so an in-process integration event handler that mutates and dispatches the same aggregate starts a new independent dispatch group of its own (never silently drops events).
   - A handler changing *another* aggregate dispatches that other aggregate as its own group (I5).
   - A second `DispatchAsync` on an aggregate with no waiting events is a no-op returning `Right(unit)` (I6).
   - Refuse any event deriving from `Event` with `DomainEventConfigurationException` as `Left` (D22).
   - Check `CancellationToken` before each event; pass it to handlers and `IEventPublisher`; return `OperationCanceledException` as `Left`.
2. **Error handling & rollback (D5, D27/F18)**:
   - `DispatchAsync` never throws; handler or mapper exceptions become `Left`.
   - Any `Left` (from a domain event handler, mapper, or `IEventPublisher`) marks the active transaction for rollback so even if the caller ignores the `Left`, the command ends with `TransactionAbortedException` wrapping the cause.
   - **Unwrapping rule (D27/F18):** unwrap errors from **domain event handlers** (so `MessageRefusedException` arrives directly for HTTP 409); pass errors from **`IEventPublisher` through unchanged** (do NOT unwrap `AggregateException` from in-process integration event handlers).
3. **Mapper registration & lookup (D28/F19)**:
   - Signature: `AddIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services) where TAggregate : class where TMapper : class, IIntegrationEventMapper<TAggregate>`.
   - At registration, throw `DomainEventConfigurationException` if `TAggregate` is an interface, if `TAggregate` implements neither `IDomainEventSource` nor `IAggregateRoot<>`, or if a mapper is already registered for `TAggregate`.
   - Lookup walks the runtime type of the aggregate and its base classes (so one mapper for a base aggregate serves derived state subclasses).
   - Scoped lifetime.
4. **Startup validation (all throwing `DomainEventConfigurationException` from `NEvo.Ddd` — D29/F20)**:
   - Report all problems in the startup check group at once.
   - Check: (a) domain event handler with `RequiresNew` or `Suppress` via `[Transactional]` attribute or `ForHandler<T>` (D16); (b) `IEventHandler<T>` handling an `IDomainEvent` type; (c) handler for an abstract event or interface (D23); (d) outbox route configured for an `IDomainEvent`; (e) `AddDomainEvents()` registered without the internal check marker from `NEvo.Ddd` (D18) when `RequireUndispatchedEventCheck == true` (not enforced when registered only via `AddEventSourcing()` — D17).
   - Without a Generic Host, run the same checks on first dispatch.

## Testing & Verification

- Follow R8 / AC13 in `tests/NEvo.Messaging.Ddd.Tests/` (`UnitOfWork_StateUnderTest_ExpectedBehavior`, visible phases, plus automated three-part naming reflection test).
- Cover every single row of:
  - In-process message table (all 7 rows: sequential despite `Parallel`, stops on first failure with and without transaction, joins caller tx despite `Suppress`/`RequiresNew`/`Supports`, skips message & handler inbox, delivers event payload, envelope mapper refuses both directions including `/dispatch`, outbox, and REST dispatch, telemetry reports domain event type name) (AC6).
  - Rules I1–I8 including re-entrant dispatch during domain event phase AND during in-process integration publishing phase (F17) (AC15).
  - Failure table: 3rd of 5 handlers fails; caller ignores handler failure & mapper failure -> `TransactionAbortedException`; domain handler `MessageRefusedException` unwrapped; `IEventPublisher` failure preserved unchanged (F18); >32 rounds -> `InvalidOperationException`; no transaction -> `DomainEventConfigurationException` (and allowed when `RequireTransaction = false`); event deriving from `Event` -> `DomainEventConfigurationException`; cancellation (AC15).
  - Mapper: none, 1-to-1, many-to-1, 1-to-many, 1 vs 2 dispatches, base-class lookup, invalid interface/non-aggregate/duplicate registration throwing `DomainEventConfigurationException` (AC4, F19).
  - All 5 startup error rows (with Generic Host and first-dispatch fallback), plus event-sourcing-only mode starting without check or transactions (AC7, AC14).
  - Non-DDD messaging host loads no `NEvo.Ddd*` assembly and existing `/dispatch` + messaging tests pass unchanged (AC1, AC6).

### Verification commands
Run each test project separately (`dotnet test` accepts a single project/solution per invocation), then run the full solution suite before finishing to verify AC1 across all existing messaging, CQRS, audit, authorization, and IAM hosts:
```bash
dotnet build
dotnet test tests/NEvo.Messaging.Tests
dotnet test tests/NEvo.Messaging.Web.Tests
dotnet test tests/NEvo.Messaging.Ddd.Tests
dotnet test tests/NEvo.Messaging.EntityFramework.Tests
dotnet test
```
