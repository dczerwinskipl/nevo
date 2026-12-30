# Screen data

## Available data

What the booking system in `examples/BookingSystem` can show and do today. It is an inventory, not a proposal for screens.

- **Seen** (no mark): read in the contract and its handler.
- **Conclusion:** follows from the code; nobody has decided or tested it.
- Paths are relative to `examples/BookingSystem`, and `NEvo.Booking.` is left out of project names.

### In short

- There is **no screen for the booking system**, only a Swagger UI on each host. The earlier Specification left a front end out on purpose
  ([D6](../../archive/update-example-app-to-real-business-case/overview.md)); this one adds it.
- Three things can be read: **rooms**, **free rooms in a period** and **reservations**, with a separate list of overdue ones. Twelve actions can
  be done.
- **Maintenance can be planned but never seen.** No endpoint returns it.
- A **hotel is only an id**, and a **reservation has no guest**.
- **No booking endpoint tells the signed-in user** who they are, what they may do or in which hotels.
- The API is the same in the monolith and in the services. The number of addresses, the delay and the failures differ.

### Who uses it, and their rights

Every right applies to certain hotels. The roles are the same in both setups (`Monolith/MonolithAuthorization.cs:35`,
`<Module>.Service/ServiceAuthorization.cs`).

| Right | Hotel manager | Reception | Maintenance planner |
| --- | --- | --- | --- |
| See rooms (`rooms.read`) | yes | yes | yes |
| Register, change, deactivate rooms (`rooms.manage`) | yes | no | no |
| See free rooms (`availability.read`) | yes | yes | yes |
| Plan, change, complete, cancel maintenance (`maintenance.manage`) | yes | no | yes |
| See reservations (`reservations.read`) | yes | yes | no |
| Reserve, change, confirm, cancel (`reservations.manage`) | yes | yes | no |

- One user can have different roles in different hotels, for example reception in A and manager in B.
- The role `iam-administrator` gives no business access. In the monolith the user `admin` has all six rights in every hotel, but from the start
  settings and not from that role (`Monolith/Properties/launchSettings.json`). In the services `admin` has none.
- Demo users (`demo/demo-data.mjs:36`): `maria` manager of A, `ewa` manager of B, `rafal` reception of A, `piotr` maintenance planner of A. **Nobody has
  two hotels or two roles**, and hotel B has no reception.

How a missing right shows:

| Situation | Answer |
| --- | --- |
| Not signed in, or the token has ended | 401 |
| The right is missing in every hotel | 403, "Permission 'reservations.read' is required." |
| The right exists, but not in the hotel of the new room or reservation | 403 |
| A list with the right in some hotels only | 200 with the rows of those hotels. Nothing says that others are left out |
| Changing a thing of another hotel, or one that may only be read | 404, the same as for a thing that does not exist |

### Signed-in user

| Data | Source | Notes |
| --- | --- | --- |
| User name | Claim `name` of the access token (`src/NEvo.Iam.Identity/Protocol/IamTokenEndpoints.cs`) | Not in the ID token. No first or last name |
| User name, e-mail, MFA | `GET /iam/me` of the identity host (`Identity.Api/OwnProfile.cs:19`) | Its permissions are those of the **identity host** (accounts, applications). The booking rights and hotels are not in it |

Signing in is ready: authorization code with PKCE at `https://localhost:7204`. An access token lasts 30 minutes. The IAM console does it in
`web/iam/admin/shared/session.ts`. A new application still has to be registered there: a client with its addresses, `TrustedRedirectUris` and
`AllowedOrigins` (`Identity.Api/appsettings.Development.json`).

### Hotels

A hotel is an id on rooms and reservations and the limit of a role. There is **no list of hotels and no name**. "Hotel A" and "Hotel B" exist only
in the demo script and the documentation; the API returns `00000000-0000-0000-0000-00000000000a`.

**Conclusion:** the only way to learn the hotels of a user is to collect the ids from their rooms. A hotel without rooms stays invisible.

### Rooms

`GET /api/rooms?hotelId&skip&take`, right `rooms.read` (`RoomManagement/RoomQueries.cs:14`)

| Data | Values |
| --- | --- |
| Name | 1 to 100 characters, for example "A 101". Spaces around it are kept. **Not unique**, not even within a hotel |
| Capacity | A whole number from 1, without an upper limit. The demo has 2 and 3. It does not limit a reservation |
| Status | `Active` or `Inactive`. An inactive room stays in the list for good |
| Room id, hotel id | GUIDs |

- Sorted by name as text, so "A 1000" comes before "A 101". 20 rows by default, at most 100; a larger `take` is cut without a message. `total` counts the rooms this
  user may see.
- Filter by hotel only: not by status, name or capacity. There is no request for a single room.
- Fresh at once.

### Free rooms in a period

`GET /api/availability/free-rooms?start&end&hotelId`, right `availability.read` (`Availability/FreeRoomQueries.cs:12`)

- Returns **only the room id and hotel id**. Name and capacity need the list of rooms, which all three roles may read, but it comes in
  pages of at most 100.
- A room is free when it is active and no valid hold, confirmed stay or planned maintenance has a day in common with the period.
- The end day is not included: 1 to 5 March is four nights, and the 5th is free for the next guest.
- Sorted by id, which means nothing to a person. No paging: all free rooms come at once.
- The end must be after the start (`period.invalid`). A past period and one of any length are accepted.
- It says that a room is free, never **why another one is not** or until when. There is no calendar of a room.
- Fresh at once in the monolith. In the services a new or deactivated room and the days given up arrive a moment later, after an outage up to
  minutes later.

### Reservations

`GET /api/reservations?hotelId&skip&take`, right `reservations.read` (`Reservations/ReservationQueries.cs:13`)

| Data | Values |
| --- | --- |
| Period | `start` and `end`, whole days, the end not included. No longest stay and no limit into the future |
| Room name | From RoomManagement. **Null when it does not answer** (services only); the room id is always there |
| Status | `Pending`, `Confirmed` or `Cancelled` |
| Confirm by | Date and time in UTC, only for `Pending`: 15 minutes after the reservation was made (setting `Reservations:TimeToConfirm`) |
| Proposed new period | Start, end and its own confirm-by time, or null. A `Pending` or a `Confirmed` reservation can have one |
| Reservation id, hotel id, room id | GUIDs. There is no short number to read out to a guest |

- Sorted by the start of the period, **oldest first, with past and cancelled ones included**. After some time of use the first page holds only old
  stays, and the current ones are further back.
- 20 rows by default, at most 100. Filter by hotel only: not by status, date, room or id. There is no request for a single reservation.
- **"Pending" does not end by itself.** After the 15 minutes the room is free for others, but the status stays `Pending` until someone cancels.
- `confirmBy` is for display. Only Availability knows whether the hold is still valid, and nothing in this list says so.

### Overdue reservations

`GET /api/reservations/overdue?hotelId&skip&take`, right `reservations.read` (`Reservations/ReservationQueries.cs:17`)

- The same rows, only those whose time to confirm is over: a `Pending` reservation or a proposed period. `total` is a ready count.
- A row does not say **which** of the two is overdue; it follows from comparing the times with the clock.
- In the services a row can still have a firm claim on the room when both answers to a confirmation were lost. Confirming first is always safe
  ([walkthrough](../../../docs/usage/example-app-walkthrough.md#what-reception-does-with-the-overdue-list)).

### What a user can do

Every action is a `POST` that answers `{}`: the new state has to be read again. The caller chooses the id of a new room, reservation or maintenance.

**Rooms** (`rooms.manage`, `RoomManagement/RoomCommands.cs`)

| Action | Input | Refusals | Can it be undone |
| --- | --- | --- | --- |
| Register, `/api/rooms` | hotel, name, capacity | `room.invalid-name`, `room.name-too-long`, `room.invalid-capacity`, `room.already-registered`, `room.missing-id` | Only by deactivating |
| Change, `/api/rooms/change` | name **and** capacity, always both | the first three, `room.inactive` | Yes, change again. The hotel cannot be changed |
| Deactivate, `/api/rooms/deactivate` | none | `room.inactive` | **No, it is final** |

Deactivating keeps existing reservations and maintenance, and the answer does not say that there are any.

**Reservations** (`reservations.manage`, `Reservations/ReservationCommands.cs`)

| Action | What happens | Refusals | Can it be undone |
| --- | --- | --- | --- |
| Reserve, `/api/reservations` | `Pending`; the room is held for 15 minutes | `period.invalid`, `reservation.period-not-in-future`, `room.not-available`, `room.unknown`, `reservation.already-made` | Yes, cancel |
| Confirm, `/confirm` | `Confirmed`. With a proposed period it **takes over that period and gives up the old days** | `hold.expired`, `reservation.cancelled` | Only by cancelling |
| Propose another period, `/change-period` | The status and the old period stay; the new days are held for 15 minutes. Replaces an earlier proposal | `period.invalid`, `reservation.period-not-in-future`, `room.not-available`, `reservation.cancelled` | Yes, withdraw |
| Withdraw the proposal, `/withdraw-change` | Only the proposal goes. Without one it succeeds and does nothing | `reservation.cancelled` | Propose again, if the days are still free |
| Cancel, `/cancel` | `Cancelled`, the days are free. Also for a confirmed or past stay | `reservation.cancelled` | **No, it is final** |

- **A stay cannot be extended, shortened or shifted by a few days.** The new period must have no day in common with the present one or with an
  earlier proposal, otherwise `room.not-available`. The way is to cancel and reserve again, and the room can be lost in between. This is decided (D16).
- The room of a reservation cannot be changed.
- The start must be after today, and today is counted in **UTC**. Between midnight and 1 or 2 a.m. in Poland the API still accepts the date that has just begun there.
- While a proposal exists, the original of a `Pending` reservation can be confirmed only after the proposal is withdrawn.

**Maintenance** (`maintenance.manage`, `Availability/MaintenanceCommands.cs`)

| Action | What happens | Refusals | Can it be undone |
| --- | --- | --- | --- |
| Plan, `/api/maintenance` | The room is blocked on these days | `room.not-available`, `period.invalid`, `maintenance.already-planned`, `maintenance.missing-id` | Yes, cancel |
| Change the period, `/change` | New days; they **may** overlap its own old ones | `room.not-available`, `period.invalid`, `maintenance.not-planned` | Yes, change again |
| Complete, `/complete` | Also before the planned end; the room is free at once | `maintenance.not-planned` | **No** |
| Cancel, `/cancel` | The room is free at once | `maintenance.not-planned` | **No** |

The last three need the id of the maintenance, and only whoever planned it knows that id. A past period is accepted. There is no field for a reason or a
description.

### Refusals and failures

One shape for all (`src/NEvo.Messaging.Web/RoutesExtensions.cs:131`): a problem document with `status`, `detail` and `nevoOutcome`, and for a refusal `nevoCode`.

| Status | Meaning | For the user |
| --- | --- | --- |
| 409 with a code from the tables above | The business says no | The code is stable, so it can have a text in each language. `detail` is an English sentence |
| 409 `concurrency-conflict` | Someone changed the same thing at the same moment. Nothing is stored | Look again and repeat. Two guests who take one room at once can get it even for different days |
| 403, 404 | See "Who uses it, and their rights" | |
| 500 | Something failed. In the services also: Availability does not answer, after up to about 10 seconds | Nothing tells "try again later" from a real error |

- **An old screen is not noticed.** The API returns no version. An action works on the present state, not on the one the user looks at: "Confirm" also
  confirms a proposal that a colleague added a minute ago.
- **Conclusion:** repeating "Reserve" with the same id is safe. If the first try was stored, the answer is `reservation.already-made`.
- **Conclusion:** a malformed date or a missing parameter gives 400 from ASP.NET, without `nevoCode`.
- Services with Availability down: reserving, proposing and confirming fail; cancelling, withdrawing and reading reservations work.

### Looks available, but is not

| What | Why |
| --- | --- |
| List of maintenance, its status or history | Stored in Availability, but no query returns it |
| Name of a hotel, list of hotels | Nothing stores them |
| Guest, number of guests, price, note | Not in the model. Guest accounts, rates, payments and check-in were left out on purpose (D4) |
| When a reservation was made, confirmed or cancelled, and by whom | Not stored. Reservations are not audited either |
| Who changed a room or maintenance | It is in the audit log, but no endpoint reads that log. `/iam/audit` of the monolith has only changes of access |
| Rights and hotels of the signed-in user | Only `GET /iam/access` of the monolith, which needs an administrator's right (`iam.access.read`). The services have nothing |
| Whether the hold of a reservation is still valid | Known to Availability only |
| Reservations of one room, occupancy, numbers for a dashboard | No filter and no summary. `total` of each list is the only count |
| Hold, confirm and release a claim; names of rooms by id | Messages between modules, without an endpoint for users; the `/dispatch` of the services answers a user with 403 |
| News without asking | No push of any kind. A screen has to read again |

### Where it runs

The UI is started and checked with the services only (U3, U6 in the [overview](overview.md#owner-decisions-2026-12-26)).

| Setup | Booking API for the browser |
| --- | --- |
| Monolith | One address, `http://localhost:7210` |
| Services | Three: rooms `:7211`, availability `:7212`, reservations `:7213` |

- **The booking hosts allow no other origin** (no CORS; only the identity host has it, `Identity.Api/IdentityHosting.cs:56`). A page on another address cannot
  call them as they are. It needs the same address, for example through a proxy, or a change of the hosts.
- **There is no Docker Compose and no image for the booking hosts.** The system starts through .NET Aspire (`AppHost/Program.cs`), which runs SQL Server, the mailbox
  and the IAM console as containers and the .NET hosts as processes.
- `examples/IamConsole/compose.yaml` is a working example of Compose here: identity host, console behind nginx and mailbox, with an exported development
  certificate. It has no booking hosts, and its accounts are different.
- What a Compose setup meets: the booking hosts need SQL Server (SQLite is used only in tests); the identity host creates its tables only in `Development`
  (`Identity.Api/Program.cs:16`); the first administrator of the monolith is set only in its launch profile; and every host must reach the
  identity host over trusted HTTPS under the same address as the browser.
- The demo script makes 4 users and 3 rooms in 2 hotels, and **no reservation and no maintenance**. The addresses of the hosts are fixed in it to the Aspire ports.

### Not known

- How many rooms, hotels and reservations a screen should be ready for. Nothing in the repository says it.
- How often the overdue cases happen. The documentation describes them, but there is no real use to learn from.

### How this was checked

- Contracts, handlers, domain models, permissions, settings and start-up code of the example, read on 2026-12-26 at commit `d6f24f58`.
- `tests/NEvo.Booking.Tests` against the real hosts over HTTP, on SQLite: monolith 84, services 142, domain and identity host 87, all passed.
  The tests that need SQL Server (trait `Category=SqlServer`: migrations and two users at the same moment) were not run.
- The application was **not** started with its containers, and nothing was looked at in a browser: there is no screen yet.

## Data on the screens

For every value and action on the [accepted screens](ux.md#screens-and-states): **there** (the API gives it), **another form** (it can be put together from what is there), **missing** (see
[Missing data](#missing-data)). Codes and rules of the sources are in [Available data](#available-data).

### Values

| Screen | Value | State | Source, or how it is made |
| --- | --- | --- | --- |
| All | User name | there | Claim `name` of the access token |
| All | Hotels of the user, places and actions they may use | **missing** (M1) | Three answers, one of each service. An answer that did not come is "unknown", not "no right" |
| All | Name of the hotel | **missing** (M2) | Without a name, or without an answer: the last 6 characters of the id |
| All | Number of waiting reservations | **missing** (M3) | `total` of the overdue list has only those whose time is over |
| Reservations | Number and shortest time in the name of the tab "Waiting" | **missing** (M3) | `total`, and the first row of the "waiting" order when its time still runs. Counted down on the screen |
| New reservation | First possible day | there | A rule: after today in UTC. The screen takes the later one of UTC and the local calendar |
| New reservation | Number of people | on the screen only | Not sent and not stored |
| New reservation | Free rooms with name and for how many people | another form | `free-rooms` gives ids; name, capacity and status from all pages of `/api/rooms` of the hotel. Both must answer |
| New reservation | "Too small" | another form | Capacity compared with the number of people |
| Reservations, summary, one reservation, room | Nights | another form | Days between `start` and `end` |
| New reservation | Summary: room, days, nights, for how many people | on the screen only | What was chosen in the first step. Nothing is sent before "Reserve room". How long the hold will be is not said, because the API does not give it (M6) |
| One reservation | Time left, until when | **missing** (M4), and **an estimate** | "Reserve room" answers `{}`, so `confirmBy` is read right afterwards, from the reservation itself (M4). When only this reading fails, the room is held and the screen says so without a time. `confirmBy` is compared with the clock of the computer. A wrong clock shows a wrong time; the answer to "Confirm" decides |
| Reservations | Rows of "Current", "Waiting", "Past and cancelled", by room and days, in the right order, with a total | **missing** (M3) | |
| Reservations | Room name | there | `roomName`; null when RoomManagement does not answer → "No name" |
| Reservations | State, overdue | another form | `status`, `confirmBy`, the proposal and the clock |
| Reservations | Rooms in the filter | there | All pages of `/api/rooms`, also inactive ones |
| One reservation | Everything about one reservation by its address | **missing** (M4) | The same fields as in the list |
| One reservation | For how many people the room is | another form | From `/api/rooms`. Left out when it does not answer |
| One reservation | Whether the room is still free after the time ran out | another form | The room is, or is not, in `free-rooms` for these days. "Not there" can mean another reservation, maintenance, a room out of use, or its own firm claim. The API does not say which, so the screen does not either, and offers "Try to confirm" |
| One reservation | Room out of use | there | `status` in `/api/rooms`. Not known when it does not answer |
| Change dates | Whether this room is free in the new days | another form | The same way |
| One reservation, Change dates | Nights that are taken, in the calendar | **missing** (M3) | The present period, a proposal whose time is not over, and the "current" reservations of the same room: confirmed ones, unconfirmed ones whose time still runs, and their proposals. Without the last part the calendar shows only the stay itself. Maintenance is in no read, so the check of the chosen days in `free-rooms` stays |
| Rooms | Name, for how many people, in use or not | there | `/api/rooms`, all pages; search and order are made on the screen |
| Rooms | Another room with the same name | another form | Compared with the list |
| Hotels | Hotels the user may manage | another form | The hotels of `hotels.manage` from M1 with the names of M2. A hotel of the rights without a name is a row too. With the right for all hotels: the whole list of M2 |
| Hotels | Number of rooms, those out of use included | there | `total` of `/api/rooms?hotelId`, one request for each row; needs `rooms.read` in that hotel, otherwise "Not known". It also decides whether "Delete hotel" can be used |
| Hotels | Another hotel with the same name | another form | Compared with the hotels the user sees |
| Panel of a room | Current reservations of the room with days, nights and state, and how many of them are unconfirmed | **missing** (M3, M5) | Needs `reservations.read` |

### Actions

The actions on reservations and rooms exist with the input they need, and none has to change (C1). The three actions on hotels are missing (M2).

| On the screen | Request | Refusals and what the screen does |
| --- | --- | --- |
| Reserve room, also pressed again after a failure | `POST /api/reservations`, id made by the screen and kept for the repetition | `room.not-available`, `room.unknown` → no longer free. `reservation.already-made` → success. `reservation.period-not-in-future` → error at the days. `concurrency-conflict`, 500 → "Try again" |
| Confirm reservation, Confirm new dates, Try to confirm | read, then `/confirm` | `hold.expired` → "Time ran out". `reservation.cancelled`, `concurrency-conflict` → changed by somebody. 500 → "Try again" |
| Cancel reservation | read, then `/cancel` | `reservation.cancelled` → shows "Cancelled" |
| Choosing a room, Choose another room | none | Nothing is held before "Reserve room" |
| Reserve again | `POST /api/reservations` with a new id, then `/cancel` of the old one | As "Reserve room". The second part can fail alone, and the screen says so |
| Choosing new dates | `GET /api/availability/free-rooms` for these days | 500, no answer → "It cannot be checked now", "Try again" |
| Hold new dates | read, then `/change-period` | `room.not-available`, `reservation.period-not-in-future`, 500 → above the button |
| Keep present dates | read, then `/withdraw-change` | `reservation.cancelled` → changed by somebody |
| Add room | `POST /api/rooms`, id made by the screen and kept for the repetition | `room.already-registered` → success. Name and capacity → at the field |
| Save changes of a room | `/api/rooms/change`, always both values | The same, and `room.inactive` → the list is read again |
| Take out of use | `/api/rooms/deactivate` | `room.inactive` → the list is read again |
| Save name, of a hotel without a name | **missing** (M2): add a hotel with the id from the rights | It has a name already → the list is read again; the same name counts as success. Name → at the field |
| Add hotel | **missing** (M2): the same action, with an id made by the screen and kept for the repetition | It exists already → success. Name → at the field |
| Save name, of a hotel with a name | **missing** (M2) | Name → at the field. 404 → "no longer in the list" |
| Delete hotel | **missing** (M2) | It has rooms → above the button. 404 → counts as done |

- After every action the state is read again (M4 for a reservation). A failure of this reading is not a failure of the action, and the screen says so.
- "Read, then" is needed because the API has no version of a reservation: the screen compares the present state with the one it shows. A change in the moment between the two is still possible and is
  accepted; no version is added (C1).
- `room.inactive` cannot come from "Reserve room" today: Availability knows such a room as not available. The screen treats it like "no longer free" all the same.

## Missing data

What the screens need and the API does not have. How it is delivered is decided in [Data and API](backend.md); here is only what is needed and what the user loses without it.

| # | Needed | For | Without it |
| --- | --- | --- | --- |
| **M1** | The hotels in which the signed-in user has rights, and which of `rooms.read`, `rooms.manage`, `availability.read`, `reservations.read`, `reservations.manage`, `hotels.manage` they have in each, or that a right applies to all hotels | Navigation, hotel menu, actions that are shown, "no access" (AC9, AC10) | The screen cannot tell "no right" from "nothing there". Guessing from 403 fails for lists, and a hotel without rooms stays invisible. **The application cannot be built without it** |
| **M2** | The hotels the user may see, with id and name; actions to add with a given id, rename and delete; different refusals for "has rooms", "exists already", empty and too long name | Top of the navigation, hotel menu, Hotels | The user sees a shortened id. Decided: hotels become data with a screen of their own ([M2](backend.md#m2-hotels)) |
| **M3** | Reservations of one hotel, selected by: state (current, waiting, past and cancelled), one room, days in common with a period, the proposed one included. Order: "current" the nearest arrival first; "waiting" running times before those that ran out, the shortest running time first, then the last one to run out; "past and cancelled" the latest first. The time of a proposal counts in place of the time of its reservation. With a `total` | The number and the shortest time at "Waiting", the number in the navigation, Reservations, the taken nights in the calendar, the panel of a room | AC3 and AC4 cannot be met: the list begins with the oldest stays, and the screen would have to read all of them, thousands, 100 at a time |
| **M4** | One reservation by its id, only for hotels with the right | The page of a reservation, reading before and after an action (the only source of `confirmBy` right after "Reserve room"), "Try again" | The screen has to search all pages before every action |
| **M5** | Number of current reservations of one room, and how many of them are unconfirmed | The panel of a room and the question before "Take out of use" (AC7) | Nothing new when M3 has the room, the state and a `total` |
| **M6** | How long a hold lasts | Nothing since the screens were designed again: there is no bar, and the summary names no number of minutes | **Not needed any more** |

- "Current" means not cancelled and departure after today; "waiting" means `Pending`, or with a proposal, whatever the days are. Which "today" is used at midnight is decided with the API; the screens
  accept UTC.
- M1, M3 and M4 exist in no form today. M2 becomes data of RoomManagement.
- **The amounts:** the lists of rooms are read whole. This is meant for up to a few hundred rooms in a hotel.

### Beyond the API

- The three services have to be reached through one address (C3).
- The demo data have no reservation and no user with two hotels. To see the screens as in the mock, they need reservations that are confirmed, waiting, with a proposed period, past and cancelled
  (AC16), and one user with rights in both hotels (AC9). Past stays will not be there, because the domain refuses them ([Data and API](backend.md#beyond-the-api)).
- A reservation that waits is only waiting for 15 minutes after the demo script. Afterwards it is shown as "Time ran out", which is a useful example too.
