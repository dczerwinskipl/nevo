# Rooms

## Screens to accept

Use the development server and sign in as the demo manager `maria`. Open `/rooms?state=room-list`. The chosen example stays in this browser when the address changes. These screens send no changes. A successful preview closes the panel without changing the list.

- **Rooms** opens on In use. Search by part of a name. The count follows the results. Out of use shows A 001 without an arrow or an action. On a phone scroll the list to see the view name between the floating buttons. Use `?state=many-rooms` for 120 rows and an empty Out of use tab.
- **A 101** opens beside the list or fills a phone. Change either field to enable Save changes. Open a stay to see it in Reservations. A 102 has a confirmed stay only. A 103 has none.
- **Take out of use** replaces the actions. For A 101 the warning explains what happens to one confirmed and one unconfirmed stay, including what happens after the deadline. Keep room returns to the draft.
- **Add room** opens a blank name and capacity 2. Try an empty name and then A 101. The duplicate hint allows adding. The new panel has no stays or removal action.
- **Refusals** use `/rooms/new?state=room-refused` or `room-capacity`. Enter a name and submit. The forced example rejects even a valid value to show the error beside the field and the retained draft. Use `room-failed` for a failed action or `room-gone` for a room taken out of use meanwhile.
- **Other states** use `/rooms?state=` followed by `room-loading`, `room-names-unreadable`, `no-rooms-in-use`, or `long-names`. Search for XYZ in the usual list for no matches. With `reservation-nights-unreadable` open A 101 to see unknown reservations while the room actions remain available. Open `/rooms/other?state=room-list` for a room outside the hotel.

## Differences from the mockup

The application supplies the heading, navigation, row height, separators, selection and phone arrows. The room count and person icon follow the existing lists. The Nevo UI number input replaces the prototype counter, with its value centred between the −/+ buttons. The question uses the shared action bar with the safe choice last. Its final sentence makes explicit that the room cannot be reserved again when confirmation time runs out. The example uses two different reservation states in A 101 so that this warning can be checked. The prototype state picker is replaced by the development addresses above.
