# Opt-in full-transaction retry middleware

## Goal
Implement explicit opt-in full-transaction retries (D9, architecture §7.B, §7.C).

## Scope
- `TransactionRetryMessageProcessingMiddleware` (stage 400): active only when resolved `RetryMode == Enabled` and the message is a root transaction owner (no outer tx, or message-level `RequiresNew`); each attempt in a fresh `AsyncServiceScope` + child context + `BeginScope`, continuing via `IMessagePipelineExecutor`; failed attempt scope disposed before backoff.
- Retry only when `TransactionCompletionState == RolledBack` **and** transient (`DbException.IsTransient`, `TimeoutException`, `ITransactionProvider.IsTransientFailure`, `TransactionRetryOptions.ShouldRetry`); optimistic-concurrency conflicts only with `RetryOnConcurrencyConflict`. `NEvo.Messaging` has no EF reference, so it never inspects EF exception types: concurrency-conflict and provider-transient classification are delegated to `ITransactionProvider.IsTransientFailure` (implemented for EF by `EfMessagingTransactionProvider` in the adapter Task, which receives the `RetryOnConcurrencyConflict` setting through the classification call/options). Tests here use a fake provider. Never retry business errors, cancellation, guarantee/configuration/duplicate errors, or `CommitOutcomeUncertain`.
- Backoff using `TransactionRetryOptions` (`MaxRetryAttempts`, `BaseDelay`, `MaxDelay`, `UseJitter`), cancellation-aware.
- Completion-state recording on the attempt context so the middleware can classify `Left`.

## Acceptance criteria
- Unit tests (fake provider): transient rolled-back failure retries and succeeds with fresh scoped instances per attempt; business failure not retried; uncertain commit not retried; cancellation stops; nested joined operations never retry locally; disabled by default.

## Verification
- `dotnet build`
- `dotnet test`
