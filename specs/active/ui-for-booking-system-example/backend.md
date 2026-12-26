# Data and API

## Gaps and decisions

Decided with the owner on 2026-12-26. The gaps M1 to M6 come from [Missing data](screen-data.md#missing-data) and were confirmed in the code at commit `460bce78`; the code of the
example has not changed since. The place "Hotels" and the unknown rights were compared again after the screens had been accepted: they need no API beyond the one decided here. Names of routes, fields and
codes are not decided here; they follow in [Contracts](#contracts). Paths are relative to `examples/BookingSystem`, without `NEvo.Booking.`.

### In short

| # | Gap | Decision | Public API of the example |
| --- | --- | --- | --- |
| M1 | Rights and hotels of the user | **Build now:** each module answers for its own rights | New: 3 reads |
| M2 | Names of hotels | **Build now, larger than asked:** hotels become data of RoomManagement, with a screen | New: 1 read, 3 actions, 1 right |
| M3 | Reservations by state, room and days | **Build now** as a new read | New: 1 read |
| M4 | One reservation by its id | **Build now** as a new read | New: 1 read |
| M5 | Reservations of a room, for "Take out of use" | **No read of its own**, M3 answers it | None |
| M6 | How long a hold lasts | **Leave it out** | None |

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
- *Assumption:* whoever has `hotels.manage` in a hotel also has `rooms.read` there, as every role of the example does. With a role in IAM that breaks this, a hotel would look unnamed, and "Give a name"
  would answer that it exists already.
- The right for all hotels exists only in the monolith, for `admin`, and its start settings name every right one by one. `hotels.manage` is not among them until it is added.
- A deleted hotel that is still in somebody's rights has no name again. Without a name, or when RoomManagement does not answer, the screens show a shortened id.

### M3, M4 and M5: reservations

**Found:** `GET /api/reservations` filters by hotel only and starts with the oldest stays (`Reservations/ReservationQueries.cs`). There is no read by id.

**Decided:** new reads, as many as the screens need. Two are enough:

1. **Reservations of one hotel** by state (current, waiting, past and cancelled), room and days, in the order of [Missing data](screen-data.md#missing-data), with a total.
2. **One reservation** by its id. Unknown and "in a hotel without the right" are the same 404, as for the actions.

- The two present lists stay untouched, also for the walkthrough and Swagger. Cost of that: three lists of reservations, whose purposes the documentation has to tell apart.
- **M5:** the dialog reads the current reservations of the room with the first read. `total` is their number. The unconfirmed ones are counted from the rows, because "waiting" also has past
  reservations and confirmed ones with a proposal.
- "Today" is the day in UTC, as in the domain (`Reservations.Domain/Period.cs`).
- *For the design:* the order of "waiting" compares times to confirm. As far as known, EF Core cannot sort a `DateTimeOffset` on SQLite, on which most tests run; this was not tried here. The overdue list
  already reads the open reservations and applies the rule in memory, which also suits "waiting". "Past and cancelled" grows for good and has to be paged in the database.
- *For the design:* every read of reservations asks RoomManagement for names and waits up to 2 seconds for them (`Reservations.Service/Program.cs`). The screens read before and after an action, so with
  a RoomManagement that hangs an action can take up to about 4 seconds longer.

### M6: length of a hold

The owner left the choice to the design. **Left out:** the bar assumes 15 minutes, the default of `Reservations:TimeToConfirm`. With another setting only the length of the bar is wrong, never the time
shown. The length is not stored with a reservation: the API could give the present setting, but not the one with which an older hold was made.

### Beyond the API

| Subject | Decision | By |
| --- | --- | --- |
| Calendar for a stay (S4) | The example may depend on `react-aria-components` directly, in the version Nevo UI uses (1.23.0 today, already in `web/iam/package-lock.json`). The two versions move together | Owner (C5) |
| One address for the browser (C3) | The container of the UI passes requests on by their path. The paths of the modules do not overlap, so the hosts need no CORS and do not change. `/api/messages` is not passed on. A path belongs to one module only, also a new one for hotels | *Assumption* |
| User with two hotels (AC9) | One more demo user with **different** roles in A and B, so that the change of the hotel also changes the places. Added to the settings of the three services and to the demo script | *Assumption* |
| Trying out "Hotels" (U7) | The same user is also manager of a **third hotel without a name and without rooms**. After the script A and B have names and rooms, so without it nobody could give a name or delete a hotel | *Assumption* |
| Demo hotels | The script adds "Hotel A" as `maria` and "Hotel B" as `ewa`. Run again, it leaves a name that somebody changed | Follows from M2 |
| Past stays in the demo data | **None.** The domain accepts only a first day after today, and the script works through the API. AC16 asks for coming ones only. "Past and cancelled" starts with cancelled ones; the tests check past ones by moving their clock | *Assumption* |

## Contracts

## Errors and permissions

## Verification
