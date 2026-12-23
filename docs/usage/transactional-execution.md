---
id: guides.transactional-execution
type: product
title: Transactional execution
status: current
summary: >
  Running application code in a transaction with ITransactionalExecutor, without or together with Messaging: closure and
  service-resolved work, RequiresNew, retry and nesting.
read_when:
  - running transactional work outside a message handler
  - combining direct transactional work with commands and events
  - choosing between a closure and a service-resolved unit
---

# Transactional execution

## Goal

Run application services and jobs with the same transaction rules as message handlers.

## Prerequisites

- [`NEvo.Transactions`](../reference/packages/NEvo.Transactions.md) and, for EF Core,
  [`NEvo.EntityFramework`](../reference/packages/NEvo.EntityFramework.md). Messaging is not needed.
- A registered context: `AddEntityFrameworkTransactions<TDbContext>()`, as in `Registration.Common` of
  [`Registration.cs`](../../samples/NEvo.Documentation.Samples/Registration.cs).

## Steps

The code is in the compiled samples, run by `tests/NEvo.Documentation.Samples.Tests`.

| You want | Use | Sample |
|---|---|---|
| "Do this atomically here" | A closure: `ExecuteAsync(token => ..)`. It joins an active transaction or opens one, in your DI scope | `InvoiceService` in [`DirectTransactionalExecution.cs`](../../samples/NEvo.Documentation.Samples/DirectTransactionalExecution.cs) |
| Work that survives the caller's rollback | The service-resolved form with `TransactionPolicy.RequiresNew` | `LoginAuditService`, same file |
| Retry on transient failures | The service-resolved form, with `DefaultRetryMode` or `Retry` enabled | `ReservationJob` and `StockReservation`, same file |
| Commands inside one transaction | Dispatch them inside the closure; they join it | `InvoiceImport` in [`NestedExecution.cs`](../../samples/NEvo.Documentation.Samples/NestedExecution.cs) |
| A direct call inside a handler | Call it; it joins the message transaction | `IssueInvoiceHandler`, same file |

`Right` commits when the call owns the transaction. `Left` rolls back, or marks a joined transaction rollback-only. A
thrown exception becomes `Left`.

## Constraints and failure modes

- **Closures are never retried.** A closure policy asking for `RequiresNew`, `Suppress` or retry throws
  `ArgumentException` at the call. Only work that can safely run again belongs in a service-resolved unit, which gets a
  fresh scope per attempt.
- **A closure cannot join a transaction of another DI scope** (`Left(TransactionGuaranteeException)`).
- **Local transactions only.** One relational connection; no distributed commit and no exactly-once delivery.
- A commit that threw leaves `CommitOutcomeUncertain`: check the stored state before repeating.

The full semantics are in the [transaction model](../development/transaction-model.md).

## Verification

`dotnet test tests/NEvo.Documentation.Samples.Tests` runs these samples on SQLite.

## Next steps

[Audit](audit.md), for audited work with the same overloads (`IAuditedExecutor`), and
[Inbox/outbox](inbox-outbox.md).
