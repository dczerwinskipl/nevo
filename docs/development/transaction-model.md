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
  Local transaction ownership, propagation, EF checkpoints, visibility,
  retry policy and commit outcomes.
related:
  - development.failure-semantics
  - development.package-boundaries
---

# Transaction model

## Transaction ownership

Model C separates messaging policy from local storage. `AddTransactionalMessaging()`
installs the retry and transaction stages. Messaging and CQRS can run without EF.
When a boundary must open, a missing `ITransactionProvider` yields
`Left(TransactionConfigurationException)`. Inspect the current boundary through
`context.GetTransactionContext()` (`ITransactionContext`). The execution feature is internal.

With `AddEntityFrameworkMessageTransactions<TDbContext>()`, the messaging adapter
delegates to `IEfTransactionCoordinator` in `NEvo.EntityFramework`. The coordinator
begins the local transaction, enlists participants, checkpoints, commits or rolls
back, and disposes resources. Only the owner completes the transaction. A joined
handler's success is provisional until the owner commits.

## Propagation and defaults

| TransactionPropagation | No active transaction | Active transaction |
|---|---|---|
| `Required` | Open one | Join |
| `Supports` | Run without one | Join |
| `RequiresNew` | Open one | Open an independent transaction in an isolated scope |
| `Suppress` | Run without one | Run outside the transaction in an isolated scope |

Commands and sequential events default to `Required`. Queries and other messages
default to `Supports`, so a standalone query avoids a transaction while a query
inside a command can read its writes. Parallel events default to `Suppress` at
both levels. Each parallel handler has its own scope. Only `Suppress` and
`RequiresNew` are supported for parallel execution. No transaction spans parallel
handlers, even if the message opens a separate boundary.

### Resolving a policy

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

`ResolvedTransactionPolicy.RetryMode` starts at `Default`, meaning unspecified.
The highest-precedence explicit value wins. For example, a contributor's
`Disabled` overrides global `Enabled`. Only when no source specifies retry
does the resolver use `TransactionalMessagingOptions.DefaultRetryMode`.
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

## Execution strategy and completion

When the primary EF context's execution strategy retries on failure, the
coordinator runs one attempt inside that strategy and captures failures as
`Either`. This permits explicit transactions with provider retries configured
without letting EF replay the handler. For whole-message replay opt into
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
