# Show the real rights and names of hotels

Connects the navigation and the place "Hotels" to R1 to R4 and A1 to A3 (AC9, AC10, AC19).

## Scope

- Rights from the three services, put together; a missing answer is "unknown" and not "no right".
- Hotels from all pages of R4, and the three actions.
- Remove rights and hotels from `made-up.ts`, with their entry in `booking-frontend.md`. Reservations stay made up until `connect-reservations`.

**What must be right**

- The requests change in read models and `api.ts`, not in components. When a component has to change, say why.
- Rights that are known stay in use when a later reading fails.
- After a deleted, renamed or added hotel the name is right everywhere at once.
- 502 and 504 without JSON are handled as a failure.

## Tests

- The hooks with the answers of the contracts: a part missing, all missing, 403, 404, each refusal code, a lost answer.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In the running Compose setup, started from an empty volume with the demo script (AC16): examples 8, 12, 13, 14 and 15 of `ux.md`. For example 12 use the hotel without a name of `anna`, because the script names A and B.
  Also as `anna`: the name on top and the places change with the hotel, and a name can be given and removed. Example 10 needs all screens and is checked in `connect-reservations`.
- As `maria`, over HTTP: naming hotel B is refused
- The refusals of the real API were seen on the screen: `hotel.has-rooms` (a room registered in Swagger while the dialog is open), `hotel.already-added` (two windows), 404
- Screens that look different than at their acceptance: the check of `development.ui-design` again, and tell the owner
