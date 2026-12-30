# Show a new failure in a scrolled-down list

The message about an action that failed after its panel was left stands at the top of the content of the list and scrolls with it. In a list that is scrolled down it comes out of sight, and reception still believes
that the action was done. The owner decided (note `25b32dc5-1ab7-8c7b-9d4f-18ce94c2610e`, decision `41165347-7839-88a3-90e7-0e361c343883`): **when a new failure comes and the list is scrolled down, scroll the list back
to its top; move no focus.** The rule is in `ux.md`, "The whole application", "An action failed after the user had left its panel".

## Scope

- In `examples/BookingSystem/web/shared/panel` (`failures.tsx`, `FailureList.tsx`, `ListWithPanel.tsx`), once for all places: reservations, rooms and hotels.
- Only a **new** failure scrolls, each new one also when others already stand there. Closing a message, opening another place, changing the hotel or the layout does not scroll because of failures that were told before.
- Only the list scrolls. The panel beside it or over it keeps its own position. No focus moves, the address does not change and nothing typed goes.
- On a phone the whole page scrolls inside Nevo UI, and an open panel covers the list. When the user comes back to the list after such a failure, the list is at its top and the message is seen. This also holds when
  the former position of the list would be restored.
- A list that is already at its top does not move.

**Not in this Task:** holding the messages fixed above the list, making them shorter, a toast or a badge, any change of their texts or of what a screen reader hears.

## Tests

- A new failure with a scrolled-down list scrolls it to the top and leaves the focus where it was. A second failure does the same.
- Closing a message and changing the place do not scroll the list because of an earlier failure.

## Verification

- In `examples/BookingSystem/web`: `npm run typecheck`, `npm test`, `npm run build`
- In the running Compose setup, with the list scrolled to its end before the answer comes (hold the answer back in the browser): at 1440 x 500 and 375 x 500, in English and Polish and in both themes, the new message is
  inside the visible part. On the phone also with a panel still open when the failure comes, then closed.
- `nevo-specflow docs check`
