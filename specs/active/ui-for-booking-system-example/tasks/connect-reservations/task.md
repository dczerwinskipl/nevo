# Work with real reservations

Connects New stay, Reservations, the page of a reservation and "Take out of use" to R5, R6 and the present actions. After it nothing on the screens is invented.

## Scope

- Reads: waiting rows and the number in the navigation, the three views with filters and pages, one reservation, current reservations of a room.
- Actions: reserve, confirm, cancel, propose, withdraw.
- Free rooms come from the API alone again.
- Delete `made-up.ts`, what only it needed, and its rule in `booking-frontend.md`.

**What must be right**

- The requests change in read models and `api.ts`, not in components. When a component has to change, say why.
- What a user must read again: after every action, when a countdown reaches zero, when the user comes back to the window.
- An action can take more than 10 seconds, and reads about 2 seconds each when RoomManagement is down. The buttons stay blocked and the line about a slow answer appears.

## Tests

- The hooks with the answers of the contracts: every refusal code of "Actions" in `screen-data.md`, 403, 404, 502 without JSON, a lost answer.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`; no import of `made-up` is left
- In the running Compose setup with the demo data, examples 1 to 7, 9 and 11 of `ux.md`. They cover:
  - AC1 to AC6: from a free room to a confirmed stay, a hold that ends, an interrupted one, a changed period
  - AC7: "Take out of use" with real reservations
  - AC11, AC12: Availability stopped, then RoomManagement stopped; no second reservation after "Try again" (count them)
  - AC13: two windows with the same room, and with the same reservation
- AC9: example 10 of `ux.md` as `anna`, at 375 px, on New stay, Reservations, one reservation and, in hotel B, Rooms
- From the list with a view, a room and dates to a reservation and back, by the heading and by the browser: view and filters are still there
- `piotr` with the service Reservations stopped: New stay with free rooms, and "Reserve" fails with its message. Start the service: after "Reserve", or after coming back to the window, "You have no access to reservations"
- AC4: a hotel with several hundred reservations, most of them cancelled. Make them through the API for this check only and say how.
- Screens that look different than at their acceptance: the check of `development.ui-design` again, and tell the owner
