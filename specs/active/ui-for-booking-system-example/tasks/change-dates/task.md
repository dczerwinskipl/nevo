# Move a stay to other dates

Proposing another period, confirming it or keeping the present one (AC5, AC6).

## Scope

- The dialog "Change dates": the calendar stands open, the nights of the present stay and of a proposal that is still held are hatched and cannot be chosen, with the reason under it.
- After both days are chosen: checking, this room is free, not available, cannot be checked with "Try again". "Hold new dates" only when it is free.
- Holding failed or refused: the dialog stays with the days.
- "Does the guest want to stay longer?" → New stay from the present day of departure.
- The states with a proposal on the page of a reservation: unconfirmed, time ran out with free days, time ran out without; "Confirm new dates", "Keep present dates", "Choose new dates", "Try to confirm". An unconfirmed
  reservation with a proposal.
- A room out of use: "Change dates" and "Choose new dates" cannot be used, with the reason.

**What must be right**

- A period may begin on the day of departure and end on the day of arrival of the present one.
- The question to confirm names the days that are taken over and the ones that are given up.
- A proposal the user has not seen is never confirmed.
- The calendar still knows nothing about reservations: blocked nights and their reason come from outside.

## Tests

- Days that cannot be chosen, as a plain function (example 4 of `ux.md`).
- The calendar with blocked nights, by mouse and keyboard.
- Holding, confirming and withdrawing: refused, lost answer, changed by somebody, another period chosen while the check runs.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- Examples 4, 5 and 11 of `ux.md` on made-up data
- The owner accepts the screen on made-up data
