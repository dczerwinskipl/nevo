---
id: guides.choosing-packages
type: product
title: Choosing packages
status: current
summary: >
  Which NEvo packages to reference for a given use case, grounded in the package
  classification groupings.
read_when:
  - deciding which NEvo NuGet packages to install for a service
---

# Choosing packages

## Goal

Know which packages to reference for your specific use case, without pulling in
capabilities you don't need. The full groupings are in
[Package classification](../reference/packages/classification.md).

## Prerequisites

None beyond [Installation](installation.md). This guide only lists packages.

## By use case

### A single-service command/event app

- [`NEvo.Core`](../reference/packages/NEvo.Core.md): always required.
- [`NEvo.Messaging`](../reference/packages/NEvo.Messaging.md): the dispatch pipeline.
- [`NEvo.Messaging.Cqrs`](../reference/packages/NEvo.Messaging.Cqrs.md): command and query
  handlers (see [Quick start](quick-start.md)).

### Cross-service messaging

Everything above, plus:

- [`NEvo.Web`](../reference/packages/NEvo.Web.md): the HTTP client the REST dispatch uses.
- [`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md): REST dispatch and
  receiving endpoints.

See [Cross-service messaging](cross-service-messaging.md).

### Transactions and EF persistence

- [`NEvo.Transactions`](../reference/packages/NEvo.Transactions.md): transactional execution
  for application code, without Messaging ([guide](transactional-execution.md)). It comes
  with Messaging too.
- [`NEvo.EntityFramework`](../reference/packages/NEvo.EntityFramework.md): the EF Core
  provider, local coordination and optional startup migrations.
- [`NEvo.Messaging.EntityFramework`](../reference/packages/NEvo.Messaging.EntityFramework.md):
  the messaging adapter and optional [inbox/outbox stores](inbox-outbox.md). Reference your
  EF database provider in the application.

Registration is in `InvoicingHost.Common` of the
[concept examples](../../examples/Concepts/NEvo.Examples.Concepts/Hosts/InvoicingHost.cs); several contexts on one
connection are in [Persistence development](../development/persistence-development.md#transaction-ownership).

### Repeatable user operations

Add these when callers may repeat write commands after a lost HTTP response (see
[Repeatable operations](repeatable-operations.md)):

- [`NEvo.Messaging`](../reference/packages/NEvo.Messaging.md): `IRepeatableMessage`, `AddOperations()`, and the stage-350 pipeline middleware.
- [`NEvo.Messaging.EntityFramework`](../reference/packages/NEvo.Messaging.EntityFramework.md): `IOperationDbContext`, `ApplyOperationConfiguration`, `AddEntityFrameworkOperations<TDbContext>()`, and bounded hourly cleanup.
- [`NEvo.Messaging.Authorization`](../reference/packages/NEvo.Messaging.Authorization.md): `IOperationCaller` (`Principal.ToKey()`) and scoped-binding enforcement before lookup.
- [`NEvo.Messaging.Web`](../reference/packages/NEvo.Messaging.Web.md): HTTP mapping (`400 operation.malformed`, `503 operation.try-again`, `409` refusals).
- Optional: [`NEvo.EntityFramework`](../reference/packages/NEvo.EntityFramework.md) (`HasVersion`, `RequireVersion`) and [`NEvo.Messaging.Audit`](../reference/packages/NEvo.Messaging.Audit.md) (replay silence).

### Domain-driven design

Add these only to modules that have [rules worth a domain model](domain-driven-design.md#1-decide-whether-a-module-needs-it):

| You want | Package | Reference it from |
|---|---|---|
| Aggregates that raise domain events, typed ids, refusals | [`NEvo.Ddd`](../reference/packages/NEvo.Ddd.md) | Domain projects. It references nothing |
| Handling domain events and making integration events of them | [`NEvo.Messaging.Ddd`](../reference/packages/NEvo.Messaging.Ddd.md) | The module with the command handlers |
| The check for forgotten events and typed ids in EF Core | [`NEvo.Ddd.EntityFramework`](../reference/packages/NEvo.Ddd.EntityFramework.md) | The module with the `DbContext` |

**Omit all three for a CRUD module.** It publishes its integration events with `IEventPublisher`.

### Authorization

Add only what you use:

| You want | Package |
|---|---|
| Permissions, checks, local roles | [`NEvo.Authorization`](../reference/packages/NEvo.Authorization.md) |
| Filtered queries and updates over EF Core | [`NEvo.Authorization.EntityFramework`](../reference/packages/NEvo.Authorization.EntityFramework.md) |
| `[RequirePermission<T>]` enforced on messages | [`NEvo.Messaging.Authorization`](../reference/packages/NEvo.Messaging.Authorization.md) |
| The HTTP user as identity, endpoint policies | [`NEvo.Web.Authorization`](../reference/packages/NEvo.Web.Authorization.md) |

See [Authorization](authorization.md).

### Embedded IAM

| You want | Package |
|---|---|
| Roles, assignments and grants managed by the application | [`NEvo.Iam`](../reference/packages/NEvo.Iam.md) |
| Its HTTP management API | [`NEvo.Iam.Web`](../reference/packages/NEvo.Iam.Web.md) |
| Accounts, sign-in, MFA and an OAuth 2 token server | [`NEvo.Iam.Identity`](../reference/packages/NEvo.Iam.Identity.md) |

An application that only checks permissions, or uses an external identity provider for
sign-in, does not need `NEvo.Iam.Identity` and takes no OpenIddict. `NEvo.Iam` brings the
audit packages. See [IAM security and deployment](iam-security-and-deployment.md).

### Audit

- [`NEvo.Audit`](../reference/packages/NEvo.Audit.md) and
  [`NEvo.Audit.EntityFramework`](../reference/packages/NEvo.Audit.EntityFramework.md).
- [`NEvo.Messaging.Audit`](../reference/packages/NEvo.Messaging.Audit.md) for message handlers.

See [Audit](audit.md).

### Orchestration (experimental)

- [`NEvo.Orchestrating`](../reference/packages/NEvo.Orchestrating.md): depends only on
  `NEvo.Core`.
- [`NEvo.Orchestrating.EntityFramework`](../reference/packages/NEvo.Orchestrating.EntityFramework.md):
  EF entity shape only, **not** a working persistence implementation.

See [Orchestration](../development/orchestration.md) before relying on it.

### Event sourcing (experimental)

- [`NEvo.Messaging.Cqrs`](../reference/packages/NEvo.Messaging.Cqrs.md): the command pipeline.
- [`NEvo.Ddd.EventSourcing`](../reference/packages/NEvo.Ddd.EventSourcing.md): the
  decider/evolver building blocks. It brings `NEvo.Ddd` and `NEvo.Messaging.Ddd`. No durable event store ships.

## Constraints and failure modes

`NEvo.Core` is the only package every consumer needs; everything else is opt-in (see
[Design philosophy](../development/architecture-overview.md#design-philosophy)). No NuGet
feed exists yet; reference the projects.

## Verification

`dotnet build` confirms the references resolve.

## Next steps

[Quick start](quick-start.md), or the guide for your use case above.
