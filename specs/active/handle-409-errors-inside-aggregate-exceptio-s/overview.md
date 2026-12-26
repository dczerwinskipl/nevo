---
id: spec.handle-409-errors-inside-aggregate-exceptio-s
type: change
title: "Handle 409 errors inside aggregate exceptio s"
status: draft
change: handle-409-errors-inside-aggregate-exceptio-s
---

# Handle 409 errors inside aggregate exceptions

## Context

When an event is handled in the publisher's own host and its handler loses a version conflict, the publisher's operation
fails with `AggregateException[DbUpdateConcurrencyException]`. The HTTP mapping does not recognise it and answers 500.
A conflict of the operation itself is a 500 too, with the text of EF Core.

What exists on `main`:

- `RoutesExtensions.ToHttpResult` in `NEvo.Messaging.Web` knows only 403 and 404. Everything else is 500. The command, query
  and `/dispatch` endpoints and `NEvo.Iam.Web` use it. `NEvo.Iam.Identity` has its own copy of the mapping
  (`IamIdentityManagementEndpoints.Result`).
- NEvo already has two conflict errors that have nothing in common in code: `IamConcurrencyConflictException` and
  `AggregateConcurrencyException` (event sourcing). Both answer 500.
- A retry of conflicts exists as an option that is off by default: `TransactionRetryOptions.RetryOnConcurrencyConflict`.

The booking system solves this in each module, but only on the branch of PR #73 (nevo-4), which is not merged.

## Goal

A concurrency conflict in a user's operation is answered with 409 by NEvo, without any code in the publishing module.

## Requirements

Confirmed by the owner:

1. **One general conflict type.** NEvo reports a concurrency conflict with its own public exception type. It depends neither
   on the persistence provider nor on a database. The original exception stays as its inner exception.
2. **EF Core.** The EF integration turns `DbUpdateConcurrencyException` into this type, also for a plain `SaveChangesAsync`
   in a handler.
3. **IAM and event sourcing.** `IamConcurrencyConflictException` and `AggregateConcurrencyException` are kinds of the general
   conflict. They keep their names and data. They answer 409 instead of 500.
4. **Finding the conflict.** The HTTP boundary looks for the conflict through any number of levels:
   - an `AggregateException` with exactly one error: look at that error;
   - an `AggregateException` with several errors: stop, it stays 500, also when all of them are conflicts;
   - any other exception: look at its inner exception. This includes `IsolatedHandlerException`, so a conflict of a handler
     in its own transaction is 409 too.
5. **One general refusal code.** Every such 409 carries the same stable code. A module cannot replace it.
6. **Event processing stays.** It keeps returning an `AggregateException`, also for a single handler. The error is unwrapped
   only where the answer is built.
7. **Between hosts nothing changes for events.** `/dispatch` of an event that meets a conflict still answers 500, so the
   event can be sent again.
8. **No automatic retry.** A conflict is not retried by itself and is not a transient error.

The exact rules, their order and the edge cases are in [Behaviour](behaviour.md).

Assumptions of the author, to be confirmed with the Specification:

- **A1.** An exception that already has a status keeps it: a 403 or 404 with a conflict as its cause stays 403 or 404.
- **A2.** `TransactionCommitOutcomeUncertainException` is never 409, whatever its cause. Nobody knows whether it was stored.
- **A3.** A command sent to `/dispatch` follows the rule of user operations: 409. Only events keep 500.
- **A4.** `RetryOnConcurrencyConflict` stays and keeps working for hosts that turned it on. IAM conflicts are still never
  retried, also with that option.
- **A5.** The problem `detail` is the message of the conflict, not the text of EF Core or of a wrapper. The general message
  does not say that nothing was stored: with a parallel event, or a handler in its own transaction, another handler may have
  saved. See [what 409 promises](behaviour.md#what-409-promises).
- **A6.** The endpoints of `NEvo.Iam.Identity` answer 409 by the same rule, although they have their own mapping today.

## Non-goals

- **The booking system.** It is separate work after PR #73, see [Follow-up](#follow-up).
- Automatic retry, deadlocks and other database errors.
- `IamAccountOperationException` with an ASP.NET Core Identity error such as `ConcurrencyFailure`. It is a list of codes, not
  a conflict exception, and stays 500.
- Any change of what the parts of an event store when one of its handlers fails.

## Constraints

- The work builds on `main`, without PR #73. There is no `MessageRefusedException`, `nevoOutcome` or `nevoCode` yet.
- PR #73 introduces 409 for refusals, with `nevoOutcome: refused` and the code in `nevoCode`. The answer defined here must fit
  it, so that joining the two changes no answer a client already reads.
- `NEvo.Messaging.Web` gets no reference to EF Core.
- A `catch (DbUpdateConcurrencyException)` around `SaveChangesAsync` must keep working. `NEvo.Iam` and `NEvo.Iam.Identity` have
  such blocks, and so do applications. The retry rules of the EF transaction provider recognise the exception too.
- Two saves happen outside the handler: NEvo saves pending changes before the commit (`EfTransaction.CheckpointAsync`), and the
  EF inbox saves them before it registers a message. A translation only around the handler would miss both.
- `IamConcurrencyConflictException` is an `InvalidOperationException` today, and the retry rules never retry that type. The
  base type of the general conflict therefore affects A4.
- The new public type and the changed answers need the owner's approval in the design.

## Open questions for the design

None of them blocks writing the Specification.

1. Where is the EF Core exception translated, so that requirement 2 and the constraints on `catch` blocks and on saves outside
   the handler hold?
2. Which package owns the type? Candidate: `NEvo.Transactions`. `NEvo.Messaging`, `NEvo.EntityFramework` and `NEvo.Iam`
   reference it already; event sourcing gets it through `NEvo.Messaging`.
3. How is the general code named, and in which member of the problem details is it sent? IAM already uses
   `concurrency-conflict` as its audit reason. PR #73 uses the member `nevoCode`.
4. Should the general conflict also give the audit reason `concurrency-conflict`? Today only IAM conflicts do.
5. How do `NEvo.Iam.Identity` and own endpoints of an application find the conflict? The mapping of `NEvo.Messaging.Web` is
   internal and visible only to `NEvo.Iam.Web`.

## Affected Areas

- `NEvo.Messaging.Web`: status mapping, and events at `/dispatch`
- `NEvo.EntityFramework`: translation of the EF Core exception, retry rules
- `NEvo.Transactions` (candidate): the public type
- `NEvo.Iam`, `NEvo.Iam.Web`, `NEvo.Iam.Identity`, `NEvo.Ddd.EventSourcing`
- Docs that state the old 500 or describe conflicts: package references of `NEvo.Messaging.Web`, `NEvo.Iam`, `NEvo.Iam.Web` and
  `NEvo.Iam.Identity`; `development.messaging-pipeline`, `development.event-sourcing`, `development.failure-semantics`; the
  guides for event sourcing, events, authorization and troubleshooting

**Changed answers for existing clients:** a conflict was 500 and becomes 409, also at the IAM endpoints. A client that repeats a
request on every 5xx no longer repeats it. Code that checks whether an error *returned* by publishing or dispatching is a
`DbUpdateConcurrencyException` now finds the general type.

## Acceptance Criteria & Verification

| # | Given | Expected |
|---|---|---|
| AC1 | A command handler calls plain `SaveChangesAsync` and loses a version conflict | 409 with the general code; the `detail` has no EF Core text |
| AC2 | A command publishes an event; its only failing handler, in the same host, loses a version conflict; the publishing code has no `catch` or translation | 409 with the general code; with a shared transaction nothing is stored; the same command succeeds when repeated |
| AC3 | As AC2, but the conflict is in a handler of an event that the first handler published | 409 |
| AC4 | As AC2, but the handler runs in its own transaction, and the publisher returns the failure | 409 |
| AC5 | Two handlers of the event fail, with two conflicts or with a conflict and another error | 500 |
| AC6 | The only error of the event is not a conflict | 500, as today |
| AC7 | An IAM role conflict at an endpoint of `NEvo.Iam.Web` and of `NEvo.Iam.Identity`; an event sourcing conflict at a command endpoint | 409 with the general code; type name and data unchanged |
| AC8 | `/dispatch` receives an event whose handler loses a conflict | 500, as today |
| AC9 | `/dispatch` receives a command that loses a conflict (A3) | 409 |
| AC10 | A conflict with the default retry options, and with `RetryOnConcurrencyConflict` on (A4) | Handled once by default; retried with the option, except an IAM conflict |
| AC11 | The result of publishing, seen by the publisher in AC2 | Still an `AggregateException`; the conflict in it has the `DbUpdateConcurrencyException` as inner exception |
| AC12 | A 403, a 404 and an uncertain commit, each with a conflict as cause (A1, A2) | 403, 404 and 500 |
| AC13 | A handler changes data without saving, NEvo saves it before the commit and loses a version conflict | 409 with the general code |
| AC14 | A handler catches `DbUpdateConcurrencyException` around `SaveChangesAsync` and returns another error | The `catch` runs; the answer follows the returned error |
| AC15 | As AC2, but the publisher ignores the failure and returns success | 409; nothing is stored |

Verified with `dotnet build` and `dotnet test` from the root and with `nevo-specflow docs check`. The conflicts of AC1 to AC4,
AC13 and AC15 come from a real database, not from a constructed exception.

## Follow-up

After this change and PR #73 are both on `main`, the booking system uses the NEvo mechanism only:

- the translation after publishing (`PublishChangeAsync` in RoomManagement and Reservations) and the local
  `catch (DbUpdateConcurrencyException)` blocks in all three modules are removed;
- the codes `room.changed-meanwhile` and `reservation.changed-meanwhile` are replaced by the general code, also in the contracts,
  the tests and the walkthrough;
- the behaviour stays: 409, nothing is stored, and repeating succeeds.

**Order of merging:** whichever of the two is merged second must join the two 409 answers in `RoutesExtensions`. The booking
modules look for `DbUpdateConcurrencyException` directly inside the `AggregateException`. Once NEvo translates it, that check no
longer matches, so these operations send the general code and the booking tests that expect the old codes fail.
