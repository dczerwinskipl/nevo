---
id: packages.nevo-messaging-audit
type: reference
title: NEvo.Messaging.Audit
status: current
dependencies:
  - NEvo.Audit
  - NEvo.Messaging
summary: >
  Message-handler integration for NEvo.Audit: [Audited] handlers and AuditAllCommands become audited operations,
  with the message id, correlation id and causation id on every record.
read_when:
  - auditing command handlers
  - diagnosing why a handler is or is not audited
---

# NEvo.Messaging.Audit

## Purpose

Wrap command handlers in an audited operation without code in the handler.

## When to use

Applications that dispatch commands through `NEvo.Messaging` and need them audited.

## When not to use

Direct code (use `IAuditedExecutor`); modules that do not reference Messaging.

## Responsibilities

- `AddMessageAudit(o => o.AuditAllCommands = ...)`.
- Entry middleware (before enforcement, so denials are audited) and an execution middleware after the inbox, so a
  duplicate delivery or a replayed [repeatable operation](../../usage/repeatable-operations.md) (done or refused) writes
  no second record. Expired (`operation.expired`) and reused (`operation.reused`) requests leave one `Failed` record;
  unauthorized replays leave one `Denied` record; malformed ids (`operation.malformed`) leave none.
- Metadata enricher: message id, correlation and causation ids.
- Startup validation of `[Audited]` handlers and their store.

## Dependencies

`NEvo.Audit` and `NEvo.Messaging`. Commands are detected by interface name; there is no reference to
`NEvo.Messaging.Cqrs`.

## Public surface

`AddMessageAudit`, `MessageAuditOptions`.

## Configuration

```csharp
services.AddNevoAudit(audit => audit.AddEntityFrameworkLog<ConfigDbContext>().AddMessageAudit(o => o.AuditAllCommands = true));
```

A handler opts in with `[Audited("operation.name")]`; `AuditAllCommands` audits every command whose store has a log.

## Limitations

Queries and events are not audited by `AuditAllCommands`.

## Related packages

[NEvo.Audit](NEvo.Audit.md), [NEvo.Audit.EntityFramework](NEvo.Audit.EntityFramework.md),
[NEvo.Messaging](NEvo.Messaging.md).

## Examples and tests

`tests/NEvo.Messaging.Audit.Tests`; `examples/Concepts/NEvo.Examples.Concepts/Configuration/` (its host in `Hosts/ConfigurationHost.cs`).
