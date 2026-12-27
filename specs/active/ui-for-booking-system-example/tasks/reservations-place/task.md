# Find the reservation a guest asks about

The list on the start page (AC3, AC4).

## Scope

- The tabs "Current", "Waiting" with the number and the shortest time, "Past and cancelled"; their rows, order, states in words and "Show more", as in "Reservations" of `ux.md`.
- Filters by room (found by typing) and days of stay (the calendar of `choose-room`, here with past days too); number of reservations; "Clear filters".
- The number at "Reservations" in the navigation, on the other places.
- Every state of the table, also a user with only `reservations.read` and a hotel without a room in use.
- Phone: rows as lines with an arrow (S11), tabs, the sheet with the filters, and the name of the view between the floating buttons (Gap 3, S10), written so that Rooms can use it.
- The read model of reservations: the row, its state from status, times and clock, the countdown. R5 with the three uses in `backend.md`, here the first two.
- A click opens the address of the reservation; what the panel shows comes with `reservation-panel`.

The arrow at the end of a row on a phone is decided (S11), see `list-with-panel`.

**What must be right**

- The order comes from the answer; the screen does not sort again. A row that comes twice because the list moved is shown once.
- Tab and filters are in the address. Changing the tab keeps the filters; opening and closing a panel keeps tab, filters, rows and position.
- A room in the address that the chosen hotel does not have is no filter; tab and days stay.
- The number and the time at "Waiting" never follow the filters.
- Without the names of rooms everything except the room filter works.
- When a filter changes quickly, only the answer for the present one is shown. A failed next page keeps the rows that are there.
- When a countdown reaches zero the list is read again. A screen reader does not hear every second.

## Tests

- State and its words as a plain function, also at the second when the time ends; filters to and from the address, also with a room of another hotel.
- "Show more" with a moved list and with a failed page.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- AC4: a hotel with several hundred reservations, most of them cancelled, made through the API only for this check. Say how
- Examples 8 and 17 of `ux.md`; the way to a reservation and back, by the panel and by the browser
