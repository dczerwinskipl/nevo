# Say what happens when a reservation cannot be loaded

Two defects in the panel of a reservation that is not loaded. Both are older than the Task that found them, and `ux.md` already says what is right.

1. **It loads for ever.** A user with a right for all hotels opens the address of a reservation while the list of hotels is empty. "Hotels" is then the only place and the start page (`ux.md`, "No hotel to choose"), but the
   address stays open with grey lines, without a request and without a message. It happens with an old address after the last hotel was deleted.
2. **The focus is lost.** The reservation could not be loaded, and "Try again" is replaced by grey lines when it is pressed. The focus falls to the page and stays there. Who uses the keyboard or a screen reader begins at the top
   again and does not hear that the reservation is there.

## Scope

- **Without a chosen hotel** every address of Reservations leads to the start page: `redirectFor` in `app/paths.ts` lets the address of one reservation pass before it asks whether there is a hotel. With a chosen hotel nothing
  changes: the address waits for the hotel of the reservation, and the rights there decide.
- **"Try again" in the panel of a reservation** (`reservations/details/ReservationDetails.tsx`), also in the message "Room … is held" after reserving (`UnreadState`): the focus is never lost.
  - While it is read again: on the button, when it stays, or on the heading of the panel.
  - Loaded: on the state (`data-panel-state`), so that a screen reader reads it. In "Change dates" on the heading.
  - Failed again: on "Try again".
  - The focus does not move when the user has gone somewhere else meanwhile.
- The other panels with "Try again" have the same pattern in the code: the room (`rooms/edit/RoomPanel.tsx`) and the free rooms of a new reservation (`reserve/RoomsUnreadable.tsx`). Try them; where the focus is lost too, correct
  it with the same part. The list of reservations already keeps it (`useFocusRowAfterReading`).

## Tests

- `app/places.test.ts`: `/reservations/abc` and `/reservations/abc/dates` without a chosen hotel lead to `/hotels`. The present tests with a hotel stay as they are.
- In the whole application: a right for all hotels, an empty list of hotels and the address of a reservation: the page "Hotels", and no request for the reservation.
- "Try again" by keyboard: loaded, failed again, not here (404), and the user has moved the focus to the list meanwhile.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In a browser at 1440 and 375 px, with the answers replaced, because no demo user has a right for all hotels: the address of a reservation with an empty list of hotels
- In a browser with the keyboard only: the answer 500, "Try again", then the real answer, with a slow one too. Where the focus is, written down for each step
