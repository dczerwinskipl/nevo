---
id: development.architecture-overview
type: architecture
title: NEvo architecture overview
status: current
read_when:
  - starting work on any module
  - evaluating scope of a change
  - writing a new specification
summary: >
  High-level overview of NEvo's modular structure, design philosophy, and current
  maturity status of each module.
related:
  - development.package-boundaries
  - development.messaging-pipeline
---

# NEvo architecture overview

NEvo is an experimental modular .NET 10 framework designed around one principle: **a simple
web service must not require the full messaging, persistence, inbox, outbox, event sourcing,
or orchestration stack**. Capabilities are opt-in and independently composable.

## Design philosophy

- Start minimal, compose as needed
- Optional capabilities over mandatory abstractions
- Clean package boundaries (no reverse dependencies)
- Functional error handling via `Either<Exception, T>` throughout (LanguageExt)
- Async-first with `CancellationToken` on all async operations

## Module map

```
NEvo.Core                       Stable    Middleware pipeline primitives, functional types
NEvo.Messaging                  Stable    Message processing pipeline, context, inbox/outbox abstractions
NEvo.Messaging.Cqrs             Stable    CQRS commands and queries on top of messaging
NEvo.Messaging.Authorization    Pre-alpha Permission enforcement on messages
NEvo.Messaging.Web              Pre-alpha HTTP transport / REST dispatch
NEvo.Messaging.EntityFramework  Pre-alpha EF-based inbox and outbox implementation
NEvo.Messaging.Audit            Pre-alpha Audit of message handlers
NEvo.Transactions               Pre-alpha Transaction policy and engine, direct transactional execution
NEvo.Authorization              Pre-alpha Permissions, grants, checks and authorized queries
NEvo.Authorization.EntityFramework Pre-alpha EF Core executor for authorized queries
NEvo.Audit                      Pre-alpha Audit runtime
NEvo.Audit.EntityFramework      Pre-alpha EF Core audit store
NEvo.Iam                        Pre-alpha Embedded IAM: catalog, roles, assignments, bootstrap
NEvo.Iam.Web                    Pre-alpha HTTP management API of IAM
NEvo.Iam.Identity               Pre-alpha Accounts, sign-in, MFA and OAuth 2 token server
NEvo.Web                        Pre-alpha Outbound HTTP client library
NEvo.Web.Authorization          Pre-alpha HTTP identity and endpoint permission policies
NEvo.EntityFramework            Pre-alpha Shared EF base (migrations, resilience)
NEvo.Ddd                        Pre-alpha Aggregates, domain events, typed ids; no dependencies
NEvo.Messaging.Ddd              Pre-alpha Dispatch of domain events, mapping to integration events
NEvo.Ddd.EntityFramework        Pre-alpha Check for forgotten domain events, typed ids in EF Core
NEvo.Ddd.EventSourcing          Experimental  Event-sourced aggregates (see event-sourcing.md)
NEvo.Orchestrating              Experimental  Saga orchestration (see orchestration.md)
NEvo.Orchestrating.EntityFramework Experimental  EF persistence for orchestration state
```

`NEvo.Messaging.Cqrs` provides both the command side (`Command`, `ICommandHandler`,
`ICommandDispatcher`) and the query side (`Query<TResult>`, `IQueryHandler`,
`IQueryDispatcher`). See `docs/reference/packages/NEvo.Messaging.Cqrs.md` for the exact
scope.

## Authorization, audit and IAM

Authorization is opt-in in levels, with the same application code at each: claim roles, local roles, then embedded IAM
in the application's own host. It has behavior tests on SQLite, some on SQL Server, and a reference example, but it is
new and has no production use. The model is [ADR-0002](../decisions/ADR-0002-authorization-model.md); the guides are
[Authorization](../usage/authorization.md), [Audit](../usage/audit.md) and
[IAM security and deployment](../usage/iam-security-and-deployment.md).

**Not built (levels 4 to 6):** a remote access provider, delegation between services, a trusted execution context
(tenancy and others), standalone IAM and federation. The design, including the remote access contract draft and the
standalone composition, is in [IAM extensibility](iam-extensibility.md).

## Current maturity

The messaging pipeline (`NEvo.Core` → `NEvo.Messaging` → CQRS extensions) is the most
exercised subsystem. It has automated tests of its mechanics and of inbox, outbox and delivery,
on SQLite and SQL Server, and the booking system (`examples/BookingSystem`) runs the same
scenarios over HTTP as a monolith and as separate services.

Event sourcing and orchestration are explicitly experimental and should not drive refactoring
priorities until the messaging and persistence layers are stabilized. Concepts that event sourcing shares with the other
DDD packages (domain events, aggregate roots, mappings to integration events) are the exception: they are changed
together, so that both styles keep one model.

## Intended engineering direction

1. Architecture documentation and protection (current)
2. Automated tests for existing messaging pipeline behavior
3. Normalize persistence and transaction ownership
4. Focused unit tests
5. Audit and simplify
6. Decide whether to continue event sourcing or orchestration

This order is context, not approved implementation scope. Each step requires its own specification.

## Invariants of the IAM store

The role is the concurrency boundary of IAM grants: every committed combination of a role's permissions and assignments
was checked as a whole by the operation that completed it, or was established by the host's bootstrap. An operation that
changes what a role gives, or to whom, advances the revision of every role its evaluation depends on, and the role
tables are never written with bulk DML. The rule for new operations is in
[Persistence development](persistence-development.md#role-concurrency-in-nevoiam); the behavior is in
[`NEvo.Iam`](../reference/packages/NEvo.Iam.md). Rules for changing how access is computed, and the extensions that
are only designed, are in [IAM extensibility](iam-extensibility.md).

## What this is not

NEvo is not intended to become a production-grade universal framework without an explicit
architectural decision. It is an experimental playground testing whether different processing
models can be added independently as extensions.
