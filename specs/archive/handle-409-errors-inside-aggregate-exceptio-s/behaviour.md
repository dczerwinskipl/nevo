# Behaviour

How NEvo answers a concurrency conflict. The goal, the scope and the acceptance criteria (AC) are in the
[overview](overview.md). Here **conflict** means the general conflict type of requirement 1, with the IAM and event sourcing
conflicts.

## Scenarios

### A user's own change loses

Two people change the same row. The second handler calls `SaveChangesAsync` and EF Core reports that the row was changed. The
second person gets 409 with the general code, reads the current state and repeats. The handler has no code for this. (AC1)

The answer is the same when the handler saves nothing itself and NEvo saves its changes just before the commit. That happens
outside every handler. (AC13)

### An event handled in the same host loses

A command changes its own data and publishes an event. A handler of another module, in the same host, changes a row that
somebody else has just changed. The publisher gets an `AggregateException` and returns it as any other error. The user gets
409 with the general code. In a shared transaction nothing is stored, and the same command succeeds when repeated. (AC2, AC11)

### The event comes from another host

The other host sends the event to `/dispatch`, and its handler loses. The answer is 500, as today. The sender treats the event
as not handled and can send it again. (AC8)

## Rules

### Which answer an error gets

The endpoint looks at the error from the outside in and takes the first row that matches:

| # | The error is | Answer |
|---|---|---|
| 1 | of an event received at `/dispatch` | as today: a conflict is 500 |
| 2 | `UnauthorizedAccessException` or `ResourceNotFoundException`, as the outermost error | 403 or 404, as today |
| 3 | a conflict | 409 with the general code |
| 4 | one of the types of row 2, but inside another error | 500, as today |
| 5 | `TransactionCommitOutcomeUncertainException` | 500 |
| 6 | an `AggregateException` with exactly one error | look at that error, from row 3 |
| 7 | an `AggregateException` with several errors | 500 |
| 8 | any other exception with an inner exception | look at the inner exception, from row 3 |
| 9 | anything else | 500, as today |

Only a conflict is searched for inside other errors. A 403 or 404 inside another error stays 500, as today. Command endpoints,
query endpoints, commands and queries at `/dispatch`, and the endpoints of `NEvo.Iam.Web` and `NEvo.Iam.Identity` all follow
this table.

### What the 409 says

- The answer is problem details, as for 403 and 404, with two additional members: `nevoOutcome: refused` and
  `nevoCode: concurrency-conflict`.
- `detail` is the message of the conflict that was found. It is not the text of EF Core and not the text of a wrapper such as
  "One or more errors occurred".
- An IAM or event sourcing conflict keeps its own message. For any other conflict the message says that the data was changed
  meanwhile and that the caller should look again and repeat.
- The full exception, with the original one inside, stays in the error result, so logs lose nothing.

### What 409 promises

**409 means: somebody else changed the data first.** It does not always mean that nothing was stored:

| Where the conflict happened | What is stored |
|---|---|
| In the transaction of the command, also in a handler that joined it | Nothing |
| In a handler with its own transaction (`RequiresNew`, `Suppress`) | Nothing of that handler. Other such handlers may have saved |
| In a handler of a parallel event | Nothing of that handler. The other handlers of the event may have saved |
| Without a transaction | Everything that was saved before the conflict |

In the last three cases repeating the command can run a successful handler twice. This is so today; only the status is new. The
guide must say it, because a 409 invites the user to repeat.

### What the publisher sees

- Publishing still returns an `AggregateException`, also for one handler. Its error is the conflict, and the
  `DbUpdateConcurrencyException` is the inner exception of the conflict.
- A `catch (DbUpdateConcurrencyException)` around `SaveChangesAsync` in an application keeps catching it. What that code returns
  instead decides the answer. (AC14)
- **Changed:** code that checks whether a *returned* error is a `DbUpdateConcurrencyException` now finds the general conflict and
  has to look at its inner exception, or check for the general type.

### Retry

- A conflict is not retried, and it does not count as a transient error.
- A host that turned on `RetryOnConcurrencyConflict` still gets its retries. When they are used up, the answer is 409.
- An IAM conflict is never retried, also with that option.

## Edge cases

| Case | Expected |
|---|---|
| The publisher ignores the failed event and returns success, in a shared transaction | The commit is refused with `TransactionAbortedException`. Its cause is the conflict, so 409 (AC15) |
| Several handlers of a sequential event; the first one loses in a shared transaction | The others are skipped, so there is one error: 409 |
| Several handlers of a parallel event; exactly one loses | 409. The changes of the others stay |
| The conflict is followed by an error of the rollback or the cleanup | Two errors in one `AggregateException`: 500 |
| The same message is delivered twice at once (`DuplicateMessageProcessingException`) | Not a conflict: 500, as today |
| Another database error: deadlock, unique index, time limit | Not a conflict: 500, as today |
| The host uses EF Core, but did not register the EF integration of NEvo | NEvo does not know the exception: 500, as today |
| A handler wraps the EF Core exception in an exception of its own | Not a conflict: 500. The handler can wrap or return the general conflict instead |
| An own endpoint of the application that does not use the mapping of NEvo | Not changed. It can recognise the general conflict type |
| A command sent to another host loses there | That host answers 409 (A3). The caller gets an `HttpRequestException`, and its own user gets 500, as today. **Changed:** an HTTP resilience handler of the caller, as in the example hosts, repeats a 500 but not a 409 |

## Acceptance scenarios

See the acceptance criteria in the [overview](overview.md#acceptance-criteria--verification).
