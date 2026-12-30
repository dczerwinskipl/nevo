---
id: development.package-boundaries
type: architecture
title: Package boundaries
status: current
read_when:
  - adding a new project reference
  - evaluating whether a new package is needed
  - checking allowed dependency direction
summary: >
  Dependency graph, allowed reference directions, and modularity rules.
  Core rule: dependencies flow downward only. No upward references.
related:
  - development.architecture-overview
---

# Package boundaries

## Dependency graph

Derived from each `src/*/*.csproj`'s `ProjectReference` entries.

```
NEvo.Core                       (no project dependencies)
  │
  ├── NEvo.Transactions             (NEvo.Core + DI/logging/options abstractions only)
  │     ├── NEvo.Messaging
  │     └── NEvo.EntityFramework
  │
  ├── NEvo.Messaging                ──── NEvo.Transactions
  │     ├── NEvo.Messaging.Cqrs
  │     │     └── NEvo.Ddd.EventSourcing  [experimental]  ──── NEvo.Ddd, NEvo.Messaging.Ddd
  │     ├── NEvo.Messaging.Ddd            ──── NEvo.Ddd
  │     ├── NEvo.Messaging.Authorization  ──── NEvo.Authorization
  │     ├── NEvo.Messaging.Web            ──── NEvo.Web, NEvo.Messaging.Cqrs
  │     └── NEvo.Messaging.EntityFramework ──── NEvo.EntityFramework
  │
  ├── NEvo.Authorization
  │     ├── NEvo.Authorization.EntityFramework  (EF Core Relational only)
  │     ├── NEvo.Messaging.Authorization
  │     ├── NEvo.Web.Authorization
  │     └── NEvo.Iam                      ──── NEvo.Messaging.Cqrs, NEvo.EntityFramework, NEvo.Transactions,
  │                                           NEvo.Audit, NEvo.Audit.EntityFramework, NEvo.Messaging.Audit
  │           ├── NEvo.Iam.Web              ──── NEvo.Messaging.Web, NEvo.Web.Authorization
  │           └── NEvo.Iam.Identity         ──── NEvo.Web.Authorization (ASP.NET Core Identity, OpenIddict)
  │
  ├── NEvo.Audit                    ──── NEvo.Transactions, NEvo.Authorization
  │     ├── NEvo.Audit.EntityFramework    ──── NEvo.EntityFramework
  │     └── NEvo.Messaging.Audit          ──── NEvo.Messaging
  │
  ├── NEvo.Web
  │
  ├── NEvo.EntityFramework          ──── NEvo.Transactions
  │
  └── NEvo.Orchestrating
        └── NEvo.Orchestrating.EntityFramework

NEvo.Ddd                        (no dependencies at all, not even NEvo.Core)
  ├── NEvo.Messaging.Ddd            ──── NEvo.Messaging
  ├── NEvo.Ddd.EntityFramework      ──── NEvo.EntityFramework
  └── NEvo.Ddd.EventSourcing        ──── NEvo.Messaging.Ddd, NEvo.Messaging.Cqrs, NEvo.Messaging
```

`NEvo.Messaging.Web` also holds a direct `ProjectReference` to `NEvo.Core` — redundant
for reachability (already transitively reached via `NEvo.Messaging`), so not drawn as a
separate edge above.

`NEvo.Transactions` owns the transaction policy types, `ITransactionalExecutor` and the
single transaction engine. `NEvo.Messaging` adapts its transactional stages to it, and
`NEvo.EntityFramework` implements its `ITransactionProvider` (`EfTransactionProvider`).
`NEvo.Transactions` references no other NEvo package except `NEvo.Core`; a host can run
transactional work with only `NEvo.Transactions` and `NEvo.EntityFramework`
(`tests/NEvo.Transactions.Independence.Tests` checks that no Messaging assembly is loaded).

The `NEvo.Messaging.EntityFramework` → `NEvo.EntityFramework` reference supplies
`IDbContext`, transaction coordination and the EF transaction provider. The EF
foundation remains independent of messaging. Neither messaging core nor CQRS references EF.

`NEvo.Audit` is storage- and messaging-agnostic: it flushes through `ITransactionBoundary.CheckpointAsync` and stores through
`IAuditStore`. `NEvo.Audit.EntityFramework` is the EF store adapter; `NEvo.Messaging.Audit` is the Messaging integration.
`tests/NEvo.Audit.Independence.Tests` runs `NEvo.Audit` and `NEvo.Audit.EntityFramework` with no Messaging assembly loaded.

`NEvo.Ddd` references no project and no package, so a domain project that uses it takes nothing else.
`NEvo.Messaging.Ddd` (dispatch of domain events) and `NEvo.Ddd.EntityFramework` (the check before a commit) do not
reference each other. What they share, the exceptions and an internal marker saying that a check is registered, is in
`NEvo.Ddd`.

Internal access (`InternalsVisibleTo`) crosses packages in these places for domain events: `NEvo.Messaging` to
`NEvo.Messaging.Ddd` (the in-process message), `NEvo.EntityFramework` to `NEvo.Ddd.EntityFramework` (contexts of a
transaction), `NEvo.Ddd` to both (the marker and `DomainEventCheckedStore`, the list of checked stores), `NEvo.Transactions`
to `NEvo.EntityFramework` and `NEvo.Messaging.Ddd` (`ITransactionalStoreEntityTypes`, the entity types of the transactional
stores, which the start-up check of the dispatcher reads) and `NEvo.Messaging.Ddd` to `NEvo.Ddd.EventSourcing`
(registration of the dispatcher).

### Naming rule

A **storage adapter** is named `NEvo.<Capability>.<Store>` (`NEvo.Audit.EntityFramework`, `NEvo.Authorization.EntityFramework`).
A **host integration** is named `NEvo.<Host>.<Capability>` (`NEvo.Messaging.Audit`, `NEvo.Messaging.Authorization`,
`NEvo.Web.Authorization`). A package that is both is split in two.

## Rules

1. Dependencies flow **downward only** — no reverse references.
2. `NEvo.Core` must remain independent of all other NEvo packages.
3. `NEvo.Orchestrating` depends only on `NEvo.Core` — orchestration does not require messaging.
4. `NEvo.Messaging` extension packages (`*.Cqrs`, `*.Web`, `*.EntityFramework`) depend on
   `NEvo.Messaging` but not on each other — **except** `NEvo.Messaging.Web`, which also
   depends on `NEvo.Messaging.Cqrs` (for CQRS-based HTTP dispatch) and `NEvo.Web` (for
   its outbound HTTP client wrapper). This is the one documented exception to the "not on
   each other" clause.
5. A consuming application must be able to include only `NEvo.Messaging.Cqrs` without
   pulling in EF, web, or auth.
6. `NEvo.Transactions` must not reference `NEvo.Messaging` or any storage package; storage
   plugs in through `ITransactionProvider`.
7. `NEvo.Audit` must not reference `NEvo.Messaging` or any storage package; storage plugs in through `IAuditStore`.
8. `NEvo.Ddd` references nothing. `NEvo.Ddd.EntityFramework` references no messaging package.

### Authorization, audit and IAM dependencies

- **OpenIddict and ASP.NET Core Identity** appear only in `NEvo.Iam.Identity`. A host that uses an external identity
  provider takes neither.
- **EF Core, among the authorization packages,** appears only in `NEvo.Authorization.EntityFramework` and
  `NEvo.Iam*`. `NEvo.Authorization`, `NEvo.Messaging.Authorization` and `NEvo.Web.Authorization` have no EF reference.
- **ASP.NET Core** (`Microsoft.AspNetCore.App`) is referenced, among these packages, only by `NEvo.Web.Authorization`,
  `NEvo.Iam.Web` and `NEvo.Iam.Identity`.
- No package references `NEvo.Iam` except `NEvo.Iam.Web` and `NEvo.Iam.Identity`.

`tests/NEvo.Authorization.Tests/PackageBoundaryTests.cs` checks these rules against the project files.

## Known unresolved decisions

`NEvo.Ddd.EventSourcing` depends on `NEvo.Messaging.Cqrs`. If event sourcing is later
made transport-agnostic, this dependency may need revisiting. Noted as an open question
for the event sourcing specification.

## Changing a dependency

Adding or removing a project reference is an **architectural decision** requiring owner
approval (see `.nevo/agent-instructions.md` — "Owner approval boundaries"). Do not add cross-package references
without a specification.

## External dependency ownership

All external package versions are centrally managed in `Directory.Packages.props`.
Do not add `Version` attributes to `PackageReference` elements. New external packages
require owner approval before being added to `Directory.Packages.props`.

`Microsoft.EntityFrameworkCore.Sqlite` is test-only in `NEvo.EntityFramework.Tests`,
`NEvo.Messaging.EntityFramework.Tests`, `NEvo.Authorization.EntityFramework.Tests`, `NEvo.Iam.Tests`,
`NEvo.Iam.Web.Tests`, `NEvo.Iam.Identity.Tests`, `NEvo.Audit.EntityFramework.Tests`, `NEvo.Audit.Independence.Tests`,
`NEvo.Messaging.Audit.Tests`, `NEvo.Ddd.EntityFramework.Tests`, `NEvo.Booking.Tests`, the `NEvo.Transactions*.Tests` projects and
`NEvo.Examples.Concepts.Tests`. Outside tests it is used by the non-packable `examples/Concepts/NEvo.Examples.Concepts`
project, by `NEvo.Booking.Monolith` (its IAM database) and by `examples/IamConsole`. Production EF packages use relational APIs
and leave the provider to the application.
