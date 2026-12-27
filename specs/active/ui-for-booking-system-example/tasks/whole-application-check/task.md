# Check the whole application between the services

Every screen was accepted and checked alone. This Task checks them together, takes the last made-up data out and corrects what it finds.

## Scope

- Delete `made-up.ts`, `?state=…` and what only they needed, also in `development.booking-frontend`.
- Go through all 22 examples of `ux.md` in the running Compose setup, started from an empty volume with the documented commands and the demo script.
- Correct the defects that are found, when the approved design says what is right. A visible change of an accepted screen needs the owner.

**What must be seen**

| Criterion | How |
| --- | --- |
| AC1 to AC3, AC5 to AC8, AC10, AC12, AC19 | The examples |
| AC9 | Example 11 as `anna` at 375 px: Reservations, both steps of a new reservation, one reservation, "Change dates" in hotel A; Rooms and a room in hotel B. Example 22 |
| AC11 | Availability stopped: reserving, confirming, proposing, cancelling. RoomManagement stopped: the list, one reservation, the slow line |
| AC13 | Two windows: the same room, the same reservation |
| AC14 | One look at each place and each panel at the four widths, in both languages and themes, next to each other: same distances, same words |
| AC16 | The demo script a second time |

- Ways across the places: from a room to its reservation and back by the browser; "Reserve the next nights"; change of the hotel with an open panel, which closes it and opens the start page
  of the other hotel; as `anna`, "Back" after it, to a reservation, "Change dates", a summary, a room and a filtered list, and the same addresses in a second window with the other hotel. Name, list, number and actions
  always belong to one hotel, as "An address from another hotel" in `ux.md` says; signing in again at the address of a panel.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`; nothing imports `made-up`
- The table above, with what was seen for each row, and each example with its result
- To see a time run out, shorten the hold for that run (`Reservations__TimeToConfirm` of the service Reservations, some seconds) and put it back
- `nevo-specflow docs check`
- Without Docker this Task cannot be finished: ask for it instead of reporting success
