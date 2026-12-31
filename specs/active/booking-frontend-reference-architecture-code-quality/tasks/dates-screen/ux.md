# Change dates after the reservation changes

**Accepted by the owner** ("Screens accepted", step 1 of this Task): the screens and the wording below, as in the pictures of this Task (commit
`0508744d`). Step 2 connected them to the real reading of the reservation; the made-up trigger is gone. The pictures show the accepted version.

## Screens to accept

### How to open them

Run the booking system as [the guide says](../../../../../docs/development/booking-frontend.md#commands) and `npm run dev`, sign in as `maria`, open
"Change dates" of a reservation, choose free days, and change the same reservation in a second window. Come back to the first window, or press "Hold new
dates": the step reads the reservation and shows what changed.

| # | Screen | What happens in the second window |
|---|---|---|
| 1 | Changed, the days still fit | A change of dates is held and confirmed, away from the chosen days. |
| 2 | Changed, the days no longer fit | A change of dates onto the chosen days is held and confirmed. |
| 3 | A colleague's change waits | New dates are held and not confirmed. When the time runs out, or they are dropped, the days can be confirmed again. |
| 4 | Cancelled | The reservation is cancelled. |
| 5 | The stay has ended | Cannot be made by hand on the day; open the address of a past reservation. |
| 6 | The time to confirm ran out | Nothing: wait for the time of an unconfirmed reservation. |
| 7, 8 | By its address | Open `/reservations/{id}/dates` of a reservation with waiting new dates, or of a cancelled one. |

### What each state shows

- The step stays open and the chosen days stay in it.
- The message stands above "Hold new dates". The same button is the new confirmation; nothing is sent until it is pressed.
- New dates possible: under the room "Now …" shows the present days, the calendar keeps the chosen days, and the room is checked again. Days that share a
  night with what is taken now get the present line "the room is not available. Choose other days." and the button cannot be used.
- Not possible now: the calendar is replaced by the present state, the waiting change (as the panel of the reservation shows it) and "Chosen days". The
  days are read only. The button cannot be used.
- No longer possible: the present state, "Present dates" and "Chosen days", read only. The button cannot be used.
- By its address: the same without "Chosen days" and without the sentence about them.
- The room is not free after a change, by the answer of Availability: the line under the calendar and "Your days no longer fit" above the button. For a room
  out of use the message says the present "You see its present state. Check it and decide again.", as other days would not help.
- After a lost answer, with other days chosen since (K8): when a reading, or the next press, finds the proposal of the first press, the step stays in state
  3 with that proposal and the other days under "Chosen days". With the same days still chosen it goes back to the reservation, as before.

### Wording

| Place | English | Polish |
|---|---|---|
| Title, changed (present text) | Somebody has just changed this reservation | Ktoś przed chwilą zmienił tę rezerwację |
| The days fit | Check your days and confirm again. | Sprawdź wybrane dni i potwierdź ponownie. |
| The days no longer fit | Your days no longer fit. Choose other days. | Wybrane dni już nie pasują. Wybierz inne dni. |
| Title, not now | New dates cannot be sent now | Nie można teraz wysłać nowego terminu |
| Why not now | Another change of dates waits for a confirmation. | Inna zmiana terminu czeka na potwierdzenie. |
| Title, no longer | New dates can no longer be chosen | Nie można już wybrać nowego terminu |
| Why, cancelled | The reservation was cancelled. | Rezerwacja została anulowana. |
| Why, ended | The stay has ended. | Pobyt już się zakończył. |
| Why, time ran out | The time to confirm the reservation has run out. | Czas na potwierdzenie rezerwacji minął. |
| After "why", with chosen days | The days you chose are still here. | Wybrane dni są zachowane. |
| Label | Chosen days | Wybrane dni |
| Button (present text) | Hold new dates | Zarezerwuj nowy termin |

A change that was found with no days chosen says the present hint "You see its present state. Check it and decide again." The other texts on these screens
are the present ones.

### Focus, widths, themes

- After a press that finds a change, the focus goes to the room and its present state. After the confirmation it is where today's way back puts it.
- A change that comes without a press does not move the focus. When the calendar goes while it has the focus, the focus goes to the room and its present
  state.
- Step 1: looked at in headless Edge with a made-up identity host and API: states 1 to 8 at 1440, 1024, 375 and 320 px in English and Polish in the light theme,
  in the dark theme in English at 1440 and 375 and in Polish at 1024 and 320. The longest room name at 1440 and 320. Nothing was wider than the window.
- Step 2: the same states, widths, languages and themes again, from readings of a made-up API. They match the accepted pictures, except that the focus
  ring is seen around the room and its state when the focus was in the calendar.
- Not tried: a real backend, a screen reader, a real phone, and a pass with the Tab key through each state.

## Differences from the mockup

There was no initial mockup and no earlier preview. Compared with the present screens:

- Today the step closes when the reservation changes and the chosen days are lost. Opened by its address when new dates are not possible, it leads back
  to the reservation. Now it stays and says why (V3, N6, K11).
- The confirmation after a change is the same button, with the message above it. There is no extra question.
- When the days cannot be sent, the calendar is not shown; the chosen days are written out.
- A chosen night that is taken now is marked by the line under the calendar and the message, not clearly in the calendar, where the chosen colour covers
  the hatching.
- Chosen days are kept while the panel stays built. A change between the wide and the phone layout, a reload, a lost right or a reservation that is not
  found any more still drops them; the Tasks that connect the step store and recovery keep them.
