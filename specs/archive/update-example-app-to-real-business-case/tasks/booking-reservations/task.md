# Add Reservations to both setups

The module that uses the others, and the reason for Model E. It is built in the monolith and as a service at the same time, because R15 is the hardest requirement.

## Scope

- `NEvo.Booking.Reservations.Contracts`: events `ReservationCancelled` and `PeriodGivenUp`, with the reservation id as order key.
- `NEvo.Booking.Reservations`: reserve, change the period, confirm, cancel, list, and list what is overdue. The steps of each handler are in "Operations of Reservations".
- Handlers of both events in Availability.
- `NEvo.Booking.Reservations.Api`, the module in the monolith, and `NEvo.Booking.Reservations.Service`.
- The list shows room names through `GetRoomNames`. **Without an answer it shows the rooms without names.**
- The time to confirm: 15 minutes, configurable (D8).

**What must be right:**

- The other module is asked **last**, after `SaveChangesAsync`.
- On an error after `HoldRoom` the handler sends `ReleaseHold` with a short token of its own, not the cancelled one, and returns the first error.
- `ConfirmClaim` is sent a second time only after `MessageReceiverUnavailableException`, **with the same message**, so the inbox recognizes it.
- The caller holds a transaction open during the call. The client for Availability therefore gets `HttpClient.Timeout` of 5 seconds, set as "Time limit" in the architecture says (review F33).
- The handlers do not know the setup.

## Tests

- Scenarios in both setups: reserve, confirm, cancel; refused for a taken room and during maintenance, with 409 and the same code; days become free after a cancellation or a changed period (AC11).
- Changed period (AC16): refused, failed and not confirmed in time, for a `Pending` and for a `Confirmed` reservation. The claim on the old period stays.
- A changed period must have no day in common with the period the reservation holds. One that shares a day (longer, shorter or shifted) is refused with 409 and `room.not-available`, and
  the reservation keeps its status and period. One that only touches the old period is accepted. Every other scenario that changes a period uses periods without a common day.
- Reception of hotel A does not see reservations of hotel B in lists, and gets the same answer as for one that does not exist (AC14).
- A hold ends after its time. Use a `TimeProvider` of the test, not a wait.

Failures of the network and of a service are the subject of `booking-failure-scenarios`.

## Verification

- `dotnet build` and `dotnet test` from the root
- `nevo-specflow docs check` when `docs/` changed (`--write` for the generated index)
- `Category=SqlServer` tests must really run (LocalDB or `NEVO_TEST_SQLSERVER`). A skipped test verifies nothing: say so in your feedback.
