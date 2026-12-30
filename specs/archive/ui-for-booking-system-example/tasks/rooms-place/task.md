# Keep the list of rooms right

The place "Rooms" for the manager (AC7, AC8).

## Scope

- The list with "In use" and "Out of use", search, number, one to three columns, in the order people count. On a phone the name of the view between the floating buttons, as on Reservations.
- The panel of a room and of a new one: name, number of people, current reservations of the room, "Take out of use" with its question.
- States: loading, failed, no rooms, nothing found, none out of use, just taken out of use, reservations not known, a room that is not in the chosen hotel.

The arrow at the end of a row on a phone is decided (S11), see `list-with-panel`.

**What must be right**

- A refused name or capacity stands at its field, and everything typed stays.
- "Add room" repeated after a failure uses the same id, and `room.already-registered` counts as success.
- The question says how many reservations are not confirmed and what that means. The number comes from all pages of the read.
- When the reservations cannot be read, everything else can still be used.
- A click on a reservation opens it in Reservations.

## Tests

- Order, search and the text of the question as plain functions; refusal codes to fields.
- Adding, changing, taking out of use: refused, a lost answer, taken out of use meanwhile.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- Example 10 of `ux.md`, and 18 for "Take out of use"
