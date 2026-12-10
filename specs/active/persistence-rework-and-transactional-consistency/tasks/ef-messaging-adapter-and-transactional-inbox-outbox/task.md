# EF messaging transaction adapter and transactional inbox/outbox

## Goal
Bridge `NEvo.Messaging`'s SPI to `IEfTransactionCoordinator` and make EF inbox/outbox participate in managed transactions (D2, D8, architecture §8–9, api-draft §5 and `NEvo.Messaging.EntityFramework` DI).

## Scope
- `EfMessagingTransactionProvider : ITransactionProvider` (maps `IEfTransaction` ↔ `ITransactionBoundary`, EF exceptions/states → messaging exceptions/states, `IsTransientFailure`).
- `AddEntityFrameworkMessageTransactions(Action<EfTransactionBuilder>?)` and `AddEntityFrameworkMessageTransactions<TDbContext>(storeKey)`: **repeated calls are additive** (accumulate store registrations; `TryAdd` the provider adapter and coordinator) — covered by a test (design-review note 1, api-draft Examples 8 and 10).
- `EntityFrameworkMessageInbox`: `EnsureEnlisted` when a tx is active; `RegisterProcessedAsync` flushes immediately inside the tx; inbox PK conflict (confirmed via `DbUpdateException.Entries`) → mark `RollbackOnly` + `Left(DuplicateMessageProcessingException)`.
- `EntityFrameworkMessageOutbox`: when a tx is active, `EnsureEnlisted` and stage the row (flushed at next checkpoint); errors mark `RollbackOnly`.
- `EfMessagingTransactionProvider.IsTransientFailure` owns EF-specific classification: `DbUpdateConcurrencyException` is retryable only when `TransactionRetryOptions.RetryOnConcurrencyConflict` is true; provider transient errors via EF/`DbException.IsTransient`.
- Tests: exception/state mapping (EF exceptions → messaging exceptions, `EfTransactionCompletionState` → `TransactionCompletionState`) and concurrency-conflict classification with the flag on/off; SQLite tests: atomic business + inbox + outbox commit and rollback; mismatched inbox/outbox context rejection; duplicate inbox race rollback.

## Acceptance criteria
- Package DAG: `NEvo.Messaging.EntityFramework` → `NEvo.Messaging`, `NEvo.EntityFramework` only.

## Verification
- `dotnet build`
- `dotnet test`
