# Reserve a room and confirm it with the guest

The second half of "New stay" and the main way through the application (AC1, AC2, AC12).

## Scope

- "Reserve" → "Held" → "Confirm reservation" → "Confirmed", in the same place, as in "New stay" of `ux.md`.
- Time over in the same view: the room still free, not free, too late, cannot be checked; "Reserve again", "Try to confirm", "Choose another room". `one-reservation` uses these states again.
- "Cancel and choose another room", and what is shown when the cancelling fails.
- Reserved, but the time could not be read.
- Waiting rows on top of New stay, and the number at "Reservations" in the navigation.
- The read model of reservations: the row, its state from status, times and clock, the order of the waiting ones, the countdown.
- Reservations are made up here (`made-up.ts`, rule in `booking-frontend.md`); the made-up ones have every state, also a proposal.

**What must be right**

- "Try again" after a failed "Reserve" uses the same id, and `reservation.already-made` counts as success. "Reserve again" uses a new id and cancels the old reservation only after the new one exists.
- Before "Confirm" and the cancelling the present state is read. When it is not the one on the screen, nothing is sent.
- A failed reading after a successful action is not shown as a failed action.
- The view changes by itself when the time is over. A screen reader hears the change of state, not every second.
- An answer that comes after the user went elsewhere changes nothing there.
- Refusals are recognized by their code (C6), and an answer that is not JSON is a failure like 500.

## Tests

- State and order as plain functions, also at the second when the time ends.
- The hooks for reserving, confirming and reserving again: refused, lost answer, already made, changed by somebody, reading failed.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- Examples 1, 2 and 3 of `ux.md` on made-up data
- The owner accepts the screen on made-up data
