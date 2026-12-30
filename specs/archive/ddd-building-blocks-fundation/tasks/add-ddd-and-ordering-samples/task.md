# Add compiled DDD pattern and Ordering mapping samples to NEvo.Documentation.Samples

## Goal

Add independent, compiled, and unit-tested examples of the evaluated DDD patterns (value object, domain service, domain policy, factory, specification, repository) **and** the `Ordering` shop example demonstrating every integration-event announcement style (N-3 from `code-readability.md`) to `samples/NEvo.Documentation.Samples` and `tests/NEvo.Documentation.Samples.Tests` so the DDD usage guide links to verified, real code (R4, R10, R23, R25, D9, D33–D35, AC4, AC12, AC13, AC18).

## Scope

### Owns
- `samples/NEvo.Documentation.Samples/`:
  - Reference `NEvo.Ddd`, `NEvo.Messaging.Ddd`, and `NEvo.Ddd.EntityFramework` as needed by the samples.
  - **DDD pattern examples (independent of Booking, R4 / R23):**
    - **Value object** (plain C# `readonly record struct` / `sealed record` with invariant factory returning `Either<Refusal, T>`).
    - **Domain service** (plain stateless class coordinating rules across two aggregates/concepts, no framework base class or marker interface).
    - **Domain policy** (plain interface/strategy or pure rule object encapsulating variable business rules, no framework base class).
    - **Factory** (static factory method or dedicated factory class constructing a valid aggregate/entity with invariants).
    - **Specification** (plain predicate/expression helper in application code, no framework base class — matching non-goal & R23).
    - **Repository** (short example showing how an application uses `DbContext` + `IAuthorizer` directly or a thin module-local query/load extension without bypassing authorization).
  - **N-3 Ordering shop example (`samples/NEvo.Documentation.Samples/Ordering/`, from `code-readability.md#2-announcing-events-when-one-line-is-not-enough`):**
    - `Order` and `Product` aggregates with domain events (`OrderPlaced`, `LineAdded`, `OrderCancelled`, `StockMoved`) and integration events (`OrderWasCancelled`, `GoodsReleased`, `OrderWasPlaced`, `StockLevelChanged`).
    - `CancelOrder.AddCancelOrder()`: two independent `AddIntegrationEventMapping` calls for `OrderCancelled` (one with event alone -> `OrderWasCancelled`, one with aggregate + event -> `GoodsReleased`).
    - `PlaceOrder.AddPlaceOrder()` + `OrderWithLinesMapper : IIntegrationEventMapper<Order>` (header with lines).
    - `StockSummaryMapper : IIntegrationEventMapper<Product>` (twenty `StockMoved` in one dispatch -> single `StockLevelChanged`, demonstrating single vs split dispatch grouping for R24).
    - `OrderingModule.AddOrdering()`: registers `AddDomainEvents()` and all slices in one module call.
- `tests/NEvo.Documentation.Samples.Tests/`:
  - Add unit/behavior tests covering every DDD pattern sample **and** the Ordering shop samples (one-to-one, one-to-several with aggregate, `OrderWithLinesMapper`, `StockSummaryMapper` in single dispatch vs split dispatch).

### Out of scope
- Adding framework base classes or marker interfaces for domain services, policies, factories, or specifications (R23, D9).
- Writing the prose guide (`write-ddd-guide-and-walkthroughs`).

## Requirements & Contracts

1. **Readable code principles (R25, D30, AC18):** write all sample code in the spirit of `docs/development/coding-conventions.md` ("Readable code"). Every domain event in the samples is either announced or has a comment explaining why it stays private (checklist item 12).
2. **No framework ceremony (R23, D9):** domain services, policies, factories, specifications, and value objects use plain C# features with zero unnecessary abstractions.
3. **Test naming standard (R8, AC13):** all new tests in `tests/NEvo.Documentation.Samples.Tests` follow `UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert phases.

## Verification commands

```bash
dotnet build
dotnet test tests/NEvo.Documentation.Samples.Tests
```
