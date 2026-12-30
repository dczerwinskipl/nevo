# Expose internal EF context list and create NEvo.Ddd.EntityFramework

## Goal

Expose internal transaction-context access in `NEvo.EntityFramework` and create `NEvo.Ddd.EntityFramework` providing the pre-commit undispatched-domain-events check, startup `DbContext` check validation, and `ConvertTypedIds` model conventions (R1, R15, R17, R21, R22, D1, D2, D18–D20, D29).

## Scope

### Owns
- `src/NEvo.EntityFramework/`:
  - Add `InternalsVisibleTo` for `NEvo.Ddd.EntityFramework`.
  - Expose internal access to the registered transactional `DbContext` types and active contexts of a transaction (do **not** collect or dispatch domain events in `NEvo.EntityFramework` — F16).
- `src/NEvo.Ddd.EntityFramework/NEvo.Ddd.EntityFramework.csproj` (new; added to `NEvo.sln`; references ONLY `NEvo.Ddd` and `NEvo.EntityFramework` — must **not** reference `NEvo.Messaging` or `NEvo.Messaging.Ddd`).
- `src/NEvo.Ddd.EntityFramework/`:
  - `UndispatchedDomainEventsException` (`namespace NEvo.Ddd.EntityFramework`, inherits `InvalidOperationException`, names aggregate/event types, never entity values).
  - `TypedIdConventions.ConvertTypedIds(this ModelConfigurationBuilder builder, Assembly assembly)` (`namespace Microsoft.EntityFrameworkCore`): configures EF Core value converters for every `ITypedId<TSelf, TValue>` in `assembly` so typed ids store as their underlying `TValue` column with no schema change.
  - `AddDomainEventCheck<TDbContext>(this IServiceCollection services) where TDbContext : DbContext` (`namespace Microsoft.Extensions.DependencyInjection`):
    - Registers the internal check marker from `NEvo.Ddd` (D18) so `NEvo.Messaging.Ddd` detects the check at startup.
    - Tracks `IDomainEventSource` aggregates saved on `TDbContext` (capturing deleted aggregates before they leave the `ChangeTracker` on `SaveChanges`) scoped to the active transaction.
    - Registers a scoped `ITransactionValidator` whose `ValidateAsync` inspects both saved notes and current `ChangeTracker` entries across all checked contexts of the transaction, returning `Left(UndispatchedDomainEventsException)` if any waiting domain event remains.
    - Implements `Abandon(ITransactionBoundary)` (D19, D20, F12): clears per-transaction notes **and** drains (`TakeDomainEvents()`) waiting events from noted/tracked aggregates so a subsequent transaction in the same DI scope gets no false alarm and publishes nothing from the rolled-back transaction.
    - Startup validation (throwing `DomainEventConfigurationException` from `NEvo.Ddd` — D29/F20): when at least one `AddDomainEventCheck` is registered, fail startup if (a) any other `DbContext` in NEvo transactions has entity types implementing `IDomainEventSource` without `AddDomainEventCheck`, or (b) a context with `AddDomainEventCheck` does not participate in NEvo transactions (`AddTransactionalDbContext`). Idempotent when called repeatedly for the same `TDbContext`.
- `tests/NEvo.Ddd.EntityFramework.Tests/` (new; added to `NEvo.sln`).

### Out of scope
- Pooled `DbContext` support (explicitly unsupported; documented in DDD guide).
- Changes to `NEvo.Messaging.EntityFramework` or `NEvo.Authorization` (no changes needed — F16, F5).

## Requirements & Contracts

1. **Package boundary (AC1, R18)**: `NEvo.Ddd.EntityFramework` references only `NEvo.Ddd` and `NEvo.EntityFramework` (never `NEvo.Messaging` or `NEvo.Messaging.Ddd`).
2. **Undispatched event check guarantees (AC7, AC16)**:
   - Detects forgotten events on new, added-only, loaded-and-unchanged, modified, and **deleted** aggregates.
   - Detects forgotten events in a second `DbContext` participating in the same transaction.
   - Works for commands, `ITransactionalExecutor` (closure and service-resolved), nested commands, and `RequiresNew`.
   - Zero false alarms when a nested command runs while an outer aggregate still holds events, when `RequiresNew` runs while an outer aggregate holds events, or when a subsequent transaction runs in the same DI scope after a prior transaction failed (returned `Left` or threw) (F12, D19).
   - Works cleanly across transaction retries (fresh scope, fresh aggregates).
3. **Startup exception consistency (D29/F20)**: both `DbContext` startup misconfigurations throw `NEvo.Ddd.DomainEventConfigurationException` (not plain `InvalidOperationException`).
4. **Typed IDs (AC17)**:
   - `ConvertTypedIds` supports EF Core `==`, `Contains`, `FindAsync`, `OrderBy`, and `(Guid)entity.TypedId` cast inside `NEvo.Authorization.EntityFramework` queries, single-object checks, and bulk updates.
   - EF Core ignores `DomainEvents` on both `AggregateRoot<TId>` and a hand-written `IDomainEventSource`.
   - Audit `ChangeCapture` and outbox `OrderKey` format typed ids as their plain value via `IFormattable`.

## Testing & Verification

- Follow R8 / AC13 in `tests/NEvo.Ddd.EntityFramework.Tests/` (`UnitOfWork_StateUnderTest_ExpectedBehavior`, visible phases, plus automated three-part naming reflection test).
- Include package boundary test confirming `NEvo.Ddd.EntityFramework` does not reach `NEvo.Messaging*`.
- Cover all rows of the check table on SQLite and `Category=SqlServer` (deleted aggregate, multiple `DbContext` types, `RequiresNew` isolation and inner-failure rollback, transaction retry) (AC7, AC16).
- Cover all **four** AC3 atomicity cases end-to-end with `NEvo.Messaging.Ddd` + `NEvo.Messaging.EntityFramework` outbox (aggregate change, domain event handler effects, and outbox rows committed together or nothing stored):
  1. **Success** (all three committed atomically),
  2. **Failing domain event handler** (aggregate change, handler effects, and outbox rows all rolled back),
  3. **Failing commit** (commit failure injected or database constraint/trigger error at commit -> nothing stored in aggregate tables, handler tables, or outbox),
  4. **Lost race** (optimistic concurrency conflict on SQL Server — covered here and reinforced by Booking's `Category=SqlServer` race tests).
- Cover both startup `DbContext` errors asserting `DomainEventConfigurationException` (D29/F20).
- Cover all `ConvertTypedIds` + authorization + audit + order-key + hand-written `IDomainEventSource` cases (AC17).

### Verification commands
Run each test project separately (`dotnet test` accepts a single project per invocation):
```bash
dotnet build
dotnet test tests/NEvo.Ddd.EntityFramework.Tests
dotnet test tests/NEvo.EntityFramework.Tests
dotnet test tests/NEvo.Messaging.EntityFramework.Tests
```
(When `NEVO_TEST_SQLSERVER` is configured, confirm `Category=SqlServer` tests pass; if SQL Server is unavailable locally, report that explicitly.)
