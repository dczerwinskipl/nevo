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

## Requirements

The owner confirmed all requirements and acceptance criteria on 2026-12-31. R1 to R9 come from the goal given with this Specification, R10 to R17 from
the owner's answers. R18 to R23 were proposed from the code; the owner confirmed them with amendments to R5, R14, R15, R19, R20 and R23, which are worked
in here.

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
| R11 | The backend checks the version atomically, as part of the write. A read and comparison before it is not enough. |
| R12 | The version is opaque. An outdated one always gets the same conflict answer, whichever operation and module. |
| R13 | After a conflict the front end keeps what the user has entered, reads the present state and lets the user decide. It never puts a newer version into a refused request and sends it again by itself. |
| R14 | Repetition stays safe. A **replay** of an operation that was completed does not do the work again and does not become a failure, also when the entity was changed afterwards. A **new operation** with an outdated version is a conflict. After a replay the UI still reads and shows the present state. |
| R15 | "Reserve again" is one command of the backend. Making the new reservation and cancelling the former one is atomic **within Reservations**. What can happen across the border to Availability is documented and tested: consistency, compensation and recovery. Nobody claims that both modules are atomic together unless that is shown. The user still ends on a new reservation with a new time to confirm. |
| R16 | The code that connects the panels of Nevo UI with the router is one small, isolated adapter for the installed version. It is easy to remove when a new version is there. A concrete proposal for panels and stacks in Nevo UI that are declared and controlled by the router is written: public API, backward compatibility, responsive behaviour and acceptance criteria. Taking a new version of Nevo UI is other work. |
| R17 | ESLint with the React Hooks rules checks the Booking front end and the IAM console, locally and in the existing `web` job of CI. The packages `eslint`, `typescript-eslint` and `eslint-plugin-react-hooks` are approved. |
| R18 | The visual design and everything a user notices stay: UX, accessibility, responsive behaviour, both themes and both languages. Only the [visible changes](#visible-changes) are approved. Any other one needs the owner's approval **before** it is built. |
| R19 | The Booking UI works in both deployments. The monolith serves the compiled application directly from its ASP.NET Core host; the services keep the present web host with its reverse proxy. There is one code base and **one build artifact**. The identity host and the client are configured at run time. No feature asks which deployment it runs in. Addresses inside the application, sign-in and sign-out work in both. Development with Vite stays. |
| R20 | What the existing tests guarantee stays covered. Tests may be reorganised, renamed, simplified or replaced to make them better, and an implementation detail is not kept only to save a test. A change of **expected behaviour** names the approved requirement it comes from. |
| R21 | The four [defects](research.md#defects-found-on-the-way) are repaired, each with a test that fails before. |
| R22 | Architecture tests also check the directions between the operations of one feature. |
| R23 | `development.react-code`, `development.booking-frontend` and the related documents describe the approved architecture and the practices others can reuse. A standard is not weakened so that the present code fits it. |

### Visible changes

V1 to V4 are approved by the owner. V5 was not asked separately: it follows from R19, because both need the same address. Nothing else that a user notices
may change without asking.

| Id | Change | From |
|---|---|---|
| V1 | Saving, taking out of use or deleting a room or hotel that somebody changed meanwhile is refused with a message. What was typed stays, next to the present values. Today it overwrites. | R10, R13 |
| V2 | The message that the former reservation could not be cancelled after "Reserve again" goes, **only when** the new command guarantees that this cannot happen. Otherwise it stays. | R15 |
| V3 | When somebody changes the reservation while new dates are being chosen, the chosen days stay as long as new dates are still possible. The step shows the changed reservation, checks the chosen days again and sends only after the user confirms anew. When new dates are no longer possible, it says why. Today the step closes and the days are lost. | R13 |
| V4 | Data the user may no longer read disappears everywhere. | R21 |
| V5 | The address of the monolith opens the Booking UI. Its Swagger UI, which is there today, gets another address. | R19 |

## Non-goals

- New business functions or a new look.
- A change of Nevo UI itself or of its version (R16).
- Refactoring the IAM console. It only gets the checks; measured on 2026-12-31, it has no violation to repair.
- Screens or versions for maintenance. The maintenance commands of Availability stay as they are.
- A Compose setup for the monolith. The monolith starts as today, with the `monolith` profile of Aspire (*assumption*; the owner asked for the UI in it, not
  for another way to start it).
- Starting the UI of the services from Aspire. Compose and Vite stay the two ways.
- Changing the rules of the domain, such as the time to confirm (D9) or no common day of old and new dates (D16).
- Messages between the modules, except where "Reserve again" needs it.

## Constraints

- **Approvals.** A change of a public API in `src/`, of Nevo UI, or a further npm or NuGet package needs the owner's decision. The three packages of R17
  and the CI step for lint are approved. Any other change of CI, for example for the UI in the monolith, is asked with the design. The HTTP API of the example
  may change (R8).
- **Both hosts.** In the monolith a failure rolls everything back; between services a hold can be left and ends by itself (D7). R15 must
  hold in both. The contracts and the business behaviour are the same; this difference in a failure is a decision and stays documented.
- **One reservation, one module.** The former and the new reservation of "Reserve again" are in the same database. The hold is in Availability and is
  asked for last, as in the other handlers.
- **Refusals are recognised by their code**, never by their text. The existing code for a conflict is `concurrency-conflict` with status 409.
- **An unknown right is not a missing one**, and an ended sign-in starts again by itself.
- **Accepted behaviour that is easy to break:** a late answer after the panel was left, the double click, the focus after an action, the countdown, the
  change of layout during a request.
- **Building .NET needs no Node**, as today: `dotnet build` and `dotnet test` work without a built front end, and the monolith then starts without the UI and
  says so (*assumption*). How the artifact reaches the monolith is designed later.
- **An unknown address under `/api` stays 404** in the monolith too. It must not answer with the page of the application, and neither must `/iam`, `/health`
  or Swagger.
- The example keeps working after every Task.

## Affected Areas

| Area | Impact |
|---|---|
| `examples/BookingSystem/web` | All features, `app`, `shared`, the architecture tests, lint |
| `NEvo.Booking.Reservations`, `.Domain`, `.Api` | Version in reads and commands, the new command for "Reserve again", repetition |
| `NEvo.Booking.RoomManagement`, `.Domain`, `.Api` | Version in reads and commands of rooms and hotels |
| `tests/NEvo.Booking.Tests` | Conflicts, repetition and "Reserve again", in the monolith and the services |
| `docs/usage/example-app-walkthrough.md`, `demo/demo-data.mjs`, Swagger | Commands with a version |
| `NEvo.Booking.Monolith`, `NEvo.Booking.Hosting` | Serving the application, its run-time configuration and the fallback for its addresses; another address for Swagger |
| `NEvo.Booking.Identity.Api` | The client `booking` also accepts the addresses of the monolith |
| `web/iam` | Lint configuration only |
| `.github/workflows/dotnet.yml` | Lint in the job `web`. Possibly a check of the UI in the monolith (Q7), which is not approved yet |
| `docs/development` | `react-code`, `booking-frontend`, `iam-frontend`, `nevo-ui`, `local-setup`; the README of the example |

**Risks.** The API change breaks every caller that does not send a version; inside this repository these are the UI, the demo script, the walkthrough and
the tests. A required version turns a repetition after a lost answer into a conflict if it is not recognised (R14). The panel code carries much accepted
behaviour, so changing it is the most likely source of regressions. The monolith
has never served these screens, so differences between the hosts can come to light there.

## Acceptance Criteria & Verification

Confirmed by the owner on 2026-12-31. AC5, AC6, AC13, AC15, AC16 and AC17 have the owner's amendments; AC19 to AC22 state what the owner asked for in R19.

| Id | Criterion | Covers | Verified by |
|---|---|---|---|
| AC1 | Two users see the same reservation, room or hotel. The first changes it. Every command of the second with the old version is refused as a conflict and changes nothing, also a command that would have had no effect. The same in the monolith and the services. | R10, R11, R12 | API tests for each command, with two changes at the same moment on SQL Server |
| AC2 | A command on an existing entity without a version is refused as a bad request. | R10 | API tests |
| AC3 | A version of a deleted hotel does not fit a hotel that was added again with the same id. | R12 | API test |
| AC4 | After a conflict the typed name, capacity or chosen days are still there, the present state is shown, and nothing is sent until the user presses again. | R13, V1, V3 | UI tests that count the requests |
| AC5 | For each command: its answer is lost after it was done, and the same operation is sent again. It is done once and answered as done, **also when somebody changed the entity in between**, and the UI shows the present state. A new operation with the same old version is a conflict. Where the page can be reloaded in between, the operation is recovered or its result is visible, and never done twice. | R14 | API tests that tell a replay from a new operation; UI tests, with a reload |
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
| AC16 | The accepted flows work in the running application at 1440, 1024, 375 and 320 px, in English and Polish, in both themes, and with the keyboard. They look as before, except for V1 to V5. | R18 | Comparison of the screens before and after |
| AC17 | The demo script and the documented walkthrough run without errors against the changed API in both deployments. | R10, R19 | Both setups |
| AC18 | The documents describe the code as it is, and their examples exist. No rule was removed or softened without the owner's decision. | R23 | Review |
| AC19 | The files of the front end in the monolith and in the web host of the services are the same. Only `config.json` differs. | R19 | Comparison of the files |
| AC20 | In both deployments: an address of a panel opened directly or reloaded shows that panel, sign-in returns to it, sign-out ends at the sign-in page, and an ended sign-in starts again by itself. An unknown address under `/api` is 404 and not the page. | R19 | Host tests; running application |
| AC21 | The front end has no condition on the deployment. | R19 | Review |
| AC22 | The same scenarios from sign-in to the result pass in both deployments: reserve and confirm, change dates, cancel, "Reserve again", a conflict, a room and a hotel changed, and a user without rights. Both ways to start are documented. | R19 | Running application, with the scenarios written down |

## Open questions

**Blocking:** none.

**Non-blocking**, for the solution design:

| Id | Question |
|---|---|
| Q1 | How does the backend recognise a replay, for how long, and does it work after a reload (R14)? Is the inbox that NEvo has usable for it? |
| Q2 | How is the version sent: in the body, or as `ETag` and `If-Match`? Does NEvo need something for it, or is the example enough? A public API in `src/` would be an owner decision. |
| Q3 | Which rules that the front end computes today should the backend answer, for example whether dates can be changed? The countdown needs some of them in the browser. |
| Q4 | What replaces the shared behaviour of `useHotelChange`, `useRoomChange` and `useReservationActions` without becoming a framework of its own (R9)? |
| Q5 | Can a stay be opened from a room without reloading the document with the installed Nevo UI? If not, this goes into the proposal (R16). |
| Q6 | Which of the stricter React rules are switched on? Booking has 35 violations of them today. |
| Q7 | How does the artifact reach the monolith, for `dotnet run`, for publishing and in CI, without Node in the .NET build? Which address does its Swagger UI get? |
| Q8 | Are the scenarios of AC22 run by hand, or by a tool? A tool would be a new package and a CI step, which the owner decides. |
