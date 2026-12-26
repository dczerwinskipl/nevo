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
a `ServiceBCommand` that writes a string to the console in `ServiceB.Api`, and an event-sourced `Document` in `Documents.Api`.
A reader sees how each feature is registered, but not how the features work together, and nothing shows the main promise of
NEvo: that a modular monolith can be split into services without rewriting it.

The owner's earlier project, [the booking system of `ai-sdlc-from-scratch`](https://github.com/dczerwinskipl/ai-sdlc-from-scratch/tree/main/01-ai-agent-instructions/advanced),
already models a hotel with the modules RoomManagement and Reservations, and has an approved design for a third one, Availability.
It is the source of the domain here. Its technical base (own `Result`, in-memory stores, one project) is not.

## Goal

A **hotel booking system** built with DDD on the finished parts of NEvo. The same modules run in one **modular monolith** host and
in **microservice** hosts. The modules can be moved out of the monolith and reached over the REST messaging endpoint **without
changing any business logic**.

### Owner decisions (2026-12-25)

| # | Decision |
|---|---|
| D1 | Only finished features are shown: transactions, IAM and authorization, command, event and query handlers, messages over REST. Sagas and event sourcing are left out now and added later |
| D2 | The framework is extended only where splitting into services needs it: inbox and outbox, queries over REST if needed, and business refusals over HTTP and REST |
| D3 | The domain is in its own projects. Two kinds of hosts run the same logic: a modular monolith and microservices |
| D4 | Three modules from the owner's earlier project: RoomManagement, Availability and Reservations. A concrete room is reserved. Room types, rates, payments and check-in come later |
| D5 | The example is split: the new system in `examples/BookingSystem`, the event sourcing example (`Documents.Api`) moves to `examples/EventSourcing`, ServiceA and ServiceB are removed |
| D6 | API only: HTTP API with Swagger, a walkthrough and automated tests; no front end |
| D7 | Added in the solution step: the business logic is the same in both kinds of hosts, the behaviour in a failure is not. In the monolith a failure rolls everything back, without outbox or inbox. Between services, "hold this room" is a synchronous command and outbox and inbox are for events (Model E in the [solution options](solution-options.md)). Without a hold on the room there is no reservation. `try/catch` and a maximum time are enough for now. The example should show the problems of microservices and why to start with a simple monolith. A saga, and a forced separate transaction in the monolith, may be shown later |
| D8 | Added in the solution step: today's outbox table is repaired, although every application with an outbox then needs a migration. An unconfirmed reservation holds its room for 15 minutes, configurable |
| D9 | A changed period of a confirmed reservation is only a proposal. The reservation stays `Confirmed` with the old period until the change is confirmed. After 15 minutes the proposal ends and nothing else changes |
| D10 | Only the two extremes are shown: the full monolith and full microservices, one host per module. A monolith with one module outside is not shown |
| D11 | Roles are scoped by hotel, and changes of rooms and of maintenance are audited (R16, R17) |
| D12 | Whole days, end excluded: the day of departure and the last day of maintenance are free for the next guest |
| D13 | The monolith uses embedded IAM. The microservices use the separate identity host, with roles from the token or from configuration. All three modes stay tested |
| D14 | F6 is repaired although the example does not need it after D10 (an addition to D2). A test of the framework covers it, not the example |
| D15 | Added in the API step: `PartitionKeyAttribute` and `PartitionKeyTypeAttribute` move from the misspelled namespace `NEvo.Messaging.Attribues` to `NEvo.Messaging.Attributes` at once, without keeping the old one |
| D16 | Added during implementation: the rule "two claims on a room never overlap" also holds for claims of one reservation. A changed period must have no day in common with a period that the reservation still holds. Extending, shortening or shifting a stay by a few days is refused as `room.not-available`; the way is to cancel and reserve again |
| D17 | Added during implementation: reception can withdraw a changed period. Only the proposal goes, the reservation keeps its status and period |

They replace the answers of the first attempt where these differ: the example no longer works around missing framework parts, and
`src/` is no longer frozen.

## Requirements

### Confirmed

They follow from the goal and from D1 to D17.

- **R1** Three modules, each with its own domain model and data: **RoomManagement** (what a room is and whether it is active),
  **Availability** (the only authority on whether a room is free in a period), **Reservations** (the reservation and its lifecycle).
- **R2** The business rules are in the domain model, in projects that no host type influences.
- **R3** One host runs all modules as a modular monolith. In the second setup each module has its own host (D10).
- **R4** Moving a module between the two changes only hosts and configuration. No file of a module changes, and no module asks
  where another one runs.
- **R5** Modules communicate only through messages: over REST between hosts, in process within one host.
- **R6** The inbox and outbox are checked and completed in the framework so that services can rely on them: see
  [Findings](#findings-inbox-outbox-and-rest).
- **R7** A query can be answered by a module in another host. The caller's code stays the same.
- **R8** A business refusal has its own 4xx status at the HTTP endpoints, and a caller on the other side of REST can recognize it
  as the same refusal as in process.
- **R9** Authorization and IAM are part of the example; the domain does not know the way roles are assigned.
- **R10** `examples/BookingSystem` replaces ServiceA and ServiceB, which are removed once every scenario has an equivalent
  ([what must survive](#what-the-replacement-must-preserve)). `Documents.Api` moves to `examples/EventSourcing` with unchanged behaviour.
- **R11** The system has an HTTP API with Swagger, a walkthrough and automated tests.
- **R15** A business operation has the same result in both kinds of hosts, also when the other module refuses. When a module or the connection
  *fails*, the monolith rolls everything back. Separate services may leave a hold behind, which ends after a maximum time (D7).
  **One exception:** if the answer to a confirmation is lost, or Reservations stops at that moment, Availability may keep a firm claim that Reservations does not know as confirmed. It does not end by
  itself. The confirmation is tried once more automatically, and reception can find such reservations and confirm again, cancel, or withdraw the change (D17).
- **R16** Roles, scoped by hotel: reception (reservations), maintenance planner (maintenance), hotel manager (rooms and both), and an
  administrator who assigns roles and gets no business access from that. The earlier project had one kind of user and no roles.
- **R17** Changes of rooms and of maintenance are audited.

### Accepted at the architecture gate

Proposed by the spec writer. The domain rules come from the owner's earlier project. The owner approved the model at the architecture gate without changing them. D16 and D17 were added later.

**Rules of the domain**

| Module | Rules |
|---|---|
| RoomManagement | A room has a name, a capacity and a status. An inactive room cannot be edited, and deactivation is final |
| Availability | Two claims on a room never overlap, whether they are reservations or maintenance, and also when both belong to one reservation (D16). It keeps its own list of rooms and asks no other module when it answers. Maintenance is `Planned`, then `Completed` (possibly earlier than planned) or `Cancelled`; only planned maintenance can be changed |
| Reservations | `Pending` (waits for the confirmation by reception, for a limited time), `Confirmed`, `Cancelled`. A changed period is a proposal: the reservation keeps its status and period until the change is confirmed (D9). The change can be withdrawn (D17). A cancelled one cannot change. The period starts in the future, in whole days with the end excluded (D12) |

- **R12** When two people reserve the same room for overlapping periods at the same time, one of them is refused.
- **R13** Planning maintenance over an existing reservation is refused, and so is reserving a room during maintenance.
- **R14** Cancelling a reservation or changing its period frees the room for others.

## Findings: inbox, outbox and REST

Checked at commit `7ddc0c17` by reading the source, by running the existing tests (`NEvo.Messaging.EntityFramework.Tests` 115,
`NEvo.Messaging.Web.Tests` 29, `ServiceBDispatchTests` 2, all passed) and with two temporary programs that ran the same handlers in one
host and in two. *Run* means observed in such a program, *read* means seen in the source or documentation only.

**What works** (run)

- A command goes to another host by registration only (`AddRestMessageDispatcher`); the calling handler does not change.
- The outbox saves events in the transaction of the business change; a rollback leaves nothing behind.
- The inbox handles a command or an event that arrives twice over `/dispatch` only once.
- Outbox, REST delivery and inbox work together on SQL Server when an application adds the missing delivery loop.

**What is missing or wrong**

| # | Finding | How | Effect |
|---|---|---|---|
| F1 | Nothing delivers the outbox. `IMessageOutbox` cannot mark a message as sent | read | Messages stay in the table for ever |
| F2 | **The outbox loses the order.** Six events published as 1 to 6 in one transaction were read back in a different order in each of three runs on SQL Server | run | "Reserved" can arrive after "cancelled". `Order` is assigned by the database at insert, not at publish |
| F3 | Two readers get the same messages, because reading takes no lock | run | Double sending with more than one instance. The inbox hides it only at receivers that have one |
| F4 | One unreadable message fails the whole batch; there is no attempt count or error state | read | One bad message can stop all others |
| F5 | The base mapping of the outbox does not work on SQLite: `NOT NULL constraint failed: OutboxMessages.Order`. The package's tests use their own value generator | run | An application that follows the guide on SQLite cannot use the outbox |
| F6 | An event is handled in process **or** goes to the outbox, never both (`DefaultEventPublishStrategyFactory.cs:13`) | read, run | With two modules left in the monolith and one taken out, the module that stayed no longer gets the event. Not needed by the example (D10), repaired anyway (D14) |
| F7 | REST knows one target per message type (`RestMessageClientFactoryConfiguration.MessageMapping`) | read | An event cannot reach two services |
| F8 | A worker that uses a new scope per message in one method fails from the second message with `ObjectDisposedException`: the message context of the first scope stays current | run | A delivery worker has to bind its own context per message |
| F9 | Queries never leave the host: `QueryDispatcher` calls the processor directly, and `NoHandlerFoundException` follows | run | R7 needs an extension. The reference of `NEvo.Messaging.Cqrs` calls this intended, so it changes a design rule |
| F10 | `/dispatch` cannot answer a query: 500 "Sequence contains no matching element" | run | Second half of R7 |
| F11 | A refusal is 500 at every endpoint, and the caller in another host gets `HttpRequestException` without the reason | run | R8 |
| F12 | **A direct command to another module means different things in the two hosts.** When the caller fails afterwards, the monolith rolls back both modules; over REST the called module keeps its change | run | See [the central problem](#the-central-problem-for-the-design) |
| F13 | The called service sees the calling service, not the user ([ADR-0002](../../../docs/decisions/ADR-0002-authorization-model.md)) | read | In the monolith the same handler runs as the user. Permissions and audit entries differ between the hosts unless the design prevents it |
| F14 | One inbox and one outbox context per host (`TryAddScoped`) | read | In the monolith all modules share one, so their contexts need one connection (`AddTransactionalDbContext`) |

### The central problem for the design

R4 and F12 meet when modules call each other directly. The earlier project does this: its decision puts the claim in Availability and the reservation in
one database transaction, and says that extracting a module would then need another pattern.

The monolith keeps this one transaction. After a split the same call goes over REST, and a failure of the caller can leave a claim behind. The owner accepts
that the hosts differ here (D7): it shows why a simple monolith is a good start. A hold without a reservation ends after the
maximum time. Only a claim that was confirmed without Reservations knowing it needs a person (R15).
[Solution options](solution-options.md) compares the ways to do it.

## What the replacement must preserve

`tests/NEvo.ExampleApp.Tests` counts as coverage of IAM in the
[testing strategy](../../../docs/development/testing-strategy.md#required-tests-per-subsystem). Each of these needs an equivalent:

- the same handlers in the modes `claims-roles`, `local-roles` and `embedded-iam`, started from the real launch profiles;
- 401 for a missing, unsigned or foreign token; 403 for a missing grant; the same 404 for an absent and an invisible object;
- lists, totals and paging over permitted rows only; moving an object out of the permitted scope refused; a limit in a permission
  condition; client headers and foreign role claims that grant nothing;
- embedded IAM: refused over-delegation with its audit entry, MFA for management, IAM and business data in separate databases,
  and an inbox that leaves IAM commands alone but runs a repeated business command once;
- a service calling another one with its own client credentials, refused for a user's token;
- the tests of the identity host and of the Documents example, unchanged apart from their location.

## Non-goals

- Sagas (`NEvo.Orchestrating*`) and event sourcing in the booking system (D1). They come in a later Specification.
- Room types, rates, payments, check-in and check-out, guest accounts and a guest-facing interface (D4).
- A front end for the booking system (D6).
- A message broker. REST is the transport.
- Passing the user's identity to another service (signed delegation, ADR-0002).
- New behaviour in `examples/IamConsole` and `samples/NEvo.Documentation.Samples`; IamConsole only follows moved files.

## Constraints

- **C1** Changes in `src/` stay within D2. Their public API is drafted in `api-draft.md` and approved by the owner before
  implementation, as [the approval boundaries](../../../.nevo/agent-instructions.md) require for API, message processing and persistence.
- **C2** The extensions are opt-in: an application that uses none of them behaves as before. The exceptions are the migration of the outbox table (D8), the corrected namespace (D15)
  and the small changes listed in the [API draft](api-draft.md#what-changes-for-existing-applications).
- **C3** No new external package without the owner's approval.
- **C4** `NEvo.Messaging.Cqrs` stays free of HTTP and EF references ([package boundaries](../../../docs/development/package-boundaries.md)).
- **C5** The name of a message on the wire contains its .NET type and assembly. Both hosts need the same contract assembly, and moving
  a message to another assembly breaks messages still in an outbox.
- **C6** `dotnet test` works without Docker, as today. SQLite serializes writers, so R12, F2 and F3 also need tests on SQL Server
  (`Category=SqlServer`).
- **C7** Documentation is in English, and stable document ids stay valid.

## Affected Areas

| Area | Impact |
|---|---|
| `NEvo.Messaging`, `NEvo.Messaging.EntityFramework` | Outbox contract, delivery, order, reading by several instances (F1 to F8). A new column or status means **a migration for every application with an outbox** |
| `NEvo.Messaging.Cqrs`, `NEvo.Messaging.Web` | Queries over REST (F9, F10). `IQueryDispatcher` should keep its shape |
| `NEvo.Messaging.Web`, `NEvo.Web` | Refusals (F11). Only a new exception type gives 409; existing errors keep 500, so `NEvo.Iam.Web`, the admin console and the tests that assert 500 are not affected |
| `examples/ExampleApp` | Disappears. ServiceA and ServiceB are replaced; the AppHost and ServiceDefaults serve the new system; ServiceDefaults is also used by the identity host and Documents |
| `NEvo.ExampleApp.Identity.Api` | Moving or renaming it breaks two others: `tests/NEvo.Iam.Identity.Tests` references the project and its namespace, and **`examples/IamConsole` compiles four of its source files and copies its folder in the Dockerfile**, which CI builds |
| `Documents.Api` | Moves. The event sourcing guides and the `NEvo.Ddd.EventSourcing` reference name its path as the canonical example |
| `tests/NEvo.ExampleApp.Tests` | Split along the examples; reads launch profiles by project name |
| Docs | `guides.example-app-walkthrough` is rewritten. Changes in the messaging, inbox/outbox, cross-service and query guides, the package references above, `known-issues`, `README.md`, `local-setup`, `testing-strategy`, `package-boundaries`, `architecture-overview` and the generated index |
| `NEvo.sln`, `.github/workflows/dotnet.yml` | Project entries; the workflow if test projects or their categories change |

**Known issues to update** on this occasion: the outbox entry, removed when F1 to F5 are repaired (D8), the discarded body of a failed response (F11), an outdated
entry about `AggregateEvolver`, and a missing one about `PersistentStepExecutor`. The last two are recorded as agent notes.

## Open questions

### Blocking

None. The three questions that decided the scope were answered by the owner (D2, D4, D5).

### Non-blocking

For the solution and architecture steps. All are answered now.

| # | Question | Proposal |
|---|---|---|
| Q1 | How do modules talk to each other (R15, F12)? | Answered: a direct command where an answer is needed, events for what has happened (D7) |
| Q2 | Does the monolith also use the outbox between its modules? | Answered: no (D7) |
| Q3 | Which splits are shown? | Answered: only all in one, and all three separate (D10) |
| Q4 | Is a query between modules needed at all? | Answered: one is shown (R7), `GetRoomNames`, where a module needs data for display. Decisions do not depend on it |
| Q5 | Which roles source fits which host? | Answered: embedded IAM in the monolith, the identity host for the services (D13) |
| Q6 | Where does the identity host live, and under which name? | Answered: it moves with the new system as `NEvo.Booking.Identity.Api`; the four shared files and the test reference are updated in the same step |
| Q7 | Are the last day of maintenance and the day of departure free? | Answered: yes, for both (D12). The earlier project counts the last day of maintenance as blocked |
| Q8 | Does the outbox worker belong to the EF package or to `NEvo.Messaging`? | Answered: to the EF package. `NEvo.Messaging` would need a new package reference ([architecture](architecture.md#in-the-framework)) |

## Risks

- **Size.** Framework work, three modules, several hosts and the move of the tests are one change. The plan should deliver the framework
  parts first, each on its own, then the modules in the monolith, then the split.
- **R15 is the hardest requirement.** If the logic is first written for the monolith, the split will show the differences too late.
  The same scenario tests should run against both kinds of hosts from the first module on; failures are tested per kind of host.
- **Order.** Repairing F2 inside one transaction does not give order between services or after a retry. The modules should tolerate
  messages out of order where possible, and the guarantee has to be written down.
- **The outbox stays "at least once".** Every receiver needs the inbox or a handler that is safe to repeat.

## Acceptance Criteria & Verification

### Confirmed

- **AC1** (R3, R4, R5) The same scenario tests pass against the monolith and against separate hosts connected over REST. Moving the modules
  to their own hosts changes no file in the module projects, and those projects reference no host and no transport package.
- **AC2** (R2) The business rules are covered by tests of the domain model that need no host and no database.
- **AC3** (R6) On SQL Server: messages are delivered in the order in which one transaction published them; two workers at once do not
  both take a message; a message that cannot be read, sent or handled does not stop messages with other keys; after a restart, undelivered messages are delivered.
- **AC4** (R6) The outbox works on SQLite with the mapping of the package.
- **AC5** (R7) The same query returns the same result from a local and from a remote module. Without the new registration, queries stay local.
- **AC6** (R8) A refusal returns 4xx with its reason, never 500. A caller in another host can tell it from a failure of the network
  or of the other service.
- **AC7** (R9, R10) Each scenario under [What the replacement must preserve](#what-the-replacement-must-preserve) is mapped to a passing test.
  `ServiceA`, `ServiceB` and `examples/ExampleApp` no longer exist; the Documents tests pass from `examples/EventSourcing`.
- **AC8** (R11, D10) The walkthrough leads through one scenario in the monolith and then with full microservices, showing what changed in
  the hosts and which problems the split adds. One command starts either form through the AppHost, and every resource becomes healthy.
- **AC9** `dotnet build` and `dotnet test` pass for `NEvo.sln`, including `Category=SqlServer` in CI; the image and the host of
  `examples/IamConsole` still build; `nevo-specflow docs check` reports no broken reference.
- **AC12** (R15) With Availability stopped, a new reservation is refused with an error and nothing is stored. A cancellation made in the meantime frees the room after
  Availability starts again. A hold whose reservation was never stored no longer blocks the room after the maximum time.
- **AC14** (R16) Reception of hotel A does not see reservations of hotel B in a list, and gets the same answer for one of them as for one
  that does not exist.
- **AC15** (R17) A change of a room or of maintenance is in the audit log with who made it, in both kinds of hosts.
- **AC16** (R15, D9) A change that is refused, fails or is not confirmed in time leaves the reservation with its status and its old period, and does not
  touch the claim on that period. This holds for a `Pending` and for a `Confirmed` reservation, in both kinds of hosts.
  A changed period that shares a day with one the reservation still holds is refused in both (D16). After a change is withdrawn, its days can be reserved (D17).
- **AC17** (R15) In the microservices, one lost answer to a confirmation still ends in `Confirmed`. When the second answer is lost too, reception finds the reservation
  in a list, and confirming it again completes it.
- **AC18** (D14) An event with a handler in the same host and a receiver in another host reaches both. A test of the framework shows it.

### Accepted at the architecture gate

- **AC10** (R12) Of two simultaneous reservations of one room for overlapping periods, exactly one is confirmed, shown on SQL Server
  in both kinds of hosts.
- **AC11** (R13, R14) Maintenance over a reservation and a reservation over maintenance are refused. After a cancellation or a
  changed period, the freed days can be reserved.
- **AC13** (R15) A message delivered twice changes the receiving module once.
