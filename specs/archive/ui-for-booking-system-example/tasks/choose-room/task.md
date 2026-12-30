# Choose a free room for a guest

Both steps of "New reservation" up to the button "Reserve room". Nothing is held here (S6, S7), so this can be accepted before reserving exists.

## Scope

- Step 1: the days in words, number of people, calendar, free rooms, "Too small for n people". Step 2: the summary with its note, "Choose another room".
- **The calendar for a stay** (Gap 1 in `ux.md`, S4), a part of its own that knows nothing about rooms or reservations: first possible day, chosen days, texts and later the blocked nights come from outside. Five weeks, always
  open. *Check first:* that the grid and the names of the days are right across two months; when they are not, tell the owner before building on.
- Blocked nights, a second period and the form only for looking come with `reservation-panel` and `change-stay-dates`.
- Free rooms put together from `free-rooms` and the rooms of the hotel. A room that is out of use or unknown in the list is left out.
- States: loading, slow, nothing free, nothing large enough, free rooms cannot be checked.
- "Add reservation" cannot be used in a hotel without a room in use.
- "Reserve room" stands in the summary and cannot be used until `reserve-room`. "The same room" comes with `change-stay-dates`.

The arrow at the end of a row on a phone is decided (S11), see `list-with-panel`.

**What must be right**

- The first arrival is the later "tomorrow" of the local calendar and of UTC.
- Days, people and room are in the address; "Choose another room" finds the same days.
- A summary whose room is not in the chosen hotel leads to step 1 with the same days and people ("An address from another hotel" in `ux.md`). It is never shown under the name of the wrong hotel.
- When the days change quickly, only the answer for the present days is shown.
- Names of 100 characters, two rooms with the same name, more than 100 rooms.

## Tests

- First possible day, nights, order and groups of the rooms as plain functions.
- The calendar by mouse and keyboard: arrival, departure, at least one night, days that cannot be chosen, a change of the month.
- The list with a refused, a lost and a late answer.
- The summary with a room of another hotel, and while the rooms cannot be read.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- As `anna`: a summary in hotel A, change to hotel B, "Back" of the browser. "Hotel B" stays, and step 1 shows the same days with the rooms of hotel B
- With Availability stopped, and with RoomManagement stopped after the panel was opened
