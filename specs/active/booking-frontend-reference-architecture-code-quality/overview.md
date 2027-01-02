---
id: spec.booking-frontend-reference-architecture-code-quality
type: change
title: "Booking Frontend Reference Architecture & Code Quality"
status: draft
change: booking-frontend-reference-architecture-code-quality
---

# Booking Frontend Reference Architecture & Code Quality

## Context

The screens of the Booking example work and were accepted. Their code grew feature by feature, and the backend was refactored afterwards without
them. A developer who opens the example to learn how a NEvo application is built finds large hooks, business processes that run in the browser, and
workarounds between the router and the panels.

An earlier audit listed eleven observations. [Research](research.md) checked each against the present code: all are still true, and four defects were
found on the way.

While the backend of this Specification was built, the owner read it and rejected the way it was written, with `ReservationAccess` as the example. They asked for
an [audit of all examples](audit-brief.md). Its [first pass](audit.md) shows that this helper is not a slip of one Task: the approved design puts the record of
operations in front of the pipeline of NEvo, so authorization, audit and the translation of errors are done a second time by hand.

Words used below:

- **Version**: a value the backend gives with an entity and gets back with a change. The front end only passes it on. It does not read, compare for
  order or compute it.
- **Conflict**: the backend refuses a change because the entity is no longer the version the user has seen.
- **Lost answer**: a request was sent and may have been done, but no answer came.
- **Replay**: exactly the same operation of the user is sent again, for example after a lost answer. It is not a new operation with an outdated version.

## Goal

The Booking example is a reference NEvo application. Its front end shows idiomatic React and TypeScript, organised by use case. Business rules and
processes are in the backend. Nobody changes a state they have not seen. A developer can follow one operation without reading the others. The same
built front end runs in the monolith and in front of the services.

This holds for the whole directory `examples/`: every example is code that we recommend to users of NEvo without reservation. It is simple, expressive and correct, and
it shows the value of NEvo instead of hiding its gaps. A problem whose cause is in NEvo is solved in NEvo.

## Requirements

The owner confirmed all requirements and acceptance criteria on 2026-12-31. R1 to R9 come from the goal given with this Specification, R10 to R17 from
the owner's answers. R18 to R23 were proposed from the code; the owner confirmed them with amendments to R5, R14, R15, R19, R20 and R23, which are worked
in here. R24 to R30 are the owner's decisions made while this Specification was written, and so are the later additions to R11, R13 and R14.
R50 to R53 are the answers of the owner of 2027-01-01, given during the design. Details are in
[Behaviour](behaviour.md) and [Design & contracts](backend.md). The rules N1 to N9 there are approved. The solution is in
[Design & contracts](backend.md#how-an-operation-is-carried-out), [Front-end architecture](architecture.md), [Public API draft](api-draft.md), [Decisions](decisions.md) and the
[proposal for Nevo UI](nevo-ui-proposal.md).

R31 to R49 come from the [brief of the owner](audit-brief.md) for the audit and from their answers of 2026-12-31. The owner accepted R31 to R46 in principle,
[clarified](audit-brief.md#clarifications-to-the-first-audit) some of them, and confirmed the clarified wording with R47 to R49. They reopened a part of the approved
design: see [What was open again](#what-was-open-again).

| Id | Requirement |
|---|---|
| R1 | The whole Booking front end is audited, and refactored where that is needed. The observations of the earlier audit are the start, not the limit. |
| R2 | Code is organised in vertical slices around use cases. Each operation on a reservation, room or hotel can be understood and changed by itself. |
| R3 | Components are small and present; hooks have one behaviour, with clear ownership of state and a clear lifecycle. |
| R4 | Calculations, presentation rules and data transformations are pure functions with their own tests. |
| R5 | Server state, URL state, local UI state and the state of an operation are kept apart. State is not duplicated or synchronised without need. A draft being edited, an immutable snapshot and the state of one operation are allowed where they have a stated purpose and lifetime. |
| R6 | API contracts, routes, search parameters, navigation state and state models are strongly typed. A type assertion needs a reason. |
| R7 | Mutations, errors, permissions, conflicts, repetition and cache updates are handled in one consistent way in all features. |
| R8 | Business rules, invariants and processes are in the backend. The front end presents, interacts and coordinates the UI. API contracts may change for this. |
| R9 | The existing stack is used: React, TypeScript, TanStack Query, TanStack Router, Nevo UI. Composition and simple code come before abstractions; no generic framework is built. |
| R10 | Every change a user makes to an existing reservation, room or hotel carries the version they have seen, deletions included. It is required: a request without it is refused. |
| R11 | The backend checks the version atomically, as part of the write. A read and comparison before it is not enough. For a new operation the version is judged before the business rules, and authorization before both. |
| R12 | The version is opaque. An outdated one always gets the same conflict answer, whichever operation and module. |
| R13 | After a conflict the front end keeps what the user has entered, reads the present state and lets the user decide. It never puts a newer version into a refused request and sends it again by itself. What the user has entered is never discarded silently. |
| R14 | Repetition stays safe. A **replay** of an operation that was completed does not do the work again and does not become a failure, also when the entity was changed afterwards. A **new operation** with an outdated version is a conflict. After a replay the UI still reads and shows the present state. What an identity stands for never changes while it is remembered, also after a refusal; other contents need a new one. A definitive refusal, a failure for now and an outcome that is not known are told apart. An identity that is too old is refused and never carried out ([N2](behaviour.md#n2-the-identity-of-an-operation)). After a reload nothing is replayed by itself, and the present state is not taken as proof of what happened to an earlier request. |
| R15 | "Reserve again" is one command of the backend. Making the new reservation and cancelling the former one is atomic **within Reservations**. What can happen across the border to Availability is documented and tested: consistency, compensation and recovery. Nobody claims that both modules are atomic together unless that is shown. The user still ends on a new reservation with a new time to confirm. |
| R16 | The code that connects the panels of Nevo UI with the router is one small, isolated adapter for the installed version. It is easy to remove when a new version is there. A concrete proposal for panels and stacks in Nevo UI that are declared and controlled by the router is written: public API, backward compatibility, responsive behaviour and acceptance criteria. Taking a new version of Nevo UI is other work. |
| R17 | ESLint with the React Hooks rules checks the Booking front end and the IAM console, locally and in the existing `web` job of CI. The packages `eslint`, `typescript-eslint` and `eslint-plugin-react-hooks` are approved. |
| R18 | The visual design and everything a user notices stay: UX, accessibility, responsive behaviour, both themes and both languages. Only the [visible changes](#visible-changes) are approved. Any other one needs the owner's approval **before** it is built. |
| R19 | The Booking UI works in both deployments. The monolith serves the compiled application directly from its ASP.NET Core host; the services keep the present web host with its reverse proxy. There is one code base and **one build artifact**. The identity host and the client are configured at run time. No feature asks which deployment it runs in. Addresses inside the application, sign-in and sign-out work in both. Development with Vite stays. |
| R20 | What the existing tests guarantee stays covered. Tests may be reorganised, renamed, simplified or replaced to make them better, and an implementation detail is not kept only to save a test. A change of **expected behaviour** names the approved requirement it comes from. |
| R21 | The six [defects](research.md#defects-found-on-the-way) are repaired, each with a test that fails before. |
| R22 | Architecture tests also check the directions between the operations of one feature. |
| R23 | `development.react-code`, `development.booking-frontend` and the related documents describe the approved architecture and the practices others can reuse. A standard is not weakened so that the present code fits it. |
| R24 | A create never becomes an update, and a replay never changes the effect of the first request. When something was created already and the user has typed other values, the UI opens it, shows the stored values, keeps the typed ones as an unsaved draft and needs an explicit "Save changes" with a version. The same holds in [all create and retry flows](behaviour.md#create-and-retry-flows). |
| R25 | The HTTP API follows one [convention](backend.md#convention-for-addresses): `/api/<module>/<resource-or-operation>`, the same in both deployments, routed by the module prefix. The module of rooms and hotels is `room-management`. The convention is documented as the recommended one for NEvo applications, not as a restriction. The complete [mapping](backend.md#endpoint-mapping) is approved. The old paths of Booking are removed at once. |
| R26 | The management API of IAM is at `/api/iam` in both deployments of Booking. The IAM console gets the base path from its existing run-time configuration, resolved in one place, with `/iam` as the default. It works in the standalone console and in the package `NEvo.Iam.AdminUi` with the same build. The addresses of OAuth, OpenID Connect and the pages for signing in stay. |
| R27 | Messages between hosts use one endpoint per host, `/internal/messages/dispatch`, never published by the proxy and protected as today. The standalone monolith does not have it; a hybrid deployment can switch it on. `/internal/messages/dispatch` becomes the default of NEvo for the sender and the receiver, and an explicit path keeps working. The breaking change and the coordinated upgrade are documented ([F1](backend.md#framework-changes)). |
| R28 | Swagger is at `/api/swagger` and only in Development. `/health` and `/alive` stay. |
| R29 | Create, update and replay keep their [different meanings](behaviour.md#b2-create-update-and-replay-are-three-different-things) in all features. |
| R30 | Drafts and unfinished operations survive a reload and a sign-in that ended, in the browser tab and only for the same user and application ([N9](behaviour.md#n9-drafts-and-unfinished-operations-in-the-browser-tab)). Nothing is sent by itself. State and permissions are read again first, and the version the user had seen stays until they have settled a conflict. |
| R31 | All projects under `examples` are audited at the level of the code, with their tests, hosts and scripts: along complete paths of execution, not file by file. Accepted decisions may be questioned. The [report](audit.md) contains what section 15 of the [brief](audit-brief.md) lists, tells confirmed findings from observations, and invents none. |
| R32 | No broad refactoring starts before the owner has accepted the findings and the proposed changes of the architecture. After that, routine corrections in the approved direction need no single approval. A significant redesign, a change of a public API and a substantial extension of the scope do. |
| R33 | Every confirmed problem is repaired in this Specification, in **all** examples. A recurring problem is solved once, at its cause. Deferring one is an explicit decision of the owner with a reason, never the default. |
| R34 | **A problem whose cause is in NEvo is solved in NEvo, not by a workaround in an example.** A workaround is not an accepted result, also not with a comment or an entry in the known issues. A problem caused by wrong use of NEvo is solved by using it correctly. |
| R35 | Before NEvo is changed, the need itself, the present flow and a better composition of what exists are examined. A proposal says where the problem comes from, shows the public API with consumer code before and after, compatibility, security, affected modules and other uses, and shows that complexity becomes less and does not only move. The owner approves each one. Nothing specific to Booking enters NEvo, and simplifying what exists comes before adding. |
| R36 | One operation of a user has **one coherent model of execution** for authorization, identity of the operation, transaction, audit and errors, with a clear owner for each. The aim is less technical ceremony and no second implementation of what NEvo does. It is **not** to move the behaviour of an application into NEvo: an application still orchestrates its use cases in its own explicit code. A check that is made more than once has a stated reason. |
| R37 | Every abstraction has a purpose that can be named: otherwise it goes. The need for `ReservationAccess` and `RoomManagementAccess` is removed. Replacing them by an injected service, or the tuple by a record, does not satisfy this. |
| R38 | **Expected failures** of the business, such as a missing right, a broken rule, a conflict or something not found, are explicit results (`Either`) until the border of the application. There **one** supported mechanism turns them into an answer. No `null`, empty id or exception stands for them, and no such result is unwrapped by throwing. **Unexpected failures** of the infrastructure, programming errors and broken contracts may stay exceptions, and are not answered as a refusal. Not every method returns `Either`. |
| R39 | Dependencies are visible in the constructor or in the parameters of a handler. `IServiceProvider` is used only where an application is composed or a scope is opened on purpose. |
| R40 | The backend is organised by use case too. An operation can be found, understood and changed in one place. Some repetition is accepted; a layer for its own sake is not. |
| R41 | The domain holds the business rules and knows nothing technical: no identity of a request or operation that exists only for repetition, no version that exists only for the store, no transport. An identifier or a version that **means** something to the business, such as the number of a reservation or an approved revision of a document, belongs to the domain. DDD is used where the rules deserve it, and a simple module stays simple. Which example shows which style, and why, is written down. |
| R42 | Each example keeps its purpose for teaching, stays small, and can be understood and run without another example. |
| R43 | The same problem is solved in the same way in all examples, unless different needs justify a difference. Where several ways exist, the recommended one is named with its reason. |
| R44 | Tests describe behaviour, separate preparation, execution and verification, and have names of the form What, When, Expected. The **scenarios and guarantees** are kept, not the present code of the tests. An integration test may read stored state when that state is itself a guarantee: persistence, security, audit or recovery. Before a complicated part is changed, tests hold its behaviour. A test is no proof that an abstraction is needed. |
| R45 | The guidance is improved where it is missing, unclear or not enforced: use of NEvo, slices, dependencies, `Either`, borders of DDD, authorization, criteria for an abstraction, tests, and what a reference implementation must be. It takes a form that an implementer and a reviewer can check. A rule is automated only where a test can decide it **reliably**: by types and references, not by searching text, without false alarms and without a large infrastructure of its own. The other rules are questions of the review. The instructions of the agents are included. |
| R46 | Simplifying weakens nothing. All [guarantees](audit.md#what-must-be-preserved) stay: order of judging, one effect, recovery, permissions asked again at a replay, no hint and no record without a right, audit records, and the approved addresses, codes and answers. Giving one up is a decision of the owner. |
| R47 | The execution of an operation is designed from the whole of what exists: execution of messages, borders of transactions, authorization of handlers, audit, inbox, retries, recovery and translation of errors. **No** new middleware, stage, API for authorization or framework for idempotency is assumed. Viable alternatives are compared by complete paths of execution and realistic code of a consumer, on the [points of attention](#points-of-attention). The result is one model with clear responsibilities, not another layer around the pipeline. |
| R48 | The resulting public APIs prove themselves on a **representative new use case**. A consumer builds it completely with supported APIs of NEvo: configuration, authorization, command, persistence, errors, idempotency where it is needed, and tests. They copy no infrastructure from Booking and need no workaround. |
| R49 | The weakness of the process (A20) is repaired in **design, implementation and review**. A draft of an API or a proposal of an architecture shows realistic code of a consumer, the real types of dependencies, signatures, return types and complete representative paths. It hides no cost behind an unexplained parameter, a delegate without a name, a general helper or omitted infrastructure. A reviewer asks whether each abstraction is needed and whether NEvo solves the problem already, and an unanswered question stops the approval. |
| R50 | Every command that writes a reservation, a room or a hotel names its hotel. The hotel is the scope of the permission and never a proof: each read for a change asks for the entity **in** this hotel. It is a part of what an identity stands for. The present permission is judged at every request, a replay after a deletion included, and before anything is read or disclosed. A hotel without the right is 403, the same for one that does not exist. The bindings of NEvo do this; no other abstraction for it. |
| R51 | An identity is remembered with an outcome only. After a failure for now, the same identity with other contents is a new operation. The backend alone guarantees that nothing of an earlier try harms it, also between services: no hold is taken over, confirmed or released wrongly, late messages do nothing to a later try, and simultaneous requests stay safe. Tests in both deployments show it **before** the old way is removed. |
| R52 | A caller cannot see whether an answer is a replay, and no envelope tells it; the trace may. Missing required fields are the matter of ASP.NET. An operation that is too old is refused the same way everywhere, deletions included, after the permission was judged. |
| R53 | The host repeats a write that lost a race. A version that is outdated is never repeated by a host. |

### What was open again

The audit reopened three parts of the approved design. The revised design closes them:

| Part | Closed by | What stayed fixed |
|---|---|---|
| The runner at the endpoint, with two projects of the example | [The life of an operation](backend.md#the-life-of-an-operation), [D-1](decisions.md#d-1-record-of-operations) | [N1 to N10](behaviour.md#agreed-rules) with the changes of R50 to R53, the [invariants](backend.md#invariants) |
| How the version is compared and reported in handlers | F4 and F6 in the [API draft](api-draft.md) | R10 to R12, and the version as a field ([D-2](decisions.md#d-2-fields-instead-of-headers), [D-3](decisions.md#d-3-random-value-instead-of-a-counter)) |
| `MapUserOperation` | `MapCommandEndpoint` of NEvo | The codes of [Errors and recovery](backend.md#errors-and-recovery) |

The Tasks `management-writes` (built, not reviewed) and `reserve-again` (not started) stay **on hold** until the breakdown gives them their new form. The code that is there stays and works.

### Points of attention

Each alternative of R47 says for each point what happens, in which step, and in which transaction. The answers are in the
[comparison](execution-comparison.md#the-points-of-attention).

1. Authorization before anything about an operation is disclosed.
2. Authorization of a replay after the resource was deleted.
3. A permission that is taken away between the request and its replay.
4. Durable records of operations and the borders of their transactions.
5. The same operation at several hosts at the same time.
6. Audit of refused, successful and replayed operations.
7. What the inbox can do already, and how its meaning differs from the idempotency of a user's operation.
8. Explicit results of an operation and tokens for concurrency.
9. Compatibility with the present users of NEvo.

### Visible changes

All are approved by the owner. Nothing else that a user notices may change without asking.

| Id | Change | From |
|---|---|---|
| V1 | Saving, taking out of use or deleting a room or hotel that somebody changed meanwhile is refused with a message. What was typed stays, next to the present values. Today it overwrites. | R10, R13 |
| V2 | The message that the former reservation could not be cancelled after "Reserve again" goes, **only when** the new command guarantees that this cannot happen. Otherwise it stays. | R15 |
| V3 | When somebody changes the reservation while new dates are being chosen, the chosen days stay. The step shows the changed reservation, checks the chosen days again and sends only after the user confirms anew. When new dates are not possible, it says why; the days then stay readable (N6). Today the step closes and the days are lost. | R13 |
| V4 | Data the user may no longer read disappears everywhere. | R21 |
| V5 | The address of the monolith opens the Booking UI. Swagger moves to `/api/swagger` in every host and exists in Development only. | R19, R28 |
| V6 | "Add room" after a lost answer, with other values: the added room is opened with its stored values, and the typed ones wait as a draft. Today they are saved silently. | R24 |
| V7 | The two defects of repetition are gone: "Reserve again" never makes a second reservation by itself, and "Change dates" never reports days as held that are not. | R21 |
| V8 | New messages: after a reload, that the result of an earlier action is not known, with "Try again", or that it can no longer be found out; after a replay, that the action was done and the entity changed since; and why a draft can no longer be saved. | R13, R14 |
| V9 | What was typed or chosen is still there after a reload and after signing in again. Today it is lost. | R30 |
| V10 | Two people who want the same room at the same moment: the second one hears at once that it is not available, instead of "try again". | R53 |

## Non-goals

- New business functions or a new look.
- A generic framework for forms or drafts (R9, R30).
- Drafts on another device, in another tab, or after the tab was closed.
- A change of Nevo UI itself or of its version (R16).
- Refactoring the front end of the IAM console in `web/iam`. It gets the checks, for which it has no violation to repair (measured on 2026-12-31), and the base path
  of R26. Its host in `examples/IamConsole` is part of the audit (R31, R33).
- An audit of NEvo itself. `src/` is examined and changed where an example shows a problem.
- The same architecture for all examples, or a showcase of every capability of NEvo.
- A public abstraction for a need that only Booking has.
- Renaming anything below the prefix of IAM. Its users stay `accounts`.
- Screens or versions for maintenance. The maintenance commands of Availability keep their behaviour; their code is part of the audit.
- A Compose setup for the monolith. The monolith starts as today, with the `monolith` profile of Aspire (*assumption*; the owner asked for the UI in it, not
  for another way to start it). For the services the owner decided on 2027-01-01 that Aspire starts the UI too, beside Compose and Vite ([D-20](decisions.md#d-20-a-module-from-the-table-to-the-screen)).
- Changing the rules of the domain, such as the time to confirm (D9) or no common day of old and new dates (D16).
- Other messages between the modules, except where "Reserve again" needs it. Only their address changes (R27).
- Keeping the old addresses of the example for a transition. The example and its UI are released together.

## Constraints

- **Approvals.** A change of a public API in `src/`, of Nevo UI, or a further npm or NuGet package needs the owner's decision. The three packages of R17
  and the CI step for lint are approved. The only other change of CI is the path of the renamed UI ([D-20](decisions.md#d-20-a-module-from-the-table-to-the-screen)), approved on 2027-01-01. The HTTP API of the example
  may change (R8). The two [changes of the framework](backend.md#framework-changes), F1 and F2, are approved. The form of what they add is in the
  [draft of the public API](api-draft.md). F4 to F10 are [proposed](decisions.md#d-13-changes-of-nevo) with the design; each needs the approval of R35. Nothing beyond them is planned.
- **NEvo stays optional and composable.** A simple service must not need more of NEvo because of a change made here, and the
  [directions between packages](../../../docs/development/package-boundaries.md) hold.
- **Both hosts.** In the monolith a failure rolls everything back; between services a hold can be left and ends by itself (D7). R15 must
  hold in both. The contracts and the business behaviour are the same; this difference in a failure is a decision and stays documented.
- **One reservation, one module.** The former and the new reservation of "Reserve again" are in the same database. The hold is in Availability and is
  asked for last, as in the other handlers.
- **Refusals are recognised by their code**, never by their text. The existing code for a conflict is `concurrency-conflict` with status 409.
- **An unknown right is not a missing one**, and an ended sign-in starts again by itself.
- **Accepted behaviour that is easy to break:** a late answer after the panel was left, the double click, the focus after an action, the countdown, the
  change of layout during a request.
- **Building .NET needs no Node**, as today: `dotnet build` and `dotnet test` work without a built front end, and the monolith then starts without the UI and
  says so (*assumption*). How the artifact reaches the monolith is in
  [Design & contracts](backend.md#the-ui-in-the-monolith).
- **An unknown address under `/api` stays 404** in the monolith too. It must not answer with the page of the application, and neither must `/internal`, `/iam`,
  `/health` or `/alive`.
- The example keeps working after every Task.

## Affected Areas

| Area | Impact |
|---|---|
| `examples/BookingSystem`, all .NET projects | Audit and repair (R31 to R49); the write path of Reservations and RoomManagement is designed again |
| `examples/Concepts`, `examples/EventSourcing`, the host in `examples/IamConsole` | Audit and repair, with their walkthroughs and tests |
| `src/` | F4 to F10: `NEvo.Messaging`, `NEvo.Messaging.Cqrs`, `.Web`, `.EntityFramework`, `.Authorization`, `.Audit`, `NEvo.EntityFramework`, `NEvo.Transactions`, `NEvo.Web`, `NEvo.Iam.Identity`, `NEvo.Iam.Web`, with their tests |
| `docs/development`, `.nevo/agents` and the generated skills | Coding conventions, testing strategy, and the instructions for design, implementation and review (R45, R49) |
| `docs/project/known-issues.md` | Entries that are solved go |
| `examples/BookingSystem/web` | All features, `app`, `shared`, the architecture tests, lint. At the end it is renamed to `examples/BookingSystem/NEvo.Booking.Ui` ([D-20](decisions.md#d-20-a-module-from-the-table-to-the-screen)); until then every document and Task says `web` |
| `NEvo.Booking.AppHost`, `Dockerfile`, `docker/ui.inc` | The setup `microservices` of Aspire starts the UI too; the addresses of the services are settings of its image |
| `NEvo.Booking.Operations`, `NEvo.Booking.Operations.Api` | Removed |
| `NEvo.Booking.Reservations`, `.Domain`, `.Api` | Commands with hotel, version and result; the new command for "Reserve again"; one file for each operation; a migration that removes the old table |
| `NEvo.Booking.RoomManagement`, `.Domain`, `.Api` | The same for rooms and hotels |
| `NEvo.Booking.Availability`, `.Domain` | Holds of the same reservation and days side by side; one file for each operation |
| `tests/NEvo.Booking.Tests` | Conflicts, repetition and "Reserve again", in the monolith and the services |
| `NEvo.Booking.Availability.Api` | The addresses of maintenance |
| `docs/usage/example-app-walkthrough.md`, `demo/demo-data.mjs` | Commands with a version, new addresses |
| `NEvo.Booking.Monolith`, `NEvo.Booking.Hosting` | Serving the application, its run-time configuration and the fallback for its addresses; Swagger at `/api/swagger` in Development; the table of operations and the repetition of lost races |
| `NEvo.Booking.ServiceHosting`, the `.Service` hosts | The path of dispatch, for the sender and the receiver |
| `NEvo.Booking.Identity.Api` | The client `booking` also accepts the addresses of the monolith; the redirect of Swagger; IAM at `/api/iam`, `me` included |
| `docker`, `web/vite.config.ts` | Routing by module prefix |
| `src/NEvo.Messaging.Web` and its tests | The default path of dispatch for the sender and the receiver (F1) |
| `src/NEvo.Iam.AdminUi` and its tests | The option for the base path (F2) |
| `web/iam` | Lint configuration, and the base path of the API in the configuration and the HTTP client |
| `examples/IamConsole` | The base path in the configuration of the standalone console |
| `.github/workflows/dotnet.yml` | Lint in the job `web`, and the path of the renamed UI |
| `docs/development` | `react-code`, `booking-frontend`, `iam-frontend`, `nevo-ui`, `local-setup`; the README of the example |
| `docs/usage`, `docs/reference/packages` | The convention for addresses; `cross-service-messaging`, `inbox-outbox` and the page of `NEvo.Messaging.Web` name the path of dispatch; the note about the breaking change and the upgrade |

**Risks of the audit.** A guarantee can be lost while the write path is replaced; the [list of guarantees](backend.md#guarantees-and-their-tests) with a test before and after is the protection. F5 puts two steps into
the pipeline of every application that switches it on, and into no other. F4 and F10 break those who decorate the dispatcher or map `me` themselves. `hotelId` breaks every caller of the example, like the
version did. The shadow version is new to readers of EF. The scope is large, so the front end waits only for the rows it needs ([order](backend.md#order-of-the-work)).

**Risks.** The API change breaks every caller that does not send a version or uses an old address; inside this repository these are the UI, the demo
script, the walkthrough and the tests. F1 breaks applications outside this repository that rely on the default path. A required version turns a
repetition after a lost answer into a conflict if it is not recognised (R14). The panel code carries much accepted behaviour, so changing it is the
most likely source of regressions. The monolith has never served these screens, so differences between the hosts can come to light there.

## Acceptance Criteria & Verification

AC1 to AC18 were confirmed by the owner on 2026-12-31. AC5, AC6, AC13, AC15, AC16 and AC17 have the owner's amendments. AC19 to AC22 state what the owner asked
for in R19, and AC23 to AC34 what the owner decided while this Specification was written. AC35 to AC51 belong to the audit and were confirmed with R31 to R49. AC52 to AC55 say what the owner's answers of 2027-01-01 mean. The scenarios behind them are in
[Behaviour](behaviour.md#acceptance-scenarios).

| Id | Criterion | Covers | Verified by |
|---|---|---|---|
| AC1 | Two users see the same reservation, room or hotel. The first changes it. Every command of the second with the old version is refused as a conflict and changes nothing, also a command that would have had no effect. The same in the monolith and the services. | R10, R11, R12 | API tests for each command, with two changes at the same moment on SQL Server |
| AC2 | A command on an existing entity without a version is refused as a bad request. | R10 | API tests |
| AC3 | A version of a deleted hotel does not fit a hotel that was added again with the same id. | R12 | API test |
| AC4 | After a conflict the typed name, capacity or chosen days are still there, the present state is shown, and nothing is sent until the user presses again. No change by somebody else closes a step with input or empties it. | R13, V1, V3 | UI tests that count the requests |
| AC5 | For each command: its answer is lost after it was done, and the same operation is sent again. It is done once and answered as done, **also when somebody changed the entity in between**, and the UI shows the present state. A new operation with the same old version is a conflict. Nothing is ever done twice, a reload included (AC30). | R14 | API tests that tell a replay from a new operation; UI tests, with a reload |
| AC6 | "Reserve again" is one request. In Reservations either the new reservation exists **and** the former one is cancelled, or neither, whatever fails. Tested: room taken, Availability not reachable, its answer lost, a failure after the hold, conflict, replay, replay after a reload. For each case a document says what Availability holds afterwards, who gives it up and when. | R15, R21 | API tests in both hosts; failure tests of the services; UI tests |
| AC6a | The partial-success message is removed only with a test or proof for each case of AC6 that the outcome cannot occur. | R15, V2 | Review of AC6 |
| AC7 | No front-end code runs a sequence of commands to do one business operation. | R8 | Review |
| AC8 | No `as never` and no `as unknown as` in the application code. Any other assertion has a comment with its reason. | R6 | Lint or architecture test |
| AC9 | Each address, its parameters and its navigation state are defined once and typed. Wrong parameters in an address give the same result as today. | R6 | Typecheck; the existing tests of addresses |
| AC10 | Lint passes without a switched-off React Hooks rule in both front ends, and CI fails on a violation. An exception needs a comment with its reason. | R17 | CI; a violation made on purpose and removed again |
| AC11 | The architecture tests refuse an import between two operations that is not on the list, shown with a wrong example. | R22 | Architecture test |
| AC12 | Commands of Nevo UI for panels and the knowledge about their timing are in one place, and an architecture test keeps them there. Features know only addresses. The adapter can be deleted without a change in a feature. | R16 | Architecture test |
| AC13 | The proposal for Nevo UI has the problem with its places, the public API, backward compatibility, the behaviour on wide and narrow windows, acceptance criteria, and what Booking could then delete. | R16 | Owner |
| AC14 | Every hook and component passes the [questions of the review](../../../docs/development/react-code.md#review-of-the-structure). The review answers them for each operation. | R2 to R5, R9 | Review with the list of operations |
| AC15 | Every guarantee of the existing tests is still tested. The review has a list of removed and replaced tests with what covers them now, and of each changed expectation with its requirement. | R18, R20 | `npm test`, `dotnet test`; the list |
| AC16 | The accepted flows work in the running application at 1440, 1024, 375 and 320 px, in English and Polish, in both themes, and with the keyboard. They look as before, except for the approved visible changes. | R18 | Comparison of the screens before and after |
| AC17 | The demo script and the documented walkthrough run without errors against the changed API in both deployments. | R10, R19 | Both setups |
| AC18 | The documents describe the code as it is, and their examples exist. No rule was removed or softened without the owner's decision. | R23 | Review |
| AC19 | The files of the front end in the monolith and in the web host of the services are the same. Only `config.json` differs. | R19 | Comparison of the files |
| AC20 | In both deployments: an address of a panel opened directly or reloaded shows that panel, sign-in returns to it, sign-out ends at the sign-in page, and an ended sign-in starts again by itself. An unknown address under `/api` is 404 and not the page. | R19 | Host tests; running application |
| AC21 | The front end has no condition on the deployment. | R19 | Review |
| AC22 | The same scenarios from sign-in to the result pass in both deployments: a draft over an ended sign-in, reserve and confirm, change dates, cancel, "Reserve again", a conflict, a room and a hotel changed, and a user without rights. Both ways to start are documented. | R19 | Running application, with the scenarios written down |
| AC23 | A create that is repeated with other contents changes nothing. "Add room" then shows the stored room and keeps the typed values, and only "Save changes" with a version writes them. For each flow of the audit a test counts the requests. | R24, V6 | API tests; UI tests |
| AC24 | The paths of every host are exactly those of the approved mapping, in Development and in Production. No old path is left in the UI, tests, scripts, proxies and documents. | R25, R28 | Host tests that compare with the list; search |
| AC25 | The IAM console works with the default `/iam` and with `/api/iam`, embedded and standalone, with the same built files. | R26 | Regression tests for both paths, in the package and in the console |
| AC26 | A sender and a receiver that both use the default of NEvo reach each other at `/internal/messages/dispatch`; so do two that both name another path. In Booking the endpoint is in the two services that receive, refuses users, is not reachable through the proxy, and does not exist in the monolith. A host with several modules can switch it on. | R27 | Tests of the package; host tests; a request to the running proxy; review of the upgrade note |
| AC27 | In Production no host answers at `/api/swagger`. In Development signing in from there works in each host. | R28 | Host tests; running application |
| AC28 | The order of judging holds for every command: without the right the answer is 403 and never a conflict or a result; an outdated version is a conflict, also when a business rule would refuse as well. The replay of a deletion is judged by the hotel of the command and the present permissions. | R11, R14, R50 | API tests with an outdated version, once without the right and once with a broken rule; a repeated deletion with and without the right |
| AC29 | For every command and every outcome of [N2](behaviour.md#n2-the-identity-of-an-operation): the same operation again gives the answer of the table; an identity that has an outcome does nothing with other contents; another user learns nothing. The same operation sent twice at the same moment, or again after the host stopped in the middle, has one effect. Malformed and unauthorized requests leave no record. | R14, R51 | API tests, with several requests at the same moment on SQL Server |
| AC30 | After a reload no change is sent before the user presses. The UI does not claim a result it has not got from the backend, also when the present state looks like one. | R14 | UI tests that count the requests, with a present state that misleads |
| AC31 | The defects E5 and E6 have regression tests that fail before the repair. | R21, V7 | UI and API tests |
| AC32 | An operation older than its record is never carried out, whether it was done or not, also when the record is gone. The cleaning removes only records that are refused already. | R14 | API tests with a clock that is set |
| AC33 | Each form keeps its input over a reload and a sign-in that ended, under the conditions of N9: same user, nothing sent, state and permissions read first, the seen version kept, removed in each named case. The tab holds no credential. | R30, V9 | UI tests for each form; a check of the stored contents |
| AC34 | When the right to read is lost, what the user entered stays, and everything read from the backend is gone from the screen, the cache and the tab. | R30, V4, V8 | UI tests |
| AC35 | The report covers every project under `examples` and leaves nothing "still to do" in its [coverage](audit.md#coverage). Each significant finding has place, path, behaviour, reason, cause, what NEvo already offers, solution, guarantees to preserve, regression tests, class, severity and where the change belongs. Each observation is confirmed or dropped, with the reason. | R31 | Review of samples against the code |
| AC36 | The owner has accepted the findings, their causes in NEvo and the revised design before the first Task that refactors or changes an API of NEvo starts. | R32 | The decision, recorded in the workflow |
| AC37 | At the end every confirmed finding is repaired, or the owner has deferred it with a reason. A list names the change and the test for each. | R33 | The list, checked at the end |
| AC38 | No example contains a workaround for a gap of NEvo. Every entry of the known issues that an example meets is solved in NEvo, and the example uses the solution. | R34 | Search and review of all examples; the known issues |
| AC39 | Each change of NEvo has the approval of the owner on a proposal with all points of R35. It has tests of its own in the package, documentation and a note about compatibility. At least one example shows what became better: less accidental complexity, readability, correctness, consistency or experience of the developer. Fewer lines are useful evidence, but not required. | R34, R35 | The decision; review with a comparison before and after |
| AC40 | `ReservationAccess`, `RoomManagementAccess` and their tuple are gone, and nothing took over their role in a module. The code of an operation contains its command, its orchestration, its rule, its data and what it tells others, and no technical ceremony that repeats for each operation. | R36, R37 | Review of one operation from the request to the answer |
| AC41 | A document shows the life of one operation: each step in its order, its transaction, and for each check of a permission the reason. No module implements again or needlessly repeats what NEvo does for authorization, audit or the translation of errors. Using a public API such as `IAuthorizer` explicitly is allowed where the use case needs it. | R36 | Review, with the reason for each explicit use |
| AC42 | In `examples`, no expected failure is unwrapped by throwing, and refusals become 403, 404 and 409 at every endpoint, those of `my-rights`, the profile and a missing document included. An unexpected failure is not answered as a refusal. Each place that still throws is an unexpected failure, a programming error or a broken contract. | R38 | API tests that fail before; review of the places that throw |
| AC43 | No module, endpoint or handler takes `IServiceProvider`. The allowed places, where an application is composed or a scope is opened, are listed with their reason. | R39 | Architecture test on the types of constructors and methods; review for the rest |
| AC44 | Someone who wants to change one operation of the backend finds it by its name and opens only its files. The review does this for one operation of each module. | R40, R41 | Review |
| AC45 | Each example builds and runs by its own instructions, and its README says what it teaches and what not. No example takes source code from another one. | R42 | Each walkthrough, run |
| AC46 | For each topic of section 12 of the brief, the documentation names one recommended way with its reason, and each difference that stays has one too. | R43 | Review |
| AC47 | The rules of R45 are in the conventions and in the instructions of designer, implementer and reviewer, as questions with a yes or no. Applied to the write path as it is today, they find its architectural problems (A1 to A9). Each automated rule fails for a wrong example and gives no false alarm in the repository. For each rule that is not automated, the reason is written down. | R45 | The trial with today's code; the tests |
| AC48 | The **scenarios** for the [guarantees](backend.md#guarantees-and-their-tests) of R46 hold in both deployments, on SQL Server too: simultaneous and repeated requests, a stopped host, a right taken away, a deletion that is repeated, and the audit records of [N10](behaviour.md#n10-what-the-audit-records). The code of the tests may change. A list names for each guarantee the test before and the test after, and no guarantee lost its test. | R44, R46 | API tests before and after; the list |
| AC49 | The design compares at least two real alternatives for the execution of an operation, on all nine [points of attention](#points-of-attention), with the complete paths of a first request, a replay, a refusal and a replay after a deletion, in both deployments. It names what is lost and gained by using only what exists. | R47 | The owner, on the design |
| AC50 | One new use case that Booking does not have, and that meets the [conditions](backend.md#the-representative-use-case), is proposed in the design and built with the final APIs, from configuration to tests. It contains no code copied from the infrastructure of Booking and no workaround. Every step a consumer must know is in the documentation. What was awkward is written down and either repaired or decided by the owner. | R48 | The code of the use case, compiled and tested; review of the complete implementation |
| AC51 | The instructions of designer, implementer and reviewer contain the rules of R49. The revised API draft follows them: every type in its code exists or is defined there. Tried on the **old** draft, the review finds the unexplained `access`, the tuple with its delegate and the missing comparison with the pipeline. | R49 | The trial with the old draft; review of the new one |
| AC52 | For every command: the right for hotel A and an entity of hotel B gives 404 and changes nothing; without the right for the named hotel the answer is 403, byte for byte the same for a hotel that exists and one that does not; the same identity with another hotel is `operation.reused` and says nothing else. | R50 | API tests for each command, in both deployments |
| AC53 | After a first try that left a hold: the same identity with the same and with other days, for reserving, changing dates and reserving again. The stored days are held and can be confirmed. Messages of the first try that arrive afterwards change nothing. Two simultaneous requests with one identity and different contents have at most one effect. | R51 | Tests in both deployments, the simultaneous ones on SQL Server; they fail with a hold id derived from the operation |
| AC54 | The answers of a first request and its replay are equal. No answer contains `replayed`. A deletion repeated after its time is `operation.expired` for a user with the right, and 403 for one without. | R52 | API tests |
| AC55 | Two users who want one room at the same moment get "done" and `room.not-available`. An outdated version is judged once. | R53 | Tests on SQL Server in both deployments |

## Open questions

**Blocking:** none. All questions are answered.

| Id | Question | Answer |
|---|---|---|
| Q1 | How is the record of operations built? | By the pipeline, in one table of the host ([D-1](decisions.md#d-1-record-of-operations)). Sending the operation again is enough to learn its result |
| Q2 | How is the version sent? | As a field of the command, like the identity ([D-2](decisions.md#d-2-fields-instead-of-headers), [D-3](decisions.md#d-3-random-value-instead-of-a-counter)) |
| Q3 | Which rules does the backend answer? | When "Reserve again" is possible, and what became of an earlier command. The [rest](architecture.md#which-rules-stay-in-the-browser) is presentation |
| Q4 | What replaces the three large hooks? | `useOperation`, a store for the open step, and one folder for each operation ([Front-end architecture](architecture.md#operations)) |
| Q5 | Can a stay be opened from a room without a reload? | Yes in the tests at three widths. The Task that builds the adapter checks it in a real browser ([D-9](decisions.md#d-9-one-owner-of-the-panel)) |
| Q6 | Which stricter React rules? | All of the plugin ([D-10](decisions.md#d-10-lint-from-the-first-day)) |
| Q7 | How does the UI reach the monolith? | From a folder next to the host ([D-11](decisions.md#d-11-files-next-to-the-host)) |
| Q8 | Are the scenarios of AC22 run by a tool? | By hand, written down; no new package and no CI step ([D-12](decisions.md#d-12-scenarios-by-hand)) |
| Q9 | Can a repetition take over its own hold? | It does not need to: each try has a hold of its own, and one that was left does not block the next try ([D-5](decisions.md#d-5-a-hold-for-each-try)) |
| Q10 | Which model of execution? | The pipeline of NEvo with two new steps, compared with three others ([comparison](execution-comparison.md)) |
| Q11 | Does the record of operations belong to NEvo, to its inbox or to Booking? | The mechanism to NEvo, next to the inbox and not in it; the table to the host ([D-1](decisions.md#d-1-record-of-operations)) |
| Q12 | How is the translation of errors shared? | `ToHttpResult` becomes public ([F7](api-draft.md#f7-the-answer-for-a-result-nevomessagingweb)) |
| Q13 | How are the two kinds of concurrency told apart? | Two types of NEvo; one is repeated by the host, the other never ([table](backend.md#two-kinds-of-concurrency)) |
| Q14 | Which of S1 to S8 are findings? | S1, S3, S6 and S7, all low. The others are dropped with a reason ([list](audit.md#the-observations)) |
| Q15 | In which order? | [Order of the work](backend.md#order-of-the-work): the front end waits for seven rows |
| Q16 | Can an operation return its result? | Yes, `Command<TResult>` ([F4](api-draft.md#f4-commands-with-a-result-nevomessagingcqrs-and-nevomessagingweb)) |
| Q17 | Which use case is representative? | Approving a refund, in `examples/Concepts`, where it stays ([conditions](backend.md#the-representative-use-case)) |
| Q18 | Does a refused identity leave a record of the audit? | Yes, one failed record ([D-17](decisions.md#d-17-a-refused-identity-in-the-audit)) |
