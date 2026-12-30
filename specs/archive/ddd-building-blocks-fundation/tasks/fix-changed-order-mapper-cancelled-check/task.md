# Guard ChangedOrderMapper against cancelled orders and update DDD guide

## Goal

Fix finding F1 from the review of `consolidate-examples-and-fix-review-tests` (notes `de9ec95e-7413-8b7b-9a1f-15939120dd99` and `6b8dae81-b214-8607-ab73-f26c6f483235`): prevent `ChangedOrderMapper` in the `Ordering` concept example from announcing `OrderWasChanged` when the order is cancelled in the same dispatch, cover it with a test, and update the matching snippet and note in `docs/usage/domain-driven-design.md`.

## Scope

### Owns
- `examples/Concepts/NEvo.Examples.Concepts/Ordering/ChangeOrder.cs`:
  - Update `ChangedOrderMapper.Map(Order order, IReadOnlyList<IDomainEvent> raised)` so that if `order.IsCancelled` is true, it yields nothing (with a concise comment stating the business reason: a cancelled order already announces `OrderWasCancelled` / `GoodsReleased`, so downstream receivers do not receive a trailing `OrderWasChanged`).
  - Keep active-order behavior unchanged: when `!order.IsCancelled` and `raised.OfType<ProductRemoved>().Any()`, yield `OrderWasChanged` with the remaining lines mapped to `OrderLineDto`.
- `tests/NEvo.Examples.Concepts.Tests/OrderingExampleTests.cs`:
  - Add a test following R8 (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible Arrange-Act-Assert phases) verifying that removing a product and cancelling the order in the same dispatch announces `OrderWasCancelled` and `GoodsReleased` and does **not** announce `OrderWasChanged`.
  - Keep existing active-order `OrderWasChanged` test passing.
- `docs/usage/domain-driven-design.md`:
  - Update the `ChangedOrderMapper` code snippet and the paragraph right below it (lines ~230–250) so they match the fixed mapper (explaining that `ChangedOrderMapper` checks `!order.IsCancelled` so cancelling an order after removing a product in the same dispatch does not announce a trailing `OrderWasChanged`, rather than telling readers the example announces `OrderWasChanged` after `OrderWasCancelled`).

### Out of scope
- Changing any framework package under `src/`.
- Modifying any other example or documentation file.

## Requirements & Contracts

1. Follow `docs/development/coding-conventions.md` ("Readable code") and D32 (any event not announced has a concise comment explaining the business reason).
2. New test follows R8 (`UnitOfWork_StateUnderTest_ExpectedBehavior` with visible phases) and passes `NEvo.Examples.Concepts.Tests`.
3. Durable docs stay valid under `nevo-specflow docs check`.

## Verification commands

```bash
dotnet build
dotnet test tests/NEvo.Examples.Concepts.Tests
nevo-specflow docs check
```
