# Document GoodsReleased post-handler state limit for same-dispatch cancellation

## Goal

Close agent note `60f20152-18d5-8c49-a3c7-cb1f3d855363` by adding a concise note below the `ChangedOrderMapper` snippet in `docs/usage/domain-driven-design.md` explaining that a product removed in the same dispatch as an order cancellation is not included in `GoodsReleased` (because the aggregate-aware mapping in `CancelOrder.cs` reads `order.Lines` as they stand after the dispatch), and that the two operations should be dispatched separately when a receiver depends on `GoodsReleased` listing every removed line.

## Scope

### Owns
- `docs/usage/domain-driven-design.md` (around lines 247–250, immediately after the paragraph below `ChangedOrderMapper`):
  - Add one clear sentence (preserving the guide's tone and existing text) noting that because `GoodsReleased` reads the remaining `order.Lines` after the dispatch, a product removed in the same dispatch before cancellation is no longer in `GoodsReleased`; dispatch the removal and cancellation separately when a receiver needs that removed product reported (a receiver that frees the whole order on `OrderWasCancelled` is unaffected).

### Out of scope
- Any `.cs` or `.csproj` edits (docs-only Task; `CancelOrder.cs`, `ChangeOrder.cs`, and `OrderingExampleTests.cs` stay unchanged).
- Updating `docs/index.generated.md` unless `nevo-specflow docs check` requires it.

## Verification commands

Docs-only Task:
```bash
nevo-specflow docs check
```
