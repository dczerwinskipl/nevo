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

## Acceptance criteria
- Unit tests (fake provider) cover: root Required commit/rollback, nested join (single commit), swallowed nested failure → `TransactionAbortedException`, RequiresNew/Suppress isolation (handler resolved from child scope, including handler-level), no checkpoint before RequiresNew/Suppress, sequential short-circuit, parallel isolation without double scope, Polly zero retries inside active tx, all guards.
- Messaging without `AddTransactionalMessaging()` and without `[Transactional]` behaves as before (AC6).

## Verification
- `dotnet build`
- `dotnet test`
