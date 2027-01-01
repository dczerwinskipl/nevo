---
id: packages.nevo-transactions
type: reference
title: NEvo.Transactions
status: current
dependencies:
  - NEvo.Core
summary: >
  Transaction policy model, shared defaults, ITransactionalExecutor for direct
  execution without Messaging, and the single transaction engine (propagation,
  checkpoint, retry, ambient scope tree, lifecycle observers).
read_when:
  - running transactional work outside a message handler
  - inspecting transaction policy types, defaults or the provider contract
  - writing an ITransactionProvider or IExecutionLifecycleObserver
  - writing an ITransactionValidator
---

# NEvo.Transactions

## Purpose

Give every caller one transaction model. Message handlers (through `NEvo.Messaging`)
and plain application code (through `ITransactionalExecutor`) run on the same internal
engine with the same policies, defaults, checkpoints and retry rules. See the
[transaction model](../../development/transaction-model.md) for the semantics.

## When to use

- Application services, background jobs or IAM-style writes that need a local
  transaction without `IMessageContext`.
- Code that composes with handlers: executor work may dispatch messages, and handlers
  may call the executor; both see one scope tree.
- Writing a storage adapter (`ITransactionProvider`) or an audit/diagnostic observer
  (`IExecutionLifecycleObserver`), or a check that runs before a commit
  (`ITransactionValidator`).

## When not to use

- Work that needs no atomicity.
- Distributed transactions: the model is local only; there is no distributed commit.

## Responsibilities

- Policy types: `TransactionPropagation`, `TransactionRetryMode`, `TransactionPolicy`
  (with `Required`, `RequiresNew`, `Supports`, `Suppress` shortcuts).
- Shared defaults: `TransactionalOptions` (`DefaultIsolationLevel`, `DefaultStoreKey`,
  `DefaultRetryMode`, `Retry`), one instance per container. `TransactionalMessagingOptions`
  forwards its shared properties here.
- `ITransactionalExecutor`: closure and service-resolved execution.
- The engine: resolve defaults, open/join/isolate/suppress, checkpoint on join, retry
  in fresh scopes, one `AsyncLocal` scope tree, lifecycle notifications, validators before a commit.
- Exceptions: `TransactionGuaranteeException`, `TransactionConfigurationException`,
  `TransactionAbortedException`, `TransactionCommitOutcomeUncertainException`,
  `ConcurrencyConflictException`, `OutdatedVersionException`.

## Dependencies

References `NEvo.Core` and `Microsoft.Extensions.Logging.Abstractions` /
`Microsoft.Extensions.Options` (DI abstractions arrive with them). No storage, no
Messaging. Storage plugs in through `ITransactionProvider`; `NEvo.EntityFramework`
supplies `EfTransactionProvider`.

## Public surface

Namespace `NEvo.Transactions` (application code): `TransactionPolicy`,
`TransactionPropagation`, `TransactionRetryMode`, `TransactionalOptions`,
`TransactionRetryOptions`, `ITransactionalExecutor`, the transaction exceptions,
`ConcurrencyConflictException` and `OutdatedVersionException`.

Namespace `NEvo.Transactions.Extensibility` (library authors): `ITransactionProvider`,
`ITransactionBoundary`, `ITransactionContext`, `TransactionOptions`,
`TransactionCompletionState`, `IExecutionScope`, `IExecutionScopeAccessor`,
`ExecutionScopeKind`, `ExecutionItems`, `IExecutionLifecycleObserver` and its event
records (`TransactionCompleted`, `AttemptCompleted`, `OperationCompleted`,
`ExecutionOutcomeTree`, `ExecutionScopeOutcome`) and `ITransactionValidator`.

`ITransactionalExecutor` has four overloads:

| Overload | Policy | Retry | Services |
|---|---|---|---|
| `ExecuteAsync<T>(work)` | Default (`Required` + defaults) | Never | Caller's scope |
| `ExecuteAsync<T>(policy, work)` | `Required` or `Supports` only | Never | Caller's scope |
| `ExecuteAsync<TService, T>(work)` | Default | Global default | `TService` from the engine's scope |
| `ExecuteAsync<TService, T>(policy, work)` | Any | Any | `TService` from the engine's scope |

Choice rule: write a closure for "do this atomically here"; use the service-resolved
form when the work needs its own transaction (`RequiresNew`, `Suppress`) or retries.
A closure policy asking for `RequiresNew`, `Suppress` or `RetryMode.Enabled` throws
`ArgumentException` at the call. A closure that would join a transaction owned by
another DI scope returns `Left(TransactionGuaranteeException)`. `Right` commits when the
call owns the transaction; `Left` rolls back or marks a joined transaction
rollback-only; a thrown exception becomes `Left`.

## Validators before a commit

```csharp
namespace NEvo.Transactions.Extensibility;

public interface ITransactionValidator
{
    Task<Either<Exception, Unit>> ValidateAsync(ITransactionBoundary transaction, CancellationToken cancellationToken);

    void Abandon(ITransactionBoundary transaction) { }
}
```

Register any number as scoped services. `ValidateAsync` runs after open changes are saved and before the commit, in the
scope that opened the transaction; an error rolls back this local transaction and becomes the result of the operation.
`Abandon` runs when the transaction is about to roll back, but not when the commit itself fails. Without a validator the
engine does nothing extra.

A validator **only reads and answers**: it changes no data, sends nothing and calls no other system. A local rollback is not
compensation of what other systems did, and `Abandon` only forgets what the validator noted. The exact order is in the
[transaction model](../../development/transaction-model.md#validators-before-a-commit).

## Concurrency conflicts

`ConcurrencyConflictException` is NEvo's one type for "somebody else changed the same data
first". It depends on no store and is an `InvalidOperationException`. When an error leaves a
message handler or a transaction, the provider turns the conflict of its store into this type,
with the original as the inner exception. `OutdatedVersionException`,
`IamConcurrencyConflictException` and `AggregateConcurrencyException` (event sourcing) derive
from it. An application may throw or return it for a store that NEvo does not know, and may
derive from it.

`OutdatedVersionException` signals that the caller acted on a stale client-seen version rather
than losing an in-flight database race (for example from
[`EntityVersions.RequireVersion`](NEvo.EntityFramework.md#entity-versions)). Because it derives
from `ConcurrencyConflictException`:

- The transaction engine **never retries** `OutdatedVersionException`, even when
  `TransactionRetryOptions.RetryOnConcurrencyConflict` is enabled. Ordinary database races
  translated to exact `ConcurrencyConflictException` remain retryable.
- `ConcurrencyConflictException.Find` returns it, and HTTP endpoints map both
  `ConcurrencyConflictException` and `OutdatedVersionException` to 409 with
  `nevoCode: "concurrency-conflict"`.
- **Compatibility:** purely additive. Existing code matching `ConcurrencyConflictException`
  also matches `OutdatedVersionException`.

`ConcurrencyConflictException.Find(exception)` returns the conflict that decides the answer to
an error, or `null`. It looks through inner exceptions and through an `AggregateException` with
exactly one error. It returns `null` for several errors, and stops at
`UnauthorizedAccessException` and `TransactionCommitOutcomeUncertainException`.
`ConcurrencyConflictException.Code` is `concurrency-conflict`. The HTTP endpoints of NEvo answer a
conflict with [409 and this code](NEvo.Messaging.Web.md#concurrency-conflicts).

```csharp
var published = await events.PublishAsync(new RoomDeactivated(id), cancellationToken);
var lostConflict = published.Match(Right: _ => false, Left: error => ConcurrencyConflictException.Find(error) is not null);
```

A conflict is retried only when `TransactionRetryOptions.RetryOnConcurrencyConflict` is on and
its type is exactly `ConcurrencyConflictException`. A derived type is never retried.

### What changes for existing code

| Code | Before | After |
|---|---|---|
| `TransactionRetryOptions.ShouldRetry`, a Polly policy of a handler, an `IExecutionLifecycleObserver` | Gets `DbUpdateConcurrencyException` | Gets the general conflict, with the EF Core exception inside |
| `ShouldRetry` for an `AggregateConcurrencyException` | Is asked | Is not asked: a derived type is never retried |
| Code that treats every `InvalidOperationException` as its own business error | Does not match a conflict of EF Core or event sourcing | Matches it; check for the conflict first |
| Code that checks whether a *returned* error is a `DbUpdateConcurrencyException` | Matches | Does not match; check for the general type and look at its inner exception |

`SaveChangesAsync` still throws what EF Core throws, so a `catch (DbUpdateConcurrencyException)`
keeps working.

## Configuration

```csharp
services.AddEntityFrameworkTransactions<ShopDbContext>(); // provider + executor
services.AddTransactionalExecution(o => o.DefaultRetryMode = TransactionRetryMode.Disabled);
```

`AddTransactionalExecution()` (namespace `Microsoft.Extensions.DependencyInjection`) is
idempotent; `AddEntityFrameworkTransactions<T>()` and `AddTransactionalMessaging()` call
it. Without a provider, opening a boundary yields
`Left(TransactionConfigurationException)`.

## Which failures are retried

A unit with retries enabled is tried again only after a confirmed rollback of a transient failure: a `TimeoutException`, a
`DbException` with `IsTransient`, or what `ITransactionProvider.IsTransientFailure` or `TransactionRetryOptions.ShouldRetry`
says. Cancellation, configuration, guarantee, aborted-transaction, uncertain-commit, validation and
`InvalidOperationException` failures are never retried. A type that is exactly `InvalidOperationException` with a
`DbException` among its causes is looked through, because the execution strategy of EF Core throws it; then only the
provider is asked. With EF Core, rules for the errors of a database are added with
[`TreatAsTransient`](NEvo.EntityFramework.md#transient-database-errors).

**Change for existing applications:** an `ITransactionProvider` of your own is now asked about such a wrapped error too. Until
now it was never retried.

## Limitations

- Local transactions only; no distributed commit or exactly-once delivery.
- Closures are never retried; move replay-safe work into a service-resolved unit.
- Observers run after the root operation completes and cannot change its result.

## Related packages

- [NEvo.Core](NEvo.Core.md) supplies `Either` and argument checks.
- [NEvo.EntityFramework](NEvo.EntityFramework.md) implements `ITransactionProvider`.
- [NEvo.Messaging](NEvo.Messaging.md) adapts its transactional stages to the engine.

## Examples and tests

- `examples/Concepts/NEvo.Examples.Concepts/DirectTransactionalExecution.cs`: compiled
  `InvoiceService`, `LoginAuditService`, `StockReservation`, `ReservationJob`, run on
  SQLite by `tests/NEvo.Examples.Concepts.Tests`.
- `tests/NEvo.Transactions.Tests`: equivalence with handlers, ownership, composition,
  rollback, guarantees, defaults, observers, single-engine checks.
- `tests/NEvo.Transactions.Independence.Tests`: runs with only `NEvo.Transactions` and
  `NEvo.EntityFramework`.
