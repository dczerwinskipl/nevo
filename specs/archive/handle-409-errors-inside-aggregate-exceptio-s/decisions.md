# Decisions

Proposed by the design; they count once the owner confirms the step. D1 to D5 answer the open questions 1 to 5 of the
[overview](overview.md#open-questions-for-the-design).

## D1. The exception is translated when it leaves a handler or a transaction

The transaction provider translates, because it already knows the store and judges its errors (`IsTransientFailure`). Hosts that
register the EF integration get it without another registration.

Rejected:

- **Inside `SaveChangesAsync`**, with an interceptor or a base context: every `catch (DbUpdateConcurrencyException)` breaks.
- **A middleware of `NEvo.Messaging.EntityFramework`:** a host that calls only `AddEntityFrameworkTransactions` would not have
  it. A middleware also sees the error after the transaction was marked rollback-only, so an ignored failure (AC15) would keep
  the EF Core exception as its cause.
- **Only in the HTTP mapping:** it would need EF Core or a comparison of type names, and the publisher would still see the
  EF Core exception.
- **A separate translator interface:** one more public type and registration for the same author, the one of the storage adapter.

Cost: `ITransactionProvider` gets a member. A provider that wraps another one and does not forward it loses the translation at the
handler, without an error.

## D2. The type lives in `NEvo.Transactions` and is an `InvalidOperationException`

Every package that needs it references `NEvo.Transactions` already. `NEvo.Core` would work too, but it knows
nothing of stored data.

With this base type `IamConcurrencyConflictException` keeps its documented base type and is still never retried. Event sourcing
gains a base type, which breaks less than losing one.

Rejected:

- **`Exception` as base type:** the IAM conflict would stop being an `InvalidOperationException` and would need its own rule
  against retries.
- **A marker interface:** no base type changes, but `catch` and `is` for the exception type would miss the IAM and event sourcing
  conflicts. Requirement 1 asks for one exception type.

Cost: the two retry rules make an exception for exactly the general type, and `ShouldRetry` can no longer ask for a retry of an
event sourcing conflict.

## D3. `nevoCode: concurrency-conflict`, together with `nevoOutcome: refused`

The word is the one IAM uses as its audit reason. The codes of modules contain a dot (`room.changed-meanwhile`), so this one cannot
be taken for a module's code. Both members are sent now, because PR #73 sends both for a 409. After joining, no client sees a
different answer.

## D4. Every conflict gets the audit reason `concurrency-conflict`

One cause, one reason. Today only the IAM conflict has it; the others are recorded as `error`. Rejected: keeping `error`, because
an operator could not tell a harmless conflict from a defect.

Cost: a report that counts the reason `error` finds fewer records.

## D5. `Find` is public and belongs to the exception type

`NEvo.Iam.Identity` does not reference `NEvo.Messaging.Web`, and applications have their own endpoints. All of them already see
`NEvo.Transactions`. Rejected: a reference from `NEvo.Iam.Identity` to `NEvo.Messaging.Web`, which would be a new dependency for a
few lines; and a second copy of the search rules, which could drift apart.

`NEvo.Iam.Identity` still writes the answer itself, as it does for 403 and 404. Tests on both sides compare the members.
