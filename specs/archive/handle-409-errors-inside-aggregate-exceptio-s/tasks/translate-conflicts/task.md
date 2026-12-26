# Report a concurrency conflict with one NEvo type

## Goal

Every concurrency conflict that leaves a handler or a transaction is a `ConcurrencyConflictException`. HTTP answers and the
audit reason do not change here; the Tasks `answer-conflicts-with-409` and `audit-conflict-reason` build on this one.

## Scope

- **`NEvo.Transactions`:** `ConcurrencyConflictException` with `Code` and `Find`; `ITransactionProvider.TranslateConflict` with
  its default; the retry rule in `TransactionEngine.IsTransient`. Signatures and XML comments as in the API draft.
- **`NEvo.EntityFramework`:** the translation in `EfTransactionProvider` and `EfTransactionExceptionMapper`, at every place the
  design lists; the retry rule in `IsTransientFailure`.
- **`NEvo.Messaging`:** `MessageHandlerAdapter` translates before it marks the transaction rollback-only.
- **`NEvo.Iam`, `NEvo.Ddd.EventSourcing`:** only the base type of `IamConcurrencyConflictException` and
  `AggregateConcurrencyException`.

The translation and both retry rules belong in one change. The new type is an `InvalidOperationException`, so without the rules
`RetryOnConcurrencyConflict` stops working.

## Order of work

1. First write tests that record today's behaviour where none exists: a conflict with the default retry options and with
   `RetryOnConcurrencyConflict`, and a `catch (DbUpdateConcurrencyException)` in a handler (AC14). See them pass on the
   unchanged code.
2. Then make the change.

## Acceptance

At the level of the returned error; the conflicts come from a real version conflict on SQLite, not from a constructed exception.

- AC1 to AC4 and AC13: `Find` returns the conflict, and its inner exception is the `DbUpdateConcurrencyException`.
- AC5: with two failing handlers `Find` returns `null`.
- AC10: handled once by default; retried with `RetryOnConcurrencyConflict`; an IAM conflict is never retried.
- AC11: publishing still returns an `AggregateException`.
- AC14: the `catch` in the handler runs, and the error it returns is the result.
- AC15: the result is a `TransactionAbortedException` with the conflict as its cause, and nothing is stored.
- Also translated: a conflict without a transaction, in the save of the inbox before it registers a message, in a checkpoint
  before a nested message, and in direct execution with `ITransactionalExecutor`.
- Unchanged: an EF Core conflict inside another exception type, an `AggregateException` without a conflict (same instance), and
  the original error when the adapter finds no usable `ITransactionProvider`.
- `NEvo.Transactions.Tests` covers every rule of `Find`, and the retry rule for the exact type and for a derived type.
- No package gets a new reference.

## Tests

`NEvo.Transactions.Tests`, `NEvo.Messaging.EntityFramework.Tests`; `NEvo.EntityFramework.Tests` and `NEvo.Messaging.Tests` where
they fit. A handler in its own transaction (AC4) needs the deferred begin of `tests/NEvo.Iam.Web.Tests/IamWebHost.cs`.

## Documentation

- Package references: `NEvo.Transactions`, `NEvo.EntityFramework`, `NEvo.Messaging`, `NEvo.Ddd.EventSourcing`, with the table
  "What changes for existing code" of the design.
- `development.transaction-model` (retry), `development.extension-points` (`ITransactionProvider`, also for a provider that wraps
  another one), `development.failure-semantics`, `development.event-sourcing` (the conflict and its base type).

## Verification

`dotnet build` and `dotnet test` from the root, and `nevo-specflow docs check`. When a SQL Server or LocalDB is available, also
`dotnet test tests/NEvo.Iam.Tests --filter Category=SqlServer`; otherwise say that these tests were skipped.
