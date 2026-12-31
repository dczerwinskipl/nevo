# Change dates after the reservation changes

Step 1, screens on made-up data. Waiting for the owner's acceptance; the accepted version and wording are recorded here when it is given.

## Screens to accept

### How to open them

Run the booking system as [the guide says](../../../../../docs/development/booking-frontend.md#commands) and `npm run dev`, sign in as `maria`, and open
`/reservations/{id}/dates?madeUp=…` of a reservation whose dates can be changed. Choose free days and press "Hold new dates": nothing is sent, and the
step shows what somebody else did meanwhile (`shared/made-up.ts`). Add `&open` to see it already done when the step is opened by its address. Without
the parameter, and in a production build, everything works as before.

| # | Screen | `madeUp=` | What to do |
|---|---|---|---|
| 1 | Changed, the days still fit | `changed` (one night longer) | Choose days that do not begin on the day of departure, press. Press again to confirm: the reservation opens. |
| 2 | Changed, the days no longer fit | `unfit` (moved onto the first chosen night) | Choose days, press. |
| 3 | A colleague's change waits | `proposal` (waits 30 seconds) | Choose days, press. After 30 seconds the days can be confirmed again. |
| 4 | Cancelled | `cancelled` | Choose days, press. |
| 5 | The stay has ended | `ended` | Choose days, press. |
| 6 | The time to confirm ran out | `ran-out` | Choose days, press. |
| 7 | By its address, a change waits | `proposal&open` | Open the address. |
| 8 | By its address, cancelled | `cancelled&open` | Open the address. |

### What each state shows

- The step stays open and the chosen days stay in it.
- The message stands above "Hold new dates". The same button is the new confirmation; nothing is sent until it is pressed.
- New dates possible: under the room "Now …" shows the present days, the calendar keeps the chosen days, and the room is checked again. Days that share a
  night with what is taken now get the present line "the room is not available. Choose other days." and the button cannot be used.
- Not possible now: the calendar is replaced by the present state, the waiting change (as the panel of the reservation shows it) and "Chosen days". The
  days are read only. The button cannot be used.
- No longer possible: the present state, "Present dates" and "Chosen days", read only. The button cannot be used.
- By its address: the same without "Chosen days" and without the sentence about them.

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
- A change that comes without a press does not move the focus. A focus that was in the calendar is lost when the calendar goes; step 2 keeps it.
- Looked at in headless Edge with a made-up identity host and API: states 1 to 8 at 1440, 1024, 375 and 320 px in English and Polish in the light theme,
  in the dark theme in English at 1440 and 375 and in Polish at 1024 and 320. The longest room name at 1440 and 320. Nothing was wider than the window.
- Not tried: a real backend, a screen reader, a real phone, and a pass with the Tab key through each state.

## Differences from the mockup

There was no initial mockup and no earlier preview. Compared with the present screens:

- Today the step closes when the reservation changes and the chosen days are lost. Opened by its address when new dates are not possible, it leads back
  to the reservation. Now it stays and says why (V3, N6, K11).
- The confirmation after a change is the same button, with the message above it. There is no extra question.
- When the days cannot be sent, the calendar is not shown; the chosen days are written out.
- A chosen night that is taken now is marked by the line under the calendar and the message, not clearly in the calendar, where the chosen colour covers
  the hatching.
- On the made-up data the list behind the panel does not change.
