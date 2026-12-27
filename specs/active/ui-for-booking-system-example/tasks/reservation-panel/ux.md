# Panel of a reservation: screens to accept

## Screens to accept

Run `npm run dev` in `examples/BookingSystem/web` with the booking system running, and sign in as `maria` or `anna`. A state
stays chosen until another one; `?state=normal` goes back. **In this step nothing is sent**: the actions are played in the
browser on invented reservations, and on real reservations they cannot be used (only "New reservation in these dates" and
"Try again" work there).

Every row of the table below is `/reservations/51000000-0000-0000-0000-0000000000NN?state=reservations`.

| NN | Screen or state |
| --- | --- |
| 01 | Unconfirmed: time left, "Confirm reservation", "Change dates", "Cancel reservation" with its question |
| 02 | Time ran out, room free: "Reserve again" |
| 03 | New dates unconfirmed: the state in words and the present dates, no actions |
| 04 | Time ran out, room not free: "Try to confirm" |
| 05 | Time ran out, the day of arrival is today |
| 06 | Time ran out in a room out of use |
| 07 | Confirmed, with taken nights of the room in the calendar |
| 08 | The stay has ended |
| 09 | Cancelled: "New reservation in these dates" |
| 10 | Confirmed in a room out of use: the note under "Change dates" |

| Situation | How to open it (on 01, or on 02 for "Reserve again") |
| --- | --- |
| The time runs out by itself | `?state=reservations-running-out`, wait 20 seconds |
| Slow answer; failed action; right taken away (403) | `?state=reservation-action-slow`, `reservation-action-failed`, `reservation-action-forbidden`, then an action |
| Somebody has just changed it; done but not read; the time ran out when confirming | `?state=reservation-changed`, `reservation-unread`, `reservation-expired`, then "Confirm reservation" |
| "Reserve again": somebody was faster; the former one cannot be cancelled | `?state=reservation-taken`, `reservation-old-not-cancelled` |
| Whether the room is free cannot be checked | 02 with `?state=reservation-room-unchecked` |
| Taken nights cannot be read | 07 with `?state=reservation-nights-unreadable` |
| Loading; failed to load | `?state=reservation-loading`, `reservation-unreadable` |
| Not here (404) | `/reservations/00000000-0000-0000-0000-000000000000` |
| Without `reservations.manage`: no actions | `?state=reservations-only-read`, click a row |
| A reservation of the other hotel | as `anna`, without a state: copy the address of a real reservation, choose the other hotel, open the address |

Also changed on screens that were accepted before (from the reviews of earlier Tasks): "Start with the days and a room."
is shown only with "Add reservation"; on a phone the focus returns to "Filters" when the sheet is closed.

## Differences from the mockup

| What | Why |
| --- | --- |
| "Change dates" cannot be used anywhere | Until the Task `change-stay-dates`, as the scope says |
| A reservation with new dates has no actions, and the calendar does not show the new dates | They come with `change-stay-dates` |
| The bar, the buttons, the toast and the frame of the panel are those of Nevo UI and of the earlier Tasks | The real components |
| The hatching of taken nights runs on from one night to the next, also between weeks | Asked by the owner; the mockup begins the stripes again in every night |
| A departure day on which another stay arrives is hatched inside the frame | That night is taken; the mockup's data had no such case |
| The key "taken nights" is shown also when the taken nights are in other weeks than those on the screen | So that it does not appear and go while moving between weeks |
| A day far from now is written with its year in "Arrival" and "Departure" | So that years are told apart, as in the list |
| While "Done, but the present state could not be read" is shown, there is no state, no countdown and no action | The former state is no longer true |
| "Could not load the reservation" when one reservation cannot be read | A new text, Polish "Nie udało się wczytać rezerwacji"; `ux.md` has none for one reservation |
| "Could not cancel the reservation" also says "Try again. Repeating it does no harm." | The same line as for confirming |
