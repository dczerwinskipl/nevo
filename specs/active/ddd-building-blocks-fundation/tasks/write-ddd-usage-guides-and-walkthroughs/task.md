# Write DDD usage guide and update usage guides and walkthroughs

## Goal

Author the comprehensive consumer-facing DDD usage guide (`docs/usage/domain-driven-design.md`) and update the related usage guides and example walkthroughs so developers know when to use DDD (and when not to), how domain/integration events and typed ids behave, and how the Booking and Documents examples demonstrate these patterns (R4, R7, R19, R20, R23, R24, AC7, AC10, AC12, AC14).

## Scope

### Owns
- **New usage guide** (`docs/usage/domain-driven-design.md`, matching `docs/templates/guide-doc-template.md`):
  - **When to use DDD and when not to (R7):** contrast Booking's rich modules (`Availability`, `Reservations`) with its CRUD module (`RoomManagement`, no DDD package, still publishes integration events).
  - **Core building blocks:** `AggregateRoot<TId>`, `IDomainEventSource`, `IDomainEvent`, `IEntity<TId>`, `IAggregateRoot<TId>`, `ITypedId<TSelf, TValue>`, `Refusal`, `RefusalExtensions.ToException`, `IDomainEventHandler<T>`, `IIntegrationEventMapper<TAggregate>`, `IDomainEventDispatcher`, `AddDomainEventCheck<TDbContext>`, `ConvertTypedIds`.
  - **Host-level `DomainEventOptions` (F21):** explain that `DomainEventOptions` applies to the whole host; modules call parameterless `AddDomainEvents()` and only the host configures options.
  - **Life of a domain event contract (R20, I1–I8, D21, D27):** ordering, handler failures, ignoring errors -> `TransactionAbortedException`, domain-handler vs `IEventPublisher` error unwrapping (F18), re-entrant dispatch during domain phase vs publishing phase (F17), 32-round loop guard (explicitly noting it applies within a single dispatch call only, not across separate groups started from in-process integration event handlers — F32), repeated dispatch, rollback/abandon, and retries.
  - **Mapper grouping & splitting a dispatch (R24):** explain what one group is for `IIntegrationEventMapper`, show the concrete Booking split example (`[HoldGivenUp, Cancelled]` -> single `ReservationCancelled` vs two dispatches -> `PeriodGivenUp` + `ReservationCancelled`), and advise unit-testing every mapper because unmapped domain events stay silently private.
  - **Strongly typed IDs & their limits (AC17, F22):** per-module ID definitions, `ToString()` override (D26), `(Guid)r.HotelId` permission binding, `Id.Value` failing in EF Core `Where` (compare typed ids instead), and `ITypedId` not implementing `IComparable` (EF Core `OrderBy(x => x.Id)` works, in-memory `OrderBy`/`ThenBy` must use `.Value`).
  - **What the undispatched-event check guarantees and what it cannot see (AC7):** explicitly list `AsNoTracking`, work outside a NEvo transaction or opened directly on `IEfTransactionCoordinator`, hosts without registrations, and unsupported pooled `DbContext` types.
  - **DDD pattern verdicts table (R4, R23, AC12):** evaluate Entities, Aggregate Roots, Value Objects, Strongly Typed IDs, Domain Events, Integration Events, Domain Services, Domain Policies, Factories, Repositories, and Specifications — each with an explicit verdict (framework building block / application code / not recommended), reason, and verified link to code in `examples/BookingSystem/` or `samples/NEvo.Documentation.Samples/`.
- **Updated usage guides & walkthroughs:**
  - `docs/usage/README.md` (add `domain-driven-design.md` to guide index).
  - `docs/usage/events.md` (domain events vs integration events decision guide; removal of `[DomainEvent]`).
  - `docs/usage/event-sourcing.md` (plain `IDomainEvent` events, `IIntegrationEventMapper`, `Id`/`CreatedAt` guidance, migration note per R19/AC14).
  - `docs/usage/transactional-execution.md` (`ITransactionValidator` usage and `Abandon`).
  - `docs/usage/choosing-packages.md` (when to add `NEvo.Ddd`, `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework`, and when to omit them for CRUD modules).
  - `docs/usage/cross-service-messaging.md` (update links into refactored Booking handlers and mappers).
  - `docs/usage/troubleshooting.md` (add `UndispatchedDomainEventsException`, `DomainEventConfigurationException` startup/registration mistakes, 32-round limit, EF `Id.Value` `Where` failure, and in-memory typed-id `OrderBy` failure).
  - `docs/usage/example-app-walkthrough.md` (update Booking walkthrough to reflect migrated Reservations & Availability and CRUD RoomManagement without DDD — AC10).
  - `examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/WALKTHROUGH.md` (update Documents walkthrough for plain events and mapper).
  - `docs/index.generated.md` (refreshed via `nevo-specflow docs check --write`).

### Out of scope
- Any `.cs` or `.csproj` edits (docs-only Task).

## Requirements & Contracts

1. Every link to `examples/BookingSystem/` and `samples/NEvo.Documentation.Samples/` points to real, verified files created/updated by the preceding Tasks (AC12).
2. All front matter, doc IDs, internal links, and generated index pass `nevo-specflow docs check`.

## Verification

Docs-only Task: run `nevo-specflow docs check --write` followed by `nevo-specflow docs check` and confirm a clean pass with zero errors.

### Verification commands
```bash
nevo-specflow docs check --write
nevo-specflow docs check
```
