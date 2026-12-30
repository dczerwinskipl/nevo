# Reserve a room and confirm it with the guest

The button "Reserve room": the main way from "Add reservation" to a confirmed stay (AC1, AC2, AC12).

## Scope

- "Reserve room" in the summary begins the hold, and the panel becomes the reservation from `reservation-panel`. Its address replaces that of the summary.
- What can go wrong, each as in the table of "New reservation" in `ux.md`:
  - the room is no longer free: back in step 1 with the message, the list is read again
  - the arrival is no longer possible: back in step 1, an error at the days
  - reserving failed, or there was no answer: above the button
  - reserved, but it could not be read
  - the right is missing (403); when the rights were unknown before, as for `piotr`, they are read again
- A slow answer, and the short message when the user went to another place before the answer came.

**What must be right**

- Pressing the button again after a failure uses the same id, and `reservation.already-made` counts as success. A new choice of room or days gets a new id.
- The reservation stands in the list, in "Waiting" and in the navigation at once.
- Leaving step 1 or 2 leaves nothing behind.
- A change of the hotel before the answer came counts as going to another place: the reservation belongs to the former hotel, the chosen one stays, and only the short message says that the room is held.
- After reserving, the browser goes back to the choice of a room, never to the summary.

## Tests

- The hook: each refusal code, 403 with known and with unknown rights, a lost answer, already made, reading failed, the user went elsewhere, also to another hotel.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser: every state named above, next to the prototype, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14)
- The owner accepts the screens in the step "Build the screens". Then the finished screens work with the real API in the running Compose setup, and only states chosen with `?state=…` are made up
- To see a time run out, shorten the hold for that run (`Reservations__TimeToConfirm` of the service Reservations, some seconds) and put it back. Do not wait 15 minutes
- Examples 1, 2, 3, 4, 7 and 19 (first sentence) of `ux.md`. For 7 count the reservations afterwards
- `piotr` with the service Reservations stopped, then started: "You have no access to reservations"
- AC13, first half: two windows reserve the same room
