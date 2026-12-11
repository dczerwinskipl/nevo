# Isolated sequential handler failures (R7.1)

## Goal
Implement D6/D11 R7.1 (architecture §8 "Isolated handler failures", api-draft `IsolatedHandlerException` and Example 10): a failing `RequiresNew`/`Suppress` sequential event handler must not doom a joined shared transaction. Resolves open notes `753ba70e` and `2f057b23`.

## Scope
- Add public `IsolatedHandlerException(Type handlerType, TransactionPropagation propagation, Exception innerException)` in `NEvo.Messaging.Transactions` (api-draft signature).
- `TransactionHandlerMiddleware` (stage 300): when a sequential handler resolves to `RequiresNew` or `Suppress`, wrap its `Left(ex)` as `Left(IsolatedHandlerException)` whether or not an outer transaction is active. Never wrap `OperationCanceledException`.
- `EventProcessingStrategyBase`: keep aggregating all failures into `Left(AggregateException)` (also for a single-handler event).
- `TransactionBoundaryRunner.JoinAsync` (stage 500): do **not** `MarkRollbackOnly` when the `Left` is an `AggregateException` whose failures are **all** `IsolatedHandlerException`; any other failure still marks `RollbackOnly` (the stage-500 join stays the authoritative marker for shared-path failures, e.g. handler-level inbox at stage 400).
- `SequentialEventProcessingStrategy`: an isolated failure does not short-circuit siblings (the shared transaction is not doomed). Apply `EventProcessingOptions.StopOnFirstFailureWhenNonTransactional` **only when no transaction is active** (`src/NEvo.Messaging/Events/SequentialEventProcessingStrategy.cs` around the stop check).
- Root event unchanged: an event that owns its transaction still rolls back on `Left`.
- Update api-draft Example-10-style tests and any `transactional-pipeline-middleware` tests that assert the interim behavior.

## Acceptance criteria (unit tests with fake `ITransactionProvider`, scenario-9 cases)
- Isolated-only (one `RequiresNew` handler and, separately, one `Suppress` handler fail) inside a command's transaction: event returns `Left(AggregateException)` with `IsolatedHandlerException` entries (original in `InnerException`), shared tx not `RollbackOnly`, siblings run, command commits when its handler returns `Right`.
- Same with `StopOnFirstFailureWhenNonTransactional = true`: siblings still run.
- Mixed failure (isolated + shared handler): tx `RollbackOnly`, rolls back.
- Shared handler-level inbox / checkpoint failure: tx `RollbackOnly`.
- Cancellation inside an isolated handler: not wrapped; tx rolls back.
- Root event with isolated-only failure: its own shared transaction rolls back.
- Single-handler event: the `IsolatedHandlerException` is inside `AggregateException.InnerExceptions`.
- The full solution including `examples/ExampleApp` builds.

## Verification
- `dotnet build`
- `dotnet test`
