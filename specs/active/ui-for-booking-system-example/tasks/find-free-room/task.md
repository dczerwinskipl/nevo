# Find a free room for a guest

The first half of "New stay": the days, the number of people and the free rooms. All of it uses endpoints that exist.

## Scope

- "Arrival and departure": one field with the calendar for a stay (Gap 1 in `ux.md`, S4). Tomorrow and one night are filled in, and the rooms are shown at once (S1).
- The calendar is a part of its own and knows nothing about rooms: the first possible day, texts and later the blocked nights come from outside. Two months, one when it is narrow; it closes with the day of
  departure; keyboard and names of the days for a screen reader. Blocked nights and standing open in a dialog come with `change-dates`; leave room for them, do not build them.
- "Number of people" and the list: those that fit first, the smallest on top, then "Too small for n people".
- Free rooms put together from `free-rooms` and all pages of `/api/rooms` of the hotel. A room that is out of use or unknown in the list is left out.
- States: loading, slow, nothing free, free rooms cannot be checked, failed.
- The days and the number of people are in the address.
- The button "Reserve" stands in every row; what it does comes with `hold-and-confirm`.

**What must be right**

- The first arrival is the later "tomorrow" of the local calendar and of UTC.
- Names of 100 characters, two rooms with the same name, and more than 100 rooms.
- When the days change quickly, only the answer for the present days is shown.

## Tests

- Rules as plain functions: first possible day, nights, order and groups of the rooms.
- The calendar: arrival and departure by mouse and keyboard, at least one night, days that cannot be chosen.
- The list with a refused, a lost and a late answer.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- The same with real rooms of the Aspire setup `microservices`, and with Availability stopped
- The owner accepts the screen on made-up data
