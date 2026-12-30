---
id: spec.ui-for-booking-system-example
type: change
title: "UI for booking system example"
status: draft
change: ui-for-booking-system-example
---

# UI for booking system example

## Context

`examples/BookingSystem` is a hotel booking system that shows NEvo as a monolith and as three services. It has an HTTP API, a Swagger UI and a
walkthrough with `curl`, and no screens: the earlier Specification left them out on purpose
([D6](../../archive/update-example-app-to-real-business-case/overview.md)). It starts only through .NET Aspire.

Somebody who wants to see what the example does has to copy tokens and GUIDs between commands. [Screen data](screen-data.md) lists what the API can
show and do today, and [UX](ux.md) who uses the screens and how.

## Goal

A developer who gets to know NEvo starts the booking system with Docker Compose, signs in as reception or as a hotel manager, and does the work of
a hotel in an ordinary application: finds a free room, reserves and confirms it, changes or cancels a stay, and manages the rooms.

### Owner decisions (2026-12-26)

| # | Decision |
| --- | --- |
| U1 | The screens are for **reception** and the **hotel manager**. The maintenance planner comes later |
| U2 | The API of the example may get **small reads and filters** that the screens need, in `examples/BookingSystem`. Business rules, the domain model and the packages in `src/` do not change |
| U3 | Docker Compose starts the **microservices** only |
| U4 | The user is a developer in the role of reception. The screens speak the language of a hotel, and show delays and failures the way reception would meet them. Technical explanations stay in the documentation |
| U5 | Reception confirms **in the same conversation** in which it reserves. The list of waiting reservations is for conversations that were interrupted |
| U6 | The UI runs only in the new Compose setup. Aspire stays as it is, without the UI |
| U7 | **Hotels become data**, an exception to U2: RoomManagement stores an id and a name, and the UI has a place to add, rename and delete hotels. A hotel with rooms cannot be deleted. Registering a room does not check the hotel, as today |
| U8 | A hotel manager manages the hotels in which they have rights, with a new right `hotels.manage`. There is no new role |

U7 and U8 were decided with the [data and API](backend.md#gaps-and-decisions), after the screens had been accepted.

U1 to U6 replace D6 of the earlier Specification. Its other decisions stay, above all D9, D12, D16 and D17 about reservations.

### In scope

- Reception and manager: free rooms in a period, reserve, confirm, propose another period, withdraw it, cancel, find a reservation, see what waits for a
  confirmation or is overdue.
- Manager: list, register, change and deactivate rooms; add, rename and delete hotels (U7).
- Sign-in and sign-out at the existing identity host.
- Reads the screens need and the API does not have ([Decisions and information](ux.md#decisions-and-information)).
- Docker Compose with the UI, the three services, the identity host, the database and the mailbox, and demo data to start with.
- Documentation: how to start it, and what to try.

## Non-goals

- Maintenance: planning it, and showing it. A room in maintenance is only "not free".
- Guests, prices, payments, check-in and check-out, notes. The domain has none of them (D4).
- Extending, shortening or shifting a stay in one step. The rule D16 stays; the UI explains it.
- Reserving for today. The domain takes a stay from tomorrow on.
- Managing accounts and roles. The IAM console does the accounts, and the settings of the services have the roles. A new hotel therefore gives nobody rights by itself.
- The monolith in Compose, and the UI in Aspire (U3, U6).
- Showing what happens between the services: which one answered, waiting events, traces (U4).
- Dashboards, statistics, export, notifications without asking.
- Screens for guests.
- A deployment for production.

## Constraints

- **C1** Only reads are added to the API, and the actions on hotels (U7). An existing action keeps its input, refusals and result (U2).
- **C2** A read shows only the hotels in which the user has the right, as the lists do today.
- **C3** The browser reaches the three services through **one address**. They have no CORS today; how it is done is decided with the API.
- **C4** The same screens must not know whether a monolith or services answer, although only the services are started and checked here. This keeps U6 a
  small change later.
- **C5** Nevo UI and the rules of `development.ui-design`. English and Polish. No other component library and no new npm or NuGet package without the owner's
  approval.
- **C6** Refusals are recognized by their code, never by the English sentence.
- **C7** The ports of Compose are open to this computer only. The passwords are for the demo and no secret is committed.
- **C8** Aspire, the walkthrough, the tests and `examples/IamConsole` keep working. The files they share with Compose stay compatible.

## Affected Areas

| Area | Impact |
| --- | --- |
| `examples/BookingSystem` | The UI, its container images, a Compose file, small reads in the modules, and hotels in RoomManagement with a table and a migration |
| `NEvo.Booking.Identity.Api` | One more client with its addresses in the settings |
| `examples/BookingSystem/demo` | Names of the hotels, a user with rights in both; reservations in different states; addresses of the Compose setup |
| `tests/NEvo.Booking.Tests` | Scenarios of the new reads and of the actions on hotels, in every mode |
| `docs/` | `development.local-setup`, `guides.example-app-walkthrough`, `README.md` of the example |
| `web/iam` | No change. The UI is an own project in `examples/BookingSystem/web`; it takes the packed Nevo UI from here and copies small parts |
| `.github/workflows/dotnet.yml` | The job `web` also checks the new UI |

## Acceptance Criteria & Verification

**The work of the hotel**

- **AC1** Reception of hotel A finds a free room for given days, reserves it and confirms it without typing or copying an id. The reservation is then shown as
  confirmed.
- **AC2** After reserving, the user sees until when the room is held and what happens then. When the time is over, the screen says that the room is no longer
  held and what to do, without a reload.
- **AC3** An interrupted reservation can be found again and confirmed or cancelled. The overdue ones are told apart from those that still have time.
- **AC4** Reception finds the reservation a caller asks about by the room and the days, also when there are several hundred past and cancelled ones.
- **AC5** Proposing another period shows both periods, and that the old one stays valid until the new one is confirmed. Before the user confirms, the screen says
  which days are taken over and which are given up.
- **AC6** Days that share a day with the present stay cannot be chosen by mistake: the screen says why and names the other ways.
- **AC7** Cancelling a reservation and deactivating a room say that they are final, and for what, before they are done. Deactivating also says whether
  the room has coming reservations.
- **AC8** A manager registers and changes a room; a refused name or capacity is explained next to the field, and nothing typed is lost.
- **AC19** A manager gives a name to a hotel of their own and changes it, and the new name is then shown everywhere. Deleting a hotel that has rooms is refused with the
  reason. A manager cannot change a hotel in which they have no rights.

**Rights**

- **AC9** Reception does not see actions on rooms. A user with rights in several hotels always sees which hotel they work in, by name.
- **AC10** A user without any right for these screens, for example `admin`, is told so and can sign out. No empty list is shown in place of a missing right.

**Between services**

- **AC11** With Availability stopped: reserving, confirming and proposing end with a message that says what was not done and that it can be tried again;
  cancelling works. With RoomManagement stopped the reservations are still shown, and a missing room name is said.
- **AC12** Trying "Reserve" again after a failure never makes a second reservation.
- **AC13** Someone else takes the room, or changes the same reservation, between looking and acting: the user learns what happened and sees the present state.

**Look**

- **AC14** Every screen passes the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish, in the light and the dark theme.

**Starting it**

- **AC15** On a computer with Docker, the development certificate and Node 24, the documented commands start everything from a clean checkout, and every
  container becomes healthy.
- **AC16** After the demo data script there are rooms in two hotels and coming reservations that are waiting, confirmed and with a proposed period. The script can
  be run again.
- **AC17** `dotnet test` and the Aspire start in both setups work as before.
- **AC18** A person who does not know the example goes through AC1 with only the README, in the running application.
