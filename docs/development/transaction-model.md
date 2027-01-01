---
id: development.transaction-model
type: architecture
title: Transaction model
status: current
read_when:
  - working with EF DbContext
  - modifying persistence behavior
  - working on transaction-related code
summary: >
  One transaction engine and policy model (NEvo.Transactions) shared by direct
  execution and Messaging: ownership, propagation, composition, retry in the
  engine, EF checkpoints, visibility, commit outcomes and lifecycle observers.
related:
  - packages.nevo-transactions
  - development.failure-semantics
  - development.package-boundaries
---

# Transaction model

## One engine, two entry points

`NEvo.Transactions` owns the transaction model. It contains the policy types
(`TransactionPolicy`, `TransactionPropagation`, `TransactionRetryMode`), the
shared defaults (`TransactionalOptions`), the direct entry point
`ITransactionalExecutor` and one internal engine. The engine resolves defaults,
opens, joins, isolates or suppresses a transaction, runs the checkpoint, owns the
retry loop and keeps one ambient scope tree per async flow. It depends on
`NEvo.Core` and the DI, logging and options abstractions only.

There are two ways into the engine:

- **Messaging.** `AddTransactionalMessaging()` installs the retry (message stage 400),
  message transaction (500) and handler transaction (handler stage 300) middlewares. They are adapters: they
  resolve the policy from the message, handler and attributes, then call the
  engine with the message pipeline as the execution host.
- **Direct execution.** `AddTransactionalExecution()` registers
  `ITransactionalExecutor` for code without `IMessageContext`: application
  services, background jobs, IAM writes. Messaging is not required; a host that
  references only `NEvo.Transactions` and `NEvo.EntityFramework` works.

Both entry points share one `TransactionalOptions` instance per container.
`TransactionalMessagingOptions` forwards `DefaultIsolationLevel`,
`DefaultStoreKey`, `DefaultRetryMode` and `Retry` to it, so a default set on
either side applies everywhere. `AddTransactionalExecution()` is idempotent and
called by every registration that needs it.

## Transaction ownership

Storage stays behind `ITransactionProvider`
(`NEvo.Transactions.Extensibility`). When a boundary must open, a missing provider
yields `Left(TransactionConfigurationException)`. Inspect the current boundary
through the scoped `ITransactionContext`, or `context.GetTransactionContext()`
inside a handler.

`AddEntityFrameworkTransactions<TDbContext>()` (`NEvo.EntityFramework`) registers
`EfTransactionProvider`, which delegates to `IEfTransactionCoordinator`, and the
executor. `AddEntityFrameworkMessageTransactions<TDbContext>()` forwards to it and
adds the messaging participation. The coordinator begins the local transaction,
enlists participants, checkpoints, commits or rolls back, and disposes resources;
it is the only code that begins or commits. Only the owner completes the
transaction. A joined unit's success is provisional until the owner commits; a
joined `Left` marks the transaction rollback-only.

## Closure or service-resolved

`ITransactionalExecutor` has two forms. The choice rule: **write a closure for
"do this atomically here"; use the service-resolved form when the work needs its
own transaction or retries.**

| | Closure `ExecuteAsync<T>(work)` | Service-resolved `ExecuteAsync<TService, T>(work)` |
|---|---|---|
| Services | The caller's DI scope (captured) | `TService` resolved from the scope the engine chose |
| Propagation | `Required`, `Supports` | All four |
| Retry | Never retried | Global default or explicit `Enabled` |
| Scope | Caller's | Owner's when joining or opening in place; isolated for `RequiresNew`/`Suppress`; fresh per retry attempt |

A closure policy asking for `RequiresNew`, `Suppress` or `RetryMode.Enabled`
throws `ArgumentException` at the call, before any work. A closure joins only a
transaction owned by the same DI scope; joining one of another scope returns
`Left(TransactionGuaranteeException)`, because its captured services could not
take part. The global `DefaultRetryMode` never applies to closures, so changing
it never makes a closure call fail.

The compiled examples live in `examples/Concepts/NEvo.Examples.Concepts`
(`DirectTransactionalExecution.cs`): `InvoiceService` (closure),
`LoginAuditService` (`RequiresNew` audit that survives the caller's rollback) and
`ReservationJob` (`StockReservation` retried in a fresh scope).
`tests/NEvo.Examples.Concepts.Tests` runs them on SQLite.

## Composition

Composition works in both directions under one scope tree:

- A handler may call the executor. The call joins the handler's transaction by
  default, isolates for `RequiresNew`/`Suppress`, and fails the guarantee for a
  closure only when the transaction belongs to another DI scope.
- Executor work may dispatch messages. Nested dispatches see the executor's
  transaction exactly as they would see a handler's. When service-resolved work
  runs in a fresh DI scope (`RequiresNew`, `Suppress`, a retry attempt) while a
  message context is ambient, Messaging binds a child message context (same
  headers and inherited features) to that scope for the duration of the work and
  restores the parent afterwards. A command dispatched from the work therefore
  activates its handler in the work's scope and joins the work's transaction,
  never the caller's.

The engine keeps one `AsyncLocal` tree of `Operation` and `Attempt` scopes
(`IExecutionScopeAccessor`). Isolation (`RequiresNew`, `Suppress`, a parallel
handler, a retry attempt) stops visibility of outer transactions. There is no
second holder; the old messaging-only execution feature is gone.

## Propagation and defaults

| TransactionPropagation | No active transaction | Active transaction |
|---|---|---|
| `Required` | Open one | Join |
| `Supports` | Run without one | Join |
| `RequiresNew` | Open one | Open an independent transaction in an isolated scope |
| `Suppress` | Run without one | Run outside the transaction in an isolated scope |

`TransactionPolicy` defaults to `Required`, unspecified isolation and store key,
and `RetryMode = Default`; `TransactionPolicy.Required`, `.RequiresNew`,
`.Supports` and `.Suppress` are shortcuts. Unspecified values resolve from
`TransactionalOptions`.

In Messaging, commands and sequential events default to `Required`. Queries and
other messages default to `Supports`, so a standalone query avoids a transaction
while a query inside a command can read its writes. Parallel events default to
`Suppress` at both levels. Each parallel handler has its own scope. Only
`Suppress` and `RequiresNew` are supported for parallel execution. No transaction
spans parallel handlers, even if the message opens a separate boundary.

### Resolving a message policy

1. For events, use the execution mode. `DefaultSequentialEventPropagation`
   applies only at the sequential event's message boundary. For other messages use the first matching
   `IMessageTransactionPolicyContributor` (CQRS defaults are configurable with
   `ConfigureCqrs`), falling back to `DefaultMessagePropagation`.
2. Apply `ForMessage<TMessage>`, then the message's `[Transactional]`. For a
   command or query, apply `ForHandler<THandler>`, then the handler attribute
   at this same boundary. A method attribute takes precedence over the class.
3. Resolve each event handler separately. Sequential handlers start with
   `Supports` relative to the resolved event boundary. By default they join a
   `Required` event and run without a transaction for a `Suppress` event.
   Parallel handlers start with
   `DefaultParallelEventHandlerPropagation`. Apply the handler rule and then
   the handler attribute.

Later explicit settings win, with one conflict check. On a command or query,
two attributes that explicitly disagree on propagation, isolation, store key or
retry yield `Left(TransactionConfigurationException)`. Attribute propagation
always counts as explicit (default `Required`). Unspecified isolation, a null
store key and `Retry = Default` take the other side's value.

`TransactionPolicy.RetryMode` starts at `Default`, meaning unspecified.
The highest-precedence explicit value wins. For example, a contributor's
`Disabled` overrides global `Enabled`. Only when no source specifies retry
does the resolver use `TransactionalOptions.DefaultRetryMode`.
The resolved mode is always `Enabled` or `Disabled`.

Joins inherit the active store and isolation. An explicit mismatch or a parallel
request for `Required` or `Supports` yields `Left(TransactionGuaranteeException)`.

## Atomicity and checkpoints

Enlisted business writes, inbox registration and in-band outbox storage commit
together on **one relational connection and local transaction**. Use one registered
context or [shared connection registration](persistence-development.md) with
`AddTransactionalDbContext<T>` for several modules. The EF stores check enlistment
and fail if they cannot participate. A business `DbContext` registered only with
`AddDbContext<T>` escapes this protection. NEvo cannot detect arbitrary writes
through it or automatically flush it. Register a separate store by key and select
it with `StoreKey` on an independent boundary, or save explicitly under `Suppress`.

- Before a synchronous nested message joins, the coordinator calls
  `SaveChangesAsync` on dirty enlisted contexts. It skips clean contexts and
  never resolves unused modules. It repeats this checkpoint before commit.
  `RequiresNew`, `Suppress` and parallel fan-out skip the outer checkpoint.
- Explicit saves flush within the open transaction. They remain reversible.
  Inbox registration flushes pending changes on its context and then immediately
  saves the inbox row to detect races. Enlisted outbox inserts normally wait
  for a flush. Outside a transaction the stores save directly and handlers
  manage their own saves.
- In a command → event → command → query chain using defaults, each joined
  dispatch flushes before the next operation reads. Database projections and
  `AsNoTracking()` reads in the same transaction see flushed changes, including
  across enlisted contexts. EF can still return stale tracked entities. Reload
  them when needed. A direct mid-handler SQL query can miss unflushed changes.

Independent transactions, external calls, other connections and later delivery
of an outbox message fall outside the atomic unit. They cannot rely on visibility
of uncommitted changes. There is no distributed commit or exactly-once delivery.


## Validators before a commit

`ITransactionValidator` (`NEvo.Transactions.Extensibility`) lets a feature veto a commit. The engine resolves the
validators from the scope that **opened** the transaction, once per attempt; a joined operation is not validated on its own.

1. The operation succeeded and the transaction is not rollback-only: the boundary's `CheckpointAsync` saves open changes, so
   that the validators see the final state.
2. `ValidateAsync` of each validator, in the order of registration. The first `Left` (or a failed checkpoint, or a
   transaction marked rollback-only meanwhile) stops the others, marks the transaction and becomes the result.
3. When the transaction is going to roll back, because the operation or a validator failed, `Abandon` is called on every
   validator. An exception of `Abandon` is logged and changes nothing. It is not called when the commit itself fails.

Without a registered validator nothing is added: no checkpoint and no call. `IsRollbackOnly` and the result of the
operation decide the commit as before.

**A validator only validates.** It reads and answers: it changes no data, sends nothing and calls no other system, because
what it adds is neither checked nor taken back. A rollback undoes what is stored in this local transaction, changes and
outbox rows. It is **not compensation**: work another system has already committed stays, and undoing it needs a message or a
process of the application's own. `Abandon` only lets a validator forget its notes.

## Retry in the engine

Retry is part of the engine, not of Messaging. A unit is retried only when its
resolved mode is `Enabled` and it is re-executable: a message handler pipeline or
service-resolved executor work. Each attempt runs in a fresh DI scope and an
isolated `Attempt` scope, so no tracked state leaks between attempts. A failure
is retried only when the attempt rolled back and the failure is transient
(`TimeoutException`, a transient `DbException`, the
provider's `IsTransientFailure` or `TransactionRetryOptions.ShouldRetry`).
Cancellation, configuration, guarantee, aborted, commit-uncertain, validation
and `InvalidOperationException` failures are never
retried, with two exceptions:

- An error of exactly the type `ConcurrencyConflictException` is retried when
  `TransactionRetryOptions.RetryOnConcurrencyConflict` is on. A type derived from it —
  such as `OutdatedVersionException` (a stale client-seen version), an IAM conflict or an
  event sourcing conflict — is never retried. When a concurrent write wins after
  `EntityVersions.RequireVersion` succeeds, the first attempt loses the database race
  (`ConcurrencyConflictException`) and retries; the next attempt reads the updated version
  and fails immediately with `OutdatedVersionException`.
- A type that is exactly `InvalidOperationException` with a `DbException` among its
  causes, which the execution strategy of EF Core throws for database errors, is looked
  through. For it only the provider is asked, not `ShouldRetry`, and
  `EfTransactionProvider` says yes only when a rule of
  [`TreatAsTransient`](../reference/packages/NEvo.EntityFramework.md#transient-database-errors)
  does.

`TransactionRetryOptions` sets attempts, delays and jitter.

## Lifecycle observers

`IExecutionLifecycleObserver` (`NEvo.Transactions.Extensibility`) is a library
extension point for audit and diagnostics. Register implementations in DI; the
engine calls them for every root operation, from either entry point:

- `TransactionCompletedAsync` once per transaction the engine opened, with its
  completion state;
- `AttemptCompletedAsync` per attempt, with `WillRetry`. Every owned
  transaction runs in at least one attempt, including handler-owned transactions
  of event handlers, which never retry (`WillRetry` is false);
- `OperationCompletedAsync` once per root, with an `ExecutionOutcomeTree` whose
  scopes mark superseded attempts (`IsSuperseded`).

Observers run sequentially after the root completes, with
`CancellationToken.None`. Their exceptions are logged and never change the
result.

### Replaced work

An attempt is *replaced* when the same parent ran a later attempt (`ExecutionScopeOutcome.IsReplacedAttempt`).
`ExecutionOutcomeTree.IsReplacedWork(scope, transactionId)` is true for a scope that is, or sits under, a replaced
attempt, and for a transaction owned by one. Observers that classify the final outcome (such as audit) ignore replaced work:
only the last attempt counts.

### Commit ownership (EF)

While `EfTransactionCoordinator` owns a transaction, application code cannot begin, commit or roll back that connection's
transaction. `AddDbContext<T>(storeKey)` installs an interceptor that throws `EfTransactionGuaranteeException` for such a call
and lets the coordinator's own calls through.

## Execution strategy and completion

When the primary EF context's execution strategy retries on failure, the
coordinator runs one attempt inside that strategy and captures failures as
`Either`. This permits explicit transactions with provider retries configured
without letting EF replay the handler. For whole-unit replay opt into
`TransactionRetryMode.Enabled` only for replay-safe work. See
[retry boundaries and cleanup](failure-semantics.md).

| Completion state | Meaning |
|---|---|
| `Committed` | Commit succeeded. Later cleanup errors cannot undo it. |
| `RolledBack` | Failure before commit took the rollback path. Inspect any accompanying rollback or cleanup errors. |
| `CommitOutcomeUncertain` | Commit threw, including cancellation during commit. Reconcile durable state before considering redelivery. |

SQLite tests leave SQL Server locking and RCSI, deadlocks, identity ordering,
schema enforcement and real retrying execution strategy faults unverified.
See [testing strategy](testing-strategy.md).

## Migration strategy

Automatic migrations on startup (`MigrationBackgroundService`) are used in example
applications. This is appropriate for development but may not be suitable for production
deployment. This decision is deferred.
