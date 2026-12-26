# UX

Decided with the owner on 2026-12-26 (U1 to U6 in the [overview](overview.md#owner-decisions-2026-12-26)). *Assumption* marks what nobody has confirmed. What the
API has today is in [Screen data](screen-data.md).

## User and goal

The person in front of the screen is a **developer who tries out NEvo in the role of a hotel employee** (U4). The screens are designed for the employee: if
reception could work with them, the developer understands the system without reading about it.

| | Reception | Hotel manager |
| --- | --- | --- |
| Comes to | Answer a guest on the phone or at the desk | Keep the list of rooms right, and stand in for reception |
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
| Which hotel | Name, and in which hotels I have rights | Work in the wrong hotel | **Missing:** names of hotels, rights and hotels of the user |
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
2. A name for each hotel. The domain has no hotel and stays so, therefore names come from settings. *Assumption;* a hotel without a name shows a shortened id.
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
