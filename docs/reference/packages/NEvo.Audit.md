---
id: packages.nevo-audit
type: reference
title: NEvo.Audit
status: current
dependencies:
  - NEvo.Core
  - NEvo.Transactions
  - NEvo.Authorization
summary: >
  Storage-agnostic audit runtime: IAuditedExecutor, IAuditLog, the final-outcome classification (rules 1-8),
  the failure writer, redaction, the nevo-audit health check and the IAuditStore extension point.
read_when:
  - auditing operations without choosing a storage first
  - implementing an IAuditStore or IAuditMetadataEnricher
  - diagnosing audit-missing, operation-required or a degraded nevo-audit check
---

# NEvo.Audit

## Purpose

One audit model for every module: operations are allocated before enforcement, attached to the execution scope tree,
and classified once per root from the engine's final outcome tree. The package knows nothing about storage or messaging.

## When to use

- Any module that must show who did what, including denied and failed attempts.
- Direct (non-message) code through `IAuditedExecutor`.

## When not to use

- Diagnostics or logs: use logging or an `IExecutionLifecycleObserver`.
- Event sourcing: the event stream is the history.

## Responsibilities

- `IAuditedExecutor`, `IAuditLog`, `AuditEvent`, `AuditOutcome`, `AuditedAttribute`, `AuditOptions`.
- Outcome classification, the failure writer (fresh DI scope, own audit-only transaction, own timeout, reconciliation by
  `OperationId`), `AuditRedaction`, health and metrics.
- Exceptions: `AuditOperationRequiredException`, `AuditRecordMissingException`, `AuditConfigurationException`;
  `IAuditReasonCode` lets any exception set its reason code; `IAuditFailureDetails` lets it add explicit, audit-safe
  details to its failure record (opt-in; the first implementation in the error chain wins, searched in the same order as
  the reason code; supplied keys never replace the framework's `error` key and are redacted by key like every detail;
  exception messages, `Exception.Data` and other properties are never read). A throwing supplier keeps the record with
  the framework's details only.

## Dependencies

`NEvo.Core`, `NEvo.Transactions`, `NEvo.Authorization` (the `Principal` type), `Microsoft.Extensions.Options` and
`Microsoft.Extensions.Diagnostics.HealthChecks.Abstractions`. No EF, no Messaging.

## Public surface

Namespace `NEvo.Audit`: the contracts above, `AuditRedaction`. `NevoAuditHealthCheck` (name `nevo-audit`) is in `NEvo.Audit.Internal`. Namespace `NEvo.Audit.Extensibility`: `IAuditStore` (`Append`, `WriteFailureAsync`,
`RequireRecords`), `AuditStoreRegistration`, `AuditMetadata`, `AuditFailure`, `IAuditMetadataEnricher`,
`AuditMetadataBuilder`, `IAuditChangeSink`. Registration: `AddNevoAudit(audit => audit.AddStore(...))`.

## Configuration

```csharp
services.AddNevoAudit(audit => audit.Configure(o => o.ApplicationContext = "shop").AddStore(registration, factory));
services.AddHealthChecks().AddCheck<NevoAuditHealthCheck>(NevoAuditHealthCheck.Name);
```

`AddNevoAudit` is idempotent and calls `AddTransactionalExecution()`. A duplicate store key throws at registration.

## Limitations

- One store per operation; `Supports` and `Suppress` are rejected by the executor.
- The health check is registered by the host (the abstractions package has no builder).

## Related packages

[NEvo.Audit.EntityFramework](NEvo.Audit.EntityFramework.md), [NEvo.Messaging.Audit](NEvo.Messaging.Audit.md),
[NEvo.Transactions](NEvo.Transactions.md).

## Examples and tests

`samples/NEvo.Documentation.Samples/ConfigurationAudit.cs`; `tests/NEvo.Audit.Tests` (in-memory store: rules 1-8,
retry, redaction, health), `tests/NEvo.Audit.Independence.Tests`.
