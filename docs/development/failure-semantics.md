---
id: development.failure-semantics
type: architecture
title: Failure and partial-failure semantics
status: current
read_when:
  - modifying event dispatch
  - adding or reordering middleware
  - working with outbox partitioning or delivery order
summary: >
  Shared rollback, isolated handler failures, inbox redelivery, retry boundaries,
  cancellation and uncertain commits.
related:
  - development.transaction-model
  - development.messaging-pipeline
---

# Failure and partial-failure semantics

## Shared failures and strict AbortOnly

A failure in work that joins the active transaction marks it rollback-only.
**Even an expected business `Left`, such as “not found” from a nested joined
query or command, dooms the shared transaction.** Catching the error or
returning `Right` cannot clear that flag. If absence is a normal result,
represent it in the success value, for example with `Option<T>`.

Shared handler exceptions, checkpoint failures and inbox or outbox failures
also prevent commit. An owner returning `Left` reports its failure. An owner
returning `Right` after swallowing a shared failure receives
`Left(TransactionAbortedException)`. Both paths roll back enlisted changes.

## Event fan-out partial-failure behavior

Event handler failures are collected in `Left(AggregateException)`.

- **Sequential, shared transaction.** Once the transaction is rollback-only,
  execution skips remaining siblings. Earlier shared successes roll back.
  Without a transaction, execution continues by default. Set
  `StopOnFirstFailureWhenNonTransactional` to stop on the first failure.
- **Sequential, isolated handler.** A failing `RequiresNew` or `Suppress`
  handler contributes an `IsolatedHandlerException` carrying the handler type,
  propagation and cause. Cancellation is never wrapped. With an active
  transaction, an isolated failure alone never skips later siblings.
  `StopOnFirstFailureWhenNonTransactional` applies only without an active
  transaction. An aggregate containing only isolated failures leaves a joined
  publisher free to handle the event error and commit by returning `Right`.
  A mixed aggregate marks the shared transaction rollback-only. A root event
  that owns its transaction rolls it back on any event `Left`, including
  isolated-only failures. Independent commits survive.
- **Parallel.** Each handler runs in isolation. Siblings can succeed and commit
  independently while the event reports failure. A publisher cannot roll back
  those effects by failing its own transaction.

Even for a single-handler event, the wrapper is an entry in
`AggregateException.InnerExceptions`. A command that can tolerate isolated
failures can check its publish error with
`ex is AggregateException agg && agg.InnerExceptions.All(e => e is IsolatedHandlerException)`.
If the check passes, the publisher can return `Right` to allow commit or
propagate `Left` to roll back. Propagate other errors, including mixed failures.

## Domain events and integration events

A domain event handler runs in the transaction of its command. A failure while domain events are handled cannot be ignored.

| Situation | Result |
|---|---|
| One of several handlers of a domain event fails | The later handlers and events do not run, nothing is mapped or published |
| A domain event handler returns a refusal or another error | The dispatch returns that error itself, not an `AggregateException`, so HTTP answers a refusal with 409 |
| Publishing an integration event fails | The error of `IEventPublisher` passes through unchanged; a failing in-process handler stays an `AggregateException`, so a failure of another module does not look like a refusal of this command |
| A mapping or mapper fails or returns `null` | Nothing is published |
| The caller ignores the error and returns `Right` | Nothing is committed: `TransactionAbortedException` with the cause inside |
| Handlers keep raising events | Error after 32 rounds of one dispatch |
| The transaction is retried | Each attempt loads new aggregates and raises its events again |

**After any failed dispatch the transaction can only roll back**: the dispatcher marks it itself. After a rollback, a check
for forgotten events discards the events still waiting on the aggregates it knows, so a later operation of the same scope
neither reports nor publishes them. Do not use an object of a failed operation again. Events of an event-sourced aggregate
are stored before they are dispatched; see [event sourcing](event-sourcing.md#dispatch-after-the-append).

## Inbox races and redelivery

A committed inbox key lets a later delivery skip processing successfully.
Concurrent deliveries can both pass the initial check and execute. The EF
inbox immediately flushes the registration. A `DbUpdateException` identifying
the inserted inbox entity maps to `DuplicateMessageProcessingException` and
marks the transaction rollback-only. Inspect the inner database error when
diagnosing the cause. Only work enlisted alongside that key rolls back.
External side effects still need idempotency.

**On root event redelivery, the inbox skips a committed sequential
`RequiresNew` handler only when `InboxOptions.EnableHandlerLevel = true`
(default `false`).** Its commit survives a
later sibling failure while the event's message inbox row rolls back. Enable
the handler inbox so the message ID and handler key commit with that handler.
Parallel events skip the message inbox and default to `HandlerLevelOnly`
when inbox processing is configured. Result-bearing messages bypass both checks.

## Retry boundaries and cleanup

[Stage ordering](messaging-pipeline.md) puts transaction retry outside the
message transaction. Retry defaults to disabled. An enabled root `Required`
or message-level `RequiresNew` owner may replay after a transient failure
with completion state `RolledBack`. Each attempt gets a fresh DI scope,
child context and transaction. Only stages after retry run again. Joined
operations have no local retry loop. Enabling retry on an event handler
returns `TransactionConfigurationException`. Handler Polly retries are
disabled inside an active transaction.

Timeouts, transient database errors, provider classification, with the
[rules of the application](../reference/packages/NEvo.EntityFramework.md#transient-database-errors), or `ShouldRetry`
can qualify. Cancellation, configuration and guarantee failures, validation
errors, duplicates, aborted transactions and uncertain commits are excluded.
The default retry budget is three retries with exponential backoff and jitter.
Design isolated and external effects to tolerate replay.

A concurrency conflict leaves a handler or a transaction as
[`ConcurrencyConflictException`](../reference/packages/NEvo.Transactions.md#concurrency-conflicts),
with the exception of the store inside. It is retried only when
`RetryOnConcurrencyConflict` is on, and never for a derived type. A publisher gets it in
the `AggregateException` of the event and, when it ignores the failure in a shared
transaction, as the cause of `TransactionAbortedException`.

Cancellation before starting prevents work. During processing or before commit,
cancellation fails the attempt with `OperationCanceledException`. The EF
coordinator rolls back with `CancellationToken.None`, clears enlisted trackers,
disposes the transaction and detaches participants. Rollback and cleanup errors
are reported alongside the original failure.

Once commit has started, an exception or cancellation yields
`TransactionCommitOutcomeUncertainException`. The coordinator clears trackers
and discards the suspect connection. **Never automatically replay this outcome.**
Check the durable business and inbox records in a fresh scope first. After
confirmed commit, cleanup trouble does not turn success into a retryable failure.

## Repeatable operations

For `IRepeatableMessage` commands when `AddOperations()` is enabled (see
[Repeatable operations](../usage/repeatable-operations.md)):

- **No persistent pending state.** A claim row is inserted in the command's own transaction. Any non-final failure
  (`ResourceNotFoundException`, unexpected error, killed connection, or timeout) rolls back the claim along with
  business changes, leaving no row behind.
- **Final refusals.** Only `MessageRefusedException` and `OutdatedVersionException` are final refusals. After the
  command transaction rolls back, message stage 350 records the refusal in a separate transaction with a 5-second
  timeout. If a concurrent request committed first, same-fingerprint callers adopt that committed outcome while
  different-fingerprint callers keep their own refusal. If recording fails or times out, the original refusal is
  still returned and the next attempt is judged anew.
- **Outdated version vs lost race.** `OutdatedVersionException` (derived from `ConcurrencyConflictException`) is
  never retried and maps to `409 concurrency-conflict`. A base `ConcurrencyConflictException` that exhausts all
  configured retries, or a database timeout, maps to `503 operation.try-again` **only** for `IRepeatableMessage`;
  ordinary commands keep `409 concurrency-conflict` and `500`.
- **Lost commit response.** `TransactionCommitOutcomeUncertainException` still answers `500`. When the caller
  retries with the same `OperationId`, the committed row is replayed if the commit succeeded, or the command runs
  once if it did not.
- **Malformed ids.** Invalid or >1-day-future `OperationId` values fail at message stage 350 with
  `MalformedMessageException("operation.malformed")` (`400`) before any transaction or audit starts.

## Answers of the receiver

`/dispatch` of `NEvo.Messaging.Web` tells the sender whether the same message may be sent again. It says `unavailable` for a
transient failure; the [status mapping](../reference/packages/NEvo.Messaging.Web.md) lists the other answers.

An error is transient when it or one of its causes is a `TimeoutException` or a `DbException` with `IsTransient`, or when the
`ITransactionProvider` of the request says so. The provider may be missing. It is asked with the state `RolledBack`, because
processing has ended. An error with a cancellation or an uncertain commit among its causes is not transient.
`MessageReceiverUnavailableException` is always transient. It is checked before its causes, so an event waits when a handler
calls a third host that is down.

**Database errors of the provider.** `SqlException` and `SqliteException` never set `IsTransient`, and NEvo references no
database provider. The application names the errors with `TreatAsTransient` of
[`NEvo.EntityFramework`](../reference/packages/NEvo.EntityFramework.md#transient-database-errors); rules for
[SQL Server and SQLite](../usage/inbox-outbox.md#database-errors-that-are-temporary) can be copied. Without a rule, an offline
or locked database and a deadlock are answered `failed`.

**Several handlers.** `/dispatch` takes the single errors out of every `AggregateException`, and the cause out of every
`IsolatedHandlerException`. The answer is `unavailable` only when **every** single error is transient: a time limit and a
refusal are `failed`, in either order. In a transaction, sequential handlers stop at the first error, so only that one is seen.
If it is transient, the event comes again and the next error shows then.

## Outbox partition-assignment semantics

Partitions are not assigned: every row is written with partition zero, and only `GetMessagesToPublishAsync` can filter by
it. A publisher of your own that reads with that method coordinates its readers itself.

The [outbox delivery](inbox-outbox.md#outbox-delivery) does not use partitions. It coordinates its workers with a lease per
row and keeps the order per `[PartitionKey]` value and receiver, with [limits](inbox-outbox.md#order-and-its-limits). It runs
outside the [transaction model](transaction-model.md): only storing the rows joins the publisher's transaction, and delivery
is at least once.

Which answers the sender counts against `MaxAttempts` (`failed`, and also a 4xx without `nevoOutcome` such as 413) and which
it defers without counting (`unavailable` among them) follows from
[how the caller reads an answer](../reference/packages/NEvo.Messaging.Web.md#how-the-caller-reads-an-answer): a
`MessageReceiverUnavailableException` defers, every other `Left` counts.
