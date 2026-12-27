# See one reservation, confirm it or cancel it

The panel of a reservation with its states and actions (AC2, AC3, AC7, AC13).

## Scope

- Every state of the table in "One reservation" of `ux.md` except the three with new dates: unconfirmed, the three kinds of "time ran out", confirmed, ended, cancelled. Also: whether the room is free cannot be checked, 404.
- Confirm, Try to confirm, Reserve again, Cancel reservation with its question, "New reservation in these dates".
- The calendar in the form only for looking: the present stay, and the taken nights of the room by the rules in "M3, M4 and M5" of `backend.md`.
- "Somebody has just changed this reservation"; confirming or cancelling failed; the right taken away (403); done, but not read afterwards; a slow answer.
- A room out of use: its note. "Change dates" stands where the table has it and cannot be used until `change-stay-dates`.
- A reservation with a proposal shows its state in words and its present dates; its actions come with `change-stay-dates`.
- Without `reservations.manage` the panel has no actions.
- **A reservation of another hotel of the user** ("An address from another hotel" in `ux.md`): the answer of R6 has `hotelId`, and the application changes to that hotel. The panel stays open.

**What must be right**

- Every action reads the present state first. When it is not the one on the screen, nothing is sent and the present state is shown.
- "Reserve again" uses a new id and cancels the old reservation only after the new one exists. When only the cancelling fails, the screen says so.
- A failed reading after an action is not shown as a failed action, and "Try again" then only reads.
- The state changes by itself when the time is over.
- An answer that comes after the user went elsewhere changes nothing there.
- Nothing of a reservation is shown, and no action can be used, under the name of another hotel. Rights and taken nights are always asked for the hotel of the reservation.
- After an action that takes its button away, the focus is on the new state in the panel.
- The panel does not wait for the taken nights, and without them everything else works.
- After an action, list, "Waiting" and the number in the navigation are right.

## Tests

- State, facts and actions as a plain function for every row of the table; taken nights as a plain function.
- Confirming, reserving again and cancelling: each refusal code of "Actions" in `screen-data.md`, a lost answer, changed by somebody, reading failed afterwards.
- The focus after "Confirm reservation" and after "Cancel reservation" with its question.
- `anna`: a reservation of A, change to B, "Back"; one of A opened directly while B is chosen, where she has other rights.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- To see a time run out, shorten the hold for that run (`Reservations__TimeToConfirm` of the service Reservations, some seconds) and put it back. Do not wait 15 minutes
- With the keyboard only: confirm, and cancel. The focus is on the new state each time
- Example 22 of `ux.md`, its first sentence, also in a second window
- "Time ran out" and "Reserve again" as in example 4 of `ux.md`, with the waiting reservation of the demo script: this Task cannot reserve on the screen yet, so the whole example is in `reserve-room`
- Example 20 of `ux.md`, 18 for "Cancel reservation", 6 with a cancelling in both windows; cancelling with Availability stopped (AC11)
