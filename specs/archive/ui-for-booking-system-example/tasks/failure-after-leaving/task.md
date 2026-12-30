# Tell a failure that comes after its panel was left

Reception presses "Confirm reservation" and opens another row before the answer. When the action fails, nothing says so today, and reception believes that it was done. The owner decided
(note `6821cafb-25e6-805a-9279-3ac79250e518`): a message above the list says what failed and for what, until the user closes it. The rule is in `ux.md`, "The whole application",
"An action failed after the user had left its panel".

The decision wanted it built with the first actions on a reservation. Those are finished, so this Task adds it to all panels at once.

## Scope

- **One part in `shared/panel`** that keeps the failures and shows them above the list. `ListWithPanel` draws them, so all three places have them. They are kept above the pages, because a page goes when another
  place is opened and the list of reservations is built again for another hotel. `shared` knows no feature: the feature gives the ready text.
- **Every action of every panel uses it:**

  | Panel | Actions | Where |
  | --- | --- | --- |
  | New reservation, summary | Reserve room | `reservations/reserve/useReserveRoom.ts` |
  | Reservation | Confirm reservation, Confirm new dates, Try to confirm, Keep present dates, Reserve again, Cancel reservation | `reservations/details/useReservationActions.ts` |
  | Change dates | Hold new dates | `reservations/change-dates/useHoldNewDates.ts` |
  | Room, new room | Save changes, Add room, Take out of use | `rooms/edit` |
  | Hotel, new hotel | Save name, Add hotel, Delete hotel | `hotels/edit` |

- **Texts:** an `Alert` (`danger`) whose title is the existing sentence of the action ("Could not confirm the reservation", "Could not hold the new dates", "Could not save the name", …), and under it for what: room and
  days of the reservation, the room, or the hotel, as they were called when the button was pressed; for a new room or hotel the typed name. The name of the hotel is added when it is not the chosen one. Its only button is
  "Close", with a name for a screen reader. New texts only where none exists, in both languages.
- `development.booking-frontend`: how an action tells a failure after its panel was left, beside the paragraph about `useNotify()`.

**What must be right**

- Every answer that means "not done" is told: no answer, 500, a refusal, a refused field, "time ran out", changed by somebody. What counts as done today stays done: `reservation.already-made`, the same name
  already there, a hotel already deleted. A done action whose reading failed is not told here.
- "Reserve again" that made the new reservation but could not cancel the old one: the existing sentence about the previous reservation stands there, with its room and days.
- Told in exactly one place. Whether the step was left is not known from its component being there: on a phone the former step stays for the time of the transition, and changing between the wide and the phone layout builds
  the panel again without the user leaving it. In that second case the failure must not be lost either.
- Left is also: the arrow from the summary or from "Change dates", another room or other days for the new reservation, a change of the hotel, and "Change dates" that closes by itself while the answer is on its way.
- A late answer still changes nothing in the panel that is open now: no focus moves, no address changes, nothing typed goes.
- A screen reader hears the message when it comes. After "Close" the focus stays in the page: on the next message, otherwise on the heading of the page.
- The message is not hidden by an error, an empty list or the loading of the list.

**Not in this Task:** asking before a panel is left, "Try again" or a link in the message, keeping it after the page is loaded again, new short messages for actions that succeed, any change of the messages above the buttons.

## Tests

- The shared part: several failures, newest first; closing one leaves the others; they stay when the place or the hotel changes.
- For each hook of the table: a failure after leaving is told above the list with the right thing; a failure without leaving only above the button; a success after leaving tells no failure.
- Leaving by another row, by the arrow, by the cross, to another place and to another hotel; "Reserve again" with the old reservation kept.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- Example 23 of `ux.md` in the running Compose setup, and "Hold new dates" and "Reserve room" left by the arrow. Where a stopped service answers too fast to leave the panel, hold the answer back in the browser
- In a browser, with the check of `development.ui-design` at 1440, 1024, 375 and 320 px, in English and Polish and in both themes (AC14): one message, three messages, a long name of a room and of a hotel, a list that was
  scrolled down when the failure came. If the message is easily missed there, say so with a picture; the owner decides
- `nevo-specflow docs check`
