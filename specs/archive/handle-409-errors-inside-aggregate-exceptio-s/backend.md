# Design & contracts

How the [behaviour](behaviour.md) is built. The public signatures are in the [API draft](api-draft.md), the choices and the
rejected alternatives in [Decisions](decisions.md).

## The design in short

1. `NEvo.Transactions` gets the public type `ConcurrencyConflictException`. The IAM and event sourcing conflicts derive from it.
2. The transaction provider learns to translate the conflict of its store. `EfTransactionProvider` turns
   `DbUpdateConcurrencyException` into the general type.
3. NEvo asks for the translation when an error **leaves** a handler or a transaction, never inside `SaveChangesAsync`.
4. The HTTP mapping finds the conflict with one shared method, `ConcurrencyConflictException.Find`, and answers 409.

## Package ownership & contracts

No package gets a new reference.

| Package | Change |
|---|---|
| `NEvo.Transactions` | `ConcurrencyConflictException`; `ITransactionProvider.TranslateConflict` with a default that changes nothing; the retry rule of `TransactionEngine.IsTransient` |
| `NEvo.EntityFramework` | `EfTransactionProvider` and `EfTransactionExceptionMapper` translate; the retry rule of `IsTransientFailure` |
| `NEvo.Messaging` | `MessageHandlerAdapter` translates the error of a handler |
| `NEvo.Messaging.Web` | The mapping of `RoutesExtensions` answers 409; `/dispatch` knows whether the message is an event |
| `NEvo.Iam`, `NEvo.Ddd.EventSourcing` | Only the base type of `IamConcurrencyConflictException` and `AggregateConcurrencyException` |
| `NEvo.Iam.Identity` | Its own mapping (`IamIdentityManagementEndpoints.Result`) uses `Find` and gives the same answer |
| `NEvo.Audit` | The reason `concurrency-conflict` for every conflict |

`NEvo.Messaging.EntityFramework` (inbox, outbox) and `NEvo.Iam.Web` need no change: they already use the EF mapper and
`ToHttpResult`.

## Where the exception is translated

| Place | Covers |
|---|---|
| `MessageHandlerAdapter`, after the handler threw or returned an error and **before** the transaction is marked rollback-only | AC1 to AC4, AC11; also without a transaction |
| `EfTransactionProvider.ExecuteInTransactionAsync`, on the result | The save before the commit (AC13), direct execution with `ITransactionalExecutor`, custom middleware |
| `EfTransactionBoundary.CheckpointAsync`, through the same mapper | The checkpoint before a nested message, the flush of the audit |
| `EfTransactionBoundary.RollbackReason`, when it is read | A failure that the publisher ignored: it is the cause of `TransactionAbortedException` (AC15) |
| `EfTransactionParticipation.Fail`, through the same mapper | The save of the inbox before it registers a message |

Rules of the translation:

- It translates a `DbUpdateConcurrencyException` that is the error itself or stands inside an `AggregateException`. An
  `AggregateException` without one stays the same instance.
- It does not look below any other exception. Replacing that exception would hide its type from the caller. So an application
  that wraps the EF Core exception in its own type gets 500, unless it wraps or returns the general conflict. The same holds for
  the `ConcurrencyException` of OpenIddict when tokens are revoked.
- The adapter resolves `ITransactionProvider` only after a failure. If there is none, or if it cannot be built or asked, the
  original error stays.
- `IEfTransactionCoordinator` and `IEfTransaction` keep EF Core exceptions, as they do for the other EF-layer errors.
- The two adapters of `NEvo.Ddd.EventSourcing` do not translate: an event store reports a conflict as
  `AggregateConcurrencyException`.

## Finding the conflict and answering

`Find` walks the error from the outside in and implements rows 3 to 9 of the
[answer table](behaviour.md#which-answer-an-error-gets). It returns the conflict, or `null` when it meets an
`UnauthorizedAccessException`, a `TransactionCommitOutcomeUncertainException`, an `AggregateException` with several errors, or
the end of the chain. `ResourceNotFoundException` needs no rule, because it takes no inner exception.

The mapping asks `Find` first and then applies the 403, 404 and 500 of today. `/dispatch` does not ask it when the message is an
`Event`, whatever the result was.

```json
{
  "status": 409,
  "detail": "The data was changed meanwhile. Look again and repeat.",
  "nevoOutcome": "refused",
  "nevoCode": "concurrency-conflict"
}
```

These are the members of PR #73, with the same meaning. On `main` only the 409 carries them.

## Data and persistence

No schema, migration or stored data changes. One stored value changes: a failed audited operation that lost a conflict gets the
reason `concurrency-conflict` instead of `error`, or instead of `audit-write-failed` when audit rows were in the same save. The
detail `error` keeps naming `DbUpdateConcurrencyException`. The classifier recognises the EF Core exception by its type name, as
it does for `DbUpdateException`, because the audit of direct execution sees the error before the provider translates it.

## Invariants

- `SaveChangesAsync` throws what EF Core throws. Every `catch (DbUpdateConcurrencyException)` keeps working.
- `NEvo.Transactions` and `NEvo.Messaging.Web` know nothing of EF Core.
- Publishing an event returns an `AggregateException`, also for one handler.
- What is committed and rolled back does not change.
- The code belongs to the type and cannot be set by a module.

## Errors and recovery

**Retry.** The general conflict is an `InvalidOperationException`, and the retry rules refuse that type. Both rules
(`TransactionEngine.IsTransient`, `EfTransactionProvider.IsTransientFailure`) make one exception: an error whose type is exactly
`ConcurrencyConflictException` follows `RetryOnConcurrencyConflict`, as `DbUpdateConcurrencyException` does. A derived type is
never retried, which keeps the rule of the IAM conflict.

**What changes for existing code**, to be listed in the package references:

| Code | Before | After |
|---|---|---|
| `TransactionRetryOptions.ShouldRetry`, a Polly policy of a handler, an `IExecutionLifecycleObserver` | Gets `DbUpdateConcurrencyException` | Gets the general conflict, with the EF Core exception inside |
| `ShouldRetry` for an `AggregateConcurrencyException` | Is asked | Is not asked: a derived type is never retried |
| Code that treats every `InvalidOperationException` as its own business error | Does not match a conflict of EF Core or event sourcing | Matches it; check for the conflict first |

**Joining with PR #73.** Whoever merges second does this:

- `ToProblem` answers a conflict with `refused` and the general code; the event branch of `DispatchProblem` stays;
- both retry rules keep the exception for the general type next to the new handling of wrapped database errors;
- a caller in another host then reads this 409 as `MessageRefusedException` with the general code, so its own user gets the same
  409 instead of the 500 of today.

## Documentation

- Package references: `NEvo.Transactions`, `NEvo.EntityFramework`, `NEvo.Messaging`, `NEvo.Messaging.Web`, `NEvo.Iam`,
  `NEvo.Iam.Web`, `NEvo.Iam.Identity`, `NEvo.Ddd.EventSourcing`, `NEvo.Audit`
- `development.failure-semantics`, `development.messaging-pipeline`, `development.transaction-model` (retry),
  `development.extension-points` (`ITransactionProvider`), `development.event-sourcing`
- Guides: events (what 409 does not promise), event sourcing, authorization, audit, troubleshooting

## Verification

A trial of this design in a scratch copy, removed afterwards, passed the existing tests of all changed packages and 13 cases with
a real version conflict on SQLite: AC1 to AC4, AC10 (without IAM), AC11 and AC13 to AC15 at the level of the returned error, and
an ignored failure of the checkpoint before a nested message. The HTTP answers, the event rule of `/dispatch` and the audit
reason were not tried.

| Test project | What it proves |
|---|---|
| `NEvo.Messaging.EntityFramework.Tests` | AC1 to AC5, AC8 to AC11, AC13 to AC15 through HTTP endpoints, with real conflicts; also a conflict in the save of the inbox and one without a transaction |
| `NEvo.Transactions.Tests` | Every row of `Find`; the retry rule for the exact and for a derived type |
| `NEvo.Messaging.Web.Tests` | The answer table, the members and the `detail`; AC6, AC12; an event at `/dispatch` |
| `NEvo.Ddd.EventSourcing.Tests`, `NEvo.Iam.Web.Tests`, `NEvo.Iam.Identity.Tests` | AC7; the two mappings give the same members |
| `NEvo.Iam.Tests` | The existing retry tests stay green (AC10 for IAM) |
| `NEvo.Audit.Tests`, `NEvo.Messaging.Audit.Tests` | The audit reason and the unchanged detail `error` |

- AC12 for 404: a 404 with a conflict as its cause cannot be built. The test covers the 404 alone.
- A handler in its own transaction (AC4) needs a deferred begin on SQLite. Otherwise the second connection waits for a lock and
  the error is no conflict. `IamWebHost` shows the interceptor.
