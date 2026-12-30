# Add aggregate-aware batch mappers and close custom-check EF Core gap

## Goal

Implement the two framework enhancements approved from the final DDD review (`51cc79bd`, decisions D39 and D40):
1. Add aggregate-aware batch mappers (`IAggregateIntegrationEventMapper<in TAggregate>` and `AddAggregateIntegrationEventMapper<TAggregate, TMapper>()`) in `NEvo.Messaging.Ddd`, consistent with the existing aggregate-aware single-event mapping API.
2. Close the configuration gap where registering `AddCustomDomainEventCheck<TValidator>()` allowed an unchecked transactional EF Core `DbContext` storing `IDomainEventSource` aggregates to pass startup validation, using the smallest practical internal extension point while keeping `NEvo.Transactions` independent of DDD and EF Core.

## Scope

### Owns
- **1A — Aggregate-aware batch mappers (`src/NEvo.Messaging.Ddd/`):**
  - New public interface `IAggregateIntegrationEventMapper<in TAggregate> where TAggregate : IDomainEventSource` with:
    ```csharp
    IEnumerable<Event> Map(TAggregate aggregate, IReadOnlyList<IDomainEvent> raised);
    ```
    (XML doc notes that `aggregate` is seen as it is after domain event handlers have run, matching aggregate-aware single-event mappings.)
  - New public DI extension in `Microsoft.Extensions.DependencyInjection.DomainEventServiceCollectionExtensions`:
    ```csharp
    IServiceCollection AddAggregateIntegrationEventMapper<TAggregate, TMapper>(this IServiceCollection services)
        where TAggregate : class, IDomainEventSource
        where TMapper : class, IAggregateIntegrationEventMapper<TAggregate>;
    ```
  - Preserve all existing mapping & mapper guarantees (D34–D36, D39):
    - Multiple independent event-only and aggregate-aware batch mappers per aggregate, registered from any slice.
    - Additive inheritance: base class registrations apply to derived aggregates; deterministic ordering keeps single-event mappings first, followed by batch mappers (both event-only and aggregate-aware in the same mapper tier, ordered by base-class depth first, then registration order).
    - Duplicate detection across same class, base class, and derived class (throwing `DomainEventConfigurationException` naming both classes).
    - Reject interfaces at registration (`DomainEventConfigurationException`).
    - Reject null integration events yielded by the mapper before anything is published (`DomainEventConfigurationException` naming the mapper).
    - If `DispatchAsync<TAggregate>(IEnumerable<IDomainEvent> events, ct)` (events-only dispatch) runs and an aggregate-aware batch mapper applies to `TAggregate`, fail with `Left(DomainEventConfigurationException)` before publishing.
    - Any failure marks the active transaction rollback-only (D5).
    - Include aggregate-aware batch mapper registrations in `EventSourcingStartupValidator`'s state-mapping check (in case a hybrid class derives from an event-sourced aggregate).
- **2A — Close custom-check + unchecked EF Core `DbContext` gap (`src/NEvo.Transactions/`, `src/NEvo.EntityFramework/`, `src/NEvo.Ddd/`, `src/NEvo.Messaging.Ddd/`, `src/NEvo.Ddd.EntityFramework/`):**
  - Use the **smallest practical internal seam** — do **not** add general-purpose public persistence metadata or model-inspection APIs:
    - In `src/NEvo.Transactions/`: add `<InternalsVisibleTo Include="NEvo.EntityFramework" />` and `<InternalsVisibleTo Include="NEvo.Messaging.Ddd" />` (and `NEvo.Transactions.Tests`) and a minimal internal store-inspection interface (e.g., `ITransactionalStoreEntityTypes`) returning `(Type StoreType, IReadOnlyCollection<Type> EntityTypes)` for registered transactional stores. `NEvo.Transactions` stays 100% independent of DDD and EF Core (references only `NEvo.Core`).
    - In `src/NEvo.EntityFramework/`: expose `EfStoreRegistry` (or a small internal adapter registered by `AddTransactionalDbContext<TDbContext>()`) implementing that internal interface by inspecting `context.Model.GetEntityTypes()` inside an async scope (zero DDD knowledge).
    - In `src/NEvo.Ddd/`: add a minimal internal marker record (e.g., `DomainEventCheckedStore(Type StoreType)`) alongside `IDomainEventCheckMarker` (already `InternalsVisibleTo` `NEvo.Messaging.Ddd` and `NEvo.Ddd.EntityFramework`). `NEvo.Ddd` stays zero-dependency.
    - In `src/NEvo.Ddd.EntityFramework/`: `AddDomainEventCheck<TDbContext>()` registers `DomainEventCheckedStore(typeof(TDbContext))`. Keep the reverse startup check (`AddDomainEventCheck<TDbContext>()` on a context without `AddTransactionalDbContext`).
    - In `src/NEvo.Messaging.Ddd/`: `DomainEventStartupValidator` inspects any registered internal transactional stores whenever `AggregatesCollectEvents && RequireUndispatchedEventCheck`, and fails with `DomainEventConfigurationException` naming the unchecked `DbContext` and its `IDomainEventSource` types whenever a store holds aggregates that collect events and lacks a matching `DomainEventCheckedStore` — **even if `AddCustomDomainEventCheck<TValidator>()` is registered and `AddDomainEventCheck` was never called**, both at Generic Host startup and on first dispatch without a Generic Host.
- **Tests:**
  - In `tests/NEvo.Messaging.Ddd.Tests/`: add unit & integration tests (R8 naming `UnitOfWork_StateUnderTest_ExpectedBehavior` + visible phases) covering `IAggregateIntegrationEventMapper<TAggregate>` (single & multiple mappers, post-handler aggregate state, additive inheritance in both registration orders, ordering alongside mappings and event-only mappers, duplicate detection across base/derived, interface rejection, null-event refusal, events-only dispatch refusal, transactional rollback on failure).
  - In `tests/NEvo.Ddd.EntityFramework.Tests/`: add tests proving that a host with `AddDomainEvents()`, `AddCustomDomainEventCheck<TValidator>()`, and an unchecked transactional `DbContext` storing an `IDomainEventSource` **fails startup (and non-host first dispatch) with `DomainEventConfigurationException`**, and succeeds once `AddDomainEventCheck<TDbContext>()` is also registered; confirm a non-EF custom-check-only host (no transactional `DbContext` storing `IDomainEventSource`) still starts cleanly.
  - Confirm package boundary tests in `NEvo.Ddd.Tests`, `NEvo.Ddd.EntityFramework.Tests`, and `NEvo.Authorization.Tests` pass unchanged.

### Out of scope
- Consolidating `samples/` into `examples/` (`consolidate-examples-and-fix-review-tests`).
- Updating `docs/` guides and package reference docs (`update-docs-for-consolidated-examples-and-pr-summary`).
- Changing existing Booking or Documents business behavior.

## Requirements & Contracts

1. Strictly preserve downward-only package boundaries (`development.package-boundaries`): `NEvo.Ddd` has zero references; `NEvo.Transactions` references only `NEvo.Core` and knows neither DDD nor EF Core; `NEvo.Messaging.Ddd` does not reference `NEvo.EntityFramework`; `NEvo.EntityFramework` does not reference `NEvo.Ddd`.
2. Follow `docs/development/coding-conventions.md` ("Readable code") and R8 test naming (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert phases).

## Verification commands

Run each affected test project individually, followed by a full solution `dotnet test`:
```bash
dotnet build
dotnet test tests/NEvo.Ddd.Tests
dotnet test tests/NEvo.Transactions.Tests
dotnet test tests/NEvo.Transactions.Independence.Tests
dotnet test tests/NEvo.EntityFramework.Tests
dotnet test tests/NEvo.Messaging.Ddd.Tests
dotnet test tests/NEvo.Ddd.EntityFramework.Tests
dotnet test tests/NEvo.Ddd.EventSourcing.Tests
dotnet test tests/NEvo.Authorization.Tests
dotnet test
```
(Note: if only `OutboxDeliveryWorkerTests.ADatabaseThatGoesAwayAndComesBack_OnSqlServer` hits its 1-minute timeout under concurrent `dotnet test` load, re-run `dotnet test tests/NEvo.Messaging.EntityFramework.Tests` standalone.)
