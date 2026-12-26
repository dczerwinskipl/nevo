# Read reservations for the screens

Gaps M3, M4 and M5: the present list has a filter by hotel only and starts with the oldest stays, and no read gives one reservation.

## Scope

- R5 `GET /api/reservations/find`: views `Current`, `Waiting`, `Past`, filters by room and period, the order of each view, pages and `total`, as in "R5: reservations for a place on the screen".
- R6 `GET /api/reservations/{reservationId}`: one row, as in "R6: one reservation".
- The rows are the ones of `GET /api/reservations`, with the room name from RoomManagement, or null when it does not answer.
- `guides.example-app-walkthrough`: what each of the three lists is for.
- The two present lists stay as they are (C1).

**What must be right**

- The time that counts in `Waiting` is the one of the proposal when there is one.
- "Today" is the day in UTC; `today` and `now` are read once for a request.
- An unconfirmed reservation in the past is in `Past` and in `Waiting`.
- `Current` and `Past` are filtered, sorted and paged in the database. Equal places are ordered by id.
- `/find`, `/overdue` and `/my-rights` are never taken for an id; a last part that is not a GUID is 404.

## Tests

- R5 in every mode with a moved clock: the rows and the order of each view, a proposal in place of its reservation, room and period, the proposed period included, pages with `total`, another hotel,
  `period.invalid`, 400 without `hotelId` or with an unknown `view`.
- R6 in every mode: own, foreign (404) and unknown; without a name when RoomManagement is down.
- R5 and R6 on SQL Server.

## Verification

- `dotnet build` and `dotnet test` from the root
- The `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in the feedback.
- `nevo-specflow docs check`
