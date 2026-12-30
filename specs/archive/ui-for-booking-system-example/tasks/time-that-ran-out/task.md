# Say clearly what happened to a time that ran out

Two things about a reservation whose time is over are unclear today. A time that ran out days ago reads like today ("ran out at 21:28" at 11:30 in the morning). And "Try to confirm" that is refused changes nothing on the
panel, so nobody sees that it was tried. The owner decided the second one on 2026-12-29. Both rules are in "One reservation" of `ux.md`, the texts in "Texts".

## Scope

- **The day**, when the time did not run out today: in the time column of "Waiting" (`reservations/list/StateText.tsx`) and in the title of the state in the panel (`reservations/details/ReservationContent.tsx`,
  `StateBlock.tsx`). One function for both, with the words for days of `reservations/dayText.ts`.
- **A refused confirmation** (`hold.expired`), when the room is not free: the result in place of the hint "it may still have the room", and no "Try to confirm". For a first hold and for new dates, each with its own sentence.
  It is the same after "Try to confirm", "Confirm reservation" and "Confirm new dates". The hook already keeps this answer (`said.expired` in `reservations/details/useReservationActions.ts`).
- The new texts in both languages.

**What must be right**

- The day and the time are of the clock of the user, not of UTC. An earlier year is written. When midnight passes while the list is open, the day appears with the next reading at the latest.
- The result belongs to this hold only. New dates that are held afterwards, or another reservation, start without it.
- Only `hold.expired` counts. After a failure (500, no answer) "Try to confirm" stays, with its message above the button, as today.
- When the room is free, or whether it is free cannot be checked, state and actions are those of the table in `ux.md`, also after a refusal.
- The pressed button is gone, so the focus goes to the state, and a screen reader hears the result.
- A room out of use keeps its own sentence beside the result.

**Not in this Task:** the title "Time for the new dates ran out", which names no time; "until {hh:mm}" of a time that still runs; remembering the refusal after the panel is closed.

`failure-after-leaving` changes the same hook. Build the two one after the other, not at the same time.

## Tests

- The text of the moment as a plain function: today, yesterday, an earlier year, one minute before and after midnight, a time zone in which the day differs from UTC.
- State and actions after a refusal as a plain function (`panelState.test.ts`): room not free, free, not known; first hold and new dates.
- In `app/reservationPanel.test.ts`: "keeps the explanation after trying to confirm a hold that ended long ago" and "counts from the answer that the time is over, when the clock here is far behind" expect "Try to confirm"
  after a refusal. They change with the decision. Also the focus after the refusal, and a 500 that keeps the button.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- Examples 24 and 25 of `ux.md` in the running Compose setup. To see a time run out, shorten the hold for that run (`Reservations__TimeToConfirm` of the service Reservations, some seconds) and put it back. For example 24
  move the clock of the browser to the next day, or say how else it was seen
- Example 25 also with new dates whose days somebody else has taken
- In a browser, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14): the list "Waiting" with a time that runs, one of today and one of another day under
  each other, and both panels after a refusal. The text with the day is longer than the column of today
- `nevo-specflow docs check`, when a document changed
