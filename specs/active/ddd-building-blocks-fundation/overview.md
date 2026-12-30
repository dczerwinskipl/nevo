---
id: spec.ddd-building-blocks-fundation
type: change
title: "Ddd building blocks fundation"
status: draft
change: ddd-building-blocks-fundation
---

# Ddd building blocks fundation

## Context

NEvo supports one style of domain modelling today: event-sourced aggregates in `NEvo.Ddd.EventSourcing`. Most applications store the
current state of an object instead, and for them the framework offers no help. The Booking System shows the result. Its domain models are
already good (private setters, factory methods, refusals as values), but every module repeats the same plumbing by hand, and a command
handler decides itself which event to publish after which change.

This Specification adds optional building blocks for state-based domain models, makes the Booking System the reference for using them and
for leaving them out, and sets one standard for unit tests.

Words used below:

- **Domain event**: something that happened inside one module. It is private to that module.
- **Integration event**: a public contract for other modules and services. Changing it affects them.
- **State-based**: the current state is stored, not the history of events.

## Goal

An application built with NEvo can model a complex part of its domain with entities, aggregates, value objects, typed ids and domain
events, turn those domain events explicitly into integration events, and deliver them reliably through the existing outbox. A simple part
of the same application needs none of this. The Booking System shows both, next to each other.

## Requirements

### Confirmed

R1 to R8 come from the goal the owner gave with this Specification. R9 to R13 are the owner's answers of 2026-12-30.

| Id | Requirement |
|---|---|
| R1 | The building blocks are optional. An application that does not use them gets no new dependency, no new registration and no changed behaviour. |
| R2 | State-based models get practical support for entities, aggregate roots, value objects and strongly typed ids. Features of C# and .NET come first (for example records). A framework type is added only where it has practical value; [AC11](#acceptance-criteria--verification) says how that is measured. |
| R3 | Domain events and integration events are clearly separated. The work covers registration, dispatch, explicit mapping, consistency with the transaction and reliable delivery through the existing NEvo infrastructure. |
| R4 | Domain services, domain policies, factories, repositories, specifications and other established DDD patterns are evaluated. Each gets a documented verdict: framework building block, application code shown in the example, or not recommended. |
| R5 | The solution fits what NEvo has: `Either`, vertical slices, CQRS, modularity, authorization, messaging and transactions. It does not duplicate an existing capability. |
| R6 | The Booking System becomes the reference implementation. Its business behaviour and both deployment models (monolith, services) stay. |
| R7 | The documentation says when to use DDD and when not to. |
| R8 | Tests follow one documented standard: names in the form `UnitOfWork_StateUnderTest_ExpectedBehavior`, and a clear Arrange-Act-Assert or Given-When-Then structure. Tests become simpler where possible and still cover business rules, integration contracts, transactions and failures. |
| R9 | Public types may be renamed, moved or changed where that is best for the project, in `NEvo.Ddd.EventSourcing` and elsewhere. |
| R10 | One or several domain events can be mapped to one integration event. Whether the mapping is generic or dedicated code is open. Event sourcing should be able to use the same mapping. |
| R11 | The example shows how the small NEvo packages work together and also without each other. A project may take a new dependency where it belongs. A CRUD part of the example does **not** reference the DDD package. |
| R12 | Everything inside the example may change: HTTP API, messages between services, database schema and audit values. When the HTTP API changes, the UI changes with it. |
| R13 | All tests of `NEvo.Booking.Tests` and all new framework tests follow R8. Other test projects change only when somebody works on them. |

### Draft

Derived from the code and from earlier decisions. The owner confirms or changes them with the solution, at the architecture gate.

| Id | Requirement | Reason |
|---|---|---|
| R14 | A domain event is handled in the transaction of the command that caused it. If a handler fails, the whole command is rolled back. | Decision D7 of the Booking specification: "In the monolith failure means we roll everything back" |
| R15 | An integration event is stored in the outbox in the same transaction as the change. In the monolith it is handled in that transaction, as today. | The same decision |
| R16 | A domain event never leaves its host, and `/dispatch` does not accept one from outside. | R3; the second half is not true today, see [F3](#findings-in-the-code) |
| R17 | A domain event that was raised is not lost silently. Either it is dispatched, or the operation reports an error. | R3 |
| R18 | The DDD package used by domain projects brings neither Messaging, EF Core nor ASP.NET Core. | R1 and the package rules in `development.package-boundaries` |
| R19 | Each changed public type has a migration note, and all users inside this repository are migrated in the same work. | R9 |

## Non-goals

- A durable event store, snapshots, event versioning or a new programming model for event sourcing. That package changes only as far as
  sharing concepts and mapping requires (R9, R10).
- A saga or process manager. The Booking specification left it for later.
- New business functions in the Booking System, or a new look of its UI.
- Renaming or restructuring tests outside `NEvo.Booking.Tests` (R13).
- A new external NuGet package. If a solution needs one, it is a separate owner decision.

## Constraints

- **Order of work in a handler carries business meaning.** Handlers of Reservations save before they call another module.
  `ChangeReservationPeriod` holds the new period *before* it gives up the earlier proposal, and `ConfirmReservation` gives up the old
  period *before* it confirms the claim. Any automatic dispatch of events must keep these results equal in both deployment models.
- **One transaction per command**, on one connection, with several `DbContext` types. The EF coordinator saves changed contexts before a
  nested message runs and again before the commit.
- **Expected failures are values** (`Either`), not exceptions.
- **Authorization stays in the query.** Aggregates are loaded through `IAuthorizer`, which filters by hotel. A repository must not
  open a way around it.
- **Approvals.** R9 allows breaking changes in principle. The concrete public API, new packages and package references still need the
  owner's approval at the gates of this workflow.

## Affected Areas

### Findings in the code

| Id | Finding | Consequence |
|---|---|---|
| F1 | `IAggregateRoot<TId>` and `IAggregateRepository` are public types of `NEvo.Ddd.EventSourcing`, which depends on `NEvo.Messaging.Cqrs`. | A state-based model cannot use them without taking Messaging. R9 allows moving them. |
| F2 | The framework already separates private and public events: `[PrivateMessage]` and `[DomainEvent]` keep an event in the process, an unmarked event is public. `[DomainEvent]` is used nowhere and has no test. All of them need a type that derives from `Event` in `NEvo.Messaging`. | Reuse or replace, but do not add a second mechanism (R5). A domain event that derives from `Event` brings Messaging into the domain (R18). |
| F3 | Only the publishing side looks at the visibility. `/dispatch` runs an event marked private when a caller with access sends it and the host has a handler. | R16 needs a change in `NEvo.Messaging.Web`. |
| F4 | The event sourcing executor publishes every aggregate event directly. The events of the Documents example are unmarked, so they are public. With outbox delivery, one without a handler and a receiver fails the command (`EventWithoutReceiverException`). | The mapping of R10 fits here too. |
| F5 | Typed ids touch six places that work with `Guid` today: JSON of messages and HTTP, binding of query parameters, the outbox order key, `ScopeDimension<T>` (needs `IParsable<T>`), audit keys and values (use `ToString`), and EF Core queries. | A plain `record struct` would change the JSON and the audit text. Each place needs a test. |
| F6 | Repeated by hand in Booking: `Refusal` and its translation (3 modules each), `Period` (2), `Version++` (15 places), a constructor only for EF Core (4 types), a save method that returns `Either` (3). | Candidates for R2, to be judged one by one. `Period` is two different concepts in two modules, so sharing it is not obvious. |
| F7 | A test allows only LanguageExt in the domain projects (`ADomain_ReferencesOnlyLanguageExt`), from an earlier approved specification. | Replaced under R11: the rule must say which domain may reference the DDD package. |
| F8 | The testing guide has another naming rule (`ExecutesMiddlewaresInCorrectOrder`) and says that Arrange-Act-Assert needs no comments. | Changed by R8. |
| F9 | The architecture overview says that event sourcing should not drive refactoring until messaging and persistence are stable. | R9 allows the change. It stays limited to shared concepts. |

### Which parts of Booking are CRUD

The owner asked to check this in the code.

| Module | What the code does | Verdict |
|---|---|---|
| **RoomManagement** (hotels, rooms) | Adds, renames and deletes hotels. Registers, changes and deactivates rooms. Checks names and capacity. One state rule: a deactivated room does not change. | CRUD. No DDD package. It still publishes `RoomRegistered` and `RoomDeactivated`, which shows integration events without DDD. |
| **Availability** (claims, maintenance) | Two valid claims on a room never overlap, whether from a reservation or from maintenance. Holds end by time. | Rich domain model |
| **Reservations** | A reservation is pending, confirmed or cancelled, with a proposed period that has its own hold. | Rich domain model |

The queries of all three modules read directly from the `DbContext` and stay that way.

### Packages, code and documents

| Area | Impact | Risk of a breaking change |
|---|---|---|
| New DDD package or packages | New public API. Number and names are decided with the solution. | None, new |
| `NEvo.Ddd.EventSourcing` and the Documents example | Shared concepts move, mapping of events | High. Allowed by R9 |
| `NEvo.Messaging`, `NEvo.Messaging.Web` | Visibility of events, `/dispatch` | Medium. Affects every host that receives messages |
| `NEvo.EntityFramework`, `NEvo.Messaging.EntityFramework` | Collecting and dispatching events inside the transaction | Medium. Transaction behaviour must stay the same for applications without DDD |
| `NEvo.Authorization`, `NEvo.Audit.EntityFramework` | Only if typed ids need it (F5) | Low |
| `examples/BookingSystem` | Domain, handlers, contracts, possibly API and schema. UI, demo script and Compose setup follow (R12). | Allowed by R12. Existing demo databases may have to be created again |
| Documentation | New DDD guide and package reference. Changes in: package boundaries, architecture overview, event sourcing, events, choosing packages, testing strategy, Booking walkthrough, cross-service messaging (links into the handlers). | None |

## Acceptance Criteria & Verification

All criteria are **draft**. The owner confirms them with the solution.

| Id | Criterion | Covers | Verified by |
|---|---|---|---|
| AC1 | A host that does not use the building blocks behaves as before and loads no DDD assembly. | R1, R18 | Package boundary tests; existing framework tests pass |
| AC2 | The rules of an aggregate and the domain events it raises are tested without a host, a database or a mock. | R2, R3 | Unit tests of the Booking domain |
| AC3 | A command stores its change, the effects of its domain event handlers and the outbox rows together, or nothing of them. Tested: success, failing handler, failing commit, lost race. | R14, R15 | Integration tests on SQLite, the race on SQL Server |
| AC4 | One domain event becomes one integration event, several become one, and an event without a mapping stays private. The same works for an event-sourced aggregate. | R3, R10 | Framework tests for both styles |
| AC5 | A receiver that is down gets the integration event later, once it is back. A repeated delivery changes nothing. | R3, R15 | Failure and repeated-message tests of the services |
| AC6 | A domain event is never written to the outbox. Sent to `/dispatch`, it is refused and no handler runs. | R16 | Framework tests of both directions |
| AC7 | A raised domain event that nobody dispatches is reported as an error. | R17 | Framework test |
| AC8 | Every business rule and failure case that the 401 test cases cover today is still covered, in the monolith and in the services. A removed or merged test names the test that replaces it. | R6, R8 | `NEvo.Booking.Tests` including `Category=SqlServer`; a list of removed tests in the review |
| AC9 | RoomManagement does not reference the DDD package. Availability and Reservations do. No domain project reaches Messaging, EF Core or ASP.NET Core. | R11, R18 | `ModuleReferenceTests` |
| AC10 | UI, demo script and walkthrough work with the changed example in both setups that support them. | R6, R12 | Front-end checks; demo script; one reservation made, changed and cancelled on the screens |
| AC11 | Each new public framework type names the hand-written code it replaces in at least two places, or the mistake it prevents. A type with neither is not added. | R2, R5 | Table in the API draft, checked in the review |
| AC12 | Each evaluated pattern has a verdict with a reason and a link to code in Booking, or a statement why it is absent. | R4, R7 | DDD guide |
| AC13 | All test methods in `NEvo.Booking.Tests` and in new framework tests have three name parts and visible phases. The testing guide has the new rule. | R8, R13 | Automated name check in the test project; review for the phases |
| AC14 | The event sourcing tests and the Documents example pass after the move of shared types, and the migration note lists every renamed or moved type. | R9, R19 | `NEvo.Ddd.EventSourcing.Tests`, `NEvo.EventSourcingExample.Tests`; review |

**Baseline.** On 2026-12-30, before any change, `dotnet test tests/NEvo.Booking.Tests` passed: 401 cases, none failed, none skipped, SQL
Server tests included. It took 5 min 44 s, so the Tasks should run it in parts.

## Open questions

**Blocking:** none. The four questions that changed the scope were answered on 2026-12-30 (R9 to R13).

**Non-blocking**, answered in the solution options and decided by the owner at the architecture gate:

| Id | Question |
|---|---|
| Q1 | How many packages, with which names, and does event sourcing depend on the shared one? |
| Q2 | What is a domain event: a plain C# type, or a type that derives from the messaging `Event`? (F2, R18) |
| Q3 | When are domain events dispatched: explicitly by the handler, when saving, or at the end of the command? The order in [Constraints](#constraints) decides which of these are possible. |
| Q4 | How are several domain events joined into one integration event: per aggregate, per save or per command? (R10) |
| Q5 | Which ids in Booking become typed, and do the public contracts between modules keep `Guid`? (F5) |
| Q6 | Does a repeated pattern of F6 become a framework type, a type inside Booking, or does it stay? |
| Q7 | Should a domain event handler be able to run *after* the commit, or is an integration event the only way to do that? (R14) |
