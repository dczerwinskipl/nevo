# Answer a refusal when an event loses a race in the monolith

In the monolith the handlers of an event run inside the user's operation. When one of them meets a version conflict in Availability, the user gets 500 with the text of EF Core. It must be a refusal, like every other version conflict of a user's operation. Everything is rolled back already, and the second try succeeds.

## Scope

| Operation | Event | Code |
|---|---|---|
| Deactivate a room | `RoomDeactivated` | `room.changed-meanwhile` |
| Cancel a reservation | `ReservationCancelled` | `reservation.changed-meanwhile` |
| Withdraw, change or confirm a changed period | `PeriodGivenUp` | `reservation.changed-meanwhile` |

- **The publishing module translates**, RoomManagement and Reservations each for itself. Both codes exist already. **The event handlers in Availability stay as they are:** between services the conflict must stay an error, so that the event is sent again. Correct their comments, which describe the old result.
- **The errors of an event arrive inside an `AggregateException`**, also a single one. Translate only when **every** error in it is a `DbUpdateConcurrencyException`. Any other error stays what it is.
- Changing a period publishes only after the new hold was made. The conflict must still release that hold and return the refusal.
- The modules reference no host and no transport package (AC1), so there is no check for "am I in the monolith". Between services publishing only stores rows and cannot meet this conflict.

**Not in this Task:** retrying by itself, and other database errors such as a deadlock.

## Tests

- **SQL Server, monolith.** SQLite lets no two writers overlap. For each row of the table: hold back the save of Availability for the event (`SaveProbe` can be extended), change the same room meanwhile, then expect 409 with the code. Nothing is stored, and the same operation succeeds when repeated.
- An event with another error in the monolith is still 500.
- Between services the same race lets the operation succeed, and the event arrives.

## Docs

`guides.example-app-walkthrough`: the part about two people at once also names cancelling and deactivating. Between services these succeed, and the event is repeated. Check whether `guides.events` needs a sentence for a publisher in the same transaction.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check --write`
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
