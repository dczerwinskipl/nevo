---
id: packages.nevo-audit-entityframework
type: reference
title: NEvo.Audit.EntityFramework
status: current
dependencies:
  - NEvo.Audit
  - NEvo.EntityFramework
summary: >
  The EF Core audit store: the append-only audit table, automatic change events, execution-time admission of every
  save and command, write exemptions and the authorized-query source AuditRecords().
read_when:
  - mapping the audit table into a DbContext
  - recording entity changes automatically (RecordChangesOf)
  - diagnosing a save or bulk command rejected before SQL
  - writing an IAuditWriteExemption
---

# NEvo.Audit.EntityFramework

## Purpose

Store audit records in the module's own `DbContext`, in the same transaction as the audited change, and enforce at
execution time that nothing bypasses the audit.

## When to use

A module whose data lives in an EF Core relational store registered with `AddEntityFrameworkTransactions`.

## When not to use

Pooled contexts (`AddDbContextPool`) are not supported by `AddEntityFrameworkLog`.

## Responsibilities

- `AuditRecord` (append-only, created only by the package), `ApplyNevoAudit(table, schema)`, `AuditRecords()`.
- `AddEntityFrameworkLog<TContext>(...)`: `RecordChangesOf<T>`, `IgnoreChangesOf<T>`, `TrackChangesIn<TOther>`,
  `RequireAuditedOperation`, `AllowOutsideOperation<T>`, `RejectRawSql`, `RequireRecords`.
- Admission rows 0-8 on every save and command: append-only, audit-only transactions, raw SQL, an open operation,
  recorded types, `RequireAuditedOperation`, exemptions, then reject. Bulk `ExecuteUpdate`/`ExecuteDelete` on the audit
  table is rejected at query compilation.
- An open operation applies only to writes **in its own transaction**: a plain `RequiresNew` or `Suppress` child under an
  audited operation commits independently, so its saves of recorded types and its audit records are rejected (a joined
  `Required` child is fine; an audited `RequiresNew` child gets its own operation).
- Change events are captured with final keys at `SavedChanges`; redaction evaluates original and current values. Original
  values are trusted only for entities loaded by a query of the context or added and then saved successfully in it; any other start of tracking (including re-attaching after `ChangeTracker.Clear()`) withdraws the trust. An attached, updated,
  removed-while-detached or re-attached entity has client-supplied originals, so with `RedactValuesWhen` its values are
  redacted and a warning is logged.

## Dependencies

`NEvo.Audit`, `NEvo.EntityFramework`, `Microsoft.EntityFrameworkCore.Relational`. Transaction commit ownership comes from
the interceptor that `AddDbContext<T>` of `NEvo.EntityFramework` installs.

## Public surface

`AuditRecord`, `AuditRecordSource`, `ApplyNevoAudit`, `AuditRecords()`, `AddEntityFrameworkLog`,
`EntityFrameworkAuditLogBuilder<TContext>`, `ChangeRecordOptions<T>`, `IAuditWriteExemption`, `AuditSaveRequest`,
`AuditCommandRequest`.

## Configuration

See [Audit](../../usage/audit.md). Startup validation checks that the audit entity and every recorded type are mapped and
keyed, that tracked contexts share the store, and that exemptions are used only with `RequireAuditedOperation`.

## Limitations

- A bulk or raw command inside an operation counts as one change; its rows are not itemized.
- Raw SQL against the audit table is not blocked unless `RejectRawSql` is set; database permissions remain the last line.

## Related packages

[NEvo.Audit](NEvo.Audit.md), [NEvo.EntityFramework](NEvo.EntityFramework.md),
[NEvo.Authorization.EntityFramework](NEvo.Authorization.EntityFramework.md) (reads the trail).

## Examples and tests

`tests/NEvo.Audit.EntityFramework.Tests` (SQLite file database), `tests/NEvo.Audit.Independence.Tests`,
`tests/NEvo.Documentation.Samples.Tests/ConfigurationAuditSampleTests.cs`.
