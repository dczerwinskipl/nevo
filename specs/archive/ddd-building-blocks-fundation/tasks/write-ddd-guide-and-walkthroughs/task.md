# Write DDD usage guide and update usage guides and walkthroughs

## Goal

Author the comprehensive consumer-facing DDD usage guide (`docs/usage/domain-driven-design.md`) and update the related usage guides and example walkthroughs so developers know when to use DDD (and when not to), how domain/integration events, mapping rules, custom checks, and typed ids work, and how the Booking, Documents, and Ordering examples demonstrate them (R4, R7, R19, R20, R23, R24, R25, D30–D38, AC7, AC10, AC12, AC14, AC18, plus note `30cfd6a9`).

## Scope

### Owns
- **New usage guide (`docs/usage/domain-driven-design.md`, matching `docs/templates/guide-doc-template.md`):**
  - **When to use DDD and when not to (R7):** contrast Booking's rich modules (`Availability`, `Reservations`) with its CRUD module (`RoomManagement`, no DDD package, still publishes integration events).
  - **Core building blocks:** `AggregateRoot<TId>`, `IDomainEventSource`, `IDomainEvent`, `IEntity<TId>`, `IAggregateRoot<TId>`, `ITypedId<TSelf, TValue>`, `Refusal`, `RefusalExtensions.ToException`, `IDomainEventHandler<T>`, `AddIntegrationEventMapping`, `IIntegrationEventMapper<TAggregate>`, `IDomainEventDispatcher`, `AddDomainEventCheck<TDbContext>`, `AddCustomDomainEventCheck<TValidator>`, `ConvertTypedIds`.
  - **Host-level `DomainEventOptions` (F21):** `DomainEventOptions` applies to the whole host; modules call parameterless `AddDomainEvents()` and only the host configures options.
  - **Life of a domain event contract (R20, I1–I8, D21, D27, F32):** ordering, handler failures, ignoring errors -> `TransactionAbortedException`, domain-handler vs `IEventPublisher` error unwrapping (F18), re-entrant dispatch during domain phase vs publishing phase (F17), 32-round loop guard (explicitly noting it applies within a single dispatch call only, not across separate groups started from in-process integration event handlers — F32), repeated dispatch, rollback/abandon, and retries.
  - **Announcing integration events (R10, R24, D32–D36, `code-readability.md`):**
    - Progress from the simplest case (one line with `AddIntegrationEventMapping`), through leaving events out with a comment explaining the business reason, several integration events from one domain event (including the overload receiving the aggregate, noting it sees post-handler state and does not compile for event sourcing), to `IIntegrationEventMapper<TAggregate>` for joining or summarizing events.
    - Include the **"I need / I use"** decision table from `code-readability.md`.
    - Explain **registration in the slice** (any number of mappings/mappers, module registers itself with one call), **additive inheritance** (base + derived add up; derived cannot switch off base; event-sourcing states are refused at start), and **order between mappings and mappers** (mappings first, then mappers; use one mapper class when cross-event order matters).
    - Explain **the group for a mapper is one dispatch call**, using the **`StockMoved` -> `StockLevelChanged`** split example from `samples/NEvo.Documentation.Samples/Ordering/` (not Booking, since `Cancel()` now raises only `Cancelled` per D32), and explain that cross-command aggregation (e.g., hourly sensor summary) belongs in a domain event handler + job/command. Recommend testing what each module announces.
  - **Strongly typed IDs & their limits (AC17, F22, D26):** per-module ID definitions, `ToString()` override, `(Guid)r.HotelId` permission binding, `Id.Value` failing in EF Core `Where` (compare typed ids instead), and `ITypedId` not implementing `IComparable` (EF Core `OrderBy(x => x.Id)` translates; in-memory `OrderBy`/`ThenBy` must use `.Value`).
  - **Undispatched-event checks, custom non-EF checks, and limits (AC7, D37, D38, note `30cfd6a9`):**
    - Explain `AddCustomDomainEventCheck<TValidator>()` for non-EF stores, explicitly warning that **a custom check does not cover EF Core `DbContext`s** (every `DbContext` storing aggregates still needs `AddDomainEventCheck<TDbContext>()`).
    - Explain that a validator only validates and local rollback is not external compensation (D38).
    - Explicitly list what the EF Core check cannot see: `AsNoTracking`, work outside a NEvo transaction or opened directly on `IEfTransactionCoordinator`, hosts without registrations, unsupported pooled `DbContext` types, an unchecked `DbContext` alongside only a custom check, **and** (from note `30cfd6a9`) an aggregate added and removed again before any save (EF Core stops tracking it).
    - Include the hand-written `IDomainEventSource` rule from note `30cfd6a9`: `DomainEvents` must have no setter (not even private) or be marked `[NotMapped]`, otherwise EF Core fails model building.
  - **DDD pattern verdicts table (R4, R23, AC12):** evaluate Entities, Aggregate Roots, Value Objects, Strongly Typed IDs, Domain Events, Integration Events, Domain Services, Domain Policies, Factories, Repositories, and Specifications — each with an explicit verdict, reason, and verified link to code in `examples/BookingSystem/` or `samples/NEvo.Documentation.Samples/`.
- **Updated usage guides & walkthroughs:**
  - `docs/usage/README.md` (add `domain-driven-design.md` to guide index).
  - `docs/usage/events.md` (domain events vs integration events decision guide; removal of `[DomainEvent]`).
  - `docs/usage/event-sourcing.md` (plain `IDomainEvent` events, `AddIntegrationEventMapping` / `IIntegrationEventMapper`, state-mapping refusal, `Id`/`CreatedAt` guidance, migration note per R19/AC14).
  - `docs/usage/transactional-execution.md` (`ITransactionValidator` validate-only contract, `Abandon`, local rollback vs compensation — D38).
  - `docs/usage/choosing-packages.md` (when to add `NEvo.Ddd`, `NEvo.Messaging.Ddd`, `NEvo.Ddd.EntityFramework`, and when to omit them for CRUD modules).
  - `docs/usage/cross-service-messaging.md` (update links into refactored Booking handlers and `ReservationIntegrationEvents.cs`).
  - `docs/usage/troubleshooting.md` (add `UndispatchedDomainEventsException`, `DomainEventConfigurationException` startup/registration mistakes including state-mapping refusal and null-return errors, 32-round limit, EF `Id.Value` `Where` failure, in-memory typed-id `OrderBy` failure, hand-written `IDomainEventSource` setter error from `30cfd6a9`, and `[Audited("operation.name")]` workaround on domain event handlers from `ef34a343`).
  - `docs/usage/example-app-walkthrough.md` (update Booking walkthrough to reflect migrated Reservations & Availability with `ReservationIntegrationEvents.cs` and CRUD RoomManagement without DDD — AC10).
  - `examples/EventSourcing/NEvo.EventSourcingExample.Documents.Api/WALKTHROUGH.md` (update Documents walkthrough for plain events and `DocumentIntegrationEvents.cs`).
  - `docs/index.generated.md` (refreshed via `nevo-specflow docs check --write`).

### Out of scope
- Any `.cs` or `.csproj` edits (docs-only Task).

## Requirements & Contracts

1. Every link to `examples/BookingSystem/` and `samples/NEvo.Documentation.Samples/` points to real, verified files created/updated by the preceding Tasks (AC12).
2. All code snippets follow the readability principles in `docs/development/coding-conventions.md` (R25, AC18), and every example announces its domain events or comments why not (checklist item 12).
3. Checklist items 5, 6, 7, 11, 12 from `code-readability.md#checklist-for-the-final-review` (guide/walkthrough portions) are satisfied.
4. All front matter, doc IDs, internal links, and generated index pass `nevo-specflow docs check`.

## Verification commands

Docs-only Task:
```bash
nevo-specflow docs check --write
nevo-specflow docs check
```
