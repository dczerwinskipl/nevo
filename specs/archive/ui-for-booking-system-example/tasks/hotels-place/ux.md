# Give a hotel its name: screens to accept

## Screens to accept

The Compose UI holds port 7209, so stop it first (`docker stop booking-system-ui-1`, later `docker start booking-system-ui-1`).
Then run `npm run dev` in `examples/BookingSystem/web` with the rest of the booking system running, and sign in as `anna`
(manager of Hotel B and of a third hotel without a name) or `maria` (Hotel A). `?state=…` chooses a state;
`?state=normal` goes back.

Without a state everything is real, saving and deleting too. In `all-hotels`, `many-hotels`, `no-hotels` and the `hotel-…`
states except `hotel-rooms-unknown`, an action is not sent: the development server pretends it and keeps the change until
the page is loaded again.

| Screen or state | How to open it |
| --- | --- |
| The list: a hotel without a name first, number of rooms | `/hotels` |
| Panel of a hotel without a name; empty field on "Save name" | click "Hotel …00000c" |
| Naming it: the name in the list and in the hotel picker, the short message | type a name, "Save name" |
| Panel of a hotel with rooms: "Delete hotel" cannot be used, with the reason | click "Hotel B" |
| The delete question for a manager, and the hotel without its name afterwards | name "Hotel …00000c", then "Delete hotel" |
| Right for all hotels: "Add hotel", its panel, the hint about the same name, the other delete question | `/hotels?state=all-hotels` |
| No hotel at all | `/hotels?state=no-hotels` |
| Many hotels, names of 100 characters | `/hotels?state=many-hotels` |
| Number of rooms not known | `/hotels?state=hotel-rooms-unknown` |
| Names cannot be read | `/hotels?state=names-unreadable` |
| Saving failed; adding failed | `?state=hotel-save-failed`, then "Save name" in any panel; `/hotels?state=hotel-add-failed`, "Add hotel" |
| Refused because of rooms | `/hotels?state=hotel-has-rooms`, "Zajazd nad Potokiem", "Delete hotel" |
| Somebody else has named it; no longer in the list; right taken away | `?state=hotel-already-named`, `hotel-gone`, `hotel-forbidden`, then save |
| Slow answer; done, but the reading failed | `?state=hotel-save-slow`, `hotel-save-unread`, then save |

## Differences from the mockup

| What | Why |
| --- | --- |
| The heading "Hotels" has no icon | The other places of the built application have none |
| The short message stands in the lower right corner, on a phone over the buttons of the panel for a few seconds | `Toast` of Nevo UI places itself |
| A panel heading cuts a very long name; the field and the list have it whole | The heading of Nevo UI |
| When the names cannot be read, the list says "Could not load the hotels" above the rows, and no row says "No name" | Nobody knows then whether a hotel has a name |
| A hotel that is not in the list, opened by its address, says so and offers "Back to hotels" | As a room that is not there; the text "Back to hotels" is new |
| A failed "Add hotel" says "Could not save the name" | `ux.md` has no text of its own for it |
| After "done, but the present state could not be read" the list says as well that it could not be read | It is true there too, and it has its own "Try again" |
