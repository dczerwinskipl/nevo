# See one reservation and cancel it

The page of a reservation with its state, and the final step of cancelling (AC7, AC13).

## Scope

- The page with its own address and the facts of every state: unconfirmed, time ran out (the views of `hold-and-confirm`), confirmed, ended, cancelled.
- "Cancel reservation": the dialog with room, period and nights, and that it cannot be undone.
- "New stay in these dates" for a cancelled one.
- Somebody changed the reservation meanwhile; confirming or cancelling failed; right taken away (403); "This reservation is not here" (404).
- A room out of use: the note above the actions. A list of rooms that does not answer: nothing is said about it.
- Actions only with `reservations.manage`; without it the page can be read.
- "Change dates" and everything about a proposal come with `change-dates`.

**What must be right**

- Every action reads the present state first. When it differs from the screen, nothing is sent and the present state is shown.
- The heading leads back to the address of Reservations from which the user came, with its parameters; without one, to Reservations. The list may not exist yet, so a test checks the address here, and
  `connect-reservations` checks the whole way.
- With several hotels a narrow window shows the hotel here too, and an address of a reservation in another hotel of the user is shown with that hotel's name.

## Tests

- State, facts and actions as a plain function for every row of the table in "One reservation" that belongs to this Task.
- Cancelling: done, refused, lost answer, changed by somebody, reading failed afterwards.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- The owner accepts the screen on made-up data
