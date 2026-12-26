# UX

Decided with the owner on 2026-12-26 (U1 to U6 in the [overview](overview.md#owner-decisions-2026-12-26), S1 to S5 in [Screens and states](#screens-and-states)). *Assumption* marks what nobody has confirmed. What the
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
3. **Choose.** Rooms by name with their capacity. The guest agrees to one.
4. **Hold.** Reception reserves it. From now on the room is held for 15 minutes, and nobody else can take it.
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
| The conversation is interrupted after the hold | Come back to it from any place, with the time that is left. A waiting reservation must not be forgotten |
| The 15 minutes are over | See that the room is no longer held. Look whether it is still free, reserve again, and cancel the old one |
| The guest does not want the held room | Cancel it at once and stay with the same days, to choose another room |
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
| Which other days | The present days, the days that cannot be chosen, whether the room is free then | A refusal in front of the guest | In another form: free rooms of the new days, looked up for this room |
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

- **First** the days and the free rooms, because a guest is waiting. **Second** what waits for a confirmation: always noticeable, with the time that is left, and quiet when
  there is nothing. **Third** finding an existing reservation. Rooms are a place of their own for managers.
- **Never to remember, count or look up:** ids, the number of nights, the minutes that are left, which day is free again, codes of refusals.
- **What goes wrong most easily, and how it is prevented:**
  - The reservation looks finished after "Reserve". It must look unfinished until it is confirmed.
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

The [mock of the whole application](mockups/booking-app.html) was accepted by the owner on 2026-12-26. Its second version corrects what the review found. The third adds "Hotels" (U7) and the states of unknown rights, and was accepted on the same day. It is in Polish, and the list "Makieta, pokaż stan" above it opens
every state it has. Its data are invented. Where this text and the mock differ, this text is right; the differences are in
[Not in the mock](#not-in-the-mock).

The owner also decided on the mocks:

| # | Decision |
| --- | --- |
| S1 | "New stay" opens with tomorrow and one night filled in, and shows the free rooms at once |
| S2 | What waits for a confirmation stands as rows on top of "New stay", with a number in the navigation. Without waiting reservations there is nothing |
| S3 | A proposed period has two actions only: confirm it, or keep the present one. Cancelling the reservation is possible after that |
| S4 | The calendar is as in the mock: two months, closes with the day of departure, and stands open in "Change dates". It is built in the example; moving it to Nevo UI is proposed later |
| S5 | "Hotels" is a place of its own, the last in the navigation. "Add hotel" is shown only to users with the right for all hotels, although no demo user has it |

### The whole application

| Place | Who sees it | For |
| --- | --- | --- |
| **New stay** | `rooms.read`, `availability.read`, `reservations.read` and `reservations.manage` | A guest wants a room |
| **Reservations**, and the page of one | `reservations.read`; actions need `reservations.manage` | A guest asks about a stay |
| **Rooms** | `rooms.read` and `rooms.manage` | The manager keeps the list right |
| **Hotels** | `hotels.manage` in at least one hotel | The manager gives a hotel its name |

- The first place the user may see is the start page. Rights count in the chosen hotel. Only "Hotels" does not depend on it: it is about all hotels the user may manage, so it stays when the hotel is
  changed.
- **Top of the navigation:** name of the hotel, "Room reservations" under it. With rights in several hotels it is a button with a menu of their names. A change opens the start page of the
  other hotel. The browser remembers the last one; the first time it is the first by name. The menu has only hotels in which the user may see at least one place;
  for a user with a right for all hotels these are the hotels of the list.
- **No hotel to choose.** This happens only with a right for all hotels and no hotel named in any right, because the hotels then come only from the list. The list is empty: "Hotels" is the only place and the
  start page, with "No hotels yet"; without `hotels.manage` the same words fill the page, without "Add the first one." and with "Sign out". The list cannot be read: a page "Could not load the hotels", with
  "Try again" and "Sign out", and no places.
- **A hotel without a name**, or when names cannot be read: "Hotel …00000a", everywhere a name would be. It is the **end** of the id: the ids of the demo hotels differ only there. `ShortId` of the
  console shows the beginning, so it does not fit. This is the only id on the screens.
- **With several hotels a narrow window shows the name of the hotel under the title of every page**, also of one reservation, because the navigation is closed there (AC9). It is text; the hotel is
  changed in the navigation. With one hotel, and on "Hotels", this line is not there.
- **Bottom of the navigation:** user name, with a menu for language, theme and sign-out.
- **Number at "Reservations":** all waiting and overdue ones of the hotel, whatever the filters are. Not shown when it is 0. On a narrow window it is at the menu button.
- **No right for any place in any hotel** (`admin`, `piotr`): no navigation entries; "You have no access to reservations" and "Sign out". Never an empty list. The top of the navigation has only
  "Room reservations" and no hotel. The text does not say that the account has no rights at all: `piotr` has some, for maintenance.
- **Rights that cannot be read are not missing rights** ([below](#rights-that-cannot-be-read)).
- **Every place has an address**, also the chosen days, the number of people, the filters and one reservation. After signing in again the user is back at that address (30 minutes, see
  [When it does not go straight](#when-it-does-not-go-straight)).
- **Read again:** after every action, when a countdown reaches zero, and when the user comes back to the window. Countdowns count by themselves.
- **Done, but the reading after it failed:** every action answers nothing, so the new state is read afterwards. When only this reading fails, the screen says that the action **was done** and that the
  present state could not be read, with "Try again", which reads and does not repeat the action.
- **Slow:** the pressed button shows a spinner and the present form of its verb ("Reserving"), and no other action can be used. After 2 seconds a line says that it takes longer than usual.
- **Loading** keeps the headings and filters and shows grey lines in place of the rows. **Failed to load** says what, with "Try again"; what did load stays.
- **Screen readers** hear a change of state (held, time over, confirmed, refused), not every second of the countdown. After a change of view the focus goes to its heading.

### Rights that cannot be read

Each service answers for its own rights (M1), so one answer can be missing when the application opens. While it runs, the rights it already knows stay in use, also when a later reading fails.

| Unknown | What the user sees |
| --- | --- |
| Rights to rooms and hotels (RoomManagement) | "New stay" and "Reservations" stay. "Rooms" and "Hotels" are not shown, because nobody knows whether the user is a manager (AC9). A line on top of every page says so, with "Try again". Names of hotels and rooms are missing at the same time, and free rooms cannot be checked |
| Rights to free rooms (Availability) | All places stay. New stay says that free rooms cannot be checked. No other line |
| Rights to reservations (Reservations) | All places stay. New stay has no waiting rows, and Reservations says that they could not be loaded. "Reserve" ends with its own failure message |
| All of them, or the known ones give no place | A page "Your rights could not be checked", with "Try again" and "Sign out". Never "You have no access" |

- The rule behind it: New stay and Reservations are shown when **no known answer rules them out**; Rooms and Hotels only when the right is known.
- So somebody without access, like `piotr`, can see New stay and Reservations for a short time while the service Reservations is down. Reservations shows only the failure. New stay shows the free rooms, which
  `piotr` may read, and "Reserve" ends with its own failure message. When the service is back, "Reserve" is refused (403): the rights are read again, and "You have no access" appears.
- The rights are read again with "Try again" and when the user comes back to the window. Then the places appear, or "You have no access" when that is the answer.

### New stay

**Question:** which room can this guest have? **First:** the days and the free rooms.

| Part, from the top | Answers | Behaviour |
| --- | --- | --- |
| Waiting rows | Did I leave somebody without an answer? | Room, period, "waiting for confirmation, m:ss left" or "time to confirm ran out at hh:mm"; a proposal starts with "new dates". **Every one whose time still runs is shown**, the shortest time first. Those whose time ran out follow, the last one to run out first, and only as many as make three rows together. When some are left out, "All waiting (n)" opens Reservations with "Waiting". The row's button opens the reservation |
| Arrival and departure | When? | One field with both days and the number of nights. First click arrival, second departure. The first possible arrival is tomorrow; earlier days cannot be chosen. "Tomorrow" is the later one of the local calendar and of UTC, so the server does not refuse it |
| Number of people | Does it fit? | From 1, starts at 2. It only sorts the rooms and is not stored |
| Free rooms, with their number | Which one? | Name, number of people, "Reserve". The smallest that fits first, then by name. A change of the days or people changes the list at once |
| Too small for n people | What if nothing fits? | A quieter group under the others. These rooms can be reserved too |

- A room shown as free that is inactive or unknown in the list of rooms is left out.
- **Reserve** has no question: the hold is short and can be given up. It answers with the view "held" in the same place.

**Held**, right after "Reserve", for the talk with the guest:

- Badge "Unconfirmed", room, the time that is left (large, with a bar), until when the room is held and what happens then. Under it arrival, departure, nights, for how many people the
  room is.
- **Confirm reservation** (primary) → view "Confirmed", with "New stay" (primary) and "Open reservation".
- **Cancel and choose another room** → cancels at once without a question, because the guest has just said no. Days and people stay.
- Time over → [Time ran out](#one-reservation), here with "Choose another room" in place of "Cancel reservation". It **cancels the reservation whose time ran out** in the same way, otherwise it would
  stay among the waiting ones for good.
- When this cancelling fails: "Could not cancel the reservation" above the view, which stays, and the same button tries again. The user can go on with "New stay" in the navigation; the reservation is
  then among the waiting ones.
- Reserved, but the time could not be read: "Room … is held", without the time that is left, and "Try again". "Confirm reservation" comes with the time.
- Left without an answer → the reservation is among the waiting rows.

| State | What the user sees and can do |
| --- | --- |
| Nothing free | "No free rooms", the period, "Change dates" |
| The room is no longer free (`room.not-available`, `room.unknown`, `room.inactive`) | A message with the name of the room; the list is read again |
| Reserving failed (500, no answer, `concurrency-conflict`) | "Could not reserve room …", with "Try again". The try uses **the same id**. `reservation.already-made` counts as success: the reservation is read and shown |
| Free rooms cannot be checked (Availability or RoomManagement does not answer) | A message in place of the list, with "Try again". It says that existing reservations can still be opened |
| The chosen arrival is no longer possible (`reservation.period-not-in-future`, a screen open over midnight) | An error at the field with the first possible day |
| Right taken away meanwhile (403) | "You no longer have access to this", nothing is lost on the screen |

### Reservations

**Question:** which stay is this guest talking about? **First:** room and days, then the state.

| Part | Behaviour |
| --- | --- |
| Room | One of the rooms of the hotel, found by typing. Inactive ones have "(out of use)" |
| Dates of stay | Any days, also past ones. Shows reservations with at least one night in the period, the proposed one included |
| Clear | Only when a filter is set |
| **Current** (starts here) | Not cancelled, departure after today. The nearest arrival first |
| **Waiting**, with a number | Unconfirmed, or with a proposed period; also overdue and past ones, because nothing ends them by itself. The same order as on New stay: running times first, the shortest on top, then those that ran out, the last one first |
| **Past and cancelled** | Departure today or earlier, or cancelled. The latest first |
| Row | Room, period with nights, state. The whole row opens the page. The filters stay when the user comes back |

- **State in a row:** "Confirmed" as quiet text. Badges only for the others: "Waiting m:ss", "Time ran out", "New dates m:ss", "New dates, time ran out" (attention), "Cancelled" (neutral).
- The year is shown in "Past and cancelled", and elsewhere when it is later than next year.
- 50 rows, then "Show more" and "Showing x of y".

| State | What the user sees |
| --- | --- |
| Nothing fits the filters | That the filter is the reason, "Clear filters" |
| No current reservation | "No current reservations", "New stay" |
| Nothing waiting, nothing past | One quiet line |
| Names of rooms missing (RoomManagement does not answer) | "No name" in every row and one note above. The room filter cannot be used; days, states and all actions can |
| Failed to load | Message with "Try again" |

### One reservation

**Question:** what is the state of this stay, and what can I do for the guest? **First:** state and room. The heading leads back to Reservations.

Facts in every state: arrival and departure with the day of the week, nights, for how many people the room is.

| State | How it is known | Says | Actions (first is primary) |
| --- | --- | --- | --- |
| **Unconfirmed** | `Pending`, time left | Time left, held until, what happens then | Confirm reservation · Change dates · Cancel reservation |
| **Time ran out**, room free | `Pending`, time over, the room is among the free ones for these days | When it ran out; the room is still free, but somebody else may take it | **Reserve again** · Cancel reservation |
| **Time ran out**, room not free | The same, the room is not among the free ones | The room is not free. It can still belong to this reservation, when an error interrupted its confirmation. Who has it is not known, so nothing is said about it. Room out of use: also that it cannot be reserved again | **Try to confirm** · Cancel reservation |
| **Time ran out**, too late | The same, arrival today or earlier | The day of arrival is no longer possible | Cancel reservation (secondary) |
| **Confirmed** | `Confirmed`, no proposal | | Change dates · Cancel reservation (both secondary) |
| **Ended** | `Confirmed`, departure today or earlier | "The stay has ended" | None |
| **New dates unconfirmed** | A proposal with time left | Time left. Both periods, the new one first. The present one stays valid until the confirmation. Which days become free | **Confirm new dates** · Keep present dates |
| **New dates, time ran out** | A proposal with time over, its days are free | The new dates are no longer held; the present ones are still valid | **Choose new dates** · Keep present dates |
| **New dates, time ran out**, not free | The same, its days are not free | The same hint as above | **Try to confirm** · Keep present dates |
| **Cancelled** | `Cancelled` | It cannot be undone | New stay in these dates (secondary), when arrival is still possible |

- An unconfirmed reservation can have a proposal too. Then nothing says that the present dates are valid: "The present dates are not confirmed either."
- **Reserve again** makes a new reservation of the same room and days, then cancels the old one, and shows the new one. Refused, because somebody was faster: the old one is not cancelled, and
  the state becomes "Time ran out", room not free. If only the cancelling fails, a message says that the old one stays among
  the waiting.
- **Every action first reads the present state.** When it is not the one on the screen, nothing is sent: "Somebody has just changed this reservation", and the screen shows the present state. The
  same for `concurrency-conflict` and `reservation.cancelled`. This is how nobody confirms a proposal they have not seen.
- **Room out of use** (`Inactive` in the list of rooms): no new dates can ever be held for it. "Change dates" and "Choose new dates" cannot be used, and a note above the actions says why, and that the stay
  itself does not change. Everything else works; a hold or proposal whose time still runs can be confirmed. When the list of rooms does not answer, nothing is said, and the check in the dialog answers
  "not available".
- `hold.expired` → the state "Time ran out".
- **Confirming failed** (500, no answer) → the state stays, a message says to try again and that a repetition does no harm.
- **Whether the room is free cannot be checked** → the state "Time ran out" says so, with "Try again" and "Cancel reservation".
- **Unknown address, or a hotel without rights** (404) → "This reservation is not here", back to Reservations.

**Change dates** (dialog). Question: can this guest come at another time, in the same room?

- The present period, a calendar, and one line with the result. After both days are chosen it says at once whether **this room** is free then. "Hold new dates" can be used only when it is.
- **While it is checked**, the line says so. **When it cannot be checked** (Availability does not answer): a message that says that, and that the new dates are not held yet, with "Try again", which
  only checks again. The chosen days stay, and "Go back" leaves the reservation as it was.
- **Holding failed** (500, no answer): "Could not hold the new dates" in the dialog, the present dates have not changed, the days stay and the same button tries again.
- The nights of the present stay, and of a proposal that is still held, are hatched and cannot be chosen, with the reason under the calendar. A period may begin on the day of departure and end on the
  day of arrival of the present one.
- "Does the guest want to stay longer?" leads to New stay from the present day of departure, one night. The other way, cancel and reserve again, is not offered as a button, because the room can be
  lost.
- Refused after all: the dialog stays, the reason is in it, the days stay chosen.
- Done: the page shows "New dates unconfirmed".

**Cancel reservation** (dialog): room, period, nights; the room becomes free for others; it cannot be undone. "Keep reservation" · "Cancel reservation" (destructive). It works also when Availability does
not answer. Done: a short message says that the room will be free in a moment.

### Rooms

**Question:** is the list of rooms right? For the manager only. **First:** name and for how many people.

- "Add room" (primary, in the heading), search by name, "In use" (starts here) and "Out of use".
- Rows by name in the order people count: A 101 before A 1000. The menu of a row: "Change room", "Take out of use". Rooms out of use have no menu. A row does not open anything.

| Dialog | Behaviour |
| --- | --- |
| Add room, Change room | Name and number of people, starts at 2. Spaces at the ends of the name are cut off. At most 100 characters can be typed. The same name as another room in use: a hint, not a refusal. Empty name: an error at the field. A refusal of the server is shown at the field it is about (`room.invalid-name`, `room.name-too-long`, `room.invalid-capacity`), and everything typed stays. "Add" repeated after a failure uses the same id; `room.already-registered` counts as success |
| Take out of use | It can no longer be reserved, and this cannot be undone. The number of current reservations with a link to them, and that the **confirmed** ones stay valid. When some are unconfirmed: how many, and that they can be confirmed only while their time runs; afterwards they cannot be reserved again, because the room takes no new hold. None: says so. Not known, because the check failed or the user has no `reservations.read`: says so, and the action can still be used |

`room.inactive` → "This room was just taken out of use", the list is read again. A new room can be reserved after a moment; the message after adding says it.

### Hotels

**Question:** what is my hotel called? For users with `hotels.manage`. **First:** hotels without a name.

- **Rows:** the hotels in which the user has `hotels.manage`; for a user with the right for all hotels every hotel of the list. Name and number of rooms, those out of use included. Hotels without a name
  come first, with "No name" under the shortened id and the button "Give a name". The others are sorted by name, with a menu: "Change name", "Delete hotel". A row does not open anything.
- **A manager cannot add a hotel** with a new id; the server refuses it. For them "add" is "Give a name", and "Add hotel" is not shown.
- **"Add hotel"** (primary, in the heading) is for a user with the right for all hotels. In the Compose setup nobody has it until the settings change.

| Dialog | Behaviour |
| --- | --- |
| Give a name | Names the hotel by its shortened id, and says that everybody who works there will see the name. Rules of the name as for a room: 1 to 100 characters, spaces at the ends cut off, the same name as another hotel is a hint and not a refusal, an error stands at the field and everything typed stays. Afterwards the name is shown everywhere at once, also on top of the navigation |
| Change name | The same, with the present name filled in |
| Add hotel | The same, and a note: adding a hotel gives nobody rights, an administrator does that. Repeating after a failure uses the same id |
| Delete hotel | Only for a hotel without rooms. For a manager it says what really happens: the hotel **loses its name and stays in this list**, because the rights to it stay, and a name can be given again; afterwards the message is "Name of the hotel removed". For a user with the right for all hotels: it disappears from the list, and the message is "Hotel deleted" |

| State | What the user sees |
| --- | --- |
| The hotel has rooms | "Delete hotel" in the menu cannot be used, with the reason under it. A room is never removed, so this is for good |
| Number of rooms cannot be read, or no `rooms.read` in this hotel | "Not known" in place of the number. "Delete hotel" can be used, and the server decides |
| The server refuses because of rooms: one was added meanwhile, or the number was not known | The refusal is in the dialog, the button cannot be used again, the list is read again |
| Somebody else has just given it a name | "This hotel already has a name", the list is read again and shows it. When it is the same name, it counts as done |
| Deleted meanwhile (404) | "This hotel is no longer in the list", the list is read again |
| The deleted hotel was the chosen one | A manager stays in it, with the shortened id on top. A user with the right for all hotels goes on with the first other hotel |
| No hotel at all | Possible only with the right for all hotels: "No hotels yet", "Add the first one." It is then the start page ([The whole application](#the-whole-application)) |
| Failed to load, saving failed | As everywhere: a message with "Try again", the dialog keeps what was typed |

### Narrow window

- The widths are those of the container, not of the window. Up to about 830 px the navigation is behind a menu button. One reservation has a back arrow in its place. With
  several hotels the name of the hotel stands under the title of every page except Hotels.
- Up to about 700 px one month in the calendar. Up to about 580 px: columns become lines (period under the room, state at the end of the row), and fields and actions take the full width, with the
  primary one on top.
- Nothing scrolls sideways at 320 px.

### Not in the mock

Small decisions of the designer, made when the screens were described. None changes the layout.

- "Try to confirm" when the time of a proposal ran out and its days are not free. The mock shows this only for an unconfirmed reservation.
- "Time ran out, too late", "Time ran out" when the room cannot be checked, a failed cancelling or holding, 404 and 403 have no picture.
- Hotels: the number of rooms not known, a hotel named or deleted by somebody else, and an empty list have no picture. The two unknown rights that change only one page are described, not drawn.
- Hotels: after a manager deleted a hotel the mock says "Usunięto hotel", and its refusal says that somebody has just added a room. The [texts](#texts) here are right.
- "No hotel to choose" has no picture. The line about unknown rights is an `Alert` with a button.
- The room filter is found by typing. The mock has a plain list.
- The text of the note about a slow answer stands in the mock on New stay only; it is the same everywhere.

### Examples to check the result

1. `rafal`: New stay → "Reserve" at a room → "Confirm reservation". Two clicks after the page is open, no id seen. Reservations shows it as confirmed.
2. Reserve, close the browser, sign in again: the reservation is among the rows on top of New stay with the time that is really left, also when three others are overdue.
3. Reserve, wait until the time is over without touching anything: the view changes to "Time ran out". "Reserve again" → 15 new minutes, and only one reservation is waiting.
4. A confirmed stay from the 4th to the 7th: in "Change dates" the 4th, 5th and 6th cannot be an arrival, the 7th can. From the 1st to the 4th can be chosen.
5. The same page open in two windows: propose new dates in one, press "Cancel reservation" in the other → "Somebody has just changed this reservation", nothing is cancelled.
6. Stop Availability, press "Reserve", start it, press "Try again": one reservation. While it is stopped, cancelling works.
7. Stop RoomManagement: Reservations shows all rows with "No name".
8. `admin` and `piotr` see "You have no access to reservations". `rafal` does not see "Rooms" and "Hotels".
9. `maria` adds "A 101" for the second time: a hint, and it can be saved. She takes out of use a room with one confirmed and one held reservation:
   the dialog says two, one of them unconfirmed. The held one can be confirmed while its time runs, and "Change dates" cannot be used at either.
10. With rights in two hotels, at 375 px: the name of the hotel is on New stay, Reservations, one reservation and Rooms without opening the navigation.
11. Stop Availability, choose new dates in "Change dates": the dialog says that it cannot be checked. Start it, "Try again": the same days are free, and can be held.
12. `maria`, before any hotel has a name: "Hotel …00000a" on top and one row in Hotels. "Give a name", "Hotel A" → the name is on top at once, and `rafal` sees it after opening the page again. "Add hotel" is
    nowhere.
13. `maria` opens the menu of Hotel A: "Delete hotel" cannot be used and says why.
14. Stop RoomManagement, open the application as `rafal`: New stay and Reservations are there, with the line about the rights. Start it, "Try again": the line goes, and "Rooms" does not appear, because `rafal` is reception.
15. Stop all three services, open the application: "Your rights could not be checked", not "You have no access".

## Texts

Written in both languages, `{…}` is a value. Numbers have plural forms (Polish `one`, `few`, `many`, `other`); the table gives one of them.

**Terms**

| English | Polish | Not | Why |
| --- | --- | --- | --- |
| Stay, Reservation | Pobyt, Rezerwacja | Booking | The stay is what the guest wants, the reservation is what is found and changed later |
| Arrival, Departure | Przyjazd, Wyjazd | Start, End, Check-in | There is no check-in in the system, and "end" hides that the last day is not a night |
| Unconfirmed | Niepotwierdzona | Pending, Oczekująca | Says what is missing. Mews has the same word |
| Held until | Trzymany do | Locked, Zablokowany | The room is held for this guest |
| Dates, New dates | Termin, Nowy termin | Period, Okres | |
| Cancel reservation | Anuluj rezerwację | | "Cancel" and "Anuluj" are used **only** for this. Dialogs are left with "Go back", "Wróć" or what is kept |
| In use, Out of use | Czynne, Wyłączone | Active, Inactive | A room, not an account |

**Navigation and shared**

| English | Polish |
| --- | --- |
| Room reservations | Rezerwacje pokoi |
| New stay · Reservations · Rooms · Hotels | Nowy pobyt · Rezerwacje · Pokoje · Hotele |
| Hotel …{end of the id} | Hotel …{koniec identyfikatora} |
| Change hotel: {hotel} | Zmień hotel: {hotel} |
| Language · Theme · Sign out | Język · Motyw · Wyloguj się |
| Try again | Spróbuj ponownie |
| Go back | Wróć |
| Back to reservations | Wróć do rezerwacji |
| Open navigation · Actions: {room} | Otwórz nawigację · Akcje: {pokój} |
| Previous month · Next month | Poprzedni miesiąc · Następny miesiąc |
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
| {n} people | {n} osoby |

**New stay**

| English | Polish |
| --- | --- |
| waiting for confirmation, {m:ss} left | czeka na potwierdzenie jeszcze {m:ss} |
| new dates waiting for confirmation, {m:ss} left | nowy termin czeka na potwierdzenie jeszcze {m:ss} |
| time to confirm ran out at {hh:mm} | czas na potwierdzenie minął o {hh:mm} |
| Finish · Check | Dokończ · Sprawdź |
| All waiting ({n}) | Wszystkie czekające ({n}) |
| Arrival and departure | Przyjazd i wyjazd |
| The earliest arrival is tomorrow. | Najwcześniejszy przyjazd to jutro. |
| Now choose the day of departure. | Teraz wybierz dzień wyjazdu. |
| The earliest possible arrival is {day}. | Najwcześniejszy możliwy przyjazd to {day}. |
| Number of people | Liczba osób |
| Free rooms | Wolne pokoje |
| No free room is large enough for {n} people. | Żaden wolny pokój nie mieści {n} osób. |
| Too small for {n} people | Za małe dla {n} osób |
| Reserve · Reserving | Zarezerwuj · Rezerwuję |
| No free rooms | Brak wolnych pokoi |
| Change dates | Zmień dni |
| Room {room} is no longer free | Pokój {room} nie jest już wolny |
| The list shows the rooms that are free now in these dates. | Lista pokazuje pokoje, które są teraz wolne w tych dniach. |
| Could not reserve room {room} | Nie udało się zarezerwować pokoju {room} |
| Try again. It will not make a second reservation. | Spróbuj ponownie. Druga rezerwacja nie powstanie. |
| Room {room} is held | Pokój {room} jest trzymany |
| Until when could not be read. The reservation is waiting for confirmation. | Nie udało się odczytać, do kiedy. Rezerwacja czeka na potwierdzenie. |
| Free rooms cannot be checked now | Nie można teraz sprawdzić wolnych pokoi |
| Existing reservations are still available. | Istniejące rezerwacje są nadal dostępne. |

**One reservation**

| English | Polish |
| --- | --- |
| Unconfirmed · Confirmed · Cancelled | Niepotwierdzona · Potwierdzona · Anulowana |
| Time ran out | Czas minął |
| New dates unconfirmed · Time for the new dates ran out | Nowy termin niepotwierdzony · Czas na nowy termin minął |
| {m:ss} to confirm | {m:ss} na potwierdzenie |
| The room is held until {hh:mm}. Without a confirmation it will be free for others again. | Pokój jest trzymany do {hh:mm}. Bez potwierdzenia znów będzie wolny dla innych. |
| Arrival · Departure · Stay · Sleeps | Przyjazd · Wyjazd · Pobyt · Pokój dla |
| Confirm reservation · Confirming | Potwierdź rezerwację · Potwierdzam |
| Cancel and choose another room | Zrezygnuj i wybierz inny pokój |
| The room is reserved. | Pokój jest zarezerwowany. |
| Open reservation | Otwórz rezerwację |
| The reservation was not confirmed by {hh:mm}. | Rezerwacja nie została potwierdzona do {hh:mm}. |
| The room is still free in these dates, but somebody else may take it. | Pokój jest nadal wolny w tych dniach, ale może go zająć ktoś inny. |
| The room is no longer free in these dates. | Pokój nie jest już wolny w tych dniach. |
| If an error interrupted the confirmation of this reservation, it may still have the room. Try to confirm to find out. | Jeśli potwierdzanie tej rezerwacji przerwał błąd, pokój może być nadal jej. Spróbuj potwierdzić, aby to sprawdzić. |
| The room is out of use and cannot be reserved again. | Pokój jest wyłączony z użytku i nie można go ponownie zarezerwować. |
| The room is out of use. This does not change the stay, but no new dates can be chosen for it. | Pokój jest wyłączony z użytku. Tego pobytu to nie zmienia, ale nie można wybrać dla niego nowego terminu. |
| The room could not be reserved again · It is no longer free in these dates. | Pokoju nie udało się zarezerwować ponownie · Nie jest już wolny w tych dniach. |
| Whether the room is still free cannot be checked now. | Nie można teraz sprawdzić, czy pokój jest nadal wolny. |
| The day of arrival has passed, so it can only be cancelled. | Dzień przyjazdu już minął, więc można ją tylko anulować. |
| Reserve again · Choose another room · Try to confirm | Zarezerwuj ponownie · Wybierz inny pokój · Spróbuj potwierdzić |
| The previous reservation could not be cancelled. It stays among the waiting ones. | Nie udało się anulować poprzedniej rezerwacji. Zostaje wśród czekających. |
| The stay has ended. | Pobyt się zakończył. |
| It cannot be undone. | Anulowania nie można cofnąć. |
| New stay in these dates | Nowy pobyt w tych dniach |
| The new dates are held until {hh:mm}. The present ones are valid until you confirm. | Nowy termin jest trzymany do {hh:mm}. Do potwierdzenia ważny jest obecny. |
| The new dates are no longer held. The present ones are still valid. | Nowy termin nie jest już trzymany. Obecny termin jest nadal ważny. |
| The present dates are not confirmed either. | Obecny termin także nie jest potwierdzony. |
| New dates · Present dates | Nowy termin · Obecny termin |
| {n} nights, arrival on {weekday} | {n} noce, przyjazd {weekday} |
| After the confirmation {present dates} will be free again. | Po potwierdzeniu dni {obecny termin} wrócą do wolnych. |
| Confirm new dates · Keep present dates · Choose new dates | Potwierdź nowy termin · Zostaw obecny termin · Wybierz nowy termin |
| Somebody has just changed this reservation | Ktoś przed chwilą zmienił tę rezerwację |
| You see its present state. Check it and decide again. | Widzisz jej obecny stan. Sprawdź go i zdecyduj jeszcze raz. |
| Could not confirm the reservation | Nie udało się potwierdzić rezerwacji |
| Try again. Repeating it does no harm. | Spróbuj ponownie. Powtórzenie niczego nie zepsuje. |
| This reservation is not here | Nie ma tu takiej rezerwacji |

**Change dates, cancel**

| English | Polish |
| --- | --- |
| Change dates · Change dates: {room} | Zmień termin · Zmień termin: {room} |
| Now {dates}, {n} nights | Teraz {termin}, {n} noce |
| Choose the day of arrival. | Wybierz dzień przyjazdu. |
| The new dates cannot share a night with the present ones. | Nowy termin nie może mieć wspólnych nocy z obecnym. |
| Does the guest want to stay longer? Reserve the next nights as a second stay | Gość chce zostać dłużej? Zarezerwuj kolejne noce jako drugi pobyt |
| {dates}, {n} nights: the room is free | {termin}, {n} noce: pokój jest wolny |
| {dates}, {n} nights: the room is not available. Choose other days. | {termin}, {n} noce: pokój jest niedostępny. Wybierz inne dni. |
| Checking whether the room is free. | Sprawdzam, czy pokój jest wolny. |
| It cannot be checked now whether the room is free · The new dates {dates} are not held yet. | Nie można teraz sprawdzić, czy pokój jest wolny · Nowy termin {termin} nie jest jeszcze zarezerwowany. |
| Hold new dates | Zarezerwuj nowy termin |
| Could not hold the new dates · Try again. The present dates have not changed. | Nie udało się zarezerwować nowego terminu · Spróbuj ponownie. Obecny termin się nie zmienił. |
| Cancel reservation · Keep reservation | Anuluj rezerwację · Zostaw rezerwację |
| The room will be free for others again. This cannot be undone. | Pokój będzie znów wolny dla innych. Anulowania nie można cofnąć. |
| Could not cancel the reservation | Nie udało się anulować rezerwacji |

**Reservations**

| English | Polish |
| --- | --- |
| Room · All · (out of use) | Pokój · Wszystkie · (wyłączony) |
| Dates of stay · Any | Dni pobytu · Dowolne |
| Reservations with at least one night in these dates. | Rezerwacje, które obejmują choć jedną noc z tych dni. |
| Clear | Wyczyść |
| Current · Waiting · Past and cancelled | Aktualne · Czekające · Minione i anulowane |
| Room · Dates · State | Pokój · Dni · Stan |
| Waiting {m:ss} · New dates {m:ss} · New dates, time ran out | Czeka {m:ss} · Nowy termin {m:ss} · Nowy termin, czas minął |
| No name | Brak nazwy |
| Names of rooms are not available at the moment. The reservations are up to date. | Nazwy pokoi są chwilowo niedostępne. Rezerwacje są aktualne. |
| Nothing fits the filters | Nic nie pasuje do filtrów |
| Change the room or the dates, or look at past and cancelled ones. | Zmień pokój lub dni albo sprawdź minione i anulowane. |
| Clear filters | Wyczyść filtry |
| No current reservations | Nie ma aktualnych rezerwacji |
| Start with the dates and a room. | Zacznij od wyboru dni i pokoju. |
| Nothing is waiting for a confirmation. | Nic nie czeka na potwierdzenie. |
| No past or cancelled reservations. | Nie ma minionych ani anulowanych rezerwacji. |
| Show more · Showing {x} of {y} | Pokaż więcej · Pokazano {x} z {y} |
| Could not load the reservations | Nie udało się wczytać rezerwacji |
| Check the connection and try again. | Sprawdź połączenie i spróbuj ponownie. |

**Rooms**

| English | Polish |
| --- | --- |
| Room name · Search | Nazwa pokoju · Szukaj |
| In use · Out of use | Czynne · Wyłączone |
| Name · Sleeps | Nazwa · Dla ilu osób |
| Add room · Change room · Save changes | Dodaj pokój · Zmień pokój · Zapisz zmiany |
| For example A 101 | Na przykład A 101 |
| Enter the name of the room. | Wpisz nazwę pokoju. |
| The name can have at most 100 characters. | Nazwa może mieć najwyżej 100 znaków. |
| The room must be for at least one person. | Pokój musi być co najmniej dla jednej osoby. |
| A room in use already has this name. They are easy to mix up. | Jest już czynny pokój o tej nazwie. Łatwo je pomylić. |
| Take out of use · Take out of use: {room} | Wyłącz z użytku · Wyłącz pokój z użytku: {room} |
| It can no longer be reserved. The room cannot be put back into use. | Nie będzie można go rezerwować. Pokoju nie da się ponownie włączyć. |
| This room has {n} current reservations | Ten pokój ma {n} aktualne rezerwacje |
| Confirmed ones stay valid. · See reservations | Potwierdzone pozostaną ważne. · Zobacz rezerwacje |
| {n} reservations are not confirmed. They can be confirmed only while their time runs. | {n} rezerwacje nie są potwierdzone. Można je potwierdzić tylko, dopóki nie minie czas. |
| The room has no current reservations. | Pokój nie ma aktualnych rezerwacji. |
| It is not known whether the room has reservations. Confirmed ones stay valid. | Nie wiadomo, czy pokój ma rezerwacje. Potwierdzone pozostaną ważne. |
| Keep room · Take room out of use | Zostaw pokój · Wyłącz pokój |
| This room was just taken out of use | Ten pokój został przed chwilą wyłączony |
| There is no such room · Nothing fits "{text}". | Nie ma takiego pokoju · Nic nie pasuje do „{text}”. |
| There are no rooms here · Add the first room, so that it can be reserved. | Nie ma tu pokoi · Dodaj pierwszy pokój, aby można go było rezerwować. |
| No room is out of use. | Żaden pokój nie jest wyłączony z użytku. |
| Could not load the rooms · Could not save the room | Nie udało się wczytać pokoi · Nie udało się zapisać pokoju |

**Hotels**

| English | Polish |
| --- | --- |
| Name · Rooms | Nazwa · Pokoje |
| {n} rooms · No rooms · Not known | {n} pokoje · Brak pokoi · Nie wiadomo |
| No name | Bez nazwy |
| Give a name · Give the hotel a name | Nadaj nazwę · Nadaj nazwę hotelowi |
| {hotel}. Everybody who works there will see the name. | {hotel}. Nazwę zobaczą wszyscy, którzy w nim pracują. |
| For example Hotel Baltic | Na przykład Hotel Bałtyk |
| Change name · Change the name of the hotel · Save name | Zmień nazwę · Zmień nazwę hotelu · Zapisz nazwę |
| Add hotel | Dodaj hotel |
| Adding a hotel gives nobody rights. An administrator does that. | Dodanie hotelu nie daje nikomu uprawnień. Nadaje je administrator. |
| Enter the name of the hotel. | Wpisz nazwę hotelu. |
| Another hotel already has this name. They are easy to mix up. | Inny hotel ma już tę nazwę. Łatwo je pomylić. |
| Delete hotel · Delete hotel: {hotel} · Keep hotel | Usuń hotel · Usuń hotel: {hotel} · Zostaw hotel |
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

"Shared part" is a composition in `web/iam/admin/shared`. Whether the example uses that code or makes its own is not decided here. The names were checked in the packed version in
`web/iam/vendor`; no screen was built.

| On the screen | Made of |
| --- | --- |
| Frame, pages, navigation | `AppShell`, `AppNavigationFrame`, `NavigationRow` with `Badge` in `trailing`, `AppWorkspace`, `WorkspaceHeader`; as in `Page` and `DetailPage` |
| Name of the hotel in a narrow window | `subtitle` of `WorkspaceHeader`. The header can cut a long name; the whole name is in the navigation |
| User | `AccountMenu` with the language and theme items |
| Hotel, several | Composition: a menu at the place of the brand. One hotel is plain text |
| Calendar | **Gap 1** |
| Number of people | `NumberInput` with `showSteppers` in a `Field` |
| Free rooms, reservations, rooms | `InformationList`, as `List` and `Row`. A row of a free room does not open, its `Button` acts. A row of a reservation opens. Rooms have an `OverflowMenu`, destructive item last |
| Hotels | As Rooms. "Give a name" is a `secondary` button at the end of the row. "Delete hotel" that cannot be used is a disabled `MenuItem` with its `description` |
| Rights not known | `Alert` (`attention`) with a small `secondary` `Button` in `actions` for a part, as for the other failures; `EmptyState` (`pane`) for all |
| Waiting rows | `InformationList` rows with an icon and a `ghost` button; no box |
| Room filter · its states | `Combobox` · `SegmentedControl` |
| State | `Badge` with a text: `attention`, `success`, `neutral` |
| Time left | Composition: text with `tabular-nums` and `Progress` (`continuous`). The bar has the colour of the component, not the brown of the mock |
| Facts | `DescriptionList` |
| Messages | `Alert` (failed, no longer free, changed by somebody), `InlineNote` (hints), `Toast` (done) |
| Dialogs | `Dialog`, as `FormDialog`; with `danger` for cancelling and taking out of use. The first button needs its own text, because `FormDialog` always says "Cancel" |
| Nothing there, no access | `EmptyState`, `pane` for a page and `inline` for a section |
| Loading | `Skeleton`; `Spinner` in the pressed button |

**Gap 1: a calendar for a stay.** `DateRangePicker` shows one month, always in a panel under a field, and needs "Done" after the choice. Its calendar cannot be used alone. The mock, accepted by the
owner (S4), has two months where there is room, closes with the second day, and stands open in a dialog.

- The example gets its own calendar, made with the tokens of Nevo UI. It is written so that it can be moved: days, blocked nights and texts come from outside, and it knows nothing about rooms.
- It needs: the first possible day; nights that cannot be chosen, with the reason beside; at least one night; an arrival on a day of departure and the other way round; the keyboard and names of the days
  for a screen reader; one month when it is narrow.
- It is based on `react-aria-components`, which Nevo UI uses inside; its range calendar can block days depending on the chosen arrival. The owner approved it as a direct dependency of the example, in
  the version Nevo UI uses, 1.23.0 today ([Data and API](backend.md#beyond-the-api)).
- The proposal to move it to Nevo UI comes after it works here. It is recorded as an idea of this Specification.

## Left out on purpose

| What | Why |
| --- | --- |
| A calendar of all rooms (rooms down, days across) | The first thought for a hotel, but no read says why or until when a room is taken, and reception asks about one guest at a time |
| Guest, contact, note, price | Not in the system (D4). Nothing on the screens pretends to have them, and the number of people is not stored |
| Dashboard, numbers, occupancy | Nobody comes for them |
| Ids of rooms and reservations, also shortened | They help neither reception nor the guest (U4). Without a name a row says "No name" |
| Which service failed, codes of refusals | U4. The documentation explains it |
| "Cancel reservation" beside a proposed period | S3: one question at a time |
| A question before "Reserve", "Confirm" and "Cancel and choose another room" | The first two are the work itself, and the third gives up a hold that is a few minutes old |
| Confirming from the list | The details have to be agreed with the guest first, and the present state read |
| A list of rooms for reception | Assumption not contradicted: they see rooms where they choose one |
| Reservations and rooms of all hotels in one list | One hotel at a time; the rows would need a hotel each |
| An address, a description or a picture of a hotel | A hotel is an id and a name (U7) |
| Giving rights to a hotel | Rights are in the settings of the services; the screen only says so |
| "Add hotel" that a manager could press and be refused | They have rights only for hotels named in the settings |
| Choosing the room of an existing reservation | The domain has no such action; it is a new reservation |
| Maintenance | U1. Such a room is only "not free" |
| Who reserved and when | Not stored |
| Notifications, sound when the time runs out | Not asked for. The number in the navigation stays until somebody acts |
