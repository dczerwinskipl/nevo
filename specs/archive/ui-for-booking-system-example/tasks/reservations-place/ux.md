# Reservations list: screens to accept

## Screens to accept

Run `npm run dev` in `examples/BookingSystem/web` with the booking system running, and sign in as `maria`. Without
`?state=…` the reservations are the real ones. A state stays chosen until another one; `?state=normal` goes back.

| Screen or state | How to open it |
| --- | --- |
| "Current", "Waiting" with the number and the shortest time, "Past and cancelled" | `/reservations?state=reservations`, then the tabs |
| Filters: room found by typing (A 001 is out of use), days of stay, "Clear filters" | the same, above the list |
| Nothing fits the filters | choose a room and days that have nothing, for example in "Waiting" |
| A countdown reaches zero | `?state=reservations-running-out`, wait 20 seconds in "Waiting" |
| Several hundred reservations, "Show more" | `?state=reservations-many`; a failed next page: `?state=reservations-more-unreadable` |
| Nothing at all | `?state=no-reservations` |
| Hotel without a room in use | `?state=no-rooms-in-use` |
| Loading and slow, failed, right taken away | `?state=reservations-loading`, `reservations-unreadable`, `reservations-forbidden` |
| Names of rooms missing | `?state=room-names-unreadable` |
| Very long names of rooms | `?state=long-names` |
| User with only `reservations.read`: no "Add reservation", no room filter | `?state=reservations-only-read` |
| Reading a shown list again fails: "Could not load the reservations" and "Try again" above the rows; after "right taken away" the rows go | no state: stop the Reservations service with the list open, then leave the window and come back |
| The number at "Reservations" in the navigation | open Rooms |
| A reservation is opened | click a row; the panel is empty until the Task `reservation-panel` |
| Phone (below 730 px): lines with an arrow, short third tab, "Filters" sheet, the name of the view between the floating buttons | the same addresses in a narrow window; scroll the list down |

## Differences from the mockup

| What | Why |
| --- | --- |
| The page heading has no icon; the tabs touch the heading of the page, and they and the filters keep its side padding | As the other pages of the application |
| Rows are a little taller, and the line between rows of one day of arrival is left out | `InformationList` of Nevo UI |
| The room filter is found by typing | `ux.md` ("Not in the mock"): `Combobox` |
| Days of the week are "pon, czw, sob, niedz" | The names the browser gives, as in the calendar of a new reservation |
| "Days of stay" 5–8 Jan shows stays with a night on 5, 6 or 7 Jan: the second chosen day is not a night. The line says "Now choose the last day", as in `ux.md` | The mockup filters the same way. If the last day should count, say so |
| A failed "Show more" keeps the rows and shows "Could not load the reservations" above the button | Not drawn in the mockup; no new text |
| Right taken away: "You no longer have access to this" in place of the list, with "Try again" | Not drawn for the list; the texts of `ux.md` |
| On a phone, "unconfirmed, … left" breaks before the time when the line is full | The column is narrower than in the mockup |
| The reservation that is opened shows only the heading | Its content is the Task `reservation-panel` |
| A shown list that cannot be read again says so above its rows, with "Try again" | Not drawn in the mockup; the texts of `ux.md` |
| A screen reader hears "time until 14:35" where the screen counts down. New words: "time until {time}", "unconfirmed, time until {time}", "new dates, time until {time}" (Polish "czas do") | A countdown that is read aloud every second cannot be used; nothing changes on the screen |
| Without the right to the rooms of the hotel there is no room filter | It could not work: the rooms cannot be read |
| When the rooms cannot be read, the room of the address is named in the grey field and on a phone | So that a part of the list is not taken for all of it |
| The days of the filter carry their year when it is not this one or the next | So that days of another year are told apart |
