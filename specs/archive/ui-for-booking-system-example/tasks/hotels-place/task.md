# Give a hotel its name

The place "Hotels" (AC19, U7, U8).

## Scope

- The list: hotels without a name first, number of rooms. The panel of a hotel without a name, with a name, and "Add hotel".
- "Delete hotel" with its question: for a manager the hotel loses its name and stays, for a user with the right for all hotels it disappears. Each has its own text and message.
- Every state of the table in "Hotels" of `ux.md`.
- Actions A1 to A3 and the number of rooms from `/api/rooms`.

The arrow at the end of a row on a phone is decided (S11), see `list-with-panel`.

**What must be right**

- A new name is at once everywhere, also on top of the navigation.
- "Add hotel" repeated after a failure uses the same id. The same name in `hotel.already-added` counts as done.
- The place does not depend on the chosen hotel and has no hotel under its title.
- What is typed stays after a refusal or a failure.

## Tests

- Rows from rights and names as a plain function: named, without a name, all hotels.
- Each action: every refusal code, 403, 404, a lost answer, changed by somebody.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- Examples 13, 14 and, for "Delete hotel", 18 of `ux.md`. For 13 use the hotel without a name of `anna`, because the demo script names A and B
- Refusals of the real API seen on the screen: `hotel.has-rooms` (a room registered in Swagger while the panel is open), `hotel.already-added` (two windows)
- As `maria`, over HTTP: naming hotel B is refused (AC19)
