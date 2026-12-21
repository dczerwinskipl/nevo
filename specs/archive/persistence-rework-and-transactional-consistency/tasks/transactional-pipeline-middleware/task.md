# Transactional message pipeline middleware

## Goal
Replace `TransactionScopeMessageProcessingMiddleware` with the policy-driven transaction pipeline (D3–D8, architecture §1–3, §5.8, §6, §7.B.5, §8), verified against a fake in-memory `ITransactionProvider`.

## Scope
- `AddTransactionalMessaging(Action<TransactionalMessagingOptions>?)` (TryAdd defaults, stage-ordered registrations).
- `TransactionMessageProcessingMiddleware` (stage 500): resolve policy; join (`Required`/`Supports` with active tx) with pre-nested-dispatch `CheckpointAsync`; open root tx via `ITransactionProvider.ExecuteInTransactionAsync`; `RequiresNew` and `Suppress` (outer active) in child scope + `CreateChildContext` + `BeginScope`, continuing via internal `IMessagePipelineExecutor` resolved from the child scope; no checkpoint before `RequiresNew`/`Suppress`; nested `Left` in joined tx marks `RollbackOnly`; parallel events resolve to message-level `Suppress` (no join, no checkpoint; may skip the extra message-level scope because every handler is already isolated).
- `TransactionHandlerMiddleware` (handler stage 300) + internal `IMessageHandlerPipelineExecutor` (stages > 300 + `MessageHandlerAdapter` in the child scope); no double scope when the context is an isolated parallel handler scope.
- `MessageHandlerAdapter`: mark `RollbackOnly` on `Left`/throw when a transaction is active.
- `PollyPolicyMessageProcessingMiddleware`: stage 500, pass-through while a transaction is active, `IsRollbackOnly` guard.
- `SequentialEventProcessingStrategy`: short-circuit remaining handlers once the shared tx is `RollbackOnly`.
- Guards: missing provider → `Left(TransactionConfigurationException)`; `[Transactional(Required|RequiresNew)]` without `AddTransactionalMessaging()` → fail fast; `InboxOptions.RequireTransaction` pipeline-ordering validation; parallel + shared tx → `TransactionGuaranteeException`.
- Remove `TransactionScopeMessageProcessingMiddleware` and its tests; update characterization tests that captured old behavior.
- **Example compile fix in this Task:** remove the `AddMessageProcessingMiddleware<TransactionScopeMessageProcessingMiddleware>()` lines in `ServiceA.Api/Program.cs` and `ServiceB.Api/Program.cs` **without** adding `AddTransactionalMessaging()` yet (no `ITransactionProvider` exists until the EF adapter Task, and Required commands would fail fast). Examples run non-transactionally until `migrate-example-app` wires `AddTransactionalMessaging()` + `AddEntityFrameworkMessageTransactions<ExampleDbContext>()`; leave a short `// TODO(migrate-example-app)` comment at that spot.

## Acceptance criteria
- Unit tests (fake provider) cover: root Required commit/rollback, nested join (single commit), swallowed nested failure → `TransactionAbortedException`, RequiresNew/Suppress isolation (handler resolved from child scope, including handler-level), no checkpoint before RequiresNew/Suppress, sequential short-circuit, parallel isolation without double scope, Polly zero retries inside active tx, all guards.
- Messaging without `AddTransactionalMessaging()` and without `[Transactional]` behaves as before (AC6).
- `CreateChildContext` excludes the **real** transaction execution feature: inside a `RequiresNew`/`Suppress` child scope and inside a parallel handler scope started while an outer transaction is active, `GetTransactionContext().IsActive == false` before the child opens its own transaction.
- The full solution including `examples/ExampleApp` builds.

## Verification
- `dotnet build`
- `dotnet test`
