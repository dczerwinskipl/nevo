# Choose a room: screens to accept

## Screens to accept

Run `npm run dev` in `examples/BookingSystem/web` with the booking system running, and sign in as `maria` (`anna` for the
change of hotel). `?state=…` chooses made-up rooms; `?state=normal` goes back to the real ones.

| Screen or state | How to open it |
| --- | --- |
| Step 1, choose a room | `/reservations/new?state=usual-rooms`, or "Add reservation" |
| Departure being chosen | click one day in the calendar; an earlier day, or the same one, chooses the arrival again |
| Step 2, summary | click a room; "Choose another room" or the arrow goes back with the same days |
| Nothing large enough, "Too small for n people" | raise "Number of people" above the largest room (10 for the made-up ones) |
| Nothing free | `?state=no-free-rooms` |
| Loading, then slow | `?state=rooms-loading`; with an answer after 8 seconds: `?state=rooms-slow` |
| Free rooms cannot be checked | `?state=free-rooms-unreadable` |
| 120 rooms | `?state=many-rooms` |
| Names of 100 characters, two rooms with one name | `?state=long-names` |
| Hotel without a room: "Add reservation" cannot be used | `/reservations?state=no-rooms-in-use` |
| Summary of a room of another hotel | as `anna`: summary in Hotel A, change to Hotel B, "Back" of the browser |

"Reserve room" is shown and cannot be used until the Task `reserve-room`. The list of reservations beside the panel is
empty until its own Task.

## Differences from the mockup

| What | Why |
| --- | --- |
| The number of people is a field with a label and steppers, without the person icon | `NumberInput` of Nevo UI, as `ux.md` names it |
| Days of the week are "pon, wt, śr, czw, pt, sob, niedz"; a day in words is "wt 5 sty", "pon 28 gru" | The names the browser gives for Polish; the mockup wrote two letters |
| The week starts on Monday in English too | The mockup is Polish only; one grid for both languages |
| The arrows of the calendar move five weeks | What the range calendar of `react-aria-components` does with five visible weeks |
| While the departure is chosen, the days under the pointer are marked up to it, and a stay can also be dragged out | The same component |
| Dragging the arrival or the departure of the chosen stay moves that end; the other stays | The same component |
| Days in the address that can no longer be chosen are said above the calendar, "The earliest possible arrival is {day}.", and the summary leads back to step 1 | The calendar then shows other days than the address names; the sentence is the one of `ux.md` |
| Leaving the calendar in the middle of a choice (for example to change the number of people) brings the former days back | Otherwise the component would take the day under the pointer as the departure |
| Rows of rooms are taller | `InformationList` of Nevo UI, as in the other lists |
| Rooms too small for the guests come largest first, then by name | The nearest to fitting first; `ux.md` does not say the order of this group |
| A hotel without a room, with the panel opened by its address, says "This hotel has no rooms yet." in place of the list | "Choose other days" would not help there |
