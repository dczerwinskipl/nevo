# Rooms and hotels: edits beside the present values

Step 1, screens on made-up data. Waiting for the owner's acceptance; the accepted version and wording are recorded here when it is given.

## Screens to accept

### How to open them

Run the booking system as [the guide says](../../../../../docs/development/booking-frontend.md#commands) and `npm run dev`, sign in as `maria`, and add
`?madeUp=…` to the address of a panel. The presses named below then send nothing; `shared/made-up.ts` answers them. Without the parameter, and in a
production build, everything works as before. Somebody who changed a room has raised its capacity by one; a hotel got `& Spa` after its name.

| # | Screen | Address | What to do |
|---|---|---|---|
| 1 | Room, save refused | `/rooms/{id}?madeUp=changed` | Type a name or a number, "Save changes". Press it again: saved. |
| 2 | Room, take out of use refused | `/rooms/{id}?madeUp=changed` | "Take out of use", confirm. The question closes. Ask and confirm again: done. |
| 3 | Room added already | `/rooms/new?madeUp=added` | Type the name of the first room and another number, "Add room". That room opens with the typed values. |
| 4 | Room out of use meanwhile | `/rooms/{id}?madeUp=gone` | Type, "Save changes". |
| 5 | Hotel, save refused | `/hotels/{id}?madeUp=changed` | Type a name, "Save name". |
| 6 | Hotel, delete refused | `/hotels/{id}?madeUp=changed` of a hotel without rooms | "Delete hotel", confirm, then once more. |
| 7 | Hotel added already | `/hotels/new?madeUp=added` | Type a name, "Add hotel". The first named hotel opens. |
| 8 | Hotel deleted meanwhile | `/hotels/{id}?madeUp=gone` | Type, "Save name". |
| 9 | Hotel named meanwhile | `/hotels/{id}?madeUp=changed` of a hotel without a name | Type a name, "Save name". |

### What each state shows

- Under a field whose content is not the present value: "Present value: …". A field the user did not touch shows the present value itself, without a note.
- The message stands above the button it is about, where a failure stands today.
- "Use present values" drops what was typed; the focus goes to the name field. It is offered only while a field differs.
- After a refused "Take out of use" or "Delete hotel" the question is closed, and only a new question and confirmation act.
- Out of use or deleted: what was typed stays, read only, and can be selected. "Save" cannot be used; "Take out of use" and "Delete hotel" are not there.
  A deleted hotel has no present value to show.

### Wording

| Place | English | Polish |
|---|---|---|
| Title, room changed | Somebody changed this room | Ktoś zmienił ten pokój |
| Title, hotel changed | Somebody changed this hotel | Ktoś zmienił ten hotel |
| Title, room added already | This room was already added | Ten pokój został już dodany |
| Title, hotel added already | This hotel was already added | Ten hotel został już dodany |
| Title, hotel named meanwhile (present text) | This hotel already has a name | Ten hotel ma już nazwę |
| Title, room out of use (present text) | This room was just taken out of use | Ten pokój został przed chwilą wyłączony |
| Title, hotel deleted (present text) | This hotel is no longer in the list | Tego hotelu nie ma już na liście |
| Save refused | Your entries are still here. Compare them with the present values and save again. | Twoje wpisy są zachowane. Porównaj je z obecnymi wartościami i zapisz ponownie. |
| Take out of use or delete refused | Look at the present state and confirm again. | Sprawdź obecny stan i potwierdź ponownie. |
| Added already | Compare your entries with the present values. Nothing is saved until you press “Save changes” / “Save name”. | Porównaj swoje wpisy z obecnymi wartościami. Nic nie zostanie zapisane, dopóki nie naciśniesz „Zapisz zmiany” / „Zapisz nazwę”. |
| No field differs | The present values are the same as yours. There is nothing to save. | Obecne wartości są takie same jak Twoje. Nie ma czego zapisywać. |
| Cannot be saved | It cannot be saved. What you typed is still here. | Nie można tego zapisać. Twoje wpisy są zachowane. |
| Under a field | Present value: {value} | Obecna wartość: {value} |
| Button | Use present values | Użyj obecnych wartości |

The messages after a done action ("Changes saved: …" and the others) are the present ones.

### Focus, widths, themes

- After a refused save the focus stays on the pressed button. After a refused confirmation it returns to the button that asked. When the save button can no
  longer be used, it goes to the heading of the panel. Enter in a field does what the save button does.
- Looked at in headless Edge with a made-up identity host and API: states 1 to 8 at 1440, 1024, 375 and 320 px in English and Polish in the light theme,
  in the dark theme in English at 1440 and 375 and in Polish at 1024 and 320; state 9 at 1440 and 375 in English. Longest names at 1440 and 320 (states
  1 and 5). Nothing was wider than the window.
- Not tried: a real backend, a screen reader, a real phone, and a pass with the Tab key through each state.
- The "No field differs" text was not opened.

## Differences from the mockup

There was no mockup and no earlier preview. Compared with the present screens, only the states above are new. Choices made here that the owner accepts or
changes with these screens:

- "Use present values" is a new button, for "or drops the draft" of scenario S1.
- What somebody else changed in a field the user did not touch is not marked.
- "No field differs" is a text that Behaviour does not name.

What the made-up data does not show, and the full implementation brings: a deleted hotel and a room out of use also leave their lists, and the panel then
has to stay with what was typed; the present values come from a new reading; drafts after a reload and lost rights belong to the recovery screens.
