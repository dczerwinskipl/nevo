# Open every detail in a panel beside the list

The frame that is built has pages. The accepted screens have one layout for all places: a list, and beside it one panel with an address of its own (S6, S8). Every screen Task after this one builds on it.

## Scope

- The page with a list and a panel in `shared`, for `/reservations`, `/rooms` and `/hotels`: the open row is marked, another row changes the panel, arrow and cross, the panel fills a phone, the hotel under its title there.
- All addresses of "Panels and addresses" in `backend.md`, and who may open them. An address of a place or an action the user has no right to leads to the start page, as today. `/reservations/new/summary` without a chosen room
  leads to the first step.
- **"An address from another hotel" in `ux.md`**, the part all panels share: a panel can tell the application to which hotel its content belongs, and the application then chooses that hotel and leaves the panel open. `/rooms/{id}` of a room the
  chosen hotel does not have says "This room is not here". Who may open the address of a reservation is decided with the rights in its hotel, so not before that hotel is known. `reservation-panel` is the first to use the
  change of the hotel.
- **The bar of actions** at the bottom of a panel, one component for all of them: always visible (Gap 2 in `ux.md`), the message above the button, the slow line, the question before something final with the safe button at the
  lower edge, and the protection against a double click.
- The feature `new-stay` goes, with its page and the page of one reservation.
- The read model of rooms gets all rooms of a hotel, from all pages.
- Until their Tasks are done, Rooms and Hotels show plain rows with the name, so that a panel can be opened, and a panel shows its heading. Reservations shows no rows yet.
- On a phone every row that opens has an arrow at its end (S11). **It is an exception the owner decided**, against the present rule of `development.ui-design`: not a mistake, and not to be reported or taken out. This holds for
  the rows of every later Task too.
- `development.booking-frontend`: features, addresses, how a panel follows its address, the bar.

**What must be right**

- The address decides which panel is open. The list is not built again when a panel opens, and keeps its position.
- That a step appears or goes is no sign for anything: on a phone the former step stays for the time of the transition.
- A change of the hotel in the navigation closes the panel in the same step. Otherwise the open reservation would choose its own hotel again. An answer for a panel that is no longer open never changes the hotel.
- A click is held back only as "A double click never does two things" in `ux.md` says; a quick click somewhere else works at once.
- Focus: the heading after a panel or a step opens, the row or button after it closes, the safe button when a question opens, and the button that
  opened it after the safe one. **When the pressed button is gone after an action, the focus goes to the new state in the panel**, never to the top of the page.

## Tests

- Address and panel, every case of the row "Panels" in "Verification" of `backend.md`.
- The bar: a second click in the same place when the button appeared or changed its meaning, one somewhere else, a key pressed twice, after 0.7 seconds (with the clock of the test); question open, left, answered; each case of the focus,
  also a button that is gone after its action.
- The hotel, with a panel made for the test: content of another hotel, "Back" after a change of the hotel, a change with an open panel, an answer that comes too late, a hotel that cannot be chosen (it stays as it was, and the
  panel says that its content is not here).
- Addresses and rights as a plain function.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test` (with the directions between features), `npm run build`
- In a browser at 1440, 1024, 390 and 320 px, on Rooms and Hotels with the rows of the demo data: open, another row, Back and Close, back and forward of the browser, an address opened directly
- The bar in a small page made only for this check and not committed: content longer than the window, at the same widths, with the question open, in both themes
- `nevo-specflow docs check`
