# Add Availability to the monolith

The only authority on whether a room is free (R1, R12, R13).

## Scope

- `NEvo.Booking.Availability.Contracts`: `HoldRoom`, `ConfirmClaim`, `ReleaseHold` and the codes of the refusals.
- `NEvo.Booking.Availability`:
  - handlers for the three commands and for `RoomRegistered` and `RoomDeactivated`; the table "Messages between modules" has the effects. The events of Reservations follow with that module;
  - plan, change, complete and cancel maintenance; show free rooms;
  - its own list of rooms. It asks no other module when it answers.
- `NEvo.Booking.Availability.Api`, and the module in the monolith with its permissions and its context in the audit log.

**What must be right:**

- **Every change of claims raises the version of the room**, so of two simultaneous writers one fails. The token has to work on SQL Server and SQLite.
- `HoldRoom` saves by itself and turns a version conflict into the refusal `room.not-available`. Maintenance over the same room can lose the same race.
- A hold gets a **duration**; Availability sets the end with its own clock.
- A room of another hotel is refused as `room.unknown`.
- The three commands carry no permission and have no endpoint in the monolith.
- Every command and event can be repeated without harm.

## Tests

- Scenarios: register a room and see it as free; maintenance blocks it; deactivated rooms; roles, hotel scope and audit of maintenance.
- Handlers of the three commands: refused, repeated, ended hold, unknown room, foreign hotel. A hold blocks maintenance and the other way round.
- **On SQL Server:** simultaneous holds for overlapping periods in several rounds. Exactly one wins, and every loser gets the refusal.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
