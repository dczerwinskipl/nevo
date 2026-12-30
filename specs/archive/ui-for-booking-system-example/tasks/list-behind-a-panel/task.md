# Show no list of a hotel without the right to it

The address of one reservation opens before the hotel of the reservation is known, because the rights are decided in that hotel (`redirectFor` in `app/paths.ts`). Behind the panel stands the list of the chosen hotel, also when
the user has no right to reservations there. The server limits every list to the hotels of the user (`backend.md`, "Rights"), so no foreign data are shown. But the page asks for what the user may not have, and an empty or failed
list stands there for a moment as if it were an answer.

The rule is in `ux.md`, "The whole application", "An address from another hotel".

## Scope

- When `reservations.read` is ruled out in the chosen hotel, `ReservationsPage` neither reads nor shows the list: no rows, no tabs with the number of "Waiting", no filters. Until the hotel of the reservation is known, there
  are the title of the page and grey lines.
- When the reservation is not here (404), its hotel cannot be chosen, or it could not be loaded: only the title. The panel says what happened, as today.
- As soon as the panel has reported its hotel, the list of that hotel is there, as today.

**What must be right**

- A right that is **not known**, because the service did not answer, is not a missing right: the list is read as today (`may` answers `undefined`, not `false`).
- With the right in the chosen hotel nothing changes: its list stands behind the panel until the hotel changes.
- The panel is not built again when the list appears: it keeps its step, its focus and what was chosen in "Change dates".
- "Back to reservations" leads where the address of the list leads without the right: to the start page.

## Tests

In the whole application (`test-support/application.ts`), with `reservations.read` in hotel B only and hotel A chosen:

- `/reservations/{id}` and `/reservations/{id}/dates` of hotel B: no request to `/reservations/find` for hotel A, also not for "Waiting"; afterwards hotel B with its list and the panel open
- an unknown reservation, and one that cannot be loaded: no request for hotel A, and neither an empty nor a failed list behind the panel
- rights to reservations that could not be read: the list is asked for, as today

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser at 1440 and 375 px, with a slow answer for the reservation. No demo user lacks this right in one of their hotels, so change the answer of `/api/reservations/my-rights` in the browser, or the roles of `anna` in
  the settings for this run, and put them back. Say which way was used
