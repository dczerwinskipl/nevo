# Keep the list of rooms right

The place "Rooms" for the manager (AC7, AC8). The list and the three actions use endpoints that exist.

## Scope

- The list with search, "In use" and "Out of use", in the order people count, from all pages of `/api/rooms`.
- "Add room", "Change room" and "Take out of use" as in "Rooms" of `ux.md`, connected to the present API.
- "Take out of use" says how many current reservations the room has and how many of them are unconfirmed. Only these numbers are made up, in the shape of R5. Without `reservations.read`, or when the reading
  fails, it says that it is not known.
- "See reservations" opens Reservations with this room.
- States: loading, failed, no rooms, nothing found, nothing out of use, "This room was just taken out of use".

**What must be right**

- A refused name or capacity stands at its field, and everything typed stays.
- "Add" repeated after a failure uses the same id, and `room.already-registered` counts as success.
- The place is not shown without `rooms.manage` in the chosen hotel.

## Tests

- Order and search as plain functions; refusal codes to fields.
- Adding, changing, taking out of use: refused, lost answer, room taken out of use meanwhile.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the same state of the mock, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in both languages and themes (AC14)
- Example 9 of `ux.md`, its first half, with the real rooms of the Aspire setup `microservices`
- The owner accepts the screen on made-up data
