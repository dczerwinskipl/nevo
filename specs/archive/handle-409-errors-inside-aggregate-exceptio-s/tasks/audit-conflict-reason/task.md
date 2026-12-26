# Record the audit reason `concurrency-conflict` for every conflict

## Goal

An operator can tell a lost conflict from a defect: every failed audited operation that lost a conflict has the reason
`concurrency-conflict`. Today only IAM conflicts have it.

## Scope

`AuditOutcomeClassifier` in `NEvo.Audit`:

- It recognises the general conflict, with its derived types, and `DbUpdateConcurrencyException` by its type name. The audit of
  direct execution sees the EF Core exception before the provider translates it.
- The reason goes before `audit-write-failed`, for a conflict in a save that also held audit rows. An `IAuditReasonCode` in the
  error chain still goes first.
- The detail `error` keeps naming `DbUpdateConcurrencyException`. A handler's error is now the general type with the EF Core
  exception inside, so the classifier has to look through exactly that type. IAM and event sourcing conflicts keep their own
  type name.

`NEvo.Audit` gets no reference to EF Core. No schema and no stored record changes.

## Acceptance

- Reason `concurrency-conflict` and detail `error` = `DbUpdateConcurrencyException` for a conflict in an audited message handler
  and in direct execution with `IAuditedExecutor`.
- The same reason when audit rows were in the save that lost.
- An event sourcing conflict gets the reason too; an IAM conflict keeps its reason and details.
- Another failed write of audit rows stays `audit-write-failed`, another `DbUpdateException` stays `database-error`, and a plain
  `InvalidOperationException` stays `error`.

## Tests

`NEvo.Audit.Tests` for the rules, `NEvo.Messaging.Audit.Tests` for the handler. At least one case uses a real version conflict on
SQLite; `NEvo.Audit.EntityFramework.Tests` has the host for it.

## Documentation

Package reference `NEvo.Audit` and the audit guide (table of outcomes). Say that a report that counts the reason `error` finds
fewer records.

## Verification

`dotnet build` and `dotnet test` from the root, and `nevo-specflow docs check`.
