# Data and API

## Gaps and decisions

Decided with the owner on 2026-12-26. The gaps M1 to M6 come from [Missing data](screen-data.md#missing-data) and were confirmed in the code at commit `460bce78`. **The API decided for M1 to M5 has been built
since.** The screens were then designed again, and every value and action on them was compared with that code on 2026-12-27: **they need no new or changed API.** "Found" below is what was there before.
Names of routes, fields and codes are not decided here; they follow in [Contracts](#contracts). Paths are relative to `examples/BookingSystem`, without `NEvo.Booking.`.

### In short

| # | Gap | Decision | Public API of the example |
| --- | --- | --- | --- |
| M1 | Rights and hotels of the user | **Build now:** each module answers for its own rights | New: 3 reads |
| M2 | Names of hotels | **Build now, larger than asked:** hotels become data of RoomManagement, with a screen | New: 1 read, 3 actions, 1 right |
| M3 | Reservations by state, room and days, also for the taken nights in the calendar | **Build now** as a new read | New: 1 read |
| M4 | One reservation by its id | **Build now** as a new read | New: 1 read |
| M5 | Reservations of a room, for its panel and "Take out of use" | **No read of its own**, M3 answers it | None |
| M6 | How long a hold lasts | **Not needed any more** | None |

- Nothing existing changes: the lists, the actions, their input, refusals and results stay as they are (C1).
- Nothing changes in `src/`. No new NuGet package.
- The screens got a place for hotels because of M2 ([UX](ux.md#hotels-1)).

### M1: rights and hotels of the user

**Found:** no booking endpoint tells it. `GET /iam/me` of the identity host knows only the permissions of that host (`Identity.Api/OwnProfile.cs`), and `GET /iam/access` of the monolith needs an
administrator. The data is there: `IAuthorizer.For(...).GetAccessAsync()` and `GetGrantsAsync()` give the grants of the caller with their hotels, in every role mode. `OwnProfile.cs` already uses them so.

**Decided:** RoomManagement, Availability and Reservations each get one read of the caller's own rights in that module. The screens put the three answers together.

- Cost: three small reads and their scenarios. No service learns the rights of another.
- Rejected: a list of roles in the settings of the UI, a second copy that can differ from the services; and no read at all, which gives up AC9 and AC10.
- The read needs no permission, only a sign-in. A user without rights gets an empty answer and not 403, because AC10 depends on the difference.
- A right can apply to **all** hotels (`ScopeConstraint.Unrestricted`), for example for `admin` in the monolith. The answer has to say so. The hotels themselves then come from the list of M2.
- When a service does not answer, its rights are **unknown**, which is not the same as missing. The screens have a state for it
  ([Rights that cannot be read](ux.md#rights-that-cannot-be-read)).

### M2: hotels

**Found:** a hotel is only an id on rooms and reservations and the limit of a role. Nothing stores a name.

**Decided by the owner:** a small CRUD, in the API **and on a screen**. This widens U2 and C1; it is U7 and U8 in the [overview](overview.md#owner-decisions-2026-12-26).

| | Rule |
| --- | --- |
| Where | RoomManagement, beside the rooms. No new service |
| What | An id and a name. Add, rename, delete, list |
| Who changes | A new right `hotels.manage`, given to the role `hotel-manager` and limited to its hotels, as `rooms.manage` is. No new role |
| Who sees the name | Everybody with `rooms.read` in that hotel |
| Add | With an id from the caller, as for a room. Refused when the hotel is in the list already |
| Delete | Only a hotel without rooms, otherwise refused |
| Refusals | One code each for: has rooms, exists already, empty name, too long name. Renaming or deleting a hotel that is not there, or not the caller's, is the same 404 |
| Rooms | Registering a room works as today, also for a hotel that is not in the list |

- Cost: an entity with a table and a migration, one read, three actions, a right in the service and in the role template of the monolith, scenarios in every mode, the demo script, a place on the screens.
- Rejected: names in the settings of the UI (cheapest, recommended first) and an API without a screen.

**What follows from these rules**

- **A manager can add only a hotel they already have rights in.** The rights of `maria` name the id of hotel A, so she can add and rename A. A hotel with a new id is refused for her. For a manager,
  "add" therefore means giving a name to a hotel from their rights that has none. Only a user with the right for all hotels can add one with a new id.
- **A new hotel gives nobody rights.** Roles are assigned in the settings of the three services, in the monolith in IAM. This stays so.
- *Assumption:* rooms out of use count as rooms. A room is never removed, so a hotel that ever had one cannot be deleted.
- **The number of rooms** on the screen needs no new API: it is `total` of `GET /api/rooms` for one hotel, one request for each row. That is enough for the few hotels of a manager.
- *Assumption:* whoever has `hotels.manage` in a hotel also has `rooms.read` there, as every role of the example does. With a role in IAM that breaks this, a hotel would look unnamed, and "Save name"
  would answer that it exists already.
- The right for all hotels exists only in the monolith, for `admin`, whose start settings name every right one by one ([Demo data and settings](#demo-data-and-settings)).
- A deleted hotel that is still in somebody's rights has no name again. Without a name, or when RoomManagement does not answer, the screens show a shortened id.

### M3, M4 and M5: reservations

**Found:** `GET /api/reservations` filters by hotel only and starts with the oldest stays (`Reservations/ReservationQueries.cs`). There is no read by id.

**Decided:** new reads, as many as the screens need. Two are enough:

1. **Reservations of one hotel** by state (current, waiting, past and cancelled), room and days, in the order of [Missing data](screen-data.md#missing-data), with a total.
2. **One reservation** by its id. Unknown and "in a hotel without the right" are the same 404, as for the actions.

- The two present lists stay untouched, also for the walkthrough and Swagger. Cost of that: three lists of reservations, whose purposes the documentation has to tell apart.
- **M5:** the panel of a room reads the current reservations of the room with the first read. `total` is their number. The unconfirmed ones are counted from the rows, because "waiting" also has past
  reservations and confirmed ones with a proposal.
- **The tab "Waiting"** takes its number from `total` and the shortest time from the first row of the first read, without filters. The number in the navigation is the same one.
- **The same room for the next nights** needs nothing: the reservation has the id of its room, and the free rooms have it or not.

**Taken nights in the calendar** (one reservation, "Change dates") are new since the screens were designed again. The first read answers them too: the current reservations of the same room.

| | Rule for the screen |
| --- | --- |
| Taken | The nights of confirmed reservations, of unconfirmed ones whose time still runs, and of proposals whose time still runs |
| Not taken | What ran out. The clock of the computer decides here, so it is an estimate |
| The reservation in the panel | Is among the rows and is told apart by its id |
| More than 100 rows | All pages are read. A room rarely has a second page |

- Cost: one more read when a reservation is opened. It needs the id of the room, so it runs beside the reading of the reservation when that was opened from a list, and after it when it was opened by its address.
  The panel does not wait for it. With RoomManagement down it takes about 2 seconds, like every read of reservations.
- **Not among them:** maintenance (U1), a stay that has ended, and the proposal of a reservation whose own stay has ended meanwhile. *Assumption:* this is good enough, because the calendar only helps to choose. The
  check of the chosen days in `free-rooms` stays and decides, and "Hold new dates" can still be refused.
- Rejected: a read of the taken nights in Availability. It would also know maintenance and the exact state of the holds, but it is new public API, and the owner left maintenance out (U1).

"Today" is the day in UTC, as in the domain (`Reservations.Domain/Period.cs`).

### M6: length of a hold

The owner left the choice to the design. **Left out, and no longer needed:** there is no bar any more, and the summary names no number of minutes. Until when a room is held is `confirmBy` of the reservation, after
"Reserve room". The length is not stored with a reservation: the API could give the present setting, but not the one with which an older hold was made.

### Beyond the API

| Subject | Decision | By |
| --- | --- | --- |
| Calendar for a stay (S4) | The example may depend on `react-aria-components` directly, in the version Nevo UI uses (1.23.0 today, already in `web/iam/package-lock.json`), and on `@internationalized/date` (3.12.4), whose days it works with. The versions move together with Nevo UI | Owner (C5) |
| Place of the UI code | An own project in `examples/BookingSystem/web`, checked by CI | Owner |
| One address for the browser (C3) | The container of the UI passes requests on by their path. The paths of the modules do not overlap, so the hosts need no CORS and do not change. `/api/messages` is not passed on. A path belongs to one module only, also a new one for hotels | *Assumption* |
| User with two hotels (AC9) | One more demo user with **different** roles in A and B, so that the change of the hotel also changes the places. Added to the settings of the three services and to the demo script | *Assumption* |
| Trying out "Hotels" (U7) | The same user is also manager of a **third hotel without a name and without rooms**. After the script A and B have names and rooms, so without it nobody could give a name or delete a hotel | *Assumption* |
| Demo hotels | The script adds "Hotel A" as `maria` and "Hotel B" as `ewa`. Run again, it leaves a name that somebody changed | Follows from M2 |
| Past stays in the demo data | **None.** The domain accepts only a first day after today, and the script works through the API. AC16 asks for coming ones only. "Past and cancelled" starts with cancelled ones; the tests check past ones by moving their clock | *Assumption* |

## Contracts

Nine new endpoints, **built and tested** in the Tasks `own-rights-api`, `hotels-api` and `reservation-reads-api`. The screens that were designed again change none of them, only who uses them. Their code belongs to
the example; `src/` stays as it is, so there is no public NEvo API and no `api-draft.md`.

| # | Request | Message | Right | Screens |
| --- | --- | --- | --- | --- |
| R1 | `GET /api/rooms/my-rights` | `GetMyRoomRights` | signed in | All: navigation, choice of the hotel, actions, "no access"; rows of Hotels |
| R2 | `GET /api/availability/my-rights` | `GetMyAvailabilityRights` | signed in | All |
| R3 | `GET /api/reservations/my-rights` | `GetMyReservationRights` | signed in | All |
| R4 | `GET /api/hotels` | `GetHotels` | `rooms.read` | All: name of the hotel; Hotels |
| R5 | `GET /api/reservations/find` | `FindReservations` | `reservations.read` | Reservations: the three tabs, number and time at "Waiting"; the number in the navigation; one reservation and "Change dates": taken nights; panel of a room |
| R6 | `GET /api/reservations/{reservationId}` | `GetReservation` | `reservations.read` | One reservation, also right after "Reserve room"; before and after every action on a reservation |
| A1 | `POST /api/hotels` | `AddHotel` | `hotels.manage` | Hotels: "Save name" of a hotel without a name, "Add hotel" |
| A2 | `POST /api/hotels/rename` | `RenameHotel` | `hotels.manage` | Hotels: "Save name" of a hotel with a name |
| A3 | `POST /api/hotels/delete` | `DeleteHotel` | `hotels.manage` | Hotels: "Delete hotel" |

The rest of the screens uses endpoints that exist ([Data on the screens](screen-data.md#data-on-the-screens)). The addresses and answers are the same in the monolith and in the services (C4). Days are
`yyyy-MM-dd`, the end not included. Ids are GUIDs. An action answers `{}`.

### R1 to R3: rights of the caller

```json
{ "rights": [
  { "permission": "rooms.read",    "allHotels": false, "hotels": ["00000000-0000-0000-0000-00000000000a", "00000000-0000-0000-0000-00000000000b"] },
  { "permission": "hotels.manage", "allHotels": false, "hotels": ["00000000-0000-0000-0000-00000000000b"] }
] }
```

- One entry for each permission of the module that the caller has somewhere; several roles are put together. No permission: `{ "rights": [] }`, never 403.
- `allHotels: true` has an empty `hotels`; the hotels then come from R4.
- The screens ignore permissions they do not know, such as `maintenance.manage`.
- Each module has its own message and types, as each has its own `HotelScope` and refusals. A common project for about 20 lines would tie the modules together.
- These messages have no parameter and therefore cannot use `MapQueryEndpoint`: it would ask for the id and time of the message in the address and answer 400. The route is a `MapGet` that dispatches the
  message. The translation of errors in `NEvo.Messaging.Web` is internal, so a failure is thrown and becomes 500, as in `OwnProfile.cs`.

### R4: hotels

`GET /api/hotels?skip=0&take=20` → `{ "items": [{ "hotelId": "…", "name": "Hotel A" }], "total": 1 }`

- The hotels of the list in which the caller has `rooms.read`, by name, then id. At most 100 at once, `total` counts the same hotels, as for rooms. The screens read all pages.
- A hotel from R1 to R3 that is not in the answer has no name. The answer does not say that; the screen compares.

### R5: reservations for a place on the screen

`GET /api/reservations/find?hotelId=…&view=Waiting&roomId=…&start=…&end=…&skip=0&take=20`

| Parameter | |
| --- | --- |
| `hotelId` | Required |
| `view` | Required: `Current`, `Waiting` or `Past`, **with the capital letter**, as `status` has it |
| `roomId` | Optional |
| `start`, `end` | Optional, only together. Reservations with at least one night in the period, of their own or the proposed period |
| `skip`, `take` | 20 by default, at most 100 |

| `view` | Which | Order |
| --- | --- | --- |
| `Current` | Not cancelled, and `end` after today | `start`, the nearest first |
| `Waiting` | `Pending`, or with a proposal, whatever the days are | Running times first, the shortest first; then those that ran out, the last one first |
| `Past` | Cancelled, or `end` today or earlier | `start`, the latest first |

- The answer is the page that `GET /api/reservations` gives: the same row, the same `total`. Equal places are ordered by id.
- The time that counts in `Waiting` is `proposal.confirmBy` when there is a proposal, otherwise `confirmBy`.
- "Today" is the day in UTC, and `today` and `now` are read once for a request.
- A past reservation nobody confirmed is in `Past` and in `Waiting`; ux.md wants it so.
- The three uses:

| For | Request | The screen takes |
| --- | --- | --- |
| The tabs of Reservations | `take=50`, with the filters; "Show more" with `skip` | The rows and `total`. It drops a row it already has, because the list can move between two pages |
| "Waiting 3 · 4:12" and the number in the navigation | `view=Waiting&take=1`, never with filters | `total`, and the time of the first row when it still runs |
| Panel of a room, taken nights | `view=Current&roomId=…&take=100`, all pages | The rows, `total` and the rows with `status` `Pending`; for the calendar the nights of [Gaps and decisions](#m3-m4-and-m5-reservations) |

- The two present lists stay. The documentation says what each is for: this one for screens, the plain list and the overdue one for the walkthrough.

### R6: one reservation

`GET /api/reservations/{reservationId}` → one row, without a page around it. 404 when there is none, or it is in a hotel without the right. An address whose last part is not a GUID is also 404.

### A1 to A3: hotels

| Action | Body | Refusals (409) |
| --- | --- | --- |
| Add | `{ "hotelId": "…", "name": "Hotel A" }` | `hotel.already-added`, `hotel.missing-id`, `hotel.invalid-name`, `hotel.name-too-long` |
| Rename | `{ "hotelId": "…", "name": "Hotel Baltic" }` | `hotel.invalid-name`, `hotel.name-too-long` |
| Delete | `{ "hotelId": "…" }` | `hotel.has-rooms` |

- A name has 1 to 100 characters and is not only spaces, as for a room. It is not unique. The server keeps the spaces at the ends; the screen cuts them off.
- "Has rooms" counts those out of use too.
- `hotel.already-added` is checked first. The screen then reads R4: the same name counts as success.
- **Registering a room does not look at the list of hotels** (C1). When somebody registers a room at the moment another person deletes the hotel, the room stays in a hotel without a name. This is allowed.

### Demo data and settings

| What | Change |
| --- | --- |
| Role `hotel-manager` | Gets `hotels.manage` in the service RoomManagement and in the role template of the monolith |
| Start settings of the monolith | `hotels.manage` is **needed** among the rights of `admin` (`Iam__Bootstrap__Grants__6`). Without it `admin` may no longer give anybody the role `hotel-manager`, because nobody can hand on a right they do not have. An existing `booking-iam.db` does not take over the change: delete the file and run the demo script again |
| New user `anna` | `reception` in A, `hotel-manager` in B and in a third hotel `00000000-0000-0000-0000-00000000000c`, which gets no name and no rooms |
| Demo script | Names A (`maria`) and B (`ewa`); `hotel.already-added` is fine. Reservations in the coming weeks as `rafal`: one waiting, one confirmed, one confirmed with a proposal, one cancelled. It asks R5 first and makes only what is missing, so a second run gives a new waiting one when the time of the first ran out |

## Errors and permissions

### What a screen gets

| Answer | When | Screen |
| --- | --- | --- |
| 200 | | |
| Any failure of R5 for the taken nights or in the panel of a room | | Only this part is missing: no hatched nights, or "It is not known whether the room has reservations". Everything else can be used |
| 400, without `nevoCode` | A missing or malformed parameter, also an unknown `view` | An error of the screen; as "failed" |
| 401 | Not signed in, or the token ended | Signs in again and comes back to the address |
| 403 | R4 to R6: the right is missing in every hotel. A1: missing in this hotel. A2, A3: missing everywhere | "You no longer have access to this" |
| 404 | R6, A2, A3: not there, or in a hotel without the right | R6: "This reservation is not here". A2: "no longer in the list". A3: counts as done |
| 409 with a code | The refusals above; `period.invalid` for R5 with one day only or with an end that is not after the start | By the code |
| 409 `concurrency-conflict` | A hotel was renamed or deleted at the same moment | As in Rooms: the list is read again |
| 500 | Something failed, also when Availability does not answer an action (about 10 seconds) | "Failed", "Try again" |
| 502, 504, **not JSON** | The service itself is down. This answer comes from the web server of the UI, at once | The same as 500. The screens must not expect a problem document |

- Two people adding the same hotel at the same moment: one of them can get 500, as with rooms. "Try again" then answers `hotel.already-added`.
- With RoomManagement down, each read of reservations takes about 2.2 seconds, because it waits for the names of rooms. An action with a read before and after it is about 4.5 seconds slower. The line
  "This is taking longer than usual" covers it; nothing is changed for it.

### Rights

| Right | Role | New |
| --- | --- | --- |
| `hotels.manage`, limited to hotels | `hotel-manager` | yes |
| `rooms.read`, `reservations.read` | as today | no |

- R1 to R3 need a sign-in and no permission. They tell only about the caller; nobody can ask about somebody else.
- Every list and every single row is limited to the hotels of the caller by the authorized query (C2), as today.
- A1 is checked against the hotel in the command, before the handler, as `RegisterRoom` is.
- **For findings F11 and F12 of the review:** while the rights to reservations are unknown, `piotr` sees free rooms, and "Reserve room" answers 502 when the service is down and 403 when it is back. A user with
  `allHotels` and an empty or missing answer of R4 has no chosen hotel, so R5 cannot be asked. [UX](ux.md#the-whole-application) says what the screens show then.

## Persistence

| Module | Change |
| --- | --- |
| RoomManagement | Table `rooms.Hotels`: `Id` (key, given by the caller), `Name` (100), `Version` (concurrency). One new migration `Hotels` that only adds the table. No reference between `Rooms` and `Hotels` |
| Reservations, Availability | None |

- Nothing is filled in for existing databases: their hotels have no name until somebody gives one.
- The three actions are in the audit log like those of rooms: `hotel.added`, `hotel.renamed`, `hotel.deleted`.
- `Current` and `Past` are filtered, sorted and paged in the database. `Waiting` reads the open reservations of the hotel and sorts them in memory, as the overdue list does. *Assumption:* a hotel has few open
  ones, because reception cancels what ran out.
- There is no new index. `HotelId` has one, which is enough for thousands of reservations in a hotel (*assumption,* not measured).

## Starting it

### The UI

- An own project in `examples/BookingSystem/web` (owner's decision): React, the same package versions as `web/iam`, Nevo UI and the HTTP client from `web/iam/vendor`, and in addition `react-aria-components`
  1.23.0 and `@internationalized/date` 3.12.4, both in the version Nevo UI has.
- Structure of `development.react-code`, with an own copy of the test for the directions between the features. Sign-in, configuration, languages, theme and page frame are copied from `web/iam` and adapted;
  `web/iam` itself does not change. The look is that of Nevo UI (C5).
- `config.json` next to the page gives the address of the identity host and the client id, as in the console. All requests to the booking system go to the own address, `/api/…`.
- Until a screen is connected, its data come from `made-up.ts` in the shape of the contracts above. The endpoints exist, so nothing has to wait for them.
- A new client `booking` in the settings of the identity host, with `/callback` and `/signed-out` under `http://localhost:7209`, and this address in `TrustedRedirectUris` and `AllowedOrigins`.
- CI (approved with the project): types, tests and build of the UI, and its image with `nginx -t`, in the job `web`.

### Panels and addresses

New since the screens were designed again. The frame that is built has pages in place of panels, so it changes first.

| Feature | Operations |
| --- | --- |
| `reservations` | `list`, `reserve` (choose a room, summary), `details` (state, confirm, cancel, reserve again), `change-dates`, `calendar` (knows nothing about rooms or reservations) |
| `rooms` | `list`, `edit` (add, change, take out of use) |
| `hotels` | `list`, `edit` (name, add, delete) |
| `shared` | The page with a list and a panel; the actions at the bottom of a panel with their question and the double click; the panel by its address |

- **The feature `new-stay` goes**, with its page and the page of a reservation. Reserving is an operation of `reservations`: it ends in the panel of a reservation and changes the same list.
- The panel of a room takes its reservations from the read model of `reservations` and opens one by its address, so there is no new direction between features.

| Address | Shows |
| --- | --- |
| `/reservations`, `/rooms`, `/hotels` | The list. Tab, filters and search are parameters and stay when a panel opens |
| `/reservations/new`, `/reservations/new/summary` | The two steps. Days, people and the chosen room are parameters, so "Choose another room" finds the same days |
| `/reservations/{id}`, `/reservations/{id}/dates` | One reservation, "Change dates" |
| `/rooms/new`, `/rooms/{id}`, `/hotels/new`, `/hotels/{id}` | The panel of a room, of a hotel |

- **The address decides which panel is open.** The list is one route, a panel is a route inside it, so the list keeps its rows and its position. A click changes the address, and the panel of Nevo UI follows it.
- Back and Close of Nevo UI change the address afterwards. Nevo UI does not say from outside which step is shown. So every step has a small wrapper: it goes on or back when the address does, and a
  `useSecondaryLeaveGuard` notes that the user is leaving. That a step appears is no sign for it, because on a phone the former step is still there for the time of the transition.
- After "Reserve room" the address of the reservation **replaces** that of the summary, so the browser does not go back to a summary that is already reserved. It goes to the choice of a room.
- `browserHistory` of `AppWorkspaceProvider` stays off: it adds entries of its own with the same address.

### Docker Compose

```mermaid
flowchart LR
  B[Browser] -->|"localhost:7209"| UI["ui (nginx)"]
  B -->|"https localhost:7204"| ID
  UI -->|"/api/rooms, /api/hotels"| R
  UI -->|"/api/availability, /api/maintenance"| A
  UI -->|"/api/reservations"| V
  subgraph N["one network: localhost is the same for all four"]
    ID[identity]
    R[rooms]
    A[availability]
    V[reservations]
  end
  N --> SQL[(sql)]
  ID --> M[mail]
```

- **One network for the four .NET hosts** (`network_mode: service:network`, with a small container that only holds the network and the ports). The identity host has to have the same address,
  `https://localhost:7204`, for the browser and for the services. So the settings files, the tokens and the demo script work without a change.
- **Certificate:** the development certificate as PEM, for the identity host as its certificate and for all four in `SSL_CERT_FILE`, so that they trust it.
- **Ports,** on `127.0.0.1` only: 7209 UI, 7204 identity, 7208 mailbox, 7211 to 7213 services for the script and Swagger. They are those of Aspire, so only one of the two can run.
- **The UI passes on** only the paths in the picture; every other `/api/…` is 404, also `/api/messages`. It looks up the address again for each request, so a service can be stopped and started, and waits
  up to 20 seconds, longer than the 10 of an action.
- **Databases:** one SQL Server with a volume. The connection strings of the three services need `Persist Security Info=True`: without it they cannot create their database in an empty server and stop at the
  start. With Aspire this does not show, because Aspire creates the databases.
- **Secrets:** a script (`demo/prepare-compose.mjs`) exports the certificate and writes `.env` with random passwords and client secrets, once. Both are ignored by Git. A new `.env` needs an empty volume.
- **Health:** every container has a check. The .NET image has neither `curl` nor `wget`; `bash` and `openssl` are there.
- The hosts run as `Development`, because the settings with the roles and the creation of the identity tables depend on it. This is not a setup for production.

### Documentation

`development.booking-frontend` (features, addresses, panels), `README.md` of the example, `development.local-setup` (Compose, `anna`, hotels, deleting `booking-iam.db`), `guides.example-app-walkthrough` (screens, hotels, what each list is for) and
`development.testing`.

## Verification

| What | How |
| --- | --- |
| R1 to R3 | One scenario in every mode for `my-rights` of each module: one role, two roles in two hotels put together, no role gives an empty list, no token gives 401; all hotels with `admin` of the monolith |
| R4, A1 to A3 | Scenarios in every mode: name, rename, delete, name again; every refusal; another hotel is 403 for adding and 404 for the others; a hotel with a room out of use cannot be deleted; reception sees the name; the audit log |
| R5 | Scenarios in every mode with a moved clock: which rows each view has and their order, a proposal in place of its reservation, room and days, the proposed period included, pages and `total`, another hotel, `period.invalid`, 400 |
| R6 | In every mode: own, foreign and unknown reservation; no name when RoomManagement is down |
| Domain | Unit tests of `Hotel` |
| SQL Server | R5 and the migration (`Category=SqlServer`) |
| Existing tests | Four compare the exact list of tables or migrations and get the new one: `MonolithHostTests`, `ServiceHostTests`, `MonolithSqlServerTests`, `ServicesSqlServerTests`. All others stay as they are (AC17) |
| Panels | Tests of the address and the panel: open, another row, next step, Back and Close of the panel, back and forward of the browser, an address opened directly at both steps, from one panel to another ("Reserve the next nights", after "Reserve room"); in a browser at 1280 and 390 px |
| UI | Unit tests of the rules (states of a reservation, places by rights, nights that are taken) and of the hooks with refusals and lost answers; the examples of [UX](ux.md#examples-to-check-the-result) in the running Compose setup; the check of `development.ui-design` for AC14 |
| Compose | From an empty volume: all containers healthy, the demo script twice, one service stopped and started again (AC11, AC15, AC16) |

### What was tried

On 2026-12-26 in a throwaway copy of commit `0b0d3e70`, which is not part of the change:

- R3 to R6 and A1 to A3 in simple form, over HTTP in the monolith and in the services with both role modes, on SQLite; R5 and R6 also on SQL Server. All passed. R1 and R2 were not written; they are the same
  code as R3.
- All tests of `NEvo.Booking.Tests` there: 341 passed, and the four named above failed for the reason given there.
- Docker Compose with the four hosts, SQL Server, the mailbox and nginx, without a UI: the present demo script ran unchanged; reserving, stopping and starting a service, and a restart with the data kept worked. The
  times in this document were measured there.
- The packages of the UI install from `examples/BookingSystem/web`, with one version of `react-aria-components`.
- **Not tried there:** a UI in a browser, signing in with the client `booking`, the health checks, another operating system than Windows with Docker Desktop.

On 2026-12-27:

- Panels and addresses as described above, in a small page with the packed Nevo UI and the router of the UI, in Edge at 1280 and 390 px: every case of the row "Panels" worked, and the list was never built again.
- 224 tests of the built endpoints passed (reservations, hotels, authorization, services).
