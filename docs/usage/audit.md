---
id: guides.audit
type: product
title: Audit
status: current
summary: >
  Auditing application operations with NEvo.Audit: one success record atomic with the change, one failure
  record after the final outcome, automatic change events for recorded entities, direct and message-handler use.
read_when:
  - adding an audit trail to a module or a handler
  - recording who changed what, including denied and failed attempts
  - choosing between AuditAllCommands, [Audited] and IAuditedExecutor
  - reading the audit trail with the authorization query API
---

# Audit

## Goal

Keep an append-only audit trail in the module's own database: every audited operation leaves exactly
one outcome. A success record commits in the same transaction as the change. A denied, failed, rolled-back
or uncertain operation leaves one failure record written after the final outcome, in its own transaction.

## Prerequisites

- [`NEvo.Audit`](../reference/packages/NEvo.Audit.md) and
  [`NEvo.Audit.EntityFramework`](../reference/packages/NEvo.Audit.EntityFramework.md) (the store).
- [`NEvo.Messaging.Audit`](../reference/packages/NEvo.Messaging.Audit.md) only for message handlers.
- A transactional store: `AddEntityFrameworkTransactions<TContext>(storeKey)` and
  `AddTransactionalExecution(o => o.DefaultStoreKey = ...)`. An audited operation runs on exactly one store, so
  **give the store a name and make it the default store**. See [Without a default store](#without-a-default-store).

## Steps

1. Map the audit table into the module's own context with `modelBuilder.ApplyNevoAudit(schema: ...)`.
2. Register the log: `AddNevoAudit(audit => audit.AddEntityFrameworkLog<ConfigDbContext>(log => ...))`. Register the
   context and its store first.
3. Choose what is audited:
   - **Every change to an entity:** `RecordChangesOf<T>()` writes one event per changed entity automatically. Add
     `IncludeValues()` for old and new values; `RedactValuesWhen(...)` and `Redact(...)` keep secrets out.
   - **Every command of a store:** `AddMessageAudit(o => o.AuditAllCommands = true)`.
   - **Selected handlers:** `[Audited("name")]` on the handler, then `IAuditLog.Record(new AuditEvent(...))`.
   - **Direct code:** `IAuditedExecutor.ExecuteAsync(...)`. Use the service-resolved overload for `RequiresNew`.
4. Optionally call `RequireAuditedOperation()` so any write to the store outside an operation is rejected
   before SQL, and `AllowOutsideOperation<T>()` for one narrow maintenance path (`IAuditWriteExemption`).
5. Register the health check once: `AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name)`.
6. Read the trail with `authorizer.For<TPermission>().Query(db.AuditRecords())`.

Compiled versions of the snippets of these steps live in `examples/Concepts/NEvo.Examples.Concepts/Configuration/` (its host in `Hosts/ConfigurationHost.cs`).

## One log for several modules

A log belongs to a store, and a store is one database connection. Modules that keep their own `DbContext` in one database
therefore share one log: a second log on the same store stops the host at start with `AuditConfigurationException`. Give
the log a context of its own in the host, and name the contexts of the modules that it tracks:

```csharp
// The shared connection, as a named store that is also the default.
services.AddEntityFrameworkSharedConnection(_ => new SqlConnection(connectionString), "booking");
services.AddTransactionalExecution(o => o.DefaultStoreKey = "booking");
services.AddTransactionalDbContext<RoomManagementDbContext>((_, connection, o) => o.UseSqlServer(connection), "booking");
services.AddTransactionalDbContext<AvailabilityDbContext>((_, connection, o) => o.UseSqlServer(connection), "booking");

// The host's own context for the audit table: modelBuilder.ApplyNevoAudit(schema: "audit").
services.AddTransactionalDbContext<AuditDbContext>((_, connection, o) => o.UseSqlServer(connection), "booking");
services.AddNevoAudit(audit => audit
    .Configure(o => o.ApplicationContext = "booking-monolith")
    .AddEntityFrameworkLog<AuditDbContext>(log => log
        .TrackChangesIn<RoomManagementDbContext>()
        .TrackChangesIn<AvailabilityDbContext>())
    .AddMessageAudit());
```

The modules only mark their handlers and record events; they know neither the log nor its context. The
[booking system](example-app-walkthrough.md) does this in
[`NEvo.Booking.Hosting`](../../examples/BookingSystem/NEvo.Booking.Hosting/DatabaseHosting.cs).

## Without a default store

What an audited operation does without `DefaultStoreKey` and without an explicit `StoreKey`:

| Setup | Result |
|---|---|
| Store registered without a name, `IAuditedExecutor` | Succeeds and writes its record |
| Store registered without a name, `[Audited]` handler or `AuditAllCommands` | `Left(ResultIsNullException)`, the handler does not run ([known issue](../project/known-issues.md)) |
| Named store, `IAuditedExecutor` | `Left(AuditConfigurationException)`: the default store has no audit log, the operation does not run |
| Named store, command handler | `Left(TransactionConfigurationException)`: no context for store `''` |

## Outcomes

| What happened | Record |
|---|---|
| Committed success | The operation's own records, committed with the change |
| Permission denied | One `Denied` record (`permission-denied` or `identity-unavailable`) |
| Failure or rollback | One `Failed` record (reason code such as `error`, `validation`, `timeout`) |
| [Concurrency conflict](events.md#concurrency-conflicts): somebody else changed the same data first | One `Failed` record with reason `concurrency-conflict` |
| Uncertain commit | One `OutcomeUnknown` record, reconciled by operation id |
| Cancelled before commit | None |
| A retried attempt that was replaced | None; only the final attempt counts |
| Replay of a [repeatable operation](repeatable-operations.md) answered from memory (done or refused) | None; the first request holds the record |
| Replay of a repeatable operation after losing permission | One `Denied` record |
| Expired (`operation.expired`) or reused (`operation.reused`) repeatable operation | One `Failed` record |
| Malformed repeatable operation (`operation.malformed`) | None (rejected before transaction and audit) |

A lost conflict has the reason `concurrency-conflict`, also when audit rows were in the save that lost, so it can be told
from a defect. Such failures had the reason `error` before (IAM conflicts already had this reason), so a report that counts
the reason `error` finds fewer records. The detail `error` names the store's exception, for EF Core
`DbUpdateConcurrencyException`; an IAM or event sourcing conflict is named by its own type.

A failure record carries the error kind and never the message or data. An exception can implement
`IAuditReasonCode` to set the reason code, and `IAuditFailureDetails` to add explicit, audit-safe details (for example
the offending ids of a rejected configuration). The first implementation in the error chain wins. Supplied keys never
replace the framework's `error` key. Detail values pass through redaction (keys such as `password` or `token` are always
masked).

## Failure modes

- `AuditOperationRequiredException` (`operation-required`): a write that needs an audited operation ran outside one.
- `AuditRecordMissingException` (`audit-missing`): an operation changed audited state but wrote no record; it rolls back.
- `AuditConfigurationException`: wrong store, forged or modified audit record, raw SQL on a log that rejects it.
- A failure record that cannot be written is logged, counted in `nevo.audit.failure_write_errors{store}` and
  turns `nevo-audit` to `Degraded` until a later failure write on that store succeeds.

## Related

- [Transaction model](../development/transaction-model.md), [Extension points](../development/extension-points.md).
- [Authorization](authorization.md) for the permissions that guard reading the trail.
- [IAM security and deployment](iam-security-and-deployment.md) for what IAM audits, and the production checklist.
