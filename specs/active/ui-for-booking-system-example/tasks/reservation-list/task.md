# Find the reservation a guest asks about

The place "Reservations" (AC3, AC4).

## Scope

- Filters by room (found by typing) and dates of stay (the calendar, here with past days too), "Clear".
- "Current", "Waiting" with its number, "Past and cancelled", with the order and the badges of "Reservations" in `ux.md`.
- 50 rows, "Show more", "Showing x of y".
- The whole row opens the reservation. View and filters are in the address, so they are there again when the user comes back; the whole way is checked in `connect-reservations`.
- States: loading, failed, nothing fits, nothing here, names of rooms missing.
- "All waiting (n)" on New stay opens the view "Waiting".
- The rows are made up in the shape of R5, several hundred of them, so that filters, order and pages can be judged.

**What must be right**

- The order comes from the answer; the screen does not sort again. A row that comes twice because the list moved is shown once.
- When only the names of rooms are missing, everything except the room filter works.
- When a filter changes quickly, only the answer for the present filter is shown.

## Tests

- Filters to and from the address; the text and tone of each state as a plain function.
- "Show more" with a moved list; a failed next page keeps the rows that are there.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- The owner accepts the screen on made-up data
