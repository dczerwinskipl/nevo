# Show in tests what a failure does in each setup

The table "Failure & transaction semantics" of the architecture as tests. The walkthrough is built on it, so each statement needs a test. A defect that shows up is corrected in this Task.

## Scope

| Situation | Monolith | Three services |
|---|---|---|
| Error or crash after the hold | Everything rolled back | Hold released, or it ends after the time to confirm |
| Availability is stopped (AC12) | Cannot happen | Reserving, changing and confirming fail and store nothing. A cancellation frees the room after the restart |
| One answer to a confirmation is lost (AC17) | Cannot happen | `Confirmed` |
| Both are lost, or a crash while confirming (AC17) | Cannot happen, or rolled back | Reception finds the reservation in the list; confirming again completes it, cancelling frees the room |
| Both are lost for a changed period (AC16) | Cannot happen | The reservation keeps status and period; confirming again completes it |
| A message arrives twice (AC13) | Cannot happen | Changes the receiver once |
| Two simultaneous reservations (AC10, SQL Server) | Exactly one | Exactly one |
| Availability answers too slowly | Cannot happen | The call ends |

- **Lose an answer after the receiver has handled the message**, for example with a handler in the HTTP client of the test. An answer that is lost before proves nothing.
- **The time limit (review F33):** measure the real duration of a call with the resilience handler of `ServiceDefaults` in place. One call ends after about 5 seconds, a confirmation with its second try after about 10.
- **Permissions of the failure cases:** the list of overdue reservations shows only the hotels of the user.
- Two points that the architecture lists as not tested: three hosts at once, and the migrations of several contexts in one database.

Tests that need a crash stop the host or skip the cleanup on purpose. Say in the test which one it does.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
- Run `tests/NEvo.Booking.Tests` three times in a row. A test that fails now and then is not finished.
