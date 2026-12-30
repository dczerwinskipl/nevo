# Give a hotel its name

The place "Hotels" (AC19, U7).

## Scope

- The rows of "Hotels" in `ux.md`: hotels without a name first, number of rooms, menu.
- "Give a name", "Change name", "Delete hotel"; "Add hotel" for a user with the right for all hotels.
- "Delete hotel" for a manager (the hotel loses its name and stays) and for a user with the right for all hotels (it disappears), each with its own dialog and message.
- Refusals and states of the table: hotel has rooms, number not known, already named by somebody else, deleted meanwhile, the chosen hotel deleted, no hotel at all, failed.
- Hotels and their actions are made up in the shape of R4 and A1 to A3. The number of rooms is `total` of the present `/api/rooms`.

**What must be right**

- A new name is at once everywhere, also on top of the navigation.
- "Add" repeated after a failure uses the same id. The same name in `hotel.already-added` counts as done.
- The place does not depend on the chosen hotel.

## Tests

- Rows from rights and names as a plain function: named, without a name, all hotels.
- Each action: refused, lost answer, changed by somebody.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- Examples 12 and 13 of `ux.md` on made-up data
- The owner accepts the screen on made-up data
