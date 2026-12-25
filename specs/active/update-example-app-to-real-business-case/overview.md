---
id: spec.update-example-app-to-real-business-case
type: change
title: "Update example app to real business case"
status: draft
change: update-example-app-to-real-business-case
---

# Update example app to real business case

## Context

`examples/ExampleApp` shows NEvo features one at a time in projects without a common business: invoices in `ServiceA.Api`,
a `ServiceBCommand` that writes a string to the console in `ServiceB.Api`, and an event-sourced `Document` in `Documents.Api`,
which the AppHost does not even start. A reader can see how each feature is registered, but not how the features work together
or when to choose which.

What the examples do not show today:

- `NEvo.Orchestrating` and `NEvo.Orchestrating.EntityFramework` are used by no example or sample.
- Audit of business commands and direct transactional execution appear only in `samples/NEvo.Documentation.Samples`.
- The inbox is active, but `AddOutbox()` is never called and no message leaves a service through the outbox.

## Goal

Replace the current ExampleApp with one realistic **hotel reservation system**, modelled with DDD, in which every NEvo
capability is used because the business needs it. It is the showcase of the framework: something a reader can run, follow
from a business scenario to the code, and copy from.

### Owner decisions (2026-12-25)

| # | Question | Decision |
|---|---|---|
| D1 | Framework gaps behind "all NEvo features" | The example fills them through existing extension points. `src/` keeps its public API. Each gap is recorded as a follow-up |
| D2 | The current ExampleApp | Replaced. Invoices, ServiceB and Documents are removed once their scenarios and tests have an equivalent. The identity host and the AppHost are kept and adapted |
| D3 | Business domain | Hotel: room types, date ranges, availability, rates, check-in and check-out |
| D4 | User interface | API only: HTTP API with Swagger, a walkthrough and automated tests |

## Requirements

### Confirmed

They follow from the goal and from D1 to D4.

- **R1** The example is a hotel reservation system covering room types, date ranges, availability, rates, check-in and check-out.
- **R2** The domain is modelled with DDD: the business rules are in the domain model, not in handlers or endpoints.
- **R3** The example shows all NEvo features, including the experimental event sourcing and orchestration.
- **R4** What the framework does not ship is implemented in the example through existing extension points, is recognizable
  there as example code, and is recorded as a framework follow-up. The gaps are listed under
  [Framework gaps](#framework-gaps-the-example-has-to-fill).
- **R5** The public API of the packages in `src/` does not change.
- **R6** The booking system takes over `examples/ExampleApp`. A current project is removed only after each of its scenarios and
  tests has an equivalent ([what must survive](#what-the-replacement-must-preserve)).
- **R7** The identity host and the AppHost stay and are adapted to the new example.
- **R8** The example has an HTTP API with Swagger, a walkthrough and automated tests.

### Draft

Proposed by the spec writer to make the confirmed ones testable. The owner has not confirmed them one by one; they can be
changed in the following steps.

**Business behaviour**

- **R9** A guest searches the availability of a hotel's room types for a stay and sees the price of the stay.
- **R10** A guest reserves a room type for a stay. A room type is never booked beyond its number of rooms on any night, also
  when two guests reserve the last room at the same time.
- **R11** A stay is a half-open range of dates (arrival, departure): one guest can leave and the next arrive on the same day.
- **R12** A reservation is confirmed only after its payment is authorized. When a later step fails, the completed steps are
  undone: the rooms are released and the payment is cancelled.
- **R13** A guest cancels an own reservation. The hotel's cancellation rule decides whether a fee is due.
- **R14** Reception checks a guest in, assigning a concrete room, and out. Only a confirmed reservation can be checked in, and
  only a checked-in one can be checked out.
- **R15** Hotel management maintains room types, the number of rooms and the rates.

**Access** (roles are examples; the scope dimension is the hotel)

| Role | May |
|---|---|
| Guest | search, reserve, and read and cancel own reservations |
| Reception | read the reservations of the assigned hotels, check in and out |
| Hotel manager | the same, plus room types, rates and fee waivers up to a limit, in the assigned hotels |
| Chain administrator | assign these roles; does not get business access by that alone |

**Use of the framework**

- **R16** Each package in `src/` has a place in the example, or the walkthrough says why it has none. The
  [coverage table](#feature-coverage) is the starting point.
- **R17** The example also shows restraint: at least one part of the domain is plain CRUD on EF Core, without event sourcing,
  messaging between services or a saga, and the walkthrough says why.
- **R18** Payment is simulated inside the example. Its outcome (accepted, declined, unavailable) can be chosen by the caller of
  the example, so that failures can be demonstrated on purpose.

## Feature coverage

A draft of which business need could carry which feature. It is not a design: contexts, services and aggregates are decided in
the solution and architecture steps.

| Capability | Packages | Business need that could carry it |
|---|---|---|
| Commands and queries | `Core`, `Messaging`, `Messaging.Cqrs` | Reserve, cancel, check in; availability and reservation lists |
| HTTP | `Messaging.Web`, `Web` | The public API; a call from one service to another |
| Events in one service and between services | `Messaging`, `Messaging.EntityFramework` | "Reservation confirmed" seen by other parts of the system |
| Transactions, inbox and outbox | `Transactions`, `EntityFramework`, `Messaging.EntityFramework` | No overbooking; no lost or doubled reservation messages |
| Event-sourced aggregates | `Ddd.EventSourcing` | The history of one reservation |
| Saga with compensation | `Orchestrating`, `Orchestrating.EntityFramework` | Hold rooms, authorize payment, confirm, or undo |
| Permissions and authorized queries | `Authorization`, `Authorization.EntityFramework`, `Messaging.Authorization`, `Web.Authorization` | Staff see their hotels only; guests see their own reservations |
| Audit | `Audit`, `Audit.EntityFramework`, `Messaging.Audit` | Rate changes and fee waivers |
| IAM | `Iam`, `Iam.Web`, `Iam.Identity` | Staff and guest accounts, role assignment, tokens of services |
| Embedded admin console | `Iam.AdminUi` | None proposed: the AppHost runs the console as a container and `examples/IamConsole` shows the embedded one |

## Framework gaps the example has to fill

Read in the source at commit `7ddc0c17`; none of it was executed in this step.

| # | Gap | Evidence | Consequence for the example |
|---|---|---|---|
| G1 | No durable event store | `FakeEventStore` is the only `IEventStreamStore` (`src/NEvo.Ddd.EventSourcing/ServiceCollectionExtensions.cs:12`) | Its own durable store, registered before `AddEventSourcing`. It must keep the `NoStream`/`Exact(version)` checks and take part in the message transaction |
| G2 | No persisted projections | [Event sourcing guide](../../../docs/usage/event-sourcing.md) § 8 | Lists and availability cannot come from replaying streams; the example keeps its own read models |
| G3 | Nothing delivers the outbox | [Known issues](../../../docs/project/known-issues.md#outbox-publishing-and-relational-test-coverage). `IMessageOutbox` can read pending messages but has no operation to mark one as sent; reads take no lock; every write uses partition zero | Its own worker, with its own way to record delivery on the `OutboxMessage` table, run as a single instance |
| G4 | No message bus | `IMessageBus` has no implementation in `src/` | Events between services need a transport chosen in the design |
| G5 | An event is handled in process **or** sent out, never both | `DefaultEventPublishStrategyFactory.CreateFor` (`src/NEvo.Messaging/Events/DefaultEventPublishStrategyFactory.cs:13`). With `AddOutbox()`, an event without a visibility attribute goes only to the outbox | Domain events and integration events must be separate types with explicit visibility. This also applies to events of event-sourced aggregates |
| G6 | Saga state is not saved | `IOrchestratorStateRepository` has no implementation; `OrchestrationManager` skips the first save and `CompleteAsync` runs on `null` (`src/NEvo.Orchestrating/OrchestrationManager.cs:35`, `:16`) | Its own repository, used with `OrchestrationRunner` and `PersistentStepExecutor` directly instead of the manager |
| G7 | A failed saga step is not recorded | `PersistentStepExecutor.WithPersistence` saves only after a successful step, and the runner sets `Failed` and `Completed` after the last save | After a restart, a saga whose step failed looks like `Running` and repeats that step instead of compensating. Steps and compensations must be safe to repeat |
| G8 | A resumed orchestrator gets no dependencies | `Activator.CreateInstance` (`src/NEvo.Orchestrating/OrchestrationReflectionHelper.cs:55`) | The example starts the resumed saga through the typed `RunAsync`, with an orchestrator from DI |
| G9 | Business refusals are HTTP 500 | `ToHttpResult` knows only 403 and 404 and is internal (`src/NEvo.Messaging.Web/RoutesExtensions.cs:84`) | "No rooms left", a version conflict and invalid input need the example's own endpoint mapping |
| G10 | No identity of the end user in the called service | [ADR-0002](../../../docs/decisions/ADR-0002-authorization-model.md), signed delegation is not built | A called service acts for the calling service. Checks on the end user belong in the service that receives the user's request |

## What the replacement must preserve

`tests/NEvo.ExampleApp.Tests` is listed as coverage of IAM in the
[testing strategy](../../../docs/development/testing-strategy.md#required-tests-per-subsystem), so removing scenarios with the
old domain would lose protection of the framework itself. Each needs an equivalent:

- the same handlers in the three modes `claims-roles`, `local-roles` and `embedded-iam`, started from the real launch profiles;
- 401 for a missing, unsigned or foreign token; 403 for a missing grant; the same 404 for an absent and an invisible object;
- lists, totals and paging over permitted rows only; moving an object out of the permitted scope refused; a limit in a permission
  condition; client headers and foreign role claims that grant nothing;
- embedded IAM: refused over-delegation with its audit entry, MFA for management, IAM and business data in separate databases,
  and an inbox that leaves IAM commands alone but runs a repeated business command once;
- a service calling another one with its own client credentials, refused for a user's token;
- event sourcing: creation, state-specific decisions, the acting identity taken from the framework and not from the request;
- the identity host's own tests: profile, password mail, and sign-in with a second factor on SQL Server.

## Non-goals

- New or changed public API in `src/`, and closing G1 to G10 in the framework. Each needs its own Specification.
- A front end for the booking system (D4).
- Real payment, channel managers, taxes, currencies, loyalty programmes, group bookings and overbooking as a strategy.
- Production readiness: the example shows structure and correctness, not scaling, hardening or operations.
- `samples/NEvo.Documentation.Samples` and `examples/IamConsole`. Both keep their invoice domain; the guides link to the samples.

## Constraints

- **C1** Owner approval is needed for a new external package, a change to CI or to the dependencies of `src/` packages
  ([owner approval boundaries](../../../.nevo/agent-instructions.md)). A message broker or an event store product would be one.
- **C2** `NEvo.Orchestrating` stays independent of messaging. The example connects them; the packages do not.
- **C3** An event-sourced command writes one stream. A change of several aggregates is an ordinary command handler or a saga.
- **C4** A version conflict of an event stream is returned and never retried by the framework
  ([event sourcing](../../../docs/development/event-sourcing.md)). The example decides what the caller gets.
- **C5** `PersistentStepExecutor` opens an ambient `TransactionScope`, while NEvo's own transactions and EF Core's retries work
  differently. The design has to show that they can be combined, or keep them apart.
- **C6** `dotnet test` works without Docker, as today. SQLite serializes writers, so R10 also needs a test on SQL Server with
  `Category=SqlServer`.
- **C7** Documentation is in English, and stable document ids stay valid.

## Affected Areas

| Area | Impact |
|---|---|
| `examples/ExampleApp` | `ServiceA.Api`, `ServiceB.Api` and `Documents.Api` are replaced, with their two `WALKTHROUGH.md` files. The AppHost, its launch profiles and client registrations change |
| `NEvo.ExampleApp.Identity.Api` | Adapted. **`tests/NEvo.Iam.Identity.Tests` references this project and its namespace**, so renaming or restructuring it breaks tests of a package |
| `tests/NEvo.ExampleApp.Tests` | Rewritten for the new domain; uses project aliases and reads `launchSettings.json` by project name |
| `NEvo.sln`, `.github/workflows/dotnet.yml` | Project entries; the workflow needs a change only if the test project or its SQL Server category changes |
| Event sourcing docs | `development.event-sourcing`, `docs/usage/event-sourcing.md`, `docs/usage/queries.md` and the `NEvo.Ddd.EventSourcing` reference name `Documents.Api` as the canonical example |
| Other docs | `guides.example-app-walkthrough` is rewritten. Links or names change in `README.md`, `local-setup`, `testing-strategy`, `package-boundaries`, `architecture-overview`, `known-issues` (it points at `ServiceBDispatch.cs`), `inbox-outbox`, `quick-start`, `docs/usage/README.md` and the `NEvo.Iam.Identity` and `NEvo.Messaging.EntityFramework` references. The generated index follows |

**Compatibility.** No package in `src/` changes, so there is no breaking change for users of the packages. Readers who follow
links to the old example files are affected. A developer who ran the old AppHost has a persistent SQL Server volume with the old
databases and has to remove it or get new database names.

## Open questions

### Blocking

None. The four questions that decided the scope were answered by the owner (D1 to D4).

### Non-blocking

To settle in the solution and architecture steps. The proposal is what happens if nobody objects.

| # | Question | Proposal |
|---|---|---|
| Q1 | How many services, and where are the borders? | Decided with the solution options; at least two, because R3 includes messages between services |
| Q2 | Which transport delivers messages from the outbox? | NEvo's HTTP dispatch, which needs no new package. A broker needs approval (C1) |
| Q3 | Which aggregates are event-sourced? | The reservation only; availability needs a check across many reservations |
| Q4 | Does every service support the three authorization modes? | One service does, as today; the others use the identity host |
| Q5 | How are guests identified? | Accounts at the identity host. Booking without an account is left out |
| Q6 | Do project names change (`ServiceA`, `ServiceB`)? | Yes, to business names. `NEvo.ExampleApp.Identity.Api` keeps its name because of the package tests |
| Q7 | Where are the framework follow-ups recorded? | In `docs/project/known-issues.md`: G5, G7, G8 and G9 are missing there |

## Risks

- **Size.** The domain, three replacements for missing infrastructure and the migration of all tests are one change. The plan
  should deliver them in steps that each leave the solution building and the old scenarios covered until replaced.
- **Example infrastructure mistaken for a recommendation.** The event store, outbox worker and saga repository will be copied.
  They must be marked as example code, with their limits.
- **A showcase that uses everything everywhere** contradicts NEvo's principle that capabilities are opt-in. R17 is the counterweight.
- **Experimental orchestration** (G6 to G8, C5) is the least proven part and should be tried first.

## Acceptance Criteria & Verification

### Confirmed

- **AC1** (R1, R8) The walkthrough takes a reader through the main scenario over HTTP: availability, reservation, payment,
  confirmation, check-in and check-out. An automated test runs the same scenario.
- **AC2** (R2) The business rules are covered by tests of the domain model that need no host and no database.
- **AC3** (R3, R16) The coverage table in the walkthrough links each package in `src/` to the code that uses it, or says why
  it is not used.
- **AC4** (R4) Data survives a restart of every service: reservations with their history, undelivered messages and unfinished
  sagas. Tests with a new host on the same database show it. Every gap the example fills is recorded in the documentation.
- **AC5** (R5) `git diff` against `main` shows no change of a public type or member in `src/`.
- **AC6** (R6) Each scenario under [What the replacement must preserve](#what-the-replacement-must-preserve) is mapped to a
  passing test, and `ServiceA`, `ServiceB`, `Documents`, invoices and their walkthroughs no longer exist in `examples/ExampleApp`.
- **AC7** (R7) One command starts the whole system through the AppHost, and every resource becomes healthy.
- **AC8** `dotnet build` and `dotnet test` pass for `NEvo.sln`, including `Category=SqlServer` in CI, and `nevo-specflow docs check`
  reports no broken reference.

### Draft

- **AC9** (R10) Two simultaneous reservations of the last room give one confirmed reservation and one business refusal, shown on
  SQL Server.
- **AC10** (R11) A stay that starts on the departure day of another one is accepted for the same room.
- **AC11** (R12, R18) With a declined payment the reservation ends as rejected and its rooms are available again. The same holds
  when the service stops between two steps and is started again.
- **AC12** (R13, R14) Forbidden transitions, such as checking in a cancelled reservation, are refused with a client error (4xx)
  that names the reason, never with 500.
- **AC13** A message delivered twice changes the receiving service once.
- **AC14** Reception of hotel A gets neither the reservations of hotel B in a list nor a different answer for one of them than for
  one that does not exist. A guest gets the same for reservations of other guests.
- **AC15** (R15) A rate change is in the audit log with who made it and what changed; a refused one is recorded too.
