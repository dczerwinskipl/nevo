---
id: packages.classification
type: reference
title: Package classification
status: current
dependencies: []
summary: >
  Groups the 24 packages under src/ into functional categories, as the entry point for
  the per-package documentation under docs/reference/packages/.
read_when:
  - checking package groups, maturity, and responsibilities across NEvo
---

# Package classification

The 24 packages under `src/` (not the projects under `examples/`). The folder `src/NEvo.Iam.AdminUi` is not counted: it
embeds the compiled admin console and is not a package yet (it is not in `NEvo.sln`); [`NEvo.Iam.AdminUi`](NEvo.Iam.AdminUi.md) describes it. See
`docs/development/package-boundaries.md` for the dependency graph these groups are
drawn from.

## Core primitives

| Package | Responsibility |
|---|---|
| [`NEvo.Core`](NEvo.Core.md) | Middleware pipeline primitives, functional types. No dependencies on other NEvo packages. |

## Transactions

| Package | Responsibility |
|---|---|
| [`NEvo.Transactions`](NEvo.Transactions.md) | Transaction policy model, `ITransactionalExecutor` and the single transaction engine shared by direct execution and Messaging. |

## Messaging core

| Package | Responsibility |
|---|---|
| [`NEvo.Messaging`](NEvo.Messaging.md) | Message processing pipeline, context, inbox/outbox abstractions. |

## Messaging extensions

| Package | Responsibility |
|---|---|
| [`NEvo.Messaging.Cqrs`](NEvo.Messaging.Cqrs.md) | CQRS command and query sides on top of messaging. |
| [`NEvo.Messaging.Authorization`](NEvo.Messaging.Authorization.md) | Permission enforcement on messages. |
| [`NEvo.Messaging.Web`](NEvo.Messaging.Web.md) | HTTP transport / REST dispatch. |
| [`NEvo.Messaging.EntityFramework`](NEvo.Messaging.EntityFramework.md) | EF-based inbox and outbox implementation. |
| [`NEvo.Messaging.Audit`](NEvo.Messaging.Audit.md) | Audit of message handlers (also listed under Audit). |

## Authorization

| Package | Responsibility |
|---|---|
| [`NEvo.Authorization`](NEvo.Authorization.md) | Permissions, grants, checks, local roles and authorized queries. |
| [`NEvo.Authorization.EntityFramework`](NEvo.Authorization.EntityFramework.md) | EF Core executor for authorized queries and bulk operations. |
| [`NEvo.Web.Authorization`](NEvo.Web.Authorization.md) | HTTP identity source and endpoint permission policies. |

## Audit

| Package | Responsibility |
|---|---|
| [`NEvo.Audit`](NEvo.Audit.md) | Audited operations, outcome classification, failure records. No storage or messaging dependency. |
| [`NEvo.Audit.EntityFramework`](NEvo.Audit.EntityFramework.md) | EF Core audit store (append-only table, change events, write admission). |
| [`NEvo.Messaging.Audit`](NEvo.Messaging.Audit.md) | Messaging integration of the audit. |

## Identity and Access Management

| Package | Responsibility |
|---|---|
| [`NEvo.Iam`](NEvo.Iam.md) | Embedded IAM: permission catalog, roles, assignments, management commands, bootstrap. |
| [`NEvo.Iam.Web`](NEvo.Iam.Web.md) | HTTP management API. |
| [`NEvo.Iam.Identity`](NEvo.Iam.Identity.md) | Accounts, sign-in, MFA and the OAuth 2 token server (ASP.NET Core Identity, OpenIddict). |

## Persistence

| Package | Responsibility |
|---|---|
| [`NEvo.EntityFramework`](NEvo.EntityFramework.md) | Shared EF base (migrations, resilience). |

## Web

| Package | Responsibility |
|---|---|
| [`NEvo.Web`](NEvo.Web.md) | HTTP client wrapper with pluggable authentication strategies (OAuth, none) and a REST client base (`NEvo.Web.Client`). |

## Domain-driven design

| Package | Responsibility |
|---|---|
| [`NEvo.Ddd`](NEvo.Ddd.md) | Aggregate roots, domain events, typed ids and refusals. No dependencies. |
| [`NEvo.Messaging.Ddd`](NEvo.Messaging.Ddd.md) | Dispatch of domain events and the mapping to integration events. |
| [`NEvo.Ddd.EntityFramework`](NEvo.Ddd.EntityFramework.md) | Check for forgotten domain events before a commit, typed ids in EF Core. |

Event-sourced aggregates use the same domain events and mappings, see
[`NEvo.Ddd.EventSourcing`](NEvo.Ddd.EventSourcing.md) below.

## Event sourcing (experimental)

| Package | Responsibility |
|---|---|
| [`NEvo.Ddd.EventSourcing`](NEvo.Ddd.EventSourcing.md) | Event-sourced aggregates. |

## Orchestration (experimental)

| Package | Responsibility |
|---|---|
| [`NEvo.Orchestrating`](NEvo.Orchestrating.md) | Saga orchestration. Depends only on `NEvo.Core`. |
| [`NEvo.Orchestrating.EntityFramework`](NEvo.Orchestrating.EntityFramework.md) | EF entity shape and table config for orchestration state — not a working persistence implementation (no `IOrchestratorStateRepository` yet). |

## Individual package docs

Every package listed above has its own doc under `docs/reference/packages/` (using the
`package` doc type and `docs/templates/package-doc-template.md`) — click through from
the tables above, or see `docs/README.md` for the full navigation hub.
