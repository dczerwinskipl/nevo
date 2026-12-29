# UX

Decided with the owner on 2026-12-26 (U1 to U8 in the [overview](overview.md#owner-decisions-2026-12-26), S1 to S12 in [Screens and states](#screens-and-states)). *Assumption* marks what nobody has confirmed. What the
API has today is in [Screen data](screen-data.md).

## User and goal

The person in front of the screen is a **developer who tries out NEvo in the role of a hotel employee** (U4). The screens are designed for the employee: if
reception could work with them, the developer understands the system without reading about it.

| | Reception | Hotel manager |
| --- | --- | --- |
| Comes to | Answer a guest on the phone or at the desk | Keep the list of rooms right, name the hotels, and stand in for reception |
| How often | Many times a day, with the guest waiting | Now and then, without hurry |
| Is done when | The guest has a confirmed stay, or knows why not | The room can be reserved, or no longer can |
| Demo user | `rafal` in hotel A | `maria` in hotel A, `ewa` in hotel B |

- The manager can do everything reception can. The screens follow the **rights** of the user, not the name of the role.
- *Assumption:* most users work in one hotel and never choose one. Who has rights in several works in one at a time. No demo user has two hotels
  today; one is needed to check this.
- *Assumption:* rooms are managed by managers only. Reception sees name and capacity where it chooses a room, and needs no list of all rooms.
- The maintenance planner and the administrator have no work here. They are told so (AC10).

## Way through

### A new stay, the main way

1. **Enter.** Sign in at the identity host and come straight back.
2. **Find.** The guest says from when to when, and for how many people. Reception enters the days and sees the free rooms.
3. **Choose.** Rooms by name with their capacity. Choosing one shows a summary; the guest agrees to it. Nothing is held yet.
4. **Reserve.** Reception presses "Reserve room". From now on the room is held for 15 minutes, and nobody else can take it.
5. **Agree.** Reception goes through the details with the guest while the time runs.
6. **Confirm**, in the same conversation and by the same person (U5).
7. **See the result:** confirmed, which room, which days. Then the next guest.

### A guest calls about a stay

1. **Find it.** A reservation has no guest, so the guest names the room and the days, or only one of them.
2. **Understand** its state: waiting, confirmed, cancelled, with a proposed period, overdue.
3. **Act:** cancel it, or propose other days.
4. For other days: propose, agree with the guest, then **confirm the change or withdraw it**, again within 15 minutes. The old days stay the guest's until the
   confirmation.

### Rooms

The manager finds a room by name, changes its name or capacity, registers a new one, or deactivates one for good.

### Hotels

Once, at the beginning, the manager gives their hotel a name, so that everybody sees a name and not an id. Later they rarely change it. Nobody comes here during the daily work.

### When it does not go straight

| What happens | What the user must be able to do |
| --- | --- |
| The conversation is interrupted after the hold | Come back to it with the time that is left. A waiting reservation must not be forgotten |
| The 15 minutes are over | See that the room is no longer held. Look whether it is still free, reserve again, and cancel the old one |
| The guest does not want the room | Before reserving: go back, nothing has to be undone. After it: cancel it, and start again with the same days |
| Nothing is free | Change the days without entering everything again |
| Somebody took the room in between | Learn it, and see the rooms that are free now |
| A colleague changed the same reservation | Learn it, and see the present state before acting |
| The guest wants to extend or shift by a few days | Learn before trying that this is not possible as a change. The ways: reserve the additional days as a second stay, when the room is free then; or cancel and reserve again, with the risk of losing the room |
| The guest wants a room for tonight | See that the earliest first day is tomorrow |
| Availability does not answer (up to 10 seconds) | See that it is still working, then what was not done, and try again without making a second reservation |
| A failure while confirming | Confirm again. This is always safe |
| The sign-in ends after 30 minutes | Sign in again without losing the place |
| Cancelled by mistake | Nothing brings it back, so the screen asks first. Afterwards the only way is a new reservation |

*Conclusion:* a second stay for additional days works, because periods that only touch do not overlap. It is then a reservation of its own, to confirm and cancel
separately.

## Decisions and information

### What the user decides, and what they need for it

"Missing" means that the API does not have it. A read or filter may be added (U2); its shape is decided in [Data and API](backend.md).

| Decision | Must be known at that moment | Cost of a wrong choice | Is it there |
| --- | --- | --- | --- |
| Which hotel | Name, and in which hotels I have rights | Work in the wrong hotel | **Missing:** names of hotels, rights and hotels of the user. Decided to add (U7, M1, M2) |
| Which days | The end day is the day of departure; the first possible day; the number of nights | A stay one night too short | Yes, a rule to show |
| Which room | Free in these days, name, capacity, enough for the guests | The guest does not fit | In another form: free rooms are ids, and names and capacity are in the list of rooms |
| Confirm now? | Room, days, nights, time that is left | The room goes to somebody else | Yes, but **whether the hold is still valid is only an estimate** from the time |
| Is something waiting? | Which reservations are not confirmed, and which of them are overdue | A forgotten guest, a room blocked or lost | Partly: overdue ones have a list, waiting ones need a filter |
| Which reservation is meant | Room, days, state | A change of somebody else's stay | **Missing:** find by room and days, leave out past and cancelled ones |
| Which other days | The present days, the days that cannot be chosen, whether the room is free then | A refusal in front of the guest | In another form: free rooms of the new days, looked up for this room. The nights of its other reservations need a filter by room |
| Confirm the change or withdraw it | Both periods, which one is given up, time that is left | The guest loses the old days | Yes |
| Cancel | Which stay it is, and that it is final | A stay is lost for good | Yes |
| Deactivate a room | That it is final, and which coming reservations it has. They stay valid | A room is lost for good | **Missing:** reservations of one room |
| Name and capacity of a room | Whether another room has the same name: the system allows it | Reception mixes up two rooms | In another form: the list of rooms |

### What the reads must make possible

1. The hotels in which the signed-in user has rights, and which rights.
2. A name for each hotel. Hotels become data with a place of their own (U7). A hotel without a name shows a shortened id.
3. Reservations by state, by room and by days, with the coming ones first.

Everything else can be put together from what exists. **Not** added: a guest, who made a reservation and when, a version of a reservation.

### Usability

- **First** the days and the free rooms, because a guest is waiting. **Second** what waits for a confirmation: always noticeable by its number and the shortest time, and quiet when
  there is nothing. **Third** finding an existing reservation. Rooms are a place of their own for managers.
- **Never to remember, count or look up:** ids, the number of nights, the minutes that are left, which day is free again, codes of refusals.
- **What goes wrong most easily, and how it is prevented:**
  - The summary looks like a reservation. It says that the room is not reserved yet.
  - The reservation looks finished after "Reserve room". It must look unfinished until it is confirmed.
  - The last day is taken for a night. The screen says "departure" and shows the nights.
  - "Confirm" takes over a proposed period that the user has not seen. The question names the days, and the present state is read before.
  - "Pending" is believed, although its time is over. Overdue is shown as a state of its own.
  - The new room is not among the free ones at once, or the days of a cancelled stay are still taken. This lasts a moment between services; the screen says that it can take a moment,
    and does not claim that it is done.
- A capacity that is too small is a hint, not a refusal: the system does not check it.

### Limits

- **Amounts.** *Assumption:* up to a few hundred rooms in a hotel, thousands of reservations over time, a few waiting at once. The API gives at most 100 rows at a time, and a list says
  when there are more.
- **Extreme values.** A room name of 100 characters, two rooms with the same name, no room name when RoomManagement does not answer, a stay of one night or of many months.
- **Freshness.** Nothing is pushed. The time that is left counts by itself; the rest is read again after every action and when the user comes back to the window.
- **Time.** Days are whole and without a time zone. "Confirm by" is shown in local time. The system counts "tomorrow" in UTC, so shortly after midnight in Poland a refusal or an
  unexpected first day is possible; the answer of the server decides.
- **Devices.** The desk of reception first. Everything also works on a phone (AC14).
- **Languages.** English and Polish.

## Screens and states

The [prototype of the whole application](mockups/booking-app.html) was accepted by the owner on 2026-12-26. It replaces the earlier mock and is made of the real components of Nevo UI, so its frame, its panel and
its behaviour on a phone are those the application will have. It is in Polish. The line under it, "Stan w prototypie", does not belong to the application: it opens 21 states, and "Zegar +5 min" moves the clock. Its
data are invented, and its file is packed, so it is for looking and clicking, not for reading its code. Where this text and the prototype differ, this text is right; the differences are in
[Not in the mock](#not-in-the-mock).

The owner also decided on the mocks. S2 and S4 were replaced when the screens were designed again; S6 to S12 come from then.

| # | Decision |
| --- | --- |
| S1 | A new reservation opens with tomorrow and one night filled in, and shows the free rooms at once |
| S2 | What waits for a confirmation has its own tab, with the number and the shortest time in its name: "Waiting 3 · 4:12". It stands nowhere else as a separate list |
| S3 | A proposed period has two actions only: confirm it, or keep the present one. Cancelling the reservation is possible after that |
| S4 | The calendar always stands open and shows five weeks, so the change of a month is not cut. It is built in the example; moving it to Nevo UI is proposed later |
| S5 | "Hotels" is a place of its own, the last in the navigation. "Add hotel" is shown only to users with the right for all hotels, although no demo user has it |
| S6 | There is no place "New stay". "Add reservation" on Reservations opens a narrow panel beside the list, with two steps: choose a room, then a summary with an ordinary button |
| S7 | Choosing a room holds nothing. **The 15 minutes begin with "Reserve room"** in the summary. Then the reservation is confirmed with "Confirm reservation" |
| S8 | Details, a change of dates, a room and a hotel are panels beside the list, not dialogs. On a phone a panel fills the screen. The question before something final stands at the bottom of the panel |
| S9 | A list says only what is not ordinary: "Confirmed" is not written in a row. A state is text without a frame, the time that is left is text without a bar |
| S10 | On a phone the tabs are visible from the start. A drop-down list alone was rejected: it hides that there are other tabs. After scrolling, when the tabs are gone, the name of the view with a list of the others floats between the menu button and "…" |
| S11 | On a phone every row that opens has an arrow at its end, because there is no hover there. In a wide window there is none. It is an exception to the present rule of `docs/development/ui-design.md` and of Nevo UI; the owner changes the rule separately |
| S12 | No grid of days, no dashboard, and nothing the API does not have |

### The whole application

| Place | Who sees it | For |
| --- | --- | --- |
| **Reservations**, and the panel of one | `reservations.read`; actions need `reservations.manage` | A guest asks about a stay, and the start page |
| "Add reservation" on it | `rooms.read`, `availability.read`, `reservations.read` and `reservations.manage` | A guest wants a room |
| **Rooms** | `rooms.read` and `rooms.manage` | The manager keeps the list right |
| **Hotels** | `hotels.manage` in at least one hotel | The manager gives a hotel its name |

- The first place the user may see is the start page. Rights count in the chosen hotel. Only "Hotels" does not depend on it: it is about all hotels the user may manage, so it stays when the hotel is
  changed.
- **One layout for all places:** a list, and beside it one panel (about 400 px, its width can be changed). The row whose panel is open is marked. Opening another row changes the panel. The arrow in its heading goes one
  step back, the cross closes the panel; in the first step both close it. The main actions stand at the bottom of the panel and are always visible.
- **Top of the navigation:** "nevo booking", and under it the hotel. With rights in several hotels it is a picker with their names. A change opens the start page of the
  other hotel. The browser remembers the last one; the first time it is the first by name. The picker has only hotels in which the user may see at least one place;
  for a user with a right for all hotels these are the hotels of the list.
- **No hotel to choose.** This happens only with a right for all hotels and no hotel named in any right, because the hotels then come only from the list. The list is empty: "Hotels" is the only place and the
  start page, with "No hotels yet"; without `hotels.manage` the same words fill the page, without "Add the first one." and with "Sign out". The list cannot be read: a page "Could not load the hotels", with
  "Try again" and "Sign out", and no places.
- **A hotel without a name**, or when names cannot be read: "Hotel …00000a", everywhere a name would be. It is the **end** of the id: the ids of the demo hotels differ only there. `ShortId` of the
  console shows the beginning, so it does not fit. This is the only id on the screens.
- **With several hotels, when the navigation is closed, the name of the hotel stands under the title of the page** (AC9). It is text; the hotel is changed in the navigation. With one hotel, and on "Hotels", this
  line is not there. **Every panel that fills a phone has the same line under its title**, because it covers the page: new reservation, summary, reservation, change of dates and room. Only the panel of a hotel has none.
- **Bottom of the navigation:** user name, with a menu for language, theme and sign-out.
- **Number at "Reservations" in the navigation:** all waiting and overdue ones of the hotel, whatever the filters are. Shown in the other places only, because on Reservations the tab says it. Not shown when it is 0.
- **No right for any place in any hotel** (`admin`, `piotr`): no navigation entries; "You have no access to reservations" and "Sign out". Never an empty list. The navigation shows no hotel. The text does not say
  that the account has no rights at all: `piotr` has some, for maintenance.
- **Rights that cannot be read are not missing rights** ([below](#rights-that-cannot-be-read)).
- **Every place has an address**, also the tab, the filters, the open panel, and in a new reservation the chosen days, the number of people and the room. After signing in again the user is back at that address (30
  minutes, see [When it does not go straight](#when-it-does-not-go-straight)). "Back" of the browser goes one step back in the panel, then closes it.
- **An address from another hotel.** The hotel is not in the address. So "Back" after a change of the hotel, a second window or an address opened directly can lead to something in another hotel of the user than the chosen
  one. The name on the screen is always the hotel of what is shown (AC9). *Assumption,* for both parts:
  - **A reservation**, also in "Change dates": the application changes to its hotel, as if it had been chosen in the navigation, but the panel stays open. Name, list, number, rights and taken nights are then those of that
    hotel. Until its hotel is known, nothing of the reservation is shown. A hotel that cannot be chosen (possible only with a right for all hotels, when it is not in the list): "This reservation is not here".
    When the chosen hotel gives no right to reservations, its list is not read and not shown behind the panel: until the hotel of the reservation is known, there are the title of the page and grey lines. When the
    reservation is not here or could not be loaded, only the title stands there, and the panel says what happened.
  - **A room that the chosen hotel does not have** counts as not there, and the hotel stays. The panel of a room says "This room is not here", with "Back to rooms". The summary of a new reservation leads to step 1 with
    the same days and people, and the free rooms of the chosen hotel. "The same room" and a filter by this room are left out. When the rooms cannot be read, this is not known, and the messages for that case stand.
- **Read again:** after every action, when a countdown reaches zero, and when the user comes back to the window. Countdowns count by themselves.
- **Done, but the reading after it failed:** every action answers nothing, so the new state is read afterwards. When only this reading fails, the screen says that the action **was done** and that the
  present state could not be read, with "Try again", which reads and does not repeat the action.
- **Slow:** the pressed button shows a spinner and the present form of its verb ("Reserving"), and no other action can be used. After 2 seconds a line above the button says that it takes longer than usual.
- **An action failed:** the message stands directly above the button that was pressed, so it is seen without scrolling, and the button tries again.
- **An action failed after the user had left its panel** (decided by the owner on 2026-12-27): a message above the list says what failed and for what, until the user closes it. The same for all panels.
  - Left means that the step with the pressed button is no longer open: another row, another step, the panel closed, another place or another hotel. The user is not asked before leaving.
  - Failed means every answer after which the panel would not say that it is done: no answer, 500 or a refusal. Also when "Reserve again" could not cancel the old reservation. Not when only the reading after a done
    action failed.
  - It stands above the list of the place where the user is then, and goes along to the other places. It names the room and the days of a reservation, the room, or the hotel; when it is about something in another hotel
    than the chosen one, also that hotel.
  - It has only "Close". Several failures stand under each other, the newest first, and each is closed on its own. Loading the page again or signing out ends them.
  - A failure is told in one place: above the button while its step is open, otherwise above the list. On a phone an open panel covers the list, so the message is seen when the panel is closed.
  - When a new failure comes and the list is scrolled down, the list scrolls back to its top, so the message is seen (decided by the owner on 2026-12-29). No focus moves. On a phone with an open panel, the list is at
    its top when the user comes back to it.
- **A double click never does two things.** This holds for every bar of actions at the bottom of a panel. A click does nothing when it lands in the same place as the click before it, and the button there has appeared or has got another
  meaning less than 0.7 seconds ago: a panel or a step opened, a question opened, the state changed, an answer came, "Somebody has just changed this reservation" appeared. Such a click starts the 0.7 seconds again. For
  the keyboard "the same place" is a key pressed twice. A quick click somewhere else works at once, and the button does not look different.
- **A question before something final** (cancel a reservation, take a room out of use, delete a hotel) replaces the actions at the bottom of the panel: the text, the final button, and **under it, at the lower edge, the safe one**
  in the full width. So the safe button lies where the button was that opened the question.
- **Loading** keeps the headings and filters and shows grey lines in place of the rows. **Failed to load** says what, with "Try again"; what did load stays.
- **Screen readers** hear a change of state (held, time over, confirmed, refused), not every second of the countdown. After a panel opens or changes its step the focus goes to its heading; after it is closed, to the
  row or button that opened it. When a question opens, the focus goes to its safe button, and the text of the question is read with it. After the safe button it returns to the button that opened the question. When the pressed
  button is gone after an action, for example after "Confirm reservation", the focus goes to the new state in the panel.

### Rights that cannot be read

Each service answers for its own rights (M1), so one answer can be missing when the application opens. While it runs, the rights it already knows stay in use, also when a later reading fails.

| Unknown | What the user sees |
| --- | --- |
| Rights to rooms and hotels (RoomManagement) | "Reservations" with "Add reservation" stays. "Rooms" and "Hotels" are not shown, because nobody knows whether the user is a manager (AC9). A line on top of every page says so, with "Try again". Names of hotels and rooms are missing at the same time, and free rooms cannot be checked |
| Rights to free rooms (Availability) | All places stay. The panel "New reservation" says that free rooms cannot be checked. No other line |
| Rights to reservations (Reservations) | All places stay. Reservations says that they could not be loaded; "Add reservation" stays. "Reserve room" ends with its own failure message |
| All of them, or the known ones give no place | A page "Your rights could not be checked", with "Try again" and "Sign out". Never "You have no access" |

- The rule behind it: Reservations and "Add reservation" are shown when **no known answer rules them out**; Rooms and Hotels only when the right is known.
- So somebody without access, like `piotr`, can see Reservations and "Add reservation" for a short time while the service Reservations is down. The list shows only the failure. The panel shows the free rooms, which
  `piotr` may read, and "Reserve room" ends with its own failure message. When the service is back, "Reserve room" is refused (403): the rights are read again, and "You have no access" appears.
- The rights are read again with "Try again" and when the user comes back to the window. Then the places appear, or "You have no access" when that is the answer.

### New reservation

Opened with "Add reservation" (on a phone a "+" button, and in "…" after scrolling). It cannot be used in a hotel without a room in use.

**Step 1, choose a room. Question:** which room can this guest have? **First:** the days and the free rooms.

| Part, from the top | Answers | Behaviour |
| --- | --- | --- |
| Days in words, with the nights | When? | "tomorrow 27 Dec – Mon 28 Dec, 1 night". Changes with every click in the calendar |
| Number of people | Does it fit? | From 1, starts at 2. It only sorts the rooms and is not stored |
| Calendar | | First click arrival, second departure. The first possible arrival is tomorrow; earlier days cannot be chosen. "Tomorrow" is the later one of the local calendar and of UTC, so the server does not refuse it |
| The same room | Can the guest stay in it? | Only when the panel was opened with "Reserve the next nights": the room of that reservation, alone and first, when it is free in the chosen days. When it is not, a line says so in this place. It follows every change of the days. The other rooms are then headed "Other free rooms" |
| Free rooms, with their number | Which one? | Name and number of people. The whole row chooses the room and opens the summary. The smallest that fits first, then by name. A change of the days or people changes the list at once |
| Too small for n people | What if nothing fits? | A group under the others. These rooms can be chosen too |

- A room shown as free that is inactive or unknown in the list of rooms is left out.
- **Choosing sends nothing** (S7).

**Step 2, summary. Question:** is this what the guest wants?

- Name of the room, arrival and departure with the day of the week, nights, for how many people the room is. A note says that the room is not reserved yet and that the time to confirm is shown after reserving. It names no
  number of minutes, because the API does not give it.
- **Reserve room** (primary): now the hold begins. The panel shows [the reservation](#one-reservation), "Unconfirmed", with the time that is left and "Confirm reservation". It stands in the list and in "Waiting" at once.
- **Choose another room**, or the arrow: back to step 1 with the same days and people. Nothing has to be cancelled.
- The panel closed in step 1 or 2 leaves nothing behind. Closed after "Reserve room" it leaves the reservation in "Waiting".

| State | What the user sees and can do |
| --- | --- |
| Nothing free | "No free rooms. Choose other days." The calendar stands above it |
| Nothing free is large enough | It says so, and the group "Too small" follows |
| The room is no longer free (`room.not-available`, `room.unknown`, `room.inactive`) | Back in step 1, a message with the name of the room at the bottom of the panel; the list is read again |
| Reserving failed (500, no answer, `concurrency-conflict`) | "Could not reserve room …" above the button in the summary; the button tries again with **the same id**. `reservation.already-made` counts as success: the reservation is read and shown |
| Reserved, but it could not be read | "Room … is held", without the time that is left, and "Try again", which only reads |
| Free rooms cannot be checked (Availability or RoomManagement does not answer) | A message in place of the list, with "Try again". It says that existing reservations are still available |
| The chosen arrival is no longer possible (`reservation.period-not-in-future`, a panel open over midnight) | Back in step 1, an error at the days with the first possible day |
| Right taken away meanwhile (403) | "You no longer have access to this" above the button, nothing is lost on the screen |

### Reservations

**Question:** which stay is this guest talking about? **First:** the day of arrival and the room. It is the start page.

| Part | Behaviour |
| --- | --- |
| **Current** (starts here) | Not cancelled, departure after today. The nearest arrival first |
| **Waiting**, with the number and the shortest time | Unconfirmed, or with a proposed period; also overdue and past ones, because nothing ends them by itself. Running times first, the shortest on top, then those that ran out, the last one first. When no time is running, only the number stands there; when nothing waits, neither |
| **Past and cancelled** | Departure today or earlier, or cancelled. The latest first |
| Room | One of the rooms of the hotel, found by typing. Inactive ones have "(out of use)" |
| Days of stay | Any days, also past ones. Shows reservations with at least one night in the period, the proposed one included |
| Clear filters | Only when a filter is set |
| Number of reservations | Of the view with its filters. Not shown when it is 0 |

- **Row of "Current" and "Past":** arrival, departure, nights, room, and the state when it is not ordinary. Reservations with the same arrival stand together and the day is written once; a screen reader hears it in
  every row.
- **Row of "Waiting":** the time that is left or when it ran out, arrival, departure, nights, room. For a proposal these are the new dates, and "new dates" stands under the room.
- **State in a row**, as text: "unconfirmed, m:ss left", "unconfirmed, time ran out", "new dates, m:ss left", "new dates, time ran out", "cancelled". Confirmed and ended stays have no word; a screen reader hears
  "Confirmed". Only the time that is left has a colour.
- The whole row opens the reservation in the panel. The tab, the filters and the position in the list stay.
- The year is shown in "Past and cancelled", and elsewhere when it is later than next year.
- 50 rows, then "Show more" and "Showing x of y".
- The three tabs are views of one list, so changing the tab keeps the filters.

| State | What the user sees |
| --- | --- |
| Nothing fits the filters | That the filter is the reason, "Clear filters" |
| No current reservation | "No current reservations", "Add reservation". A hotel without a room in use: "This hotel has no rooms yet.", with "Go to rooms" for whoever may add one |
| Nothing waiting, nothing past | One quiet line |
| Names of rooms missing (RoomManagement does not answer) | "No name" in every row and one note above. The room filter cannot be used; days, states and all actions can |
| Failed to load | Message with "Try again". "Add reservation" can be used |
| Only `reservations.read` | No "Add reservation", and the panel has no actions |

### One reservation

**Question:** what is the state of this stay, and what can I do for the guest? **First:** the room and the state.

Every state shows the name of the room, for how many people it is, the state in words, and the facts: arrival and departure with the day of the week, nights. Under them the calendar: the present stay framed, new dates in
blue, nights of other reservations of this room hatched, with a key for what is there. It is only for looking and can be moved to other weeks.

| State | How it is known | Says | Actions (first is primary) |
| --- | --- | --- | --- |
| **Unconfirmed** | `Pending`, time left | "14:59 until 14:47", and that the room will be free for others afterwards | Confirm reservation · Change dates · Cancel reservation |
| **Time ran out**, room free | `Pending`, time over, the room is among the free ones for these days | When it ran out; the room is still free, but somebody else may take it | **Reserve again** · Cancel reservation |
| **Time ran out**, room not free | The same, the room is not among the free ones | The room is not free. It can still belong to this reservation, when an error interrupted its confirmation. Who has it is not known, so nothing is said about it. Room out of use: also that it cannot be reserved again | **Try to confirm** · Cancel reservation |
| **Time ran out**, too late | The same, arrival today or earlier | The day of arrival has passed | Cancel reservation (secondary) |
| **Confirmed** | `Confirmed`, no proposal | | Change dates · Cancel reservation (both secondary) |
| **Ended** | `Confirmed`, departure today or earlier | "The stay has ended" | None |
| **New dates unconfirmed** | A proposal with time left | Time left. Both periods, the new one first. The present one stays valid until then. Under the present one: after the confirmation these days are free again (AC5) | **Confirm new dates** · Keep present dates |
| **Time for the new dates ran out** | A proposal with time over, its days are free | The present dates are still valid | **Choose new dates** · Keep present dates |
| **Time for the new dates ran out**, not free | The same, its days are not free | The same hint as above | **Try to confirm** · Keep present dates |
| **Cancelled** | `Cancelled` | | New reservation in these dates (secondary), when arrival is still possible |

- **After "Confirm reservation"** the state in the panel becomes "Confirmed", with a short message. There is no separate screen. The next guest: "Add reservation" stands above the list.
- An unconfirmed reservation can have a proposal too. Then nothing says that the present dates are valid: "The present dates are not confirmed either."
- **Reserve again** makes a new reservation of the same room and days, then cancels the old one, and shows the new one. Refused, because somebody was faster: the old one is not cancelled, and
  the state becomes "Time ran out", room not free. If only the cancelling fails, a message says that the old one stays among
  the waiting.
- **Every action first reads the present state.** When it is not the one on the screen, nothing is sent: "Somebody has just changed this reservation" on top of the panel, and the panel shows the present state. The
  same for `concurrency-conflict` and `reservation.cancelled`. This is how nobody confirms a proposal they have not seen.
- **Room out of use** (`Inactive` in the list of rooms): no new dates can ever be held for it. "Change dates" and "Choose new dates" cannot be used, and a note says why, and that the stay
  itself does not change. Everything else works; a hold or proposal whose time still runs can be confirmed. When the list of rooms does not answer, nothing is said, and the check in "Change dates" answers
  "not available".
- `hold.expired` → the state "Time ran out". **This answer is final** (decided by the owner on 2026-12-29): the reservation no longer has the room, and trying again cannot change it. So when the room is not free, the
  result stands in place of the hint that the reservation may still have it, and "Try to confirm" is not offered: "Cancel reservation" stays, or "Keep present dates" for new dates. The same after "Confirm reservation" and
  "Confirm new dates". When the room becomes free, the state is the one for a free room, as in the table. The screen knows the answer only while the panel is open; opened again, it offers "Try to confirm" again.
- **Time that ran out on another day** is said with the day, in the list and in the panel: such a reservation waits until somebody handles it, and "ran out at 21:28" would read like today. Of today only the time is said. The
  day and the time are those of the clock of the user, and an earlier year is written too.
- **Confirming failed** (500, no answer) → the state stays, a message says to try again and that a repetition does no harm.
- **Whether the room is free cannot be checked** → the state "Time ran out" says so, with "Try again" and "Cancel reservation".
- **The nights of other reservations cannot be read** → the calendar shows only the present stay, and no hatched nights are in the key. Nothing else changes.
- **Unknown address, or a hotel without rights** (404) → "This reservation is not here", "Back to reservations", which closes the panel.

**Change dates** (the next step of the same panel). Question: can this guest come at another time, in the same room?

- The room, the present period, the calendar, and one line that says what to choose next and then the result. After both days are chosen it says at once whether **this room** is free then. "Hold new dates" can be used only
  when it is.
- **Nights that cannot be chosen** are hatched: those of the present stay, of a proposal that is still held, and of the other reservations of the room. A period may begin on a day of departure and end on a day of
  arrival. Planned maintenance is not among them, because no read says it, so the check of the chosen days stays.
- **While it is checked**, the line says so. **When it cannot be checked** (Availability does not answer): a message that says that, and that the new dates are not held yet, with "Try again", which
  only checks again. The chosen days stay, and the arrow leaves the reservation as it was.
- **Holding failed** (500, no answer): "Could not hold the new dates" above the button, the present dates have not changed, the days stay and the same button tries again.
- Under the calendar stands why the new dates cannot share a night with the present ones, and that a longer stay is a second reservation. "Reserve the next nights" opens a new reservation from the present day of
  departure, one night, with [the same room](#new-reservation) first. The other way, cancel and reserve again, is not offered as a button, because the room can be lost.
- Refused after all: the panel stays, the reason is in it, the days stay chosen.
- Done: the panel shows "New dates unconfirmed".

**Cancel reservation.** The bottom of the panel changes into the question: the room becomes free for others; it cannot be undone. "Cancel reservation" (destructive), and under it "Keep reservation". Room and days stand above it. It
works also when Availability does not answer. Done: the state "Cancelled", and a short message says that the room will be free in a moment.

### Rooms

**Question:** is the list of rooms right? For the manager only. **First:** name and for how many people.

- "Add room" (primary, in the heading), the tabs "In use" (starts here) and "Out of use", search by name, number of rooms.
- Rooms by name in the order people count: A 101 before A 1000, in one to three columns by the width. A click opens the room in the panel. Rooms out of use do not open: nothing can be changed there.

**The panel of a room**, also for a new one without the last two parts:

| Part | Behaviour |
| --- | --- |
| Name, number of people | A new one starts at 2. Spaces at the ends of the name are cut off. At most 100 characters can be typed. The same name as another room in use: a hint, not a refusal. Empty name: an error at the field. A refusal of the server is shown at the field it is about (`room.invalid-name`, `room.name-too-long`, `room.invalid-capacity`), and everything typed stays. "Save changes" can be used only after a change. "Add room" repeated after a failure uses the same id; `room.already-registered` counts as success |
| Current reservations, with their number | Dates, nights and the state when it is not ordinary. A click opens the reservation, in the place Reservations. None: says so. Not known, because the reading failed or the user has no `reservations.read`: says so, and everything else can still be used |
| Take out of use | The bottom of the panel changes into the question: it can no longer be reserved, and this cannot be undone. With reservations: the **confirmed** ones stay valid. When some are unconfirmed: how many, and that they can be confirmed only while their time runs; afterwards they cannot be reserved again, because the room takes no new hold. "Take room out of use" (destructive), and under it "Keep room" |

`room.inactive` → "This room was just taken out of use", the list is read again. A new room can be reserved after a moment; the message after adding says it.

Empty: no rooms at all, nothing fits the search, no room out of use.

### Hotels

**Question:** what is my hotel called? For users with `hotels.manage`. **First:** hotels without a name.

- **Rows:** the hotels in which the user has `hotels.manage`; for a user with the right for all hotels every hotel of the list. Name and number of rooms, those out of use included. Hotels without a name
  come first, with "No name" under the shortened id. The others are sorted by name. A click opens the hotel in the panel.
- **A manager cannot add a hotel** with a new id; the server refuses it. For them "add" is giving a name to a hotel without one, and "Add hotel" is not shown.
- **"Add hotel"** (primary, in the heading) is for a user with the right for all hotels. In the Compose setup nobody has it until the settings change.

| Panel | Behaviour |
| --- | --- |
| A hotel without a name | Its shortened id in the heading, an empty field, and that everybody who works there will see the name. "Save name". Rules of the name as for a room: 1 to 100 characters, spaces at the ends cut off, the same name as another hotel is a hint and not a refusal, an error stands at the field and everything typed stays. Afterwards the name is shown everywhere at once, also on top of the navigation |
| A hotel with a name | The same with the present name; "Save name" can be used only after a change. Under it "Delete hotel" |
| Add hotel | The same field, and a note: adding a hotel gives nobody rights, an administrator does that. Repeating after a failure uses the same id |
| Delete hotel | Only for a hotel without rooms. The question stands at the bottom of the panel, with "Delete hotel" (destructive) and under it "Keep hotel". For a manager it says what really happens: the hotel **loses its name and stays in this list**, because the rights to it stay, and a name can be given again; afterwards the message is "Name of the hotel removed". For a user with the right for all hotels: it disappears from the list, and the message is "Hotel deleted" |

| State | What the user sees |
| --- | --- |
| The hotel has rooms | "Delete hotel" cannot be used, with the reason under it. A room is never removed, so this is for good |
| Number of rooms cannot be read, or no `rooms.read` in this hotel | "Not known" in place of the number. "Delete hotel" can be used, and the server decides |
| The server refuses because of rooms: one was added meanwhile, or the number was not known | The refusal is above the button, the button cannot be used again, the list is read again |
| Somebody else has just given it a name | "This hotel already has a name", the list is read again and shows it. When it is the same name, it counts as done |
| Deleted meanwhile (404) | "This hotel is no longer in the list", the list is read again |
| The deleted hotel was the chosen one | A manager stays in it, with the shortened id on top. A user with the right for all hotels goes on with the first other hotel |
| No hotel at all | Possible only with the right for all hotels: "No hotels yet", "Add the first one." It is then the start page ([The whole application](#the-whole-application)) |
| Failed to load, saving failed | As everywhere: a message with "Try again", the panel keeps what was typed |

### Narrow window

| Width of the window | What changes |
| --- | --- |
| From 1108 px | Navigation always open, the panel beside the list |
| 730 to 1107 px | Navigation behind a menu button, the panel still beside the list. Nevo UI decides both widths |
| Below 730 px, a phone | One thing at a time: the panel fills the screen, with the arrow back and without the cross |

- **The list follows its own width**, not that of the window. Below about 610 px the columns become lines: the arrival on the left, and beside it the room with "until …, n nights" and the state under it. The heading of
  the columns goes.
- **Phone, tabs:** visible at the top, with "Past" in place of "Past and cancelled"; a screen reader hears the full name. They fit side by side at 320 px, with the number and the time. When the numbers grow, the row can be
  moved sideways, never the page.
- **Phone, filters:** a line under the tabs with the number of reservations, or with what is filtered and "Clear", and the button "Filters". It opens a sheet from the bottom with the room and the days, and a button that says
  how many reservations fit.
- **Phone, after scrolling:** the header with the title goes with the page. The two floating buttons of Nevo UI appear: the menu, and "…" with the action of the page. Between them floats the name of the view, for example
  "Current", which opens a list of the others (S10). Choosing one goes to the top of the list. The same on Rooms; Hotels has no tabs.
- **Phone, rows that open** have an arrow at the end (S11). A room out of use has none.
- **Phone, the bottom of a panel** stays at the lower edge while the content scrolls under it, and the content ends above it. The space of the system bar of the phone is added below.
- Days of the calendar are 44 px high on a phone and 36 px otherwise.
- Nothing scrolls sideways at 320 px.

### Not in the mock

Small decisions of the designer, made when the screens were described. None changes the layout.

- The prototype is only in Polish and has no sign-in. Language, theme and sign-out are in the menu of the user; only the theme works there.
- The room filter is found by typing. The prototype has a plain list, and its field for the number of people is made of two buttons.
- "Try to confirm" when the days of a proposal are not free, "Time ran out" when the room cannot be checked, a reservation that could not be read after reserving, and an arrival that is no longer possible have no picture of
  their own.
- "Your rights could not be checked", "No hotel to choose" and the two unknown rights that change only one page are described, not drawn. So are, for hotels: the number of rooms not known, a hotel named or deleted by
  somebody else, and an empty list.
- In the prototype the reading that failed after an action, and a failed cancelling after "Reserve again", cannot be seen.

### Examples to check the result

1. `rafal`: "Add reservation" → a room → "Reserve room" → "Confirm reservation". Four clicks, no id seen. The list shows it, without a word about its state, and the panel says "Confirmed".
2. Choose a room and look at the summary: "Waiting" has the same number as before. "Choose another room" → the same days, and still nothing is reserved.
3. Reserve, close the browser, sign in again: the number and the shortest time stand at "Waiting", and the reservation is there with the time that is really left, also when three others are overdue.
4. Reserve, wait until the time is over without touching anything: the panel changes to "Time ran out". "Reserve again" → a new time, and only one reservation is waiting.
5. A confirmed stay from the 4th to the 7th: in "Change dates" the 4th, 5th and 6th cannot be an arrival, the 7th can. From the 1st to the 4th can be chosen. Nights of another reservation of this room are hatched too.
6. The same reservation open in two windows: propose new dates in one, cancel it in the other → "Somebody has just changed this reservation", nothing is cancelled.
7. Stop Availability, press "Reserve room", start it, press it again: one reservation. While it is stopped, cancelling works.
8. Stop RoomManagement: Reservations shows all rows with "No name".
9. `admin` and `piotr` see "You have no access to reservations". `rafal` does not see "Rooms" and "Hotels".
10. `maria` adds "A 101" for the second time: a hint, and it can be saved. She takes out of use a room with one confirmed and one held reservation:
    the panel shows both, and the question says that one is not confirmed. The held one can be confirmed while its time runs, and "Change dates" cannot be used at either.
11. With rights in two hotels, at 375 px: the name of the hotel is on Reservations, Rooms, both steps of a new reservation, one reservation, "Change dates" and a room without opening the navigation.
12. Stop Availability, choose new dates in "Change dates": the panel says that it cannot be checked. Start it, "Try again": the same days are free, and can be held.
13. `maria`, before any hotel has a name: "Hotel …00000a" on top and one row in Hotels. Open it, "Hotel A", "Save name" → the name is on top at once, and `rafal` sees it after opening the page again. "Add hotel" is
    nowhere.
14. `maria` opens Hotel A in Hotels: "Delete hotel" cannot be used and says why.
15. Stop RoomManagement, open the application as `rafal`: Reservations is there, with the line about the rights. Start it, "Try again": the line goes, and "Rooms" does not appear, because `rafal` is reception.
16. Stop all three services, open the application: "Your rights could not be checked", not "You have no access".
17. At 375 px: three tabs are visible. Scroll the list down: the menu, "Current" and "…" float over it. "Current" → "Waiting": the waiting ones, from the top.
18. Double-click "Cancel reservation" at a confirmed stay and at one whose time ran out: the question is open and the stay is not cancelled. The same with "Take out of use" and "Delete hotel".
19. Double-click "Reserve room", also when the answer is fast: the reservation is unconfirmed. Double-click "Confirm new dates" while a colleague has changed them: the message is there and nothing is confirmed.
20. With the keyboard only: "Cancel reservation" → the focus is on "Keep reservation" and the question is read. Enter → the focus is on "Cancel reservation" again.
21. A stay in A 104, "Change dates", "Reserve the next nights": A 104 stands first as "The same room". Choose days in which it is taken: the panel says so and shows the others.
22. `anna` opens a reservation in hotel A, changes to hotel B, presses "Back" of the browser: "Hotel A" is on top of the navigation again, and the reservation stands beside the list of hotel A. The same from the summary
    of a new reservation in hotel A: "Hotel B" stays, and step 1 shows the same days with the rooms of hotel B.
23. Stop Availability, press "Confirm reservation" and open another row before the answer: above the list stands "Could not confirm the reservation" with the room and the days of the first one. It stays when other rows or
    another place are opened, until it is closed. The same with "Save changes" of a room and "Save name" of a hotel, when their answer is slow and a failure.
24. A reservation whose time ran out yesterday: in "Waiting" and in the panel stands the day with the time. One whose time ran out today has only the time.
25. A reservation whose time ran out, while its room is reserved for somebody else in the same days: "Try to confirm" → the panel says that the confirmation was tried and that this reservation no longer has the room. "Try
    to confirm" is gone, "Cancel reservation" is there.

## Texts

Written in both languages, `{…}` is a value. Numbers have plural forms (Polish `one`, `few`, `many`, `other`); the table gives one of them.

**Terms**

| English | Polish | Not | Why |
| --- | --- | --- | --- |
| Reservation, Stay | Rezerwacja, Pobyt | Booking | The reservation is what is made, found and changed. "Stay" only for the days the guest is there: "Days of stay", "The stay has ended" |
| Arrival, Departure | Przyjazd, Wyjazd | Start, End, Check-in | There is no check-in in the system, and "end" hides that the last day is not a night |
| Reserve, then Confirm | Zarezerwuj, potem Potwierdź | Book, Save | Two actions of the system with two different results |
| Unconfirmed | Niepotwierdzona | Pending, Oczekująca | Says what is missing. Mews has the same word |
| Dates, New dates | Termin, Nowy termin | Period, Okres | |
| Cancel reservation | Anuluj rezerwację | | "Cancel" and "Anuluj" are used **only** for this. A question is left with what is kept: "Keep reservation" |
| In use, Out of use | Czynne, Wyłączone | Active, Inactive | A room, not an account |

**Navigation and shared**

| English | Polish |
| --- | --- |
| Room reservations | Rezerwacje pokoi |
| Reservations · Rooms · Hotels | Rezerwacje · Pokoje · Hotele |
| Hotel …{end of the id} | Hotel …{koniec identyfikatora} |
| Change hotel: {hotel} | Zmień hotel: {hotel} |
| Language · Theme · Sign out | Język · Motyw · Wyloguj się |
| Light · Dark · As in the system | Jasny · Ciemny · Jak w systemie |
| Try again | Spróbuj ponownie |
| Open navigation · Close navigation | Otwórz nawigację · Zamknij nawigację |
| Back: {place or step} · Close · Width of the panel | Wróć: {miejsce lub krok} · Zamknij · Szerokość panelu |
| More | Więcej |
| Earlier weeks · Later weeks | Wcześniejsze tygodnie · Późniejsze tygodnie |
| today · tomorrow | dziś · jutro |
| {day}, chosen · {day}, present dates · {day}, taken (screen reader) | {dzień}, wybrany · {dzień}, obecny termin · {dzień}, zajęty (czytnik ekranu) |
| present dates · new dates · taken nights (key of the calendar) | obecny termin · nowy termin · zajęte noce (opis kalendarza) |
| Fewer people · More people | Mniej osób · Więcej osób |
| This is taking longer than usual. Still waiting for an answer. | To trwa dłużej niż zwykle. Jeszcze czekamy na odpowiedź. |
| You have no access to reservations | Nie masz dostępu do rezerwacji |
| This account cannot see reservations or manage rooms or hotels. An administrator can give it the rights. | To konto nie może przeglądać rezerwacji ani zarządzać pokojami ani hotelami. Uprawnienia może nadać administrator. |
| Not all rights could be checked. "Rooms" and "Hotels" may be missing in the menu. | Nie udało się sprawdzić wszystkich uprawnień. W menu może brakować miejsc „Pokoje” i „Hotele”. |
| Your rights could not be checked | Nie udało się sprawdzić uprawnień |
| It is not known yet what this account may see. Try again in a moment. | Nie wiadomo jeszcze, co to konto może zobaczyć. Spróbuj ponownie za chwilę. |
| Done, but the present state could not be read | Zrobione, ale nie udało się odczytać obecnego stanu |
| You no longer have access to this | Nie masz już do tego dostępu |
| An administrator can give it back. | Może go przywrócić administrator. |
| {n} nights | {n} noce |
| {n} people · for {n} people | {n} osoby · dla {n} osób |

**New reservation**

| English | Polish |
| --- | --- |
| Add reservation | Dodaj rezerwację |
| New reservation · Summary | Nowa rezerwacja · Podsumowanie |
| Number of people | Liczba osób |
| Now choose the day of departure. | Teraz wybierz dzień wyjazdu. |
| The earliest possible arrival is {day}. | Najwcześniejszy możliwy przyjazd to {day}. |
| Choose a free room | Wybierz wolny pokój |
| No free room is large enough for {n} people. | Żaden wolny pokój nie mieści {n} osób. |
| Too small for {n} people | Za małe dla {n} osób |
| The same room · Other free rooms | Ten sam pokój · Inne wolne pokoje |
| Room {room} is not free in these days. Choose other days or another room. | Pokój {room} nie jest wolny w tych dniach. Wybierz inne dni albo inny pokój. |
| No free rooms. Choose other days. | Brak wolnych pokoi. Wybierz inne dni. |
| The room is not reserved yet. After reserving you will see until when it has to be confirmed. | Pokój nie jest jeszcze zarezerwowany. Po rezerwacji zobaczysz, do kiedy trzeba ją potwierdzić. |
| Reserve room · Reserving | Zarezerwuj pokój · Rezerwuję |
| Choose another room | Wybierz inny pokój |
| Room {room} is no longer free · The list shows the rooms that are free now. | Pokój {room} nie jest już wolny · Na liście są pokoje wolne teraz. |
| Could not reserve room {room} | Nie udało się zarezerwować pokoju {room} |
| Try again. It will not make a second reservation. | Spróbuj ponownie. Druga rezerwacja nie powstanie. |
| Room {room} is held | Pokój {room} jest trzymany |
| Until when could not be read. The reservation is waiting for confirmation. | Nie udało się odczytać, do kiedy. Rezerwacja czeka na potwierdzenie. |
| Free rooms cannot be checked now | Nie można teraz sprawdzić wolnych pokoi |
| Existing reservations are still available. | Istniejące rezerwacje są nadal dostępne. |

**One reservation**

| English | Polish |
| --- | --- |
| Reservation | Rezerwacja |
| Unconfirmed · Confirmed · Cancelled | Niepotwierdzona · Potwierdzona · Anulowana |
| Time ran out at {hh:mm} | Czas minął o {hh:mm} |
| Time ran out on {day}, {hh:mm} (not today) | Czas minął {dzień}, {hh:mm} (nie dziś) |
| New dates unconfirmed · Time for the new dates ran out | Nowy termin niepotwierdzony · Czas na nowy termin minął |
| Time to confirm · {m:ss} until {hh:mm} | Na potwierdzenie · {m:ss} do {hh:mm} |
| Afterwards the room will be free for others again. | Potem pokój znów będzie wolny dla innych. |
| Arrival · Departure · Nights · Room for | Przyjazd · Wyjazd · Noce · Pokój dla |
| Confirm reservation · Confirming | Potwierdź rezerwację · Potwierdzam |
| The room is still free in these dates, but somebody else may take it. | Pokój jest nadal wolny w tych dniach, ale może go zająć ktoś inny. |
| The room is no longer free in these dates. | Pokój nie jest już wolny w tych dniach. |
| If an error interrupted the confirmation of this reservation, it may still have the room. Try to confirm to find out. | Jeśli potwierdzanie tej rezerwacji przerwał błąd, pokój może być nadal jej. Spróbuj potwierdzić, aby to sprawdzić. |
| The confirmation was tried: this reservation no longer has the room. | Próba potwierdzenia się nie udała: ta rezerwacja nie ma już pokoju. |
| The confirmation was tried: the room is no longer held for the new dates. | Próba potwierdzenia się nie udała: pokój nie jest już zarezerwowany na nowy termin. |
| The room is out of use and cannot be reserved again. | Pokój jest wyłączony z użytku i nie można go ponownie zarezerwować. |
| The room is out of use. This does not change the stay, but no new dates can be chosen for it. | Pokój jest wyłączony z użytku. Tego pobytu to nie zmienia, ale nie można wybrać dla niego nowego terminu. |
| The room could not be reserved again · It is no longer free in these dates. | Pokoju nie udało się zarezerwować ponownie · Nie jest już wolny w tych dniach. |
| Whether the room is still free cannot be checked now. | Nie można teraz sprawdzić, czy pokój jest nadal wolny. |
| The day of arrival has passed, so it can only be cancelled. | Dzień przyjazdu już minął, więc można ją tylko anulować. |
| Reserve again · Try to confirm | Zarezerwuj ponownie · Spróbuj potwierdzić |
| The previous reservation could not be cancelled. It stays among the waiting ones. | Nie udało się anulować poprzedniej rezerwacji. Zostaje wśród czekających. |
| The stay has ended | Pobyt zakończony |
| New reservation in these dates | Nowa rezerwacja w tych dniach |
| New dates · Present dates | Nowy termin · Obecny termin |
| Until then the present dates are valid. | Do tego czasu ważny jest obecny termin. |
| After the confirmation these days will be free again. | Po potwierdzeniu te dni znów będą wolne. |
| The present dates are still valid. | Obecny termin jest nadal ważny. |
| The present dates are not confirmed either. | Obecny termin także nie jest potwierdzony. |
| Confirm new dates · Keep present dates · Choose new dates | Potwierdź nowy termin · Zostaw obecny termin · Wybierz nowy termin |
| Somebody has just changed this reservation | Ktoś przed chwilą zmienił tę rezerwację |
| You see its present state. Check it and decide again. | Widzisz jej obecny stan. Sprawdź go i zdecyduj jeszcze raz. |
| Could not confirm the reservation | Nie udało się potwierdzić rezerwacji |
| Try again. Repeating it does no harm. | Spróbuj ponownie. Powtórzenie niczego nie zepsuje. |
| Could not change the reservation | Nie udało się zmienić rezerwacji |
| This reservation is not here · Back to reservations | Nie ma tu takiej rezerwacji · Wróć do rezerwacji |

**Change dates, cancel**

| English | Polish |
| --- | --- |
| Change dates | Zmień termin (przycisk) · Zmiana terminu (nagłówek) |
| Now {dates}, {n} nights | Teraz {termin}, {n} noce |
| Choose the day of arrival. | Wybierz dzień przyjazdu. |
| The new dates cannot share a night with the present ones. Does the guest want to stay longer? That is a second reservation of this room. | Nowy termin nie może mieć wspólnych nocy z obecnym. Gość chce zostać dłużej? To druga rezerwacja tego pokoju. |
| Reserve the next nights | Zarezerwuj kolejne noce |
| {dates}, {n} nights: the room is free | {termin}, {n} noce: pokój jest wolny |
| {dates}, {n} nights: the room is not available. Choose other days. | {termin}, {n} noce: pokój jest niedostępny. Wybierz inne dni. |
| Checking whether the room is free. | Sprawdzam, czy pokój jest wolny. |
| It cannot be checked now whether the room is free · The new dates {dates} are not held yet. | Nie można teraz sprawdzić, czy pokój jest wolny · Nowy termin {termin} nie jest jeszcze zarezerwowany. |
| Hold new dates | Zarezerwuj nowy termin |
| Could not hold the new dates · Try again. The present dates have not changed. | Nie udało się zarezerwować nowego terminu · Spróbuj ponownie. Obecny termin się nie zmienił. |
| Cancel reservation · Keep reservation · Cancelling | Anuluj rezerwację · Zostaw rezerwację · Anuluję |
| The room will be free for others again. This cannot be undone. | Pokój będzie znów wolny dla innych. Anulowania nie można cofnąć. |
| Could not cancel the reservation | Nie udało się anulować rezerwacji |

**Reservations**

| English | Polish |
| --- | --- |
| Which reservations (screen reader) | Które rezerwacje (czytnik ekranu) |
| Current · Waiting · Past and cancelled | Aktualne · Czekające · Minione i anulowane |
| Past (on a phone, for the third tab) | Minione (na telefonie, dla trzeciej zakładki) |
| Time · Arrival · Departure · Nights · Room | Czas · Przyjazd · Wyjazd · Noce · Pokój |
| until {day}, {n} nights | do {dzień}, {n} noce |
| unconfirmed, {m:ss} left · unconfirmed, time ran out | niepotwierdzona, jeszcze {m:ss} · niepotwierdzona, czas minął |
| new dates, {m:ss} left · new dates, time ran out | nowy termin, jeszcze {m:ss} · nowy termin, czas minął |
| cancelled | anulowana |
| {m:ss} left · ran out at {hh:mm} · new dates (in "Waiting") | jeszcze {m:ss} · minął {hh:mm} · nowy termin (w „Czekających”) |
| ran out on {day}, {hh:mm} (in "Waiting", not today, for example "ran out on 26 Dec, 21:28") | minął {dzień}, {hh:mm} (w „Czekających”, nie dziś, na przykład „minął 26 gru, 21:28”) |
| {n} reservations | {n} rezerwacje |
| All rooms · {room} (out of use) | Wszystkie pokoje · {pokój} (wyłączony) |
| Days of stay · Now choose the last day. | Dni pobytu · Teraz wybierz ostatni dzień. |
| Clear filters · Clear (on a phone) | Wyczyść filtry · Wyczyść (na telefonie) |
| Filters · Show: {n} | Filtry · Pokaż: {n} |
| No name | Brak nazwy |
| Names of rooms are not available at the moment. The reservations are up to date. | Nazwy pokoi są chwilowo niedostępne. Rezerwacje są aktualne. |
| Nothing fits the filters | Nic nie pasuje do filtrów |
| Change the room or the days, or look at past and cancelled ones. | Zmień pokój lub dni albo sprawdź minione i anulowane. |
| Change the room or the days. (in "Past and cancelled") | Zmień pokój lub dni. (w „Minionych i anulowanych”) |
| No current reservations | Nie ma aktualnych rezerwacji |
| Start with the days and a room. | Zacznij od wyboru dni i pokoju. |
| This hotel has no rooms yet. · Go to rooms | W tym hotelu nie ma jeszcze pokoi. · Przejdź do pokoi |
| Nothing is waiting for a confirmation. | Nic nie czeka na potwierdzenie. |
| No past or cancelled reservations. | Nie ma minionych ani anulowanych rezerwacji. |
| Show more · Showing {x} of {y} | Pokaż więcej · Pokazano {x} z {y} |
| Could not load the reservations | Nie udało się wczytać rezerwacji |
| Check the connection and try again. | Sprawdź połączenie i spróbuj ponownie. |

**Rooms**

| English | Polish |
| --- | --- |
| Which rooms (screen reader) · In use · Out of use | Które pokoje (czytnik ekranu) · Czynne · Wyłączone |
| Room name · Search for a room | Nazwa pokoju · Szukaj pokoju |
| For how many people | Dla ilu osób |
| Add room · New room · Save changes · Saving | Dodaj pokój · Nowy pokój · Zapisz zmiany · Zapisuję |
| For example A 101 | Na przykład A 101 |
| Enter the name of the room. | Wpisz nazwę pokoju. |
| The name can have at most 100 characters. | Nazwa może mieć najwyżej 100 znaków. |
| The room must be for at least one person. | Pokój musi być co najmniej dla jednej osoby. |
| A room in use already has this name. They are easy to mix up. | Jest już czynny pokój o tej nazwie. Łatwo je pomylić. |
| Current reservations · None | Aktualne rezerwacje · Brak |
| It is not known whether the room has reservations. Confirmed ones stay valid. | Nie wiadomo, czy pokój ma rezerwacje. Potwierdzone pozostaną ważne. |
| Take out of use | Wyłącz z użytku |
| It can no longer be reserved. The room cannot be put back into use. | Nie będzie można go rezerwować. Pokoju nie da się ponownie włączyć. |
| Confirmed reservations stay valid. | Potwierdzone rezerwacje pozostaną ważne. |
| {n} reservations are not confirmed. They can be confirmed only while their time runs. | {n} rezerwacje nie są potwierdzone. Można je potwierdzić tylko, dopóki nie minie czas. |
| Keep room · Take room out of use | Zostaw pokój · Wyłącz pokój |
| Could not take the room out of use | Nie udało się wyłączyć pokoju |
| This room was just taken out of use | Ten pokój został przed chwilą wyłączony |
| This room is not here · Back to rooms | Nie ma tu takiego pokoju · Wróć do pokoi |
| There is no such room · Nothing fits "{text}". | Nie ma takiego pokoju · Nic nie pasuje do „{text}”. |
| There are no rooms here · Add the first room, so that it can be reserved. | Nie ma tu pokoi · Dodaj pierwszy pokój, aby można go było rezerwować. |
| No room is out of use. | Żaden pokój nie jest wyłączony z użytku. |
| Could not load the rooms · Could not save the room | Nie udało się wczytać pokoi · Nie udało się zapisać pokoju |

**Hotels**

| English | Polish |
| --- | --- |
| {n} rooms · No rooms · Not known | {n} pokoje · Brak pokoi · Nie wiadomo |
| No name | Bez nazwy |
| Name of the hotel · Save name | Nazwa hotelu · Zapisz nazwę |
| Everybody who works there will see the name. | Nazwę zobaczą wszyscy, którzy w nim pracują. |
| For example Hotel Baltic | Na przykład Hotel Bałtyk |
| Add hotel · New hotel | Dodaj hotel · Nowy hotel |
| Adding a hotel gives nobody rights. An administrator does that. | Dodanie hotelu nie daje nikomu uprawnień. Nadaje je administrator. |
| Enter the name of the hotel. | Wpisz nazwę hotelu. |
| Another hotel already has this name. They are easy to mix up. | Inny hotel ma już tę nazwę. Łatwo je pomylić. |
| Delete hotel · Keep hotel · Deleting | Usuń hotel · Zostaw hotel · Usuwam |
| A hotel with rooms cannot be deleted, also when they are out of use. | Hotelu z pokojami nie można usunąć, także gdy są wyłączone z użytku. |
| The hotel will lose its name. It stays in this list, because you still have rights to it, and it can be given a name again. | Hotel straci nazwę. Zostanie na tej liście, bo nadal masz do niego uprawnienia, i będzie można nadać mu nazwę ponownie. |
| The hotel will disappear from the list. | Hotel zniknie z listy. |
| This hotel cannot be deleted · It has rooms. Those out of use count too. | Nie można usunąć tego hotelu · Są w nim pokoje. Liczą się także wyłączone z użytku. |
| This hotel already has a name | Ten hotel ma już nazwę |
| This hotel is no longer in the list | Tego hotelu nie ma już na liście |
| No hotels yet · Add the first one. | Nie ma jeszcze hoteli · Dodaj pierwszy hotel. |
| Could not load the hotels · Could not save the name · Could not delete the hotel | Nie udało się wczytać hoteli · Nie udało się zapisać nazwy · Nie udało się usunąć hotelu |

**Short messages after an action** (they disappear, never for a failure)

| English | Polish |
| --- | --- |
| The room is waiting for a confirmation (only when the user has gone to another place before the answer came) | Pokój czeka na potwierdzenie (tylko gdy użytkownik przeszedł gdzie indziej, zanim przyszła odpowiedź) |
| The room is reserved | Pokój jest zarezerwowany |
| New dates confirmed | Nowy termin potwierdzony |
| The present dates stay | Zostaje obecny termin |
| Reservation cancelled. The room will be free in a moment. | Rezerwacja anulowana. Pokój będzie wolny za chwilę. |
| Room added: {room}. It can be reserved in a moment. | Dodano pokój: {room}. Za chwilę będzie można go rezerwować. |
| Changes saved: {room} | Zapisano zmiany: {room} |
| Room taken out of use: {room} | Wyłączono pokój: {room} |
| Name saved: {hotel} | Zapisano nazwę: {hotel} |
| Hotel added: {hotel} | Dodano hotel: {hotel} |
| Name of the hotel removed: {former name} (for a manager) | Usunięto nazwę hotelu: {dawna nazwa} (dla kierownika) |
| Hotel deleted: {hotel} (with the right for all hotels) | Usunięto hotel: {hotel} (z prawem do wszystkich hoteli) |

## Components and gaps in Nevo UI

The prototype is built from the packed version of Nevo UI in `examples/BookingSystem/web`, so the frame, the panel, the lists, the tabs and the buttons were seen working together. Four components could not be used in it
because of the size of the file: `Combobox`, `NumberInput`, `DatePicker` and `DataTable`.

| On the screen | Made of |
| --- | --- |
| Frame, navigation | `AppShell`, `AppNavigationFrame`, `NavigationList` with `NavigationRow` (the number in `trailing`), `NevoBrandLogo` with `product="booking"` |
| List and the panel beside it | `AppWorkspace` with `split="dynamic"` and `AppWorkspaceProvider`. A panel is a `defineSecondaryStack`, opened with `useSecondaryNavigation().open`; its steps are screens of the stack (`useSecondaryStack().navTo`, `back`). Two steps of a new reservation, and "Change dates" under the reservation |
| Heading of a page and of a panel | `WorkspaceHeader`; its main action becomes a "+" on a phone and goes into "…" after scrolling. Name of the hotel: `subtitle`, which can cut a long name; the whole name is in the navigation |
| Main actions at the bottom of a panel | **Gap 2** |
| User · choice of the hotel | `AccountMenu` with the language and theme items · `Select`; one hotel is plain text |
| Tabs · the floating name of the view on a phone | `Tabs` · **gap 3** |
| Calendar | **Gap 1** |
| Number of people | `NumberInput` with `showSteppers` in a `Field` |
| Rows of all lists | `InformationList` with `interactive` and `selected`. The button of the row is stretched over it. New composition: columns inside the row, by the width of the container |
| Arrow of a row on a phone | `Icon`, decorative, only where the panel fills the screen (S11) |
| Room filter · days | `Combobox` · `Popover` with the calendar. On a phone both in a `Drawer` from the bottom |
| State, time that is left | Composition: text, `tabular-nums`, the colour `status-attention` for the time only |
| Facts | `DescriptionList` |
| Messages | `Alert` (failed, also above the list after its panel was left; no longer free, changed by somebody), `InlineNote` (hints, slow answer), `Toast` (done) |
| Rights not known | `Alert` (`attention`) with a small `secondary` `Button` in `actions` for a part, as for the other failures; `EmptyState` (`pane`) for all |
| Name fields | `Field` with `TextInput` and `Field.Error` |
| Question before something final | Composition at the bottom of the panel: a group named by its sentence, a `destructive` button and under it a `secondary` one, both in the full width |
| Nothing there, no access | `EmptyState`, `pane` for a page or a panel and `inline` for a quiet line |
| Loading | `Skeleton`; `Spinner` in the pressed button |

**Gap 1: a calendar for a stay.** `DateRangePicker` shows one month, always in a panel under a field, and needs "Done" after the choice. Its calendar cannot be used alone. The accepted one (S4) always stands open and shows five
weeks across the change of a month.

- The example gets its own calendar, made with the tokens of Nevo UI. It is written so that it can be moved: days, blocked nights and texts come from outside, and it knows nothing about rooms.
- It needs: the first possible day; nights that cannot be chosen, with a key; a second period beside the chosen one; at least one night; an arrival on a day of departure and the other way round; a form that is only for
  looking; the keyboard and names of the days for a screen reader; days of 44 px on a phone.
- It is based on `react-aria-components`, which Nevo UI uses inside; its range calendar can block days depending on the chosen arrival. The owner approved it as a direct dependency of the example, in
  the version Nevo UI uses, 1.23.0 today ([Data and API](backend.md#beyond-the-api)). The five weeks are its
  `visibleDuration`; *to check first when it is built:* that the grid and the names of the days are right across two months.
- The proposal to move it to Nevo UI comes after it works here. It is recorded as an idea of this Specification.

**Gap 2: actions at the lower edge of a panel.** Nevo UI has no part for them. Beside the list `position: sticky` is enough. When the panel fills a phone, Nevo UI scrolls the whole page inside clipped layers, so the bar must be
`position: fixed`, its height is measured, and the same space is left under the content.
The example makes one component for all panels; it also holds back the second click of a double click, so that no screen has to remember it.

**Gap 3: the name of the view between the floating buttons.** The floating row takes a part of its own only for a panel (`renderCompactNavigation`), not for the main page. The example puts a `Select` in the shape of the
floating buttons over the page, at the same height, and shows it when the tabs have gone (`useAppContentScrollOwner`).

**To know when building:** on a phone Nevo UI keeps the step the user leaves mounted for the time of the transition. Nothing may be sent or cancelled only because a step appears or goes.

## Left out on purpose

| What | Why |
| --- | --- |
| A calendar of all rooms (rooms down, days across) | S12. The first thought for a hotel, but no read says why or until when a room is taken, and reception asks about one guest at a time |
| Guest, contact, note, price, hours of arrival, room types | Not in the system (D4). Nothing on the screens pretends to have them, and the number of people is not stored |
| Dashboard, numbers, occupancy | S12. Nobody comes for them |
| "New stay" as a place of its own | S6. Adding is one action on the list, and the list stays in sight |
| Waiting reservations above the list or in the panel for adding | S2. One list for one tab; the number and the shortest time are in its name |
| Holding a room as soon as it is chosen | S7. Looking at the summary would take the room from others and would have to be undone |
| A bar for the time that is left, frames around a state | S9. The time says it, and the bar would need the length of a hold, which the API does not give |
| Ids of rooms and reservations, also shortened | They help neither reception nor the guest (U4). Without a name a row says "No name" |
| Which service failed, codes of refusals | U4. The documentation explains it |
| "Cancel reservation" beside a proposed period | S3: one question at a time |
| A question before "Reserve room" and "Confirm reservation" | They are the work itself, and the summary stands before them |
| Confirming from the list | The details have to be agreed with the guest first, and the present state read |
| A list of rooms for reception | Assumption not contradicted: they see rooms where they choose one |
| Reservations and rooms of all hotels in one list | One hotel at a time; the rows would need a hotel each |
| An address, a description or a picture of a hotel | A hotel is an id and a name (U7) |
| Giving rights to a hotel | Rights are in the settings of the services; the screen only says so |
| "Add hotel" that a manager could press and be refused | They have rights only for hotels named in the settings |
| Choosing the room of an existing reservation | The domain has no such action; it is a new reservation |
| Check-in, housekeeping, reports, a reason for taking a room out of use | Not in the system |
| Maintenance | U1. Such a room is only "not free" |
| Who reserved and when | Not stored |
| Notifications, sound when the time runs out | Not asked for. The number at "Waiting" stays until somebody acts |

