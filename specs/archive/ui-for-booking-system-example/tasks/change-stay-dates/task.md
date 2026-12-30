# Move a stay to other dates

Proposing another period, confirming it or keeping the present one (AC5, AC6).

## Scope

- The step "Change dates": calendar with nights that cannot be chosen, the line with the result, "Hold new dates", every state described there in `ux.md`.
- The states with new dates in the panel of a reservation: unconfirmed, time ran out, time ran out and not free; an unconfirmed reservation with new dates. Confirm new dates, Keep present dates, Choose new dates, Try to
  confirm. Both periods in the calendar.
- "Reserve the next nights", and "The same room" in step 1 of a new reservation with its line when the room is not free.
- A room out of use: neither "Change dates" nor "Choose new dates".

**What must be right**

- A period may begin on a day of departure and end on a day of arrival.
- The check of the chosen days decides, not the hatched nights. It is asked for the present choice only.
- New dates the user has not seen are never confirmed.
- The panel says which days are taken over and which are given up (AC5).
- The calendar still knows nothing about reservations.
- `/reservations/{id}/dates` of another hotel changes the hotel as the panel of the reservation does, and the right is checked in that hotel. "The same room" is left out when the chosen hotel does
  not have it ("An address from another hotel" in `ux.md`).

## Tests

- Nights that cannot be chosen as a plain function (example 5); "the same room" for free, taken and changed days, and for a room of another hotel.
- The address of "Change dates" of another hotel, with and without the right there.
- The calendar with blocked nights by mouse and keyboard.
- Holding, confirming and withdrawing: each refusal code, a lost answer, changed by somebody, other days chosen while the check runs.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- To see a time run out, shorten the hold for that run (`Reservations__TimeToConfirm` of the service Reservations, some seconds) and put it back. Do not wait 15 minutes
- Examples 5, 6, 12, 19 (second sentence) and 21 of `ux.md`
