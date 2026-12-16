# Document transaction model, failure semantics, and pipeline changes

## Goal
Move authoritative transaction/pipeline knowledge from the Specification into durable `docs/` (AC7, architecture "Authoritative documentation updates").

## Scope
- `docs/development/transaction-model.md`: replace `TransactionScope` model with Model C — ownership, 4 propagation modes and defaults, resolution chains, checkpoints, read-your-own-writes limits, guarantee/non-guarantee limits, unregistered `DbContext` limit, EF execution-strategy compatibility, opt-in retry, commit outcome classification, SQLite-unverified behaviors.
- `docs/development/failure-semantics.md`: strict AbortOnly — **explicitly including that an expected business `Left` (e.g. not-found) from a nested joined query/command dooms the shared transaction** (design-review note 4); sequential short-circuit; parallel partial success; inbox duplicate race; retry boundaries; uncertain commits; cancellation and cleanup; **sequential `RequiresNew` handler re-execution on redelivery unless `InboxOptions.EnableHandlerLevel = true`** (note 2).
- `docs/development/messaging-pipeline.md`, `docs/development/processing-model.md`: stage constants, registration-order independence, removal of `ForceSingleThread()`, `EventExecutionMode`, isolated parallel scopes, Polly pass-through inside tx; fix stale `IQueryHandler` adapter claim.
- `docs/development/message-context.md`: `BeginScope`, `CreateChildContext`, accessor fix.
- `docs/development/testing-strategy.md`: new test projects, updated coverage table, SQLite limits (reference `tests/NEvo.EntityFramework.Tests/README.md` § "Behaviors not verified by SQLite").
- `docs/usage/authorization.md` and `docs/reference/packages/NEvo.Messaging.Authorization.md`: replace registration-order guidance with explicit stage registration (`UserContextMiddleware` at `MessageProcessingStage.Authorization`, `ValidatePermissionMiddleware` at `MessageProcessingHandlerStage.Authorization`) and explain that authorization runs outside the transaction and inbox.
- `docs/development/extension-points.md` if middleware/transaction extension points are listed there.

## Acceptance criteria
- No doc still describes `TransactionScopeMessageProcessingMiddleware` or `ForceSingleThread()` as current.

## Verification
- `nevo-specflow docs check` (use `--write` if indexes need regeneration)
