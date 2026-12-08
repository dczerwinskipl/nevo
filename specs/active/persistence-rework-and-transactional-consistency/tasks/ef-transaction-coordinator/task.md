# EF Core local transaction coordinator in NEvo.EntityFramework

## Goal
Implement reusable, messaging-independent EF Core transaction coordination (D2, D5, D6, D8, D9, architecture §4, §5, §7, "Failure & transaction semantics", api-draft §4 and `NEvo.EntityFramework` DI).

## Scope
- `IEfTransactionCoordinator` (scoped), `IEfTransaction` (no `IAsyncDisposable`), `IEfConnectionScope`, `EfTransactionOptions`, `EfTransactionCompletionState`, `EfTransactionBuilder`, EF exceptions.
- Single-`DbContext` mode (pooled and non-pooled, Aspire-compatible) and shared-connection multi-`DbContext` mode: `AddEntityFrameworkTransactions<TDbContext>(storeKey)`, `AddEntityFrameworkTransactions(Action<EfTransactionBuilder>)`, `AddEntityFrameworkSharedConnection`, `AddTransactionalDbContext<TDbContext>` (auto-enlist on resolution, pre-resolved and lazy). All registrations additive and `TryAdd*`.
- Enlistment fail-fast (mismatched store/connection), `EnsureEnlisted`, checkpoints (only enlisted contexts with `HasChanges()`), `RollbackOnly` on checkpoint failure, single commit, rollback with `CancellationToken.None`, `ChangeTracker.Clear()` + `UseTransaction(null)` on rollback/uncertain, connection discard, `AggregateException` preserving original error, `CommitOutcomeUncertain` classification, cancellation semantics.
- `IExecutionStrategy` compatibility: single attempt inside `ExecuteAsync` with non-throwing `Either` capture when `RetriesOnFailure` (no `DisableRetry` needed); `IsTransientFailure`.
- `MigrationBackgroundService<TDbContext>`: forward `stoppingToken`; otherwise kept minimal.
- SQLite tests in `tests/NEvo.EntityFramework.Tests`: commit, rollback, two `DbContext`s on one shared connection (atomic commit/rollback), lazy enlistment, mismatched connection rejection, explicit `SaveChangesAsync` + checkpoint skip, cancellation cleanup, rollback-failure preservation, uncertain commit (fault-injecting interceptor/fake), retrying execution strategy executes once (test strategy with `RetriesOnFailure = true`).

## Acceptance criteria
- `NEvo.EntityFramework` has zero messaging references.
- SQLite-unverified behaviors (SQL Server locking/RCSI, deadlock victims, `IDENTITY` for `OutboxMessage.Order`, `"nEvo"` schema enforcement, real `SqlServerRetryingExecutionStrategy` fault injection) are listed in `tests/NEvo.EntityFramework.Tests/README.md` under the heading `## Behaviors not verified by SQLite`; the docs Task references that file.

## Verification
- `dotnet build`
- `dotnet test`
