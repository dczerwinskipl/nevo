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
- A registered context: `AddEntityFrameworkTransactions<TDbContext>()`, as in `InvoicingHost.Common` of
  [`InvoicingHost.cs`](../../examples/Concepts/NEvo.Examples.Concepts/Hosts/InvoicingHost.cs).

## Steps

The code is in the compiled concept examples, run by `tests/NEvo.Examples.Concepts.Tests`.

| You want | Use | Example |
|---|---|---|
| "Do this atomically here" | A closure: `ExecuteAsync(token => ..)`. It joins an active transaction or opens one, in your DI scope | `InvoiceService` in [`DirectTransactionalExecution.cs`](../../examples/Concepts/NEvo.Examples.Concepts/DirectTransactionalExecution.cs) |
| Work that survives the caller's rollback | The service-resolved form with `TransactionPolicy.RequiresNew` | `LoginAuditService`, same file |
| Retry on transient failures | The service-resolved form, with `DefaultRetryMode` or `Retry` enabled | `IssueDraftJob` and `DraftIssuer`, same file |
| Commands inside one transaction | Dispatch them inside the closure; they join it | `InvoiceImport` in [`NestedExecution.cs`](../../examples/Concepts/NEvo.Examples.Concepts/NestedExecution.cs) |
| A direct call inside a handler | Call it; it joins the message transaction | `IssueInvoiceHandler`, same file |

`Right` commits when the call owns the transaction. `Left` rolls back, or marks a joined transaction rollback-only. A
thrown exception becomes `Left`.

## Check a transaction before it commits

An `ITransactionValidator` answers whether a transaction may commit. Register any number as scoped services:

```csharp
services.AddScoped<ITransactionValidator, MyValidator>();
```

- `ValidateAsync` runs after open changes are saved, in the scope that opened the transaction, once per attempt. An error
  rolls back the transaction and becomes the result.
- **It only reads and answers.** It changes no data, sends nothing and calls no other system: work it adds would be neither
  checked nor taken back.
- `Abandon` runs when the transaction is about to roll back, so that the validator forgets what it noted. It does not run
  when the commit itself fails.
- **A rollback is local and is no compensation.** It undoes what this transaction stored. What another system already
  committed stays, until your application sends a message or runs a process that undoes it.

The check for forgotten domain events is such a validator
([Domain-driven design](domain-driven-design.md#9-check-that-no-event-is-forgotten)).

## Constraints and failure modes

- **Closures are never retried.** A closure policy asking for `RequiresNew`, `Suppress` or retry throws
  `ArgumentException` at the call. Only work that can safely run again belongs in a service-resolved unit, which gets a
  fresh scope per attempt.
- **A closure cannot join a transaction of another DI scope** (`Left(TransactionGuaranteeException)`).
- **Local transactions only.** One relational connection; no distributed commit and no exactly-once delivery.
- A commit that threw leaves `CommitOutcomeUncertain`: check the stored state before repeating.

The full semantics are in the [transaction model](../development/transaction-model.md).

## Verification

`dotnet test tests/NEvo.Examples.Concepts.Tests` runs these examples on SQLite.

## Next steps

[Audit](audit.md), for audited work with the same overloads (`IAuditedExecutor`), and
[Inbox/outbox](inbox-outbox.md).
