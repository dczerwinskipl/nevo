---
id: spec.handle-409-errors-inside-aggregate-exceptio-s
type: change
title: "Handle 409 errors inside aggregate exceptio s"
status: draft
change: handle-409-errors-inside-aggregate-exceptio-s
---

# Handle 409 errors inside aggregate exceptio s

## Context

## Goal

<!-- Initial goal captured when this specification was created; refine or rewrite it freely. -->

Problem. When an event handled in the same host loses a version conflict, the publisher's operation fails with AggregateException[DbUpdateConcurrencyException]. HTTP does not recognise it and answers 500 with the text of EF Core. The booking system fixes this locally: each publishing module translates the error itself, and every new publication has to remember to do it.

Goal. A concurrency conflict in a user's operation is answered with 409 by NEvo, without any code in the publishing module.

Expected behaviour

NEvo reports a concurrency conflict with its own exception type, independent of the persistence provider. The original exception stays as its inner exception.
The EF integration turns DbUpdateConcurrencyException into this type.
The HTTP boundary answers 409 for the conflict itself, and for an AggregateException whose only error is that conflict.
An AggregateException with several errors stays as it is, also when all of them are conflicts.
Event processing keeps returning an AggregateException, also for a single handler. It is unwrapped only where the answer is built.
Between hosts nothing changes: /dispatch of an event answers failed, and the event is sent again.
A conflict is not retried automatically and is not treated as a transient error.
Booking system. The local translation after publishing and the local catch (DbUpdateConcurrencyException) blocks are replaced by the NEvo mechanism, so there is only one. Its behaviour stays: 409, nothing is stored, and repeating succeeds.

To decide during design

One general refusal code, or a way for a module to keep its own (room.changed-meanwhile, reservation.changed-meanwhile).
Where the EF exception is translated, so that a plain SaveChangesAsync in a handler is covered.
The package of the new public exception type (candidate: NEvo.Transactions).
Out of scope. Automatic retry, deadlocks and other database errors.

You can also Propose different layer - event dispatching and hanling it result, etc, or general rule. 

Example of this booking system is on a branch feature/nevo-4-*

Probably we can wrap db concurrect exceptio into some more general nevo conflict exceptio to remove coupling to db conflicts only

## Non-goals

## Constraints

## Affected Areas

## Acceptance Criteria & Verification
